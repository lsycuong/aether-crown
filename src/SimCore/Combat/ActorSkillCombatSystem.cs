using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Combat;

public enum SkillCastStatus : byte
{
    Rejected = 0,
    Executed = 1,
    QueuedApproach = 2
}

public readonly record struct SkillCastOutcome(
    SkillCastStatus Status,
    SkillArchetype Archetype = SkillArchetype.MeleeStrike,
    int MpSpent = 0
)
{
    public bool Accepted => Status != SkillCastStatus.Rejected;
    public bool QueuedApproach => Status == SkillCastStatus.QueuedApproach;
}

/// <summary>
/// Full RTS-scale, zero-allocation, deterministic Skill Combat System (30Hz SimWorld.Step)
/// with 1:1 parity to source <c>SkillExecutor</c>, <c>SkillCatalog.CalculateDamage</c>,
/// <c>BuffSystem</c>, <c>ProjectileSystem</c>, and <c>VfxSystem</c>.
/// Drives all enabled units (soldiers, officers, commanders, 20 AI factions) and citizens.
/// </summary>
public sealed partial class ActorSkillCombatSystem
{
    public const double SkillTickSec = 0.05; // 20Hz skill cadence

    public ActorBuffCooldownStore Buffs { get; } = new();
    public RealmProjectilePool Projectiles { get; } = new();
    public RealmVfxAndPopupStore Vfx { get; } = new();

    public int TotalSkillsCast { get; private set; }
    public int TotalHitsApplied { get; private set; }
    public int TotalAerialVolleysFired { get; private set; }
    public int TotalMultiBurstShotsFired { get; private set; }
    public double LastStepMs { get; private set; }

    private uint _rngState = 4242u;
    private float _mpRegenAccumSec;
    private SimWorld? _activeStepWorld;

    // Pre-allocated scratch buffers (0-alloc in Step)
    private readonly PeriodicBuffTick[] _periodicTickBuf = new PeriodicBuffTick[1024];
    private readonly RealmProjectileHitEvent[] _projHitBuf = new RealmProjectileHitEvent[4096];
    private readonly ActorLevelUpEvent[] _levelUpBuf = new ActorLevelUpEvent[ActorProfileStore.MaxLevelUpEvents];
    private readonly int[] _teamAlliances = new int[EconomyAndBuildSystem.MaxTeams];
    private readonly ushort[] _passiveSyncedStamp = new ushort[ActorBuffCooldownStore.Capacity];

    private readonly TargetPositionResolver _targetPosResolverDelegate;

    public ActorSkillCombatSystem()
    {
        _targetPosResolverDelegate = ResolveTargetPositionForProjectile;
    }

    public void Reset(int matchSeed)
    {
        Buffs.Reset();
        Projectiles.Reset(matchSeed);
        Vfx.Reset(matchSeed);
        ResetArchetypePools();
        Array.Clear(_passiveSyncedStamp);
        TotalSkillsCast = 0;
        TotalHitsApplied = 0;
        TotalAerialVolleysFired = 0;
        TotalMultiBurstShotsFired = 0;
        LastStepMs = 0.0;
        _mpRegenAccumSec = 0f;
        _rngState = matchSeed != 0 ? (uint)matchSeed ^ 0xA5A5A5A5u : 4242u;
        if (_rngState == 0u) _rngState = 4242u;
    }

