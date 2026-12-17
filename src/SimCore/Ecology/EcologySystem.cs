using System;
using AetherCrown.Map;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// Deterministic 30Hz 0-alloc Ecology, Abyssal Wyrmbrood Hives (T1..T5), Blood Eclipse Cycle,
/// 7 Multi-Phase World Bosses, Telegraph Ring Buffer, EggPity Loot, and 4 Living Seasons.
/// </summary>
public sealed partial class EcologySystem
{
    public const int MaxHives = 96;
    public const int MaxBossEncounters = 8;
    public const int MaxTelegraphs = 32;
    public const int MaxCarrion = 64;
    public const int AbyssalTeamId = 19;
    public const int DefaultEclipseCycleTicks = 64800; // 3 campaign days = 36 min @ 30Hz
    public const int DefaultEclipseActiveTicks = 9000; // 300s = 5 min @ 30Hz
    public const int DefaultSeasonTicks = 43200;       // 24 min @ 30Hz (2 days/season)
    public const int WorldBossRespawnLockTicks = 129600;
    public const float BossLeashRadiusPx = 55f * 20f;  // 55 tiles = 1100 px

    public readonly HiveState[] Hives = new HiveState[MaxHives];
    public readonly BossEncounterState[] Bosses = new BossEncounterState[MaxBossEncounters];
    public readonly TelegraphZone[] Telegraphs = new TelegraphZone[MaxTelegraphs];
    public readonly BattlefieldCarrion[] Carrion = new BattlefieldCarrion[MaxCarrion];
    public readonly TeamEcologyLootState[] TeamLoot = new TeamEcologyLootState[EconomyAndBuildSystem.MaxTeams];

    // Fast O(1) lookup tables indexed by UnitStore slot (0-alloc in combat/render hot loops!)
    public readonly sbyte[] UnitSlotToHiveIdx = new sbyte[UnitStore.Capacity];
    public readonly sbyte[] UnitSlotToBossIdx = new sbyte[UnitStore.Capacity];
    public readonly sbyte[] UnitSlotToObjBossIdx = new sbyte[UnitStore.Capacity];
    public readonly sbyte[] UnitSlotSpawnedByHiveIdx = new sbyte[UnitStore.Capacity];

    public BloodEclipseState Eclipse;
    public SeasonDirectorState Season;

    public int HiveCount { get; private set; }
    public int ActiveBossCount { get; private set; }
    public int ActiveTelegraphCount { get; private set; }
    public int CarrionCount { get; private set; }
    public int MatchSeed { get; private set; } = 4242;
    public ulong RngState { get; private set; } = 0x9E3779B97F4A7C15UL;

    public bool IsBloodEclipseActive => Eclipse.Phase == BloodEclipsePhase.EclipseActive;
    public bool IsBloodDuskOrActive => Eclipse.Phase is BloodEclipsePhase.BloodDusk or BloodEclipsePhase.EclipseActive;
    public float EclipseVisualIntensity => Eclipse.Phase switch
    {
        BloodEclipsePhase.EclipseActive => 1.0f,
        BloodEclipsePhase.BloodDusk => 0.55f,
        BloodEclipsePhase.EarlyWarning => 0.15f,
        _ => 0f
    };

    public EcologySystem()
    {
        Reset(4242);
    }

    public void Reset(int matchSeed)
    {
        MatchSeed = matchSeed;
        RngState = SplitMix64((ulong)(uint)matchSeed ^ 0xA5A5A5A5DEADBEEFUL);
        Array.Clear(Hives);
        Array.Clear(Bosses);
        Array.Clear(Telegraphs);
        Array.Clear(Carrion);
        Array.Clear(TeamLoot);
        Array.Fill(UnitSlotToHiveIdx, (sbyte)-1);
        Array.Fill(UnitSlotToBossIdx, (sbyte)-1);
        Array.Fill(UnitSlotToObjBossIdx, (sbyte)-1);
        Array.Fill(UnitSlotSpawnedByHiveIdx, (sbyte)-1);

        HiveCount = 0;
        ActiveBossCount = 0;
        ActiveTelegraphCount = 0;
        CarrionCount = 0;
        _carrionCursor = 0;
        _telegraphCursor = 0;
        _hiveTimeSliceCursor = 0;
        Array.Clear(_iceSectorMap);
        _iceSectorCount = 0;

        Eclipse = new BloodEclipseState
        {
            Phase = BloodEclipsePhase.Dormant,
            CycleDurationTicks = DefaultEclipseCycleTicks,
            CycleTicksRemaining = DefaultEclipseCycleTicks,
            ActiveTicksRemaining = 0,
            WaveIndex = 0,
            EclipseCount = 0
        };

        Season = new SeasonDirectorState
        {
            CurrentSeason = SeasonKind.Spring,
            TransitionRowCursor = 0,
            SeasonDurationTicks = DefaultSeasonTicks,
            SeasonTicksLeft = DefaultSeasonTicks,
            SeasonRngState = SplitMix64((ulong)(uint)matchSeed ^ 0x517CC1B727220A95UL),
            WinterSnowFactor = 0f,
            BlizzardActive = 0,
            MiracleWarmthTicks = 0,
            CataclysmCdTicks = 0
        };
    }

