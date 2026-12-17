using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    private void ApplyHitToTarget(
        SimWorld world,
        RealmMasterCatalog catalog,
        int casterActorIndex,
        int targetActorIndex,
        SkillDefinition skill,
        int level,
        int hitDivisor,
        bool hasPrecomputed = false,
        DamageCalculationResult precomputed = default)
    {
        if (!TryGetActorState(world, casterActorIndex, out _, out float cx, out float cy, out _, out _, out bool casterDead, out int casterTeam, out CombatantStats casterStats) || casterDead)
            return;
        if (!TryGetActorState(world, targetActorIndex, out _, out float tx, out float ty, out _, out _, out bool targetDead, out int targetTeam, out CombatantStats targetStats) || targetDead)
            return;

        ActorBuffModifiers atkMods = Buffs.GetModifiers(casterActorIndex);
        ActorBuffModifiers defMods = Buffs.GetModifiers(targetActorIndex);
        bool wasElectrified = defMods.IsElectrified;

        DamageCalculationResult dmg = hasPrecomputed
            ? precomputed
            : CalculateDamage(in casterStats, in targetStats, skill, level, in atkMods, in defMods, isAttackingMob: true, ref _rngState);

        if (hitDivisor > 1 && !hasPrecomputed)
            dmg = dmg with { FinalDamage = Math.Max(0, dmg.FinalDamage / hitDivisor) };

        if (dmg.IsMiss)
        {
            Vfx.SpawnPopup(RealmPopupLabelKind.Miss, DamagePopupKind.Miss, tx, ty - 20f);
            return;
        }

        int dealt = dmg.FinalDamage;
        bool executed = false;

        if (skill.ConsumesElectrified && wasElectrified)
        {
            Buffs.TryConsumeBuff(targetActorIndex, BuffKind.Electrified, out _);
            if (!targetStats.IsEliteOrBoss)
            {
                dealt = Math.Max(dealt, targetStats.CurrentHp);
                executed = true;
                Vfx.SpawnPopup(RealmPopupLabelKind.Execute, DamagePopupKind.Execute, tx, ty - 26f);
            }
            else
            {
                Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.TrueDamage, tx, ty - 22f, dealt);
            }
        }

        // MpShield damage absorption (Song Ho Cong Thu: absorbs % incoming damage using defender's MP)
        if (!executed && defMods.MpShieldAbsorbPercent > 0 && targetStats.CurrentMp > 0 && dealt > 1)
        {
            int wantAbsorb = Math.Max(1, dealt * defMods.MpShieldAbsorbPercent / 100);
            int absorbed = Math.Min(targetStats.CurrentMp, wantAbsorb);
            if (absorbed > 0)
            {
                SpendActorMp(world, targetActorIndex, absorbed);
                dealt = Math.Max(1, dealt - absorbed);
            }
        }

        if (!executed)
            Vfx.SpawnPopup(RealmPopupLabelKind.Damage, dmg.PopupKind, tx, ty - 20f, dealt);

        if (dmg.TrueDamageBonus > 0)
        {
            dealt += dmg.TrueDamageBonus;
            Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.TrueDamage, tx + 8f, ty - 30f, dmg.TrueDamageBonus);
        }

        bool isCritOrBao = dmg.IsCrit || dmg.IsBaoKich;
        bool targetSurvived = ApplyDamageToActor(world, targetActorIndex, dealt, casterActorIndex, casterTeam, isCritOrBao);
        Buffs.NotifyActorDamaged(targetActorIndex);
        TotalHitsApplied++;

        if (isCritOrBao)
            Vfx.PushCameraShake(tx, ty, 0.25f, 1.5f);

        // Hit sparks & melee/beam impact VFX (exact SkillExecutor.cs lines 828-851)
        if (skill.Archetype is SkillArchetype.MeleeStrike or SkillArchetype.BeamRay)
        {
            int baseSpark = isCritOrBao ? 12 : 11;
            int hitFx = skill.ImpactEffectId == 11 ? baseSpark : skill.ImpactEffectId;
            if (hitFx >= 0)
            {
                if (hitFx != 11 && hitFx != 12)
                    Vfx.SpawnClassicEffect(catalog, baseSpark, tx, ty - 10f, CombatEffectLayer.High);
                CombatEffectLayer layer = (hitFx == 13 || hitFx == 14) ? CombatEffectLayer.Low : CombatEffectLayer.High;
                Vfx.SpawnClassicEffect(catalog, hitFx, tx, ty - 10f, layer);
                if (hitFx == 14)
                {
                    Vfx.SpawnClassicEffect(catalog, 14, tx - 10f, ty - 25f, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 14, tx + 10f, ty - 25f, CombatEffectLayer.Low);
                    Vfx.SpawnClassicEffect(catalog, 14, tx, ty - 35f, CombatEffectLayer.Low);
                }
            }
        }
        else if (skill.ImpactEffectId >= 0 &&
                 skill.Archetype is not (SkillArchetype.HomingBolt or SkillArchetype.HelixWave or SkillArchetype.SkyRainAoe or SkillArchetype.GroundNova))
        {
            Vfx.SpawnClassicEffect(catalog, skill.ImpactEffectId, tx, ty - 12f, CombatEffectLayer.High);
        }

        // Lifesteal (e.g. Van Tien Quy Tam)
        int lifestealPct = ActorBuffCooldownStore.ReadLevelValue(skill.LifestealPercentByLevel, level);
        if (lifestealPct > 0 && dealt > 0)
        {
            int heal = Math.Max(1, dealt * lifestealPct / 100);
            HealActorHp(world, casterActorIndex, heal);
            Vfx.SpawnPopup(RealmPopupLabelKind.Heal, DamagePopupKind.Heal, cx, cy - 22f, heal);
        }

        // Poison detonation (Bat Kim Tien Dao)
        if (skill.DetonatesPoison && targetSurvived && Buffs.TryConsumeBuff(targetActorIndex, BuffKind.Poison, out ActorActiveBuff poisonBuff))
        {
            int burstDmg = Math.Max(1, (int)(poisonBuff.Value * MathF.Max(1f, poisonBuff.RemainingSec)));
            targetSurvived = ApplyDamageToActor(world, targetActorIndex, burstDmg, casterActorIndex, casterTeam, isCrit: true);
            Vfx.SpawnPopup(RealmPopupLabelKind.PoisonDetonate, DamagePopupKind.Crit, tx, ty - 32f, burstDmg, colorRgbaOverride: 0x66BB6AFFu);
        }

        // Poison Arrow active buff proc (Buff 4 = Doc)
        if (atkMods.HasPoisonArrow && targetSurvived)
        {
            BuffDefinition? poisonDef = catalog.GetBuff(4);
            if (poisonDef != null)
            {
                int poisonPerSec = Math.Max(1, casterStats.Attack * atkMods.PoisonArrowPercent / 100);
                Buffs.ApplyBuff(targetActorIndex, poisonDef, level, casterActorIndex, overrideValue: poisonPerSec, overrideDurationSec: atkMods.PoisonArrowDurationSec);
            }
        }

        // Skill debuff proc (Electrified, Stun, Petrify, ArmorBreak, Blind, DeepWound)
        if (skill.ApplyBuffId >= 0 && !skill.IsPassive && skill.ApplyBuffChancePercent > 0 && targetSurvived)
        {
            if (NextDouble() * 100.0 < skill.ApplyBuffChancePercent)
            {
                BuffDefinition? debuff = catalog.GetBuff(skill.ApplyBuffId);
                if (debuff != null)
                {
                    Buffs.ApplyBuff(targetActorIndex, debuff, level, casterActorIndex);
                    if (!string.IsNullOrEmpty(debuff.FloatingLabel))
                    {
                        uint col = CombatSystem.ParseHexColorRgba(debuff.LabelColorHex, 0x80DEEAFFu);
                        Vfx.SpawnPopup(RealmPopupLabelKind.BuffLabel, DamagePopupKind.Status, tx, ty - 32f, 0, (short)debuff.Id, col);
                    }
                }
            }
        }

        // Chain lightning reaction when hitting an already-Electrified target
        if (wasElectrified && !skill.ConsumesElectrified && targetSurvived)
        {
            Buffs.TryConsumeBuff(targetActorIndex, BuffKind.Electrified, out _);
            TriggerChainLightning(world, casterActorIndex, casterTeam, targetActorIndex, targetTeam, tx, ty, Math.Max(1, dealt / 4));
        }

        // Thorns reflection
        if (defMods.ReflectChancePercent > 0 && NextDouble() * 100.0 < defMods.ReflectChancePercent)
        {
            int reflectDmg = Math.Max(1, dealt * defMods.ReflectDamagePercent / 100);
            ApplyReflectDamageToCaster(world, casterActorIndex, reflectDmg);
            Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.Reflect, cx, cy - 24f, reflectDmg);
        }
    }

    private void TriggerChainLightning(SimWorld world, int casterActorIndex, int casterTeam, int originActorIndex, int originTeam, float ox, float oy, int chainDmg)
    {
        Span<float> ptsX = stackalloc float[2];
        Span<float> ptsY = stackalloc float[2];
        int chainCount = 0;
        Span<int> nearby = stackalloc int[16];
        UnitStore store = world.Store;
        if (world.SpatialGrid.HasCells)
        {
            int n = world.SpatialGrid.QueryRadius(store, ox, oy, 40f, SpatialHashGrid.PlaneGround, nearby);
            for (int i = 0; i < n && chainCount < 2; i++)
            {
                int slot = nearby[i];
                if (slot == originActorIndex || slot == casterActorIndex) continue;
                if ((store.Flags[slot] & (UnitFlags.Active | UnitFlags.Dead)) != UnitFlags.Active) continue;
                if (!AreTeamsHostile(world, casterTeam, store.TeamId[slot])) continue;

                float nx = store.PosX[slot];
                float ny = store.PosY[slot];
                if (Distance(ox, oy, nx, ny) > 40f) continue;

                ptsX[chainCount] = nx;
                ptsY[chainCount] = ny - 10f;
                chainCount++;
                ApplyDamageToActor(world, slot, chainDmg, casterActorIndex, casterTeam, isCrit: false);
                Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.Reflect, nx, ny - 18f, chainDmg);
            }
        }
        _ = originTeam;

        if (chainCount > 0)
            Projectiles.SpawnBeamRay(ox, oy - 10f, ptsX, ptsY, chainCount, chained: false, colorRgba: 0xFFEE58FFu, durationSec: 0.35f);
    }

    private void ApplyPeriodicBuffTick(SimWorld world, in PeriodicBuffTick tick)
    {
        if (tick.DeltaHp < 0)
        {
            if (TryGetActorPosition(world, tick.ActorIndex, out float tx, out float ty, out _, out _))
            {
                int dmg = -tick.DeltaHp;
                int srcTeam = TryGetActorTeam(world, tick.SourceActorIndex, out int st) ? st : -1;
                ApplyDamageToActor(world, tick.ActorIndex, dmg, tick.SourceActorIndex, srcTeam, isCrit: false);
                Vfx.SpawnPopup(RealmPopupLabelKind.Damage, DamagePopupKind.Status, tx, ty - 20f, dmg, colorRgbaOverride: 0x66BB6AFFu);
            }
        }
        else if (tick.DeltaHp > 0)
        {
            if (TryGetActorState(world, tick.ActorIndex, out _, out _, out _, out _, out _, out bool dead, out _, out CombatantStats stats) && !dead)
            {
                int heal = Math.Max(1, stats.MaxHp * tick.DeltaHp / 100);
                HealActorHp(world, tick.ActorIndex, heal);
            }
        }
    }

    private void DrainLevelUpEventsToVfx(SimWorld world, RealmMasterCatalog catalog)
    {
        int n = world.Actors.DrainLevelUpEvents(_levelUpBuf);
        for (int i = 0; i < n; i++)
        {
            ref readonly ActorLevelUpEvent ev = ref _levelUpBuf[i];
            Vfx.SpawnPopup(RealmPopupLabelKind.LevelUp, DamagePopupKind.Crit, ev.WorldX, ev.WorldY - 36f, ev.NewLevel, colorRgbaOverride: 0xFFD700FFu);
            Vfx.SpawnClassicEffect(catalog, 25, ev.WorldX, ev.WorldY - 12f, CombatEffectLayer.High, loops: 2);
            int actorIdx = ev.IsCitizen != 0
                ? ActorBuffCooldownStore.CitizenToActorIndex(ev.SlotIndex)
                : ActorBuffCooldownStore.UnitToActorIndex(ev.SlotIndex);
            if (TryGetActorState(world, actorIdx, out ActorProfileData prof, out _, out _, out _, out _, out _, out _, out _))
                SyncPassiveSkillsIfNeeded(catalog, actorIdx, in prof);
        }
    }

    private static void EmitSkillCastSfx(SimWorld world, SkillDefinition skill, float x, float y)
    {
        if (world.Combat.RecentSounds.Count >= 128) return;
        string sfx = skill.Archetype switch
        {
            SkillArchetype.MeleeStrike => (skill.SkillId & 1) == 0 ? "wpn_sword_clash1" : "wpn_sword_clash2",
            SkillArchetype.BeamRay => "lighting_burst",
            SkillArchetype.SkyRainAoe or SkillArchetype.GroundNova => "wpn_mortar_thump",
            SkillArchetype.HomingBolt when skill.ClassId == (int)ClassId.CungThu => "wpn_bow_twang",
            _ => "plasma_fire"
        };
        world.Combat.RecentSounds.Add(new SoundEvent(sfx, x, y));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool AreTeamsHostile(SimWorld world, int teamA, int teamB)
    {
        if (teamA == teamB || teamA < 0 || teamB < 0) return false;
        if (world.DiplomacyMaskActive)
            return world.AreTeamsHostile(teamA, teamB);
        int aA = (uint)teamA < (uint)_teamAlliances.Length ? _teamAlliances[teamA] : teamA;
        int aB = (uint)teamB < (uint)_teamAlliances.Length ? _teamAlliances[teamB] : teamB;
        return aA != aB;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Distance(float x1, float y1, float x2, float y2)
    {
        float dx = x2 - x1;
        float dy = y2 - y1;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
