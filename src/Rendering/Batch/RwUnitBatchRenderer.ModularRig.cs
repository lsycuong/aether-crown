using System;
using System.Collections.Generic;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private readonly RigRuntimeTracker _unitRigTracker = new(UnitStore.Capacity);
    private readonly int[] _rigSortSlots = new int[4096];
    private readonly float[] _rigSortY = new float[4096];
    private readonly int[] _prevRigSlots = new int[2048];
    private readonly byte[] _prevRigArch = new byte[2048];
    private readonly float[] _prevRigX = new float[2048];
    private readonly float[] _prevRigY = new float[2048];
    private readonly float[] _prevRigSize = new float[2048];
    private readonly int[] _prevRigHull = new int[2048];
    private readonly byte[] _prevRigTeam = new byte[2048];
    private int _prevRigCount;
    private float _renderDeltaSec = 1f / 60f;

    private static void WriteScaledInstanceFlip(
        float[] buf, int idx, int stride, float rotRad, float sx, float sy,
        float x, float y, float r, float g, float b, float a, float mode, int encodedSlot, float flash, bool flipX)
    {
        float cos = MathF.Cos(rotRad);
        float sin = MathF.Sin(rotRad);
        int off = idx * stride;
        buf[off + 0] = cos * sx; buf[off + 1] = -sin * sy; buf[off + 2] = 0f; buf[off + 3] = x;
        buf[off + 4] = sin * sx; buf[off + 5] = cos * sy;  buf[off + 6] = 0f; buf[off + 7] = y;
        if (stride >= 12) { buf[off + 8] = r; buf[off + 9] = g; buf[off + 10] = b; buf[off + 11] = a; }
        if (stride >= 16)
        {
            buf[off + 12] = mode;
            buf[off + 13] = RwMegaAtlasPacker.DecodeLocalCell(encodedSlot);
            buf[off + 14] = RwMegaAtlasPacker.EncodeShaderPageParam(encodedSlot) + (flipX ? 2048f : 0f);
            buf[off + 15] = flash;
        }
    }

    private void BeginModularRigFrame(UnitStore store, float renderDelta)
    {
        _renderDeltaSec = Math.Clamp(renderDelta, 0.001f, 0.10f);
        _unitRigTracker.AdvanceClock(_renderDeltaSec);

        if (_atlas != null && _world?.Registry != null)
        {
            var wf = _world.WarForge;
            for (int f = 0; f < SimCore.WarForge.WarForgeSystem.MaxFactions; f++)
            {
                for (int sIdx = 0; sIdx < SimCore.WarForge.WarForgeSystem.MaxSlotsPerFaction; sIdx++)
                {
                    if (wf.Patterns[f, sIdx].ChassisId == 0) continue;
                    ushort tid = (ushort)(SimCore.WarForge.WarForgeSystem.RuntimeTypeIdBase + f * SimCore.WarForge.WarForgeSystem.MaxSlotsPerFaction + sIdx);
                    var wfDef = _world.Registry.GetUnitById(tid);
                    if (wfDef != null && wfDef.Core.WarForgeChassisId > 0)
                        _atlas.RegisterDynamicWarForgeSpec(wfDef);
                }
            }
        }

        // Spawn smooth Death/Collapse ghosts for any previously visible modular rig unit that just died
        for (int i = 0; i < _prevRigCount; i++)
        {
            int s = _prevRigSlots[i];
            UnitFlags uf = store.Flags[s];
            if ((uf & UnitFlags.Active) == 0 || (uf & UnitFlags.Dead) != 0)
            {
                RwColorRgb tc = RwTeamColors.GetColor(_prevRigTeam[i]);
                _unitRigTracker.SpawnDeathGhost(
                    (RigArchetypeKind)_prevRigArch[i],
                    _prevRigX[i], _prevRigY[i], _prevRigSize[i],
                    4, 0, 0,
                    tc.R / 255f, tc.G / 255f, tc.B / 255f,
                    (uint)s, _prevRigHull[i]);
            }
        }
        _prevRigCount = 0;
    }

    private RigEvalInput BuildUnitModularRigInput(
        UnitStore store,
        int s,
        in UnitVisualSpec spec,
        float ux, float uy,
        bool underConst,
        out float baseSize,
        out RigGroupKind rigGroup)
    {
        RigArchetypeKind arch = spec.ModularRigKind;
        float vx = store.VelX[s], vy = store.VelY[s];
        float speedPx = MathF.Sqrt(vx * vx + vy * vy);
        float maxSpd = MathF.Max(1f, store.MaxSpeed[s]);
        float hp = store.Hp[s];
        float maxHp = MathF.Max(1f, store.MaxHp[s]);
        float hpRatio = Math.Clamp(hp / maxHp, 0f, 1f);
        float sinceAtk = store.TimeAlive[s] - store.LastAttackTime[s];
        rigGroup = ProceduralBoneRigEvaluator.GetGroup(arch);
        float actionDur = rigGroup == RigGroupKind.Character ? 0.38f : 0.45f;
        bool attacking = sinceAtk >= 0f && sinceAtk < actionDur;

        float fdx, fdy;
        if (speedPx > 3f) { fdx = vx; fdy = vy; }
        else if (store.TargetSlot[s] >= 0 && (uint)store.TargetSlot[s] < UnitStore.Capacity &&
                 (store.Flags[store.TargetSlot[s]] & UnitFlags.Active) != 0)
        {
            fdx = store.PosX[store.TargetSlot[s]] - ux;
            fdy = store.PosY[store.TargetSlot[s]] - uy;
        }
        else
        {
            fdx = MathF.Cos(store.Heading[s]);
            fdy = MathF.Sin(store.Heading[s]);
        }
        ColonySimulationSystem.ComputeFacing5(fdx, fdy, out byte dir5, out byte flipX);

        float telegraph01 = 0f, spawnCharge01 = 0f;
        byte isGrounded = 0, isStaggered = 0, hiveTier = 1, mutationMask = 0;
        _world?.Ecology.TryGetRenderHints(s, out telegraph01, out spawnCharge01, out isGrounded, out isStaggered, out hiveTier, out mutationMask);
        if (store.GroundedActive[s] > 0) isGrounded = 1;
        byte eclipseActive = (byte)(_world?.Ecology.IsBloodEclipseActive == true ? 1 : 0);
        byte eraTier = _world?.Empire.GetTeamEra(store.TeamId[s]) ?? 1;

        RigAnimState desired;
        if (spec.IsBuilding)
        {
            desired = underConst
                ? RigAnimState.UnderConstruction
                : (hpRatio < 0.30f ? RigAnimState.Wounded : (attacking ? RigAnimState.AttackWorkFire : RigAnimState.IdleBreathe));
        }
        else
        {
            desired = isStaggered != 0
                ? RigAnimState.Staggered
                : (telegraph01 > 0.02f ? RigAnimState.SkillTelegraph
                : (attacking ? RigAnimState.AttackWorkFire
                : (hpRatio < 0.30f ? RigAnimState.Wounded
                : (speedPx > maxSpd * 0.72f ? RigAnimState.Run
                : (speedPx > 3f ? RigAnimState.Walk : RigAnimState.IdleBreathe)))));
        }

        float wheelRad = arch is RigArchetypeKind.VehicleCatapult or RigArchetypeKind.VehicleSteamWagon or RigArchetypeKind.VehicleMortar or RigArchetypeKind.TitanRail ? 7.5f : 0f;
        _unitRigTracker.UpdateChannel(
            s, _renderDeltaSec, ux, uy, hp, store.LastAttackTime[s], false,
            desired, wheelRad, actionDur,
            out RigAnimState prevSt, out float cf01, out float act01, out float hurt01,
            out float wheelAngle, out float lagX, out float lagY);

        byte titanDeployState = 0;
        byte titanAegisActive = 0;
        int titanIdx = _world?.Titans.FindTitanIndexByUnit(s) ?? -1;
        if (titanIdx >= 0)
        {
            ref var ts = ref _world!.Titans.Titans[titanIdx];
            titanDeployState = (byte)ts.DeployState;
            titanAegisActive = (byte)(SimCore.Titans.TitanAndRailSystem.HasModule(ref ts, SimCore.Titans.TitanModuleId.TM_B01_AegisWardDome) ? 1 : 0);
        }
        byte isSubmerged = (byte)((store.Flags[s] & UnitFlags.Submerged) != 0 ? 1 : 0);

        bool workingBuilding = (spec.IsBuilding && !underConst &&
                               (arch is RigArchetypeKind.BuildingFoundry or RigArchetypeKind.BuildingInferno or RigArchetypeKind.BuildingExtractor ||
                                _world?.Economy.TryGetHeadQueueItem(s, out _, out _) == true)) || titanDeployState == 2;
        bool hasBanner = spec.IsBuilding && (arch is RigArchetypeKind.BuildingCommandCitadel or RigArchetypeKind.BuildingBarracks or RigArchetypeKind.BuildingWatchtower);
        bool hasCrystal = (spec.IsBuilding && (arch is RigArchetypeKind.BuildingAetherSanctum or RigArchetypeKind.BuildingSkySpear or RigArchetypeKind.BuildingCommandCitadel)) || titanAegisActive != 0;
        bool isWindmill = spec.IsBuilding && (arch is RigArchetypeKind.BuildingExtractor or RigArchetypeKind.BuildingFoundry);

        baseSize = spec.IsBuilding ? spec.HullQuadSize : MathF.Max(28f, spec.VisualHalfExtent * 2.2f);
        if (rigGroup == RigGroupKind.MonsterBoss && (int)arch >= (int)RigArchetypeKind.BossIgnisVex)
            baseSize = 84f;
        else if (rigGroup == RigGroupKind.MonsterHive)
            baseSize = arch == RigArchetypeKind.ArenaObjectivePillar ? 64f : 72f;
        else if (rigGroup == RigGroupKind.TitanCitadel)
            baseSize = 128f;
        else if (rigGroup == RigGroupKind.NavalSkyVessel)
            baseSize = arch is RigArchetypeKind.NavalDreadMonitor or RigArchetypeKind.SkyCarrierArk ? 88f : 64f;

        UnitVisualSpec.UnpackWarForge(spec.WarForgePacked, out byte wfCh, out byte wfCr, out byte wfW0, out byte wfW1, out byte wfW2, out byte wfAug);
        int nemIdx = _world != null ? _world.Mercenaries.FindNemesisByUnitSlot(s) : -1;
        uint nemScarMask = nemIdx >= 0 ? _world!.Mercenaries.Nemeses[nemIdx].ScarMask : 0u;

        return new RigEvalInput
        {
            Archetype = arch,
            State = desired,
            PrevState = prevSt,
            CrossFade01 = cf01,
            AnimTimeSec = _unitRigTracker.ClockSec,
            ActionPhase01 = act01,
            HurtFlash01 = hurt01,
            WheelAngleRad = wheelAngle,
            TurretAngleRad = store.TurretHeading[s],
            SpeedPx = speedPx,
            HpRatio = hpRatio,
            BaseSizePx = baseSize,
            BuildProgress01 = underConst ? store.BuildProgress[s] : 1f,
            Dir5 = dir5,
            FlipX = flipX,
            IsWorkingActive = (byte)(workingBuilding ? 1 : 0),
            HasBanner = (byte)(hasBanner ? 1 : 0),
            HasAetherCrystal = (byte)(hasCrystal ? 1 : 0),
            IsWindmill = (byte)(isWindmill ? 1 : 0),
            SecondaryLagX = lagX,
            SecondaryLagY = lagY,
            TelegraphPhase01 = telegraph01,
            SpawnCharge01 = spawnCharge01,
            IsGrounded = isGrounded,
            IsStaggered = isStaggered,
            HiveTier = hiveTier,
            EclipseActive = eclipseActive,
            MutationMask = mutationMask,
            EraTier = eraTier,
            TitanDeployState = titanDeployState,
            IsSubmerged = isSubmerged,
            WarForgeChassisId = wfCh,
            WarForgeCoreId = wfCr,
            WarForgeWeapon0 = wfW0,
            WarForgeWeapon1 = wfW1,
            WarForgeWeapon2 = wfW2,
            WarForgeAugmentId = wfAug,
            NemesisScarMask = nemScarMask,
            SeedSalt = (uint)(s * 53 + store.TypeId[s])
        };
    }

    private void EvaluateModularRigToWorker(
        SyncWorkerState w,
        UnitStore store,
        int s,
        in UnitVisualSpec spec,
        float ux, float uy,
        float r, float g, float b, float alpha,
        float renderMode,
        bool underConst, bool selected,
        int stride)
    {
        if (_atlas == null || !_atlas.HasModularRigParts || !spec.HasModularRig)
            return;

        RigEvalInput inp = BuildUnitModularRigInput(store, s, in spec, ux, uy, underConst, out float baseSize, out RigGroupKind rigGroup);
        w.AddPrevRig(s, (byte)spec.ModularRigKind, ux, uy, baseSize, spec.HullCell, (byte)Math.Clamp(store.TeamId[s], 0, 255));

        bool naturalMonsterTint = rigGroup is RigGroupKind.MonsterBoss or RigGroupKind.MonsterHive;
        float hr = naturalMonsterTint ? 1f : r;
        float hg = naturalMonsterTint ? 1f : g;
        float hb = naturalMonsterTint ? 1f : b;
        float selFlash = selected ? 0.14f : 0f;

        Span<RigPartDrawCmd> parts = w.PartsScratch;
        int pCount = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, alpha, parts);
        for (int p = 0; p < pCount; p++)
        {
            ref readonly RigPartDrawCmd cmd = ref parts[p];
            if (cmd.Alpha <= 0.01f) continue;

            if (cmd.Sheet == PartAtlasSheet.BaseUnitHull)
            {
                if (spec.HullCell <= 0) continue;
                float sx = spec.HullQuadSize * (cmd.Width / 80f);
                float sy = spec.HullQuadSize * (cmd.Height / 80f);
                SyncWorkerState.EnsureCap(ref w.Hull, w.HullN, stride);
                WriteScaledInstanceFlip(
                    w.Hull, w.HullN++, stride, cmd.RotRad, sx, sy,
                    ux + cmd.OffsetX, uy + cmd.OffsetY,
                    hr * cmd.TintR, hg * cmd.TintG, hb * cmd.TintB, cmd.Alpha,
                    renderMode, spec.HullCell, MathF.Max(selFlash, cmd.Flash), false);
                continue;
            }

            int slot = _atlas.ResolveRigPartSlot(cmd.Sheet, cmd.CellCol, cmd.CellRow, out float cellScale);
            if (slot <= 0) continue;

            float qw = cmd.Width * cellScale;
            float qh = cmd.Height * cellScale;
            float px = ux + cmd.OffsetX;
            float py = uy + cmd.OffsetY;
            float flash = MathF.Max(selFlash, cmd.Flash);

            if (cmd.IsShadow != 0)
            {
                SyncWorkerState.EnsureCap(ref w.Shadow, w.ShadowN, stride);
                WriteScaledInstanceFlip(w.Shadow, w.ShadowN++, stride, cmd.RotRad, qw, qh, px, py, 0f, 0f, 0f, cmd.Alpha, 3f, slot, 0f, cmd.FlipX != 0);
            }
            else if (cmd.ZBias < 0f)
            {
                bool teamMask = cmd.Role == RigPartRole.CloakHair;
                SyncWorkerState.EnsureCap(ref w.LimbUnder, w.LimbUnderN, stride);
                WriteScaledInstanceFlip(w.LimbUnder, w.LimbUnderN++, stride, cmd.RotRad, qw, qh, px, py, teamMask ? hr : cmd.TintR, teamMask ? hg : cmd.TintG, teamMask ? hb : cmd.TintB, cmd.Alpha, teamMask ? 0f : 4f, slot, flash, cmd.FlipX != 0);
            }
            else if (cmd.Role is RigPartRole.Torso or RigPartRole.Chassis or RigPartRole.BuildingBase)
            {
                SyncWorkerState.EnsureCap(ref w.Hull, w.HullN, stride);
                WriteScaledInstanceFlip(w.Hull, w.HullN++, stride, cmd.RotRad, qw, qh, px, py, cmd.TintR, cmd.TintG, cmd.TintB, cmd.Alpha, 4f, slot, flash, cmd.FlipX != 0);
            }
            else
            {
                bool teamMask = cmd.Role is RigPartRole.CloakHair or RigPartRole.BannerFlag;
                SyncWorkerState.EnsureCap(ref w.Over, w.OverN, stride);
                WriteScaledInstanceFlip(w.Over, w.OverN++, stride, cmd.RotRad, qw, qh, px, py, teamMask ? hr : cmd.TintR, teamMask ? hg : cmd.TintG, teamMask ? hb : cmd.TintB, cmd.Alpha, teamMask ? 0f : 4f, slot, flash, cmd.FlipX != 0);
            }
        }
    }

    private void WriteUnitModularRigInstances(
        UnitStore store,
        int s,
        in UnitVisualSpec spec,
        float ux, float uy,
        float r, float g, float b, float alpha,
        float renderMode,
        bool underConst, bool selected,
        int stride,
        ref int hullCount, ref int shadowCount, ref int limbUnderCount, ref int overCount)
    {
        if (_atlas == null || !_atlas.HasModularRigParts || !spec.HasModularRig)
            return;

        RigEvalInput inp = BuildUnitModularRigInput(store, s, in spec, ux, uy, underConst, out float baseSize, out RigGroupKind rigGroup);
        if (_prevRigCount < _prevRigSlots.Length)
        {
            int wi = _prevRigCount++;
            _prevRigSlots[wi] = s;
            _prevRigArch[wi] = (byte)spec.ModularRigKind;
            _prevRigX[wi] = ux;
            _prevRigY[wi] = uy;
            _prevRigSize[wi] = baseSize;
            _prevRigHull[wi] = spec.HullCell;
            _prevRigTeam[wi] = (byte)Math.Clamp(store.TeamId[s], 0, 255);
        }

        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        float selFlash = selected ? 0.14f : 0f;
        bool naturalMonsterTint = rigGroup is RigGroupKind.MonsterBoss or RigGroupKind.MonsterHive;
        float hr = naturalMonsterTint ? 1f : r;
        float hg = naturalMonsterTint ? 1f : g;
        float hb = naturalMonsterTint ? 1f : b;

        int pCount = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, alpha, parts);

        EmitRigCmdsToUnitMeshes(
            parts, pCount, ux, uy, spec.HullCell, spec.HullQuadSize,
            hr, hg, hb,
            renderMode, selFlash, stride,
            ref hullCount, ref shadowCount, ref limbUnderCount, ref overCount);
    }

    private void WriteDeathGhostRigInstances(
        int stride,
        ref int hullCount, ref int shadowCount, ref int limbUnderCount, ref int overCount)
    {
        if (_atlas == null || !_atlas.HasModularRigParts) return;

        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        for (int i = 0; i < RigRuntimeTracker.MaxDeathGhosts; i++)
        {
            ref readonly RigDeathGhostSlot gh = ref _unitRigTracker.DeathGhosts[i];
            if (gh.Active == 0) continue;

            var inp = new RigEvalInput
            {
                Archetype = gh.Archetype,
                State = RigAnimState.DeathCollapse,
                PrevState = RigAnimState.IdleBreathe,
                CrossFade01 = 1f,
                AnimTimeSec = _unitRigTracker.ClockSec,
                DeathTimeSec = gh.ElapsedSec,
                BaseSizePx = gh.BaseSizePx,
                Dir5 = gh.Dir5,
                FlipX = gh.FlipX,
                CitizenJobId = gh.CitizenJobId,
                SeedSalt = gh.SeedSalt
            };

            int pCount = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, 1f, parts);
            EmitRigCmdsToUnitMeshes(
                parts, pCount, gh.PosX, gh.PosY, gh.BaseHullSlot, gh.BaseSizePx,
                gh.TintR, gh.TintG, gh.TintB, 0f, 0f, stride,
                ref hullCount, ref shadowCount, ref limbUnderCount, ref overCount);
        }
    }

    private void EmitRigCmdsToUnitMeshes(
        Span<RigPartDrawCmd> parts, int pCount,
        float ux, float uy,
        int baseHullSlot, float baseHullQuad,
        float teamR, float teamG, float teamB,
        float hullColorMode, float selFlash,
        int stride,
        ref int hullCount, ref int shadowCount, ref int limbUnderCount, ref int overCount)
    {
        if (_atlas == null) return;

        for (int p = 0; p < pCount; p++)
        {
            ref readonly RigPartDrawCmd cmd = ref parts[p];
            if (cmd.Alpha <= 0.01f) continue;

            if (cmd.Sheet == PartAtlasSheet.BaseUnitHull)
            {
                if (baseHullSlot <= 0 || hullCount >= UnitStore.Capacity) continue;
                EnsureMeshCapacity(_hullMesh, ref _hullBuffer, hullCount, UnitStore.Capacity);
                float sx = baseHullQuad * (cmd.Width / 80f);
                float sy = baseHullQuad * (cmd.Height / 80f);
                WriteScaledInstanceFlip(
                    _hullBuffer, hullCount++, stride, cmd.RotRad, sx, sy,
                    ux + cmd.OffsetX, uy + cmd.OffsetY,
                    teamR * cmd.TintR, teamG * cmd.TintG, teamB * cmd.TintB, cmd.Alpha,
                    hullColorMode, baseHullSlot, MathF.Max(selFlash, cmd.Flash), false);
                continue;
            }

            int slot = _atlas.ResolveRigPartSlot(cmd.Sheet, cmd.CellCol, cmd.CellRow, out float cellScale);
            if (slot <= 0) continue;

            float qw = cmd.Width * cellScale;
            float qh = cmd.Height * cellScale;
            float px = ux + cmd.OffsetX;
            float py = uy + cmd.OffsetY;
            float flash = MathF.Max(selFlash, cmd.Flash);

            if (cmd.IsShadow != 0)
            {
                if (shadowCount >= UnitStore.Capacity) continue;
                EnsureMeshCapacity(_shadowMesh, ref _shadowBuffer, shadowCount, UnitStore.Capacity);
                WriteScaledInstanceFlip(_shadowBuffer, shadowCount++, stride, cmd.RotRad, qw, qh, px, py, 0f, 0f, 0f, cmd.Alpha, 3f, slot, 0f, cmd.FlipX != 0);
            }
            else if (cmd.ZBias < 0f)
            {
                if (limbUnderCount >= KinematicsCapacity) continue;
                EnsureMeshCapacity(_limbUnderMesh, ref _limbUnderBuffer, limbUnderCount, KinematicsCapacity);
                bool teamMask = cmd.Role == RigPartRole.CloakHair;
                float tr = teamMask ? teamR : cmd.TintR;
                float tg = teamMask ? teamG : cmd.TintG;
                float tb = teamMask ? teamB : cmd.TintB;
                WriteScaledInstanceFlip(_limbUnderBuffer, limbUnderCount++, stride, cmd.RotRad, qw, qh, px, py, tr, tg, tb, cmd.Alpha, teamMask ? 0f : 4f, slot, flash, cmd.FlipX != 0);
            }
            else if (cmd.Role is RigPartRole.Torso or RigPartRole.Chassis or RigPartRole.BuildingBase)
            {
                if (hullCount >= UnitStore.Capacity) continue;
                EnsureMeshCapacity(_hullMesh, ref _hullBuffer, hullCount, UnitStore.Capacity);
                WriteScaledInstanceFlip(_hullBuffer, hullCount++, stride, cmd.RotRad, qw, qh, px, py, cmd.TintR, cmd.TintG, cmd.TintB, cmd.Alpha, 4f, slot, flash, cmd.FlipX != 0);
            }
            else
            {
                if (overCount >= KinematicsCapacity) continue;
                EnsureMeshCapacity(_overMesh, ref _overBuffer, overCount, KinematicsCapacity);
                bool teamMask = cmd.Role is RigPartRole.CloakHair or RigPartRole.BannerFlag;
                float tr = teamMask ? teamR : cmd.TintR;
                float tg = teamMask ? teamG : cmd.TintG;
                float tb = teamMask ? teamB : cmd.TintB;
                WriteScaledInstanceFlip(_overBuffer, overCount++, stride, cmd.RotRad, qw, qh, px, py, tr, tg, tb, cmd.Alpha, teamMask ? 0f : 4f, slot, flash, cmd.FlipX != 0);
            }
        }
    }
}