    public void Step(SimWorld world, float dt)
    {
        if (dt <= 0f || world.CurrentMap == null) return;

        // Ensure MonsterHive Abyssal team is hostile to all normal teams
        ConfigureAbyssalHostility(world);

        StepSeasons(world, dt);
        StepCarrion(dt);
        StepHives(world, dt);
        StepBloodEclipse(world, dt);
        StepBosses(world, dt);
        StepTelegraphs(world, dt);
    }

    private static void ConfigureAbyssalHostility(SimWorld world)
    {
        TeamState abyss = world.Economy.GetTeam(AbyssalTeamId);
        abyss.Alliance = AbyssalTeamId;
        abyss.IsAi = false;
    }

    public void OnUnitKilled(SimWorld world, int victimSlot, RwUnitDef? def, int attackerTeam, int attackerSlot)
    {
        UnitStore store = world.Store;
        float vx = store.PosX[victimSlot];
        float vy = store.PosY[victimSlot];

        // 1. Record BattlefieldCarrion for non-building units
        if ((store.Flags[victimSlot] & UnitFlags.Building) == 0)
        {
            float supply = Math.Max(1f, def?.Core.SupplyCost ?? 2f);
            AddCarrion(vx, vy, supply);
        }

        // 2. Hive cleared?
        sbyte hiveIdx = UnitSlotToHiveIdx[victimSlot];
        if (hiveIdx >= 0 && hiveIdx < MaxHives && Hives[hiveIdx].Active != 0)
        {
            UnitSlotToHiveIdx[victimSlot] = -1;
            HandleHiveCleared(world, hiveIdx, attackerTeam);
            return;
        }

        // 3. Arena Objective pillar destroyed?
        sbyte objBossIdx = UnitSlotToObjBossIdx[victimSlot];
        if (objBossIdx >= 0 && objBossIdx < MaxBossEncounters && Bosses[objBossIdx].Active != 0)
        {
            UnitSlotToObjBossIdx[victimSlot] = -1;
            HandleBossObjectiveDestroyed(world, objBossIdx, victimSlot);
            return;
        }

        // 4. World Boss killed?
        sbyte bossIdx = UnitSlotToBossIdx[victimSlot];
        if (bossIdx >= 0 && bossIdx < MaxBossEncounters && Bosses[bossIdx].Active != 0)
        {
            UnitSlotToBossIdx[victimSlot] = -1;
            HandleBossDefeated(world, bossIdx, attackerTeam);
            return;
        }

        // 5. Monster unit spawned from hive killed -> hunting rations & Watchlist #1 cap
        sbyte srcHive = UnitSlotSpawnedByHiveIdx[victimSlot];
        if (srcHive >= 0 && srcHive < MaxHives)
        {
            UnitSlotSpawnedByHiveIdx[victimSlot] = -1;
            if (Hives[srcHive].Active != 0 && Hives[srcHive].SpawnedAliveCount > 0)
                Hives[srcHive].SpawnedAliveCount--;

            // Mutation Bit 4: Blight-Burst explodes on death (r=3.5 tiles = 70px, 120 Arcane)
            if (srcHive < MaxHives && (Hives[srcHive].MutationMask & MonsterMutationMask.BlightBurst) != 0)
                TriggerBlightBurstDeathExplosion(world, vx, vy, store.TeamId[victimSlot]);

            if ((uint)attackerTeam < EconomyAndBuildSystem.MaxTeams && attackerTeam != AbyssalTeamId)
            {
                // Hunting wild/hive monsters feeds Winter survival rations directly into attacker's settlement!
                GrantHuntRationsToTeam(world, attackerTeam, 18f);
                if (Hives[srcHive].TotalUnitsSpawned <= 15)
                {
                    TeamLoot[attackerTeam].RelicShards += 6;
                }
            }
        }
    }