    public void CancelActorCombat(SimWorld world, int actorIndex)
    {
        RemovePendingApproachForCaster(actorIndex);
        RemovePendingReleaseForCaster(actorIndex);
        if ((uint)actorIndex < UnitStore.Capacity)
        {
            ref ActorMotionState m = ref world.ActorMotions.UnitMotions[actorIndex];
            if (m.AnimState == (byte)CharacterAnimState.Attack)
            {
                ActorMotionSystem.Revive(ref m, in world.Actors.UnitProfiles[actorIndex], world.Actors.Catalog);
            }
        }
        else if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            if ((uint)cIdx < (uint)world.Colony.VisualCitizenCount)
            {
                ref ActorMotionState m = ref world.ActorMotions.CitizenMotions[cIdx];
                if (m.AnimState == (byte)CharacterAnimState.Attack)
                {
                    ActorMotionSystem.Revive(ref m, in world.Colony.Citizens[cIdx].Profile, world.Actors.Catalog);
                }
            }
        }
    }

    private bool ShouldDropPendingApproachForManualOrder(SimWorld world, int casterActorIndex, int targetActorIndex)
    {
        if ((uint)casterActorIndex < UnitStore.Capacity)
        {
            OrderType ord = world.Store.Order[casterActorIndex];
            if (ord is OrderType.Stop or OrderType.HoldPosition or OrderType.Build or OrderType.Repair or OrderType.Reclaim or OrderType.LoadCargo)
                return true;
            if (ord == OrderType.Move &&
                !ActorBuffCooldownStore.IsWorldMonsterActor(targetActorIndex) &&
                world.Store.TargetSlot[casterActorIndex] != targetActorIndex)
                return true;
            if (ord == OrderType.Move && ActorBuffCooldownStore.IsWorldMonsterActor(targetActorIndex))
            {
                for (int i = 0; i < _pendingApproachCount; i++)
                {
                    if (_pendingApproaches[i].CasterActorIndex == casterActorIndex)
                    {
                        float dx = world.Store.TargetX[casterActorIndex] - _pendingApproaches[i].LastChaseTargetX;
                        float dy = world.Store.TargetY[casterActorIndex] - _pendingApproaches[i].LastChaseTargetY;
                        if (dx * dx + dy * dy > 36f)
                            return true;
                        break;
                    }
                }
            }
            return false;
        }
        if (ActorBuffCooldownStore.IsCitizenActor(casterActorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(casterActorIndex);
            if ((uint)cIdx >= (uint)world.Colony.VisualCitizenCount) return true;
            ref readonly var cit = ref world.Colony.Citizens[cIdx];
            if (cit.ManualLocked != 0 && cit.State is CitizenState.Move or CitizenState.Idle)
                return true;
            if (cit.State is CitizenState.Eat or CitizenState.Rest or CitizenState.Heal or CitizenState.Flee or CitizenState.Strike)
                return true;
        }
        return false;
    }

    public void ClearActor(int actorIndex)
    {
        Buffs.ClearActor(actorIndex);
        if ((uint)actorIndex < (uint)_passiveSyncedStamp.Length)
            _passiveSyncedStamp[actorIndex] = 0;
        RemovePendingApproachForCaster(actorIndex);
        RemovePendingReleaseForCaster(actorIndex);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private double NextDouble() => NextDouble(ref _rngState);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double NextDouble(ref uint rngState)
    {
        uint x = rngState;
        if (x == 0u) x = 0x6D2B79F5u;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        rngState = x;
        return (x & 0x00FFFFFFu) * (1.0 / 16777216.0);
    }

    /// <summary>
    /// Exact 1:1 port of <c>SkillCatalog.CalculateDamage</c> using deterministic PRNG (0-alloc).
    /// </summary>
    public static DamageCalculationResult CalculateDamage(
        in CombatantStats attacker,
        in CombatantStats defender,
        SkillDefinition skill,
        int skillLevel,
        in ActorBuffModifiers attackerMods,
        in ActorBuffModifiers defenderMods,
        bool isAttackingMob,
        ref uint rngState)
    {
        int clampedLevel = Math.Clamp(skillLevel, 1, 10);

        if (attackerMods.IsBlinded || NextDouble(ref rngState) * 100.0 < Math.Max(0f, defender.DodgeChancePercent + defenderMods.DodgePercent - 2.5f) * 0.5f)
        {
            if (attackerMods.IsBlinded || NextDouble(ref rngState) < 0.025)
                return new DamageCalculationResult(0, 0, false, false, false, true, DamagePopupKind.Miss);
        }

        float effectiveAttack = attacker.Attack * (1f + attackerMods.AttackPercent / 100f);
        int damPercent = ActorBuffCooldownStore.ReadLevelValue(skill.DamagePercentByLevel, clampedLevel);
        double skillScale = Math.Max(0.2, damPercent / 100.0);
        double raw = effectiveAttack * skillScale * (isAttackingMob ? 1.15 : 1.0);

        if (attackerMods.MaxMpDamagePercent > 0)
            raw += attacker.MaxMp * (attackerMods.MaxMpDamagePercent / 100.0);
        if (attackerMods.CurrentHpDamagePercent > 0)
            raw += attacker.CurrentHp * (attackerMods.CurrentHpDamagePercent / 100.0);
        if (skill.ClassId == (int)ClassId.DauSi && skill.SkillId == 8 && attacker.MaxHp >= 1000)
        {
            int hpPercentBonus = attacker.MaxHp / 1000;
            raw += raw * (hpPercentBonus / 100.0);
        }

        double critRate = attacker.CritChancePercent + attackerMods.CritPercent;
        bool isCrit = NextDouble(ref rngState) * 100.0 < critRate;
        bool isBaoKich = !isCrit && NextDouble(ref rngState) * 100.0 < attacker.BaoKichChancePercent;

        if (isCrit || isBaoKich)
        {
            raw *= 2.0;
            if (isCrit && defenderMods.IsPoisoned && attackerMods.PoisonCritBonusPercent > 0)
                raw += raw * (attackerMods.PoisonCritBonusPercent / 100.0);
        }

        double armorPierceChance = attacker.ArmorPiercePercent + attackerMods.ArmorPierceChancePercent;
        bool isArmorPierce = NextDouble(ref rngState) * 100.0 < armorPierceChance;

        bool isMagicAttacker = skill.ClassId == (int)ClassId.PhapSu;
        float baseDef = isMagicAttacker ? defender.MagicDefense : defender.Defense;
        float effectiveDef = MathF.Max(0f, baseDef * (1f + (defenderMods.DefensePercent - defenderMods.ArmorReductionPercent) / 100f));

        if (!isArmorPierce)
            raw = Math.Max(1.0, raw - effectiveDef * 0.55);

        if (defenderMods.DamageReductionPercent > 0)
            raw *= Math.Max(0.1, 1.0 - defenderMods.DamageReductionPercent / 100.0);

        double roll = 0.7 + NextDouble(ref rngState) * 0.2;
        int finalDmg = Math.Max(1, (int)Math.Round(raw * roll));

        int trueBonus = 0;
        if (attackerMods.TrueDamageFlat > 0 || attackerMods.TrueDamageAttackPercent > 0)
            trueBonus = Math.Max(1, attackerMods.TrueDamageFlat + (int)(effectiveAttack * attackerMods.TrueDamageAttackPercent / 100f));

        DamagePopupKind popup = isCrit || isBaoKich
            ? DamagePopupKind.Crit
            : (isArmorPierce ? DamagePopupKind.TrueDamage : DamagePopupKind.Normal);

        return new DamageCalculationResult(finalDmg, trueBonus, isCrit, isBaoKich, isArmorPierce, false, popup);
    }

    public void Step(SimWorld world, float dt)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || !catalog.IsLoaded || dt <= 0f)
            return;

        long ts = System.Diagnostics.Stopwatch.GetTimestamp();
        _activeStepWorld = world;
        try
        {
            world.Economy.FillTeamAlliances(_teamAlliances);

            // 1. Cooldowns & MP regeneration
            Buffs.TickCooldowns(dt);
            StepMpRegeneration(world, dt);

            // 2. Auto-Cast AI for enabled military units & commanders
            StepAutoCastForUnits(world, catalog);

            // 3. Pending approach, windup releases, multi-bursts, ice waves, aerial lifts (Cung 5)
            TickPendingApproaches(world, catalog, dt);
            TickPendingCastReleases(world, catalog, dt);
            TickPendingBursts(world, catalog, dt);
            TickPendingIceWaves(world, catalog, dt);
            TickPendingAerialLifts(world, catalog, dt);

            // 4. Periodic buff ticks (Poison DoT & MaxHpRegenPassive HoT)
            int tickCount = Buffs.Update(dt, _periodicTickBuf);
            for (int i = 0; i < tickCount; i++)
                ApplyPeriodicBuffTick(world, in _periodicTickBuf[i]);

            // 5. Continuous projectile integration + impact hit resolution
            int hitCount = Projectiles.Step(catalog, dt, Vfx, _targetPosResolverDelegate, _projHitBuf);
            for (int i = 0; i < hitCount; i++)
                ResolveProjectileHit(world, catalog, in _projHitBuf[i]);

            // 6. VFX + popups update & Level-Up gold popups
            Vfx.Update(catalog, dt);
            DrainLevelUpEventsToVfx(world, catalog);
        }
        finally
        {
            _activeStepWorld = null;
            LastStepMs = System.Diagnostics.Stopwatch.GetElapsedTime(ts).TotalMilliseconds;
        }
    }

    public SkillCastOutcome TryCastSkill(
        SimWorld world,
        int casterActorIndex,
        int skillId,
        int primaryTargetActorIndex,
        bool isClanSkill = false,
        int overrideSkillLevel = 0,
        bool allowApproach = true)
    {
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        if (catalog == null || !catalog.IsLoaded)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        if (!TryGetActorState(world, casterActorIndex, out ActorProfileData casterProfile, out float cx, out float cy, out _, out uint casterGen, out bool casterDead, out int casterTeam, out CombatantStats casterStats))
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        if (casterDead)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        SyncPassiveSkillsIfNeeded(catalog, casterActorIndex, in casterProfile);

        SkillDefinition? skill = isClanSkill
            ? catalog.GetClanSkill(skillId)
            : catalog.GetClassSkill(casterProfile.ClassId, skillId);
        if (skill == null || skill.IsPassive)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        if (Buffs.IsCrowdControlled(casterActorIndex))
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        if (Buffs.GetCooldownRemaining(casterActorIndex, skillId, isClanSkill) > 0f)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        int level;
        if (overrideSkillLevel > 0)
        {
            level = Math.Clamp(overrideSkillLevel, 1, 10);
        }
        else
        {
            int learntLv = isClanSkill ? (int)casterProfile.ClanSkillLv : (int)casterProfile.GetSkillLevel(skillId);
            if (learntLv <= 0)
                return new SkillCastOutcome(SkillCastStatus.Rejected);
            if (!isClanSkill && casterProfile.Level < ActorProgressionSystem.RequiredLevelForNext(skill, 0))
                return new SkillCastOutcome(SkillCastStatus.Rejected);
            level = Math.Clamp(learntLv, 1, 10);
        }

        int mpCost = ActorBuffCooldownStore.ReadLevelValue(skill.MpCostByLevel, level);
        if (casterStats.CurrentMp < mpCost)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        if (skill.Archetype == SkillArchetype.SelfBuff)
            return ExecuteSkillNow(world, catalog, casterActorIndex, casterGen, casterTeam, skill, level, primaryTargetActorIndex, mpCost);

        if (!TryGetActorState(world, primaryTargetActorIndex, out _, out float tx, out float ty, out _, out uint targetGen, out bool targetDead, out _, out _))
            return new SkillCastOutcome(SkillCastStatus.Rejected);
        if (targetDead)
            return new SkillCastOutcome(SkillCastStatus.Rejected);

        float dist = Distance(cx, cy, tx, ty);
        float effRange = ComputeEffectiveSkillRange(world, casterActorIndex, primaryTargetActorIndex, skill.Range);
        if (dist > effRange)
        {
            if (!allowApproach)
                return new SkillCastOutcome(SkillCastStatus.Rejected);
            QueuePendingApproach(world, casterActorIndex, casterGen, primaryTargetActorIndex, targetGen, skill, (byte)level);
            return new SkillCastOutcome(SkillCastStatus.QueuedApproach, skill.Archetype);
        }

        RemovePendingApproachForCaster(casterActorIndex);
        return ExecuteSkillNow(world, catalog, casterActorIndex, casterGen, casterTeam, skill, level, primaryTargetActorIndex, mpCost);
    }

    public void SyncPassiveSkillsIfNeeded(RealmMasterCatalog catalog, int actorIndex, in ActorProfileData profile)
    {
        if ((uint)actorIndex >= (uint)_passiveSyncedStamp.Length || profile.Enabled == 0)
            return;

        ushort stamp = (ushort)((profile.ClassId << 12) ^ (profile.Level << 5) ^ profile.GetTotalSkillLevels() ^ 1);
        if (stamp == 0) stamp = 1;
        if (_passiveSyncedStamp[actorIndex] == stamp)
            return;
        _passiveSyncedStamp[actorIndex] = stamp;

        SkillDefinition[] classSkills = catalog.GetClassSkills(profile.ClassId);
        for (int i = 0; i < classSkills.Length; i++)
        {
            SkillDefinition s = classSkills[i];
            if (!s.IsPassive || s.ApplyBuffId < 0) continue;
            byte lv = profile.GetSkillLevel(s.SkillId);
            if (lv == 0) continue;
            BuffDefinition? bDef = catalog.GetBuff(s.ApplyBuffId);
            if (bDef != null)
                Buffs.ApplyBuff(actorIndex, bDef, lv, actorIndex);
        }
    }

    private SkillCastOutcome ExecuteSkillNow(
        SimWorld world,
        RealmMasterCatalog catalog,
        int casterActorIndex,
        uint casterGen,
        int casterTeam,
        SkillDefinition skill,
        int level,
        int primaryTargetActorIndex,
        int mpCost)
    {
        // Consume MP & Song Ho Cong Thu MP -> HP heal conversion
        ActorBuffModifiers casterMods = Buffs.GetModifiers(casterActorIndex);
        SpendActorMp(world, casterActorIndex, mpCost);
        if (mpCost > 0 && casterMods.MpToHpHealPercent > 0)
        {
            int heal = Math.Max(1, mpCost * casterMods.MpToHpHealPercent / 100);
            HealActorHp(world, casterActorIndex, heal);
            if (TryGetActorPosition(world, casterActorIndex, out float hx, out float hy, out _, out _))
                Vfx.SpawnPopup(RealmPopupLabelKind.Heal, DamagePopupKind.Heal, hx, hy - 28f, heal);
        }

        int cdMs = ActorBuffCooldownStore.ReadLevelValue(skill.CooldownMsByLevel, level);
        if (cdMs > 0)
            Buffs.SetCooldown(casterActorIndex, skill.SkillId, skill.IsClanSkill, cdMs / 1000f);

        if (skill.SelfBonusBuffId >= 0)
        {
            BuffDefinition? bonusBuff = catalog.GetBuff(skill.SelfBonusBuffId);
            if (bonusBuff != null)
                Buffs.ApplyBuff(casterActorIndex, bonusBuff, level, casterActorIndex);
        }

        TotalSkillsCast++;

        if (skill.Archetype == SkillArchetype.SelfBuff)
        {
            ExecuteSelfBuff(world, catalog, casterActorIndex, casterTeam, skill, level, primaryTargetActorIndex);
            return new SkillCastOutcome(SkillCastStatus.Executed, skill.Archetype, mpCost);
        }

        uint targetGen = GetActorGen(world, primaryTargetActorIndex);
        if (TryGetActorPosition(world, casterActorIndex, out float cx, out float cy, out _, out _) &&
            TryGetActorPosition(world, primaryTargetActorIndex, out float tx, out float ty, out _, out _))
        {
            byte facing = ActorMotionSystem.DirectionFromDelta(tx - cx, ty - cy);
            ushort? attackTicks = skill.AttackTickCount > 0 ? (ushort)skill.AttackTickCount : null;
            StartActorAttackAnimation(world, catalog, casterActorIndex, primaryTargetActorIndex, facing, skill, attackTicks);
            EmitSkillCastSfx(world, skill, cx, cy);
        }

        int releaseTick = Math.Max(1, skill.ReleaseTick > 0 ? skill.ReleaseTick : 3);
        QueuePendingCastRelease(casterActorIndex, casterGen, primaryTargetActorIndex, targetGen, skill, (byte)level, releaseTick * SkillTickSec);
        return new SkillCastOutcome(SkillCastStatus.Executed, skill.Archetype, mpCost);
    }

    private void ResolveProjectileHit(SimWorld world, RealmMasterCatalog catalog, in RealmProjectileHitEvent hit)
    {
        if (!IsActorAlive(world, hit.CasterActorIndex, hit.CasterGen)) return;
        if (!IsActorAlive(world, hit.TargetActorIndex, hit.TargetGen)) return;

        SkillDefinition? skill = hit.IsClanSkill != 0
            ? catalog.GetClanSkill(hit.SkillId)
            : catalog.GetClassSkill(hit.ClassId, hit.SkillId);
        if (skill == null) return;

        ApplyHitToTarget(
            world, catalog, hit.CasterActorIndex, hit.TargetActorIndex, skill, hit.SkillLevel,
            hitDivisor: 1,
            hasPrecomputed: hit.HasPrecomputedHit != 0,
            precomputed: hit.PrecomputedHit);
    }
}
