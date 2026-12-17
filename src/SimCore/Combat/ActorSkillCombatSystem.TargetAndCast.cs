using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    private void SpawnIceRainShardWave(
        SimWorld world, RealmMasterCatalog catalog, int casterIdx, uint casterGen, byte casterDir, int targetIdx, SkillDefinition skill, byte level)
    {
        if (!TryGetActorPosition(world, targetIdx, out float tx, out float ty, out _, out _)) return;
        uint tGen = GetActorGen(world, targetIdx);
        for (int j = 0; j < 6; j++)
        {
            float ox = -25f + (float)(NextDouble() * 50.0);
            float oy = -25f + (float)(NextDouble() * 50.0);
            Projectiles.SpawnProjectile(catalog, new RealmProjectileSpawnArgs
            {
                CasterActorIndex = casterIdx,
                CasterGen = casterGen,
                TargetActorIndex = targetIdx,
                TargetGen = tGen,
                Skill = skill,
                SkillLevel = level,
                StartX = tx + ox + 50f,
                StartY = ty + oy - 160f,
                TargetX = tx + ox,
                TargetY = ty + oy,
                CasterDir = (CharacterDirection)casterDir,
                MotionKind = RealmProjectileMotionKind.SkyRain,
                InitialAngleDeg = -1,
                DamageOverride = -1,
                VisualOnly = true,
                ArrowIdOverride = -1
            });
        }
    }

    private void ExecuteSelfBuff(SimWorld world, RealmMasterCatalog catalog, int casterIdx, int casterTeam, SkillDefinition skill, int level, int targetIdx)
    {
        int recipientIdx = casterIdx;
        if (skill.CanBuffAlly && targetIdx >= 0 && targetIdx != casterIdx &&
            TryGetActorTeam(world, targetIdx, out int tTeam) && !AreTeamsHostile(world, casterTeam, tTeam) &&
            IsActorAlive(world, targetIdx, GetActorGen(world, targetIdx)))
        {
            recipientIdx = targetIdx;
        }

        if (skill.ApplyBuffId < 0) return;
        BuffDefinition? buffDef = catalog.GetBuff(skill.ApplyBuffId);
        if (buffDef == null) return;

        Buffs.ApplyBuff(recipientIdx, buffDef, level, casterIdx);
        if (TryGetActorPosition(world, recipientIdx, out float rx, out float ry, out _, out _))
        {
            if (!string.IsNullOrEmpty(buffDef.FloatingLabel))
            {
                uint col = CombatSystem.ParseHexColorRgba(buffDef.LabelColorHex, 0x80DEEAFFu);
                Vfx.SpawnPopup(RealmPopupLabelKind.BuffLabel, DamagePopupKind.Status, rx, ry - 26f, 0, (short)buffDef.Id, col);
            }
            if (buffDef.EffectId >= 0)
            {
                CombatEffectLayer layer = buffDef.IsCenter ? CombatEffectLayer.High : CombatEffectLayer.Low;
                Vfx.SpawnClassicEffect(catalog, buffDef.EffectId, rx, ry - (buffDef.IsCenter ? 16f : 4f), layer, loops: 2);
            }
        }
    }

    private int CollectTargets(
        SimWorld world, int casterIdx, int casterTeam, SkillDefinition skill, int primaryTargetIdx, uint primaryTargetGen, Span<int> dest)
    {
        if (!IsActorAlive(world, primaryTargetIdx, primaryTargetGen)) return 0;
        if (!TryGetActorPosition(world, primaryTargetIdx, out float px, out float py, out _, out _)) return 0;

        int count = 0;
        dest[count++] = primaryTargetIdx;
        if (!skill.IsAoe || skill.AoeRadius <= 0)
            return count;

        if (world.SpatialGrid.HasCells)
        {
            Span<int> nearby = stackalloc int[32];
            UnitStore store = world.Store;
            int n = world.SpatialGrid.QueryRadius(store, px, py, skill.AoeRadius, SpatialHashGrid.PlaneGround, nearby);
            float radSq = skill.AoeRadius * (float)skill.AoeRadius;
            for (int i = 0; i < n && count < dest.Length; i++)
            {
                int slot = nearby[i];
                if (slot == primaryTargetIdx || slot == casterIdx) continue;
                if ((store.Flags[slot] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active) continue;
                if (!AreTeamsHostile(world, casterTeam, store.TeamId[slot])) continue;
                float dx = store.PosX[slot] - px;
                float dy = store.PosY[slot] - py;
                if (dx * dx + dy * dy <= radSq)
                    dest[count++] = slot;
            }
        }
        AppendAoeWorldMonsters(world, casterTeam, primaryTargetIdx, px, py, skill.AoeRadius, dest, ref count);
        return count;
    }

    private RealmProjectileSpawnArgs BuildProjectileArgs(
        SimWorld world, RealmMasterCatalog catalog, int casterIdx, uint casterGen,
        in ActorProfileData casterProfile, float cx, float cy, byte casterDir,
        int targetIdx, SkillDefinition skill, byte level,
        RealmProjectileMotionKind motion, int angleOverride = -1, int hitDivisor = 1)
    {
        int dxOff = 0, dyOff = -18;
        CharacterClassDef? clsDef = (uint)casterProfile.ClassId < (uint)catalog.ClassesById.Length ? catalog.ClassesById[casterProfile.ClassId] : null;
        if (clsDef != null && clsDef.SplashOffset.Count > 0)
        {
            int dIdx = Math.Clamp((int)casterDir, 0, clsDef.SplashOffset.Count - 1);
            dxOff = clsDef.SplashOffset[dIdx].Dx;
            dyOff = clsDef.SplashOffset[dIdx].Dy;
        }

        TryGetActorState(world, casterIdx, out _, out _, out _, out _, out _, out _, out _, out CombatantStats casterStats);
        TryGetActorState(world, targetIdx, out _, out float tx, out float ty, out _, out uint targetGen, out _, out _, out CombatantStats targetStats);
        TryGetActorPosition(world, targetIdx, out _, out _, out int targetH, out float targetKnockZ);

        ActorBuffModifiers atkMods = Buffs.GetModifiers(casterIdx);
        ActorBuffModifiers defMods = Buffs.GetModifiers(targetIdx);
        DamageCalculationResult dmg = CalculateDamage(in casterStats, in targetStats, skill, level, in atkMods, in defMods, isAttackingMob: true, ref _rngState);
        int perHitDmg = Math.Max(0, dmg.FinalDamage / Math.Max(1, hitDivisor));
        DamageCalculationResult scaledHit = dmg with { FinalDamage = perHitDmg };

        float targetCenterY = motion == RealmProjectileMotionKind.SkyRain
            ? ty
            : ty + targetKnockZ - Math.Max(10, targetH / 2);
        bool isMounted = casterProfile.MountKind != (byte)MountCategory.None && casterProfile.MountIndex >= 0;
        float mountOffsetY = isMounted ? -10f : 0f;

        return new RealmProjectileSpawnArgs
        {
            CasterActorIndex = casterIdx,
            CasterGen = casterGen,
            TargetActorIndex = targetIdx,
            TargetGen = targetGen,
            Skill = skill,
            SkillLevel = level,
            StartX = cx + dxOff,
            StartY = cy + dyOff + mountOffsetY,
            TargetX = tx,
            TargetY = targetCenterY,
            CasterDir = (CharacterDirection)casterDir,
            MotionKind = motion,
            InitialAngleDeg = angleOverride,
            DamageOverride = perHitDmg,
            HasPrecomputedHit = true,
            PrecomputedHit = scaledHit,
            VisualOnly = false,
            ArrowIdOverride = -1
        };
    }

    private void TickPendingApproaches(SimWorld world, RealmMasterCatalog catalog, float dt)
    {
        _isTickingApproaches = true;
        try
        {
            for (int i = _pendingApproachCount - 1; i >= 0; i--)
            {
                if (i >= _pendingApproachCount) continue;
                ref PendingApproachSlot req = ref _pendingApproaches[i];
                if (req.CasterActorIndex < 0 ||
                    !IsActorAlive(world, req.CasterActorIndex, req.CasterGen) ||
                    !IsActorAlive(world, req.TargetActorIndex, req.TargetGen) ||
                    Buffs.IsCrowdControlled(req.CasterActorIndex) ||
                    ShouldDropPendingApproachForManualOrder(world, req.CasterActorIndex, req.TargetActorIndex))
                {
                    _pendingApproachCount--;
                    if (i < _pendingApproachCount) _pendingApproaches[i] = _pendingApproaches[_pendingApproachCount];
                    continue;
                }

                SkillDefinition? skill = req.IsClanSkill != 0
                    ? catalog.GetClanSkill(req.SkillId)
                    : catalog.GetClassSkill(req.ClassId, req.SkillId);
                if (skill == null ||
                    !TryGetActorPosition(world, req.CasterActorIndex, out float cx, out float cy, out _, out _) ||
                    !TryGetActorPosition(world, req.TargetActorIndex, out float tx, out float ty, out _, out _))
                {
                    _pendingApproachCount--;
                    if (i < _pendingApproachCount) _pendingApproaches[i] = _pendingApproaches[_pendingApproachCount];
                    continue;
                }

                req.ApproachElapsedSec += dt;
                float effRange = ComputeEffectiveSkillRange(world, req.CasterActorIndex, req.TargetActorIndex, skill.Range);
                float commitRange = ComputeApproachCommitRange(effRange);
                float dist = Distance(cx, cy, tx, ty);

                int mpCost = ActorBuffCooldownStore.ReadLevelValue(skill.MpCostByLevel, req.SkillLevel);
                bool readyToCast = TryGetActorState(world, req.CasterActorIndex, out _, out _, out _, out _, out _, out _, out int casterTeam, out CombatantStats cStats) &&
                    cStats.CurrentMp >= mpCost &&
                    Buffs.GetCooldownRemaining(req.CasterActorIndex, req.SkillId, req.IsClanSkill != 0) <= 0f;

                if (readyToCast && (dist <= commitRange || (dist <= effRange && req.ApproachElapsedSec >= 0.35f)))
                {
                    PendingApproachSlot copy = req;
                    _pendingApproachCount--;
                    if (i < _pendingApproachCount) _pendingApproaches[i] = _pendingApproaches[_pendingApproachCount];

                    ClearTemporaryApproachOrder(world, copy.CasterActorIndex);
                    ExecuteSkillNow(world, catalog, copy.CasterActorIndex, copy.CasterGen, casterTeam, skill, copy.SkillLevel, copy.TargetActorIndex, mpCost);
                }
                else if (dist > commitRange)
                {
                    IssueMoveApproachOrder(world, req.CasterActorIndex, req.TargetActorIndex, ref req);
                }
            }
        }
        finally
        {
            _isTickingApproaches = false;
        }
    }

    private void TickPendingCastReleases(SimWorld world, RealmMasterCatalog catalog, float dt)
    {
        _isTickingReleases = true;
        try
        {
            for (int i = _pendingReleaseCount - 1; i >= 0; i--)
            {
                if (i >= _pendingReleaseCount) continue;
                ref PendingCastReleaseSlot rel = ref _pendingReleases[i];
                if (rel.CasterActorIndex < 0 || !IsActorAlive(world, rel.CasterActorIndex, rel.CasterGen))
                {
                    _pendingReleaseCount--;
                    if (i < _pendingReleaseCount) _pendingReleases[i] = _pendingReleases[_pendingReleaseCount];
                    continue;
                }

                SkillDefinition? skill = rel.IsClanSkill != 0
                    ? catalog.GetClanSkill(rel.SkillId)
                    : catalog.GetClassSkill(rel.ClassId, rel.SkillId);
                if (skill == null)
                {
                    _pendingReleaseCount--;
                    if (i < _pendingReleaseCount) _pendingReleases[i] = _pendingReleases[_pendingReleaseCount];
                    continue;
                }

                rel.ElapsedWindupSec += dt;
                rel.RemainingDelaySec -= dt;

                int windupTick = (int)Math.Floor(rel.ElapsedWindupSec / SkillTickSec);
                if (windupTick != rel.LastWindupTickEmitted && rel.RemainingDelaySec > 0.0)
                {
                    rel.LastWindupTickEmitted = (short)windupTick;
                    EmitClassChargeVfx(world, catalog, rel.CasterActorIndex, skill, windupTick);
                }

                if (rel.RemainingDelaySec <= 1e-6)
                {
                    PendingCastReleaseSlot copy = rel;
                    _pendingReleaseCount--;
                    if (i < _pendingReleaseCount) _pendingReleases[i] = _pendingReleases[_pendingReleaseCount];
                    ReleaseSkillEffect(world, catalog, copy.CasterActorIndex, copy.CasterGen, skill, copy.SkillLevel, copy.PrimaryTargetActorIndex, copy.PrimaryTargetGen);
                }
            }
        }
        finally
        {
            _isTickingReleases = false;
        }
    }

    private void EmitClassChargeVfx(SimWorld world, RealmMasterCatalog catalog, int casterIdx, SkillDefinition skill, int windupTick)
    {
        if (skill.ReleaseTick <= 3) return;
        if (!TryGetActorState(world, casterIdx, out ActorProfileData prof, out float cx, out float cy, out byte dir, out _, out _, out _, out _))
            return;

        int dxOff = 0, dyOff = -18;
        CharacterClassDef? cls = (uint)prof.ClassId < (uint)catalog.ClassesById.Length ? catalog.ClassesById[prof.ClassId] : null;
        if (cls != null && cls.SplashOffset.Count > 0)
        {
            int dIdx = Math.Clamp((int)dir, 0, cls.SplashOffset.Count - 1);
            dxOff = cls.SplashOffset[dIdx].Dx;
            dyOff = cls.SplashOffset[dIdx].Dy;
        }
        float sx = cx + dxOff;
        float sy = cy + dyOff;

        switch (prof.ClassEnum)
        {
            case ClassId.KiemKhach:
                if ((windupTick & 1) == 0)
                {
                    if (skill.SkillId is 6 or 7)
                        Vfx.SpawnClassicEffect(catalog, 3, cx, cy - 40f, CombatEffectLayer.High);
                    else if (skill.SkillId == 2)
                    {
                        Vfx.SpawnClassicEffect(catalog, 10, sx, cy - 80f, CombatEffectLayer.High);
                        Vfx.SpawnClassicEffect(catalog, 3, sx, sy, CombatEffectLayer.High);
                    }
                    else
                        Vfx.SpawnClassicEffect(catalog, 3, sx, sy, CombatEffectLayer.High);
                }
                break;

            case ClassId.ChienBinh:
                if (windupTick >= 0 && windupTick < 8)
                {
                    CombatEffectLayer layer = windupTick < 4 ? CombatEffectLayer.High : CombatEffectLayer.Low;
                    Vfx.SpawnClassicEffect(catalog, 15, cx + RotateSplashDaoX[windupTick], cy - 10f + RotateSplashDaoY[windupTick], layer);
                }
                break;

            case ClassId.DauSi:
                if (windupTick < 6)
                {
                    float r = 20f - windupTick;
                    Vfx.SpawnClassicEffect(catalog, 4, cx - r, cy - 4f, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 4, cx + r, cy - 4f, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 4, cx, cy - 4f + r, CombatEffectLayer.Low);
                }
                if (windupTick % 3 == 0)
                    Vfx.SpawnClassicEffect(catalog, 11, sx, sy, CombatEffectLayer.High);
                break;

            case ClassId.CungThu:
                if (skill.SkillId == 1)
                {
                    if (windupTick == 1) Vfx.SpawnClassicEffect(catalog, 16, sx, sy, CombatEffectLayer.High);
                    break;
                }
                if (windupTick % 5 == 0)
                    Vfx.SpawnClassicEffect(catalog, 16, sx, sy, CombatEffectLayer.High);
                if (windupTick % 7 == 0)
                {
                    float r = MathF.Max(4f, 30f - windupTick);
                    Vfx.SpawnClassicEffect(catalog, 17, sx + r, sy, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 17, sx - r, sy, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 17, sx, sy + r, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 17, sx, sy - r, CombatEffectLayer.Low);
                }
                break;
        }
    }
}