    public void GrantHuntRationsToTeam(SimWorld world, int teamId, float rations)
    {
        var ss = world.Colony.Settlements;
        for (int sid = 0; sid < ss.SettlementCount; sid++)
        {
            if (ss.Active[sid] && ss.OwnerTeam[sid] == teamId)
            {
                ss.StockRations[sid] = Math.Clamp(ss.StockRations[sid] + rations, 0f, 5000f);
                return;
            }
        }
    }

    public float GetIncomingDamageMultiplier(int victimSlot, DamageType dmgType, bool attackerIsMelee)
    {
        float mult = 1.0f;

        // 1. Hive adaptive soft resistance (0..20%) on spawned monsters
        sbyte srcHive = (uint)victimSlot < UnitStore.Capacity ? UnitSlotSpawnedByHiveIdx[victimSlot] : (sbyte)-1;
        if (srcHive >= 0 && srcHive < MaxHives && Hives[srcHive].Active != 0)
        {
            byte resPct = Hives[srcHive].GetResistPct(dmgType);
            if (resPct > 0) mult *= (1f - resPct * 0.01f);
            if (dmgType == DamageType.Kinetic && (Hives[srcHive].MutationMask & MonsterMutationMask.Stonehide) != 0)
                mult *= 0.80f;
        }

        // 2. World Boss modifiers
        sbyte bossIdx = (uint)victimSlot < UnitStore.Capacity ? UnitSlotToBossIdx[victimSlot] : (sbyte)-1;
        if (bossIdx >= 0 && bossIdx < MaxBossEncounters && Bosses[bossIdx].Active != 0)
        {
            ref readonly var b = ref Bosses[bossIdx];
            ref readonly var spec = ref EcologyCatalogs.GetBossSpec(b.BossKind);

            if (b.LeashResetting != 0) return 0.1f;

            // Flying boss takes 50% melee damage unless Grounded
            if (spec.IsFlying && b.IsGrounded == 0 && attackerIsMelee)
                mult *= 0.50f;

            // Arena objectives shield reduces damage by 60% (70% for Vael-Nyx)
            if (b.ActiveObjectiveCount > 0)
                mult *= (1f - spec.ObjectiveReductionPct);

            // Staggered window grants +35% bonus damage!
            if (b.StaggeredTicks > 0)
                mult *= 1.35f;

            // Vael-Nyx <10% Desperation: takes +25% more damage
            if (b.BossKind == WorldBossKind.VaelNyx && b.PhaseIndex >= 3)
                mult *= 1.25f;
        }

        return mult;
    }

    public void OnUnitDamaged(SimWorld world, int victimSlot, float rawDamage, DamageType dmgType, int attackerTeam, int attackerSlot, UnitStatusFlags appliedStatus)
    {
        if ((uint)victimSlot >= UnitStore.Capacity) return;

        // Record damage types against Hive for Adaptive Resistance
        sbyte hiveIdx = UnitSlotToHiveIdx[victimSlot];
        if (hiveIdx >= 0 && hiveIdx < MaxHives && Hives[hiveIdx].Active != 0)
        {
            Hives[hiveIdx].RecordDamageType(dmgType, rawDamage);
            return;
        }

        // Boss mechanics: Wing-Break, Interrupt, Phase tracking, Joint Crusade contribution
        sbyte bossIdx = UnitSlotToBossIdx[victimSlot];
        if (bossIdx >= 0 && bossIdx < MaxBossEncounters && Bosses[bossIdx].Active != 0)
        {
            HandleBossDamaged(world, bossIdx, rawDamage, dmgType, attackerTeam, attackerSlot, appliedStatus);
        }
    }

    public bool TryRollAndGrantEgg(int teamId, byte biomeId, EggKind candidateEgg, float baseChance01, bool isHiveClear, SimWorld? world = null)
    {
        if ((uint)teamId >= EconomyAndBuildSystem.MaxTeams) return false;
        biomeId = (byte)(biomeId % BiomeCatalog.BiomeCount);
        ref var loot = ref TeamLoot[teamId];

        float pityBonus = isHiveClear ? loot.GetPity(biomeId) * 0.01f : 0f;
        float eclipseMult = IsBloodEclipseActive ? 2.0f : 1.0f;
        float effectiveChance = Math.Clamp((baseChance01 + pityBonus) * eclipseMult, 0f, 1f);

        bool guaranteed = isHiveClear && loot.GetPity(biomeId) >= 80; // 5th clear (0 -> 20 -> 40 -> 60 -> 80 -> 100%!)
        float roll = NextFloat01();
        if (guaranteed || baseChance01 >= 0.999f || roll < effectiveChance)
        {
            loot.AddEgg(candidateEgg, 1);
            world?.Empire.GrantEgg(teamId, (Empire.BeastSpeciesId)(int)candidateEgg, 1);
            if (isHiveClear) loot.SetPity(biomeId, 0);
            return true;
        }

        if (isHiveClear)
        {
            byte nextPity = (byte)Math.Min(100, loot.GetPity(biomeId) + 20);
            loot.SetPity(biomeId, nextPity);
        }
        return false;
    }

    public bool TryGetRenderHints(int unitSlot, out float telegraph01, out float spawnCharge01, out byte isGrounded, out byte isStaggered, out byte hiveTier, out byte mutationMask)
    {
        telegraph01 = 0f;
        spawnCharge01 = 0f;
        isGrounded = 0;
        isStaggered = 0;
        hiveTier = 1;
        mutationMask = 0;
        if ((uint)unitSlot >= UnitStore.Capacity) return false;

        sbyte hiveIdx = UnitSlotToHiveIdx[unitSlot];
        if (hiveIdx >= 0 && hiveIdx < MaxHives && Hives[hiveIdx].Active != 0)
        {
            spawnCharge01 = Hives[hiveIdx].SpawnCharge01;
            hiveTier = Hives[hiveIdx].Tier;
            mutationMask = (byte)Hives[hiveIdx].MutationMask;
            return true;
        }

        sbyte bossIdx = UnitSlotToBossIdx[unitSlot];
        if (bossIdx >= 0 && bossIdx < MaxBossEncounters && Bosses[bossIdx].Active != 0)
        {
            ref readonly var b = ref Bosses[bossIdx];
            isGrounded = b.IsGrounded;
            isStaggered = (byte)(b.StaggeredTicks > 0 ? 1 : 0);
            if (b.InterruptRemainingTicks > 0)
                telegraph01 = 1f - (b.InterruptRemainingTicks / 90f);
            else
                telegraph01 = FindActiveTelegraphProgressForSource(unitSlot);
            return true;
        }

        sbyte srcHive = UnitSlotSpawnedByHiveIdx[unitSlot];
        if (srcHive >= 0 && srcHive < MaxHives && Hives[srcHive].Active != 0)
        {
            mutationMask = (byte)Hives[srcHive].MutationMask;
            return true;
        }

        return false;
    }

    private float FindActiveTelegraphProgressForSource(int unitSlot)
    {
        for (int i = 0; i < MaxTelegraphs; i++)
        {
            ref readonly var t = ref Telegraphs[i];
            if (t.Active != 0 && t.SourceSlot == unitSlot && t.DurationSec > 0.01f)
                return Math.Clamp(t.ElapsedSec / t.DurationSec, 0f, 1f);
        }
        return 0f;
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private uint NextU32()
    {
        RngState = SplitMix64(RngState);
        return (uint)(RngState >> 32);
    }

    private float NextFloat01() => (NextU32() & 0xFFFFFFu) / 16777216f;

    private static byte GetTierFromBiomass(float biomass, byte minTier, byte maxTier)
    {
        byte tier = 1;
        if (biomass >= 1400f) tier = 5;
        else if (biomass >= 900f) tier = 4;
        else if (biomass >= 500f) tier = 3;
        else if (biomass >= 200f) tier = 2;
        return Math.Clamp(tier, minTier, maxTier);
    }
}
