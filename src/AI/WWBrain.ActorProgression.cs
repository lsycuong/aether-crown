using System;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// Phase 09 AI Doctrine (0-alloc, deterministic, 3-Tier Sim LOD aware):
/// - Ensures AI settlements (Team 1..18) spawn Lv 1 random-gender citizens who farm resources &amp; hunt level-matched monsters.
/// - Auto-allocates skills, gear tiers, and mounts as AI citizens/units level from Lv 1 -&gt; Lv 60+.
/// - Maintains balanced 5-class armies (Kiếm Khách / Chiến Binh / Pháp Sư / Đấu Sĩ / Cung Thủ).
/// - Coordinates Lv 40+ AI combat squads to raid nearby World Bosses.
/// </summary>
public static class WWBrainActorProgression
{
    public static int LastCitizensSpawnedForAi { get; private set; }
    public static int LastClassesRebalanced { get; private set; }
    public static int LastBossRaidsIssued { get; private set; }

    public static void ResetTestCounters()
    {
        LastCitizensSpawnedForAi = 0;
        LastClassesRebalanced = 0;
        LastBossRaidsIssued = 0;
    }

    public static void StepKingdomActorProgressionAndBossRaids(
        SimWorld world,
        RwUnitRegistry? registry,
        int teamId,
        AetherKingdomBrain.TeamState st,
        WWIntel.TeamSnapshot own)
    {
        _ = registry;
        if (!st.IsAiControlled || st.IsDefeated || world.CurrentMap == null)
            return;

        if (st.LodTier == SimLodTier.TierC_StrategicAbstract)
            return;

        if (st.LodTier == SimLodTier.TierB_RegionalSkirmish && ((world.TickNumber / 60L + teamId) & 1L) != 0)
            return;

        StepSettlementCitizensAndAutoHunt(world, teamId, st);
        StepArmyClassBalanceAndBossRaids(world, teamId, st, own);
    }

    private static void StepSettlementCitizensAndAutoHunt(SimWorld world, int teamId, AetherKingdomBrain.TeamState st)
    {
        ColonySimulationSystem col = world.Colony;
        SettlementStore ss = col.Settlements;
        if (ss.SettlementCount == 0)
            return;

        Span<byte> citCountBySid = stackalloc byte[SettlementStore.MaxSettlements];
        int totalAliveVisual = 0;
        int visCount = col.VisualCitizenCount;
        RealmMasterCatalog? catalog = world.Actors.Catalog;
        ActorGearTierTable? gearTiers = world.Actors.GearTiers;

        for (int i = 0; i < visCount; i++)
        {
            ref VisualCitizenSlot c = ref col.Citizens[i];
            if (c.Alive == 0) continue;
            totalAliveVisual++;
            ushort sid = c.HomeSettlementId;
            if (sid < SettlementStore.MaxSettlements && citCountBySid[sid] < 250)
                citCountBySid[sid]++;

            if (c.TeamId != teamId) continue;

            if (c.Profile.Enabled == 0)
            {
                ActorProgressionSystem.InitNewbornOrNovice(
                    world.Actors, ref c, i, world.MatchSeed, world.TickNumber + i, rollRandomGender: false);
            }

            if (!c.Profile.ManualGearLock &&
                (c.Profile.UnspentSkillPts > 0 || NeedsEquipmentTierSync(in c.Profile, isCitizen: true)))
            {
                ActorProgressionSystem.AutoAllocateSkills(catalog, ref c.Profile, i * 31 + teamId);
                ActorProgressionSystem.ApplyEquipmentProgressionForLevel(
                    catalog, gearTiers, ref c.Profile, i * 31 + teamId, isCitizen: true);
                ActorProgressionSystem.RecomputeStats(ref c.Profile, out int derivedMaxHp);
                float targetHp = ActorProgressionSystem.ComputeCitizenTargetMaxHp(in c, derivedMaxHp);
                if (targetHp > c.MaxHp)
                    c.MaxHp = targetHp;
                c.Hp = MathF.Min(c.Hp, c.MaxHp);
                float mountSpd = ActorProgressionSystem.ComputeMountMoveSpeed(catalog, in c.Profile);
                float citSpdCap = c.AgeGroup == CitizenAgeGroup.Elder ? MathF.Min(mountSpd, 72f) : mountSpd;
                if (citSpdCap > c.MoveSpeed)
                    c.MoveSpeed = citSpdCap;
            }

            if (c.ManualLocked != 0 || c.AgeGroup == CitizenAgeGroup.Child || sid >= SettlementStore.MaxSettlements)
                continue;

            if (c.State is CitizenState.Idle or CitizenState.Work)
            {
                bool needsFarm = ss.StockRations[sid] < 140f ||
                                 ss.StockAlloy[sid] < 90f ||
                                 c.Profile.Level < 3 ||
                                 ((i + teamId + (int)(world.TickNumber / 60L)) % 5 == 0);
                c.State = needsFarm ? CitizenState.FarmResource : CitizenState.AutoHuntMonster;
                c.PrevTaskState = c.State;
                c.StateTimerSec = needsFarm ? 18f : 24f;
            }
        }

        int safeCap = Math.Clamp(col.EffectiveVisualCitizenCap, 1, ColonySimulationSystem.MaxVisualCitizens) - 4;
        RwTmxMap map = world.CurrentMap!;
        for (int sid = 0; sid < ss.SettlementCount && totalAliveVisual < safeCap; sid++)
        {
            if (!ss.Active[sid] || ss.OwnerTeam[sid] != teamId) continue;
            int desired = ss.Tier[sid] >= SettlementTier.MarketTownT2 ? 3 : 2;
            while (citCountBySid[sid] < desired && totalAliveVisual < safeCap)
            {
                uint h = GenderGearResolver.DeterministicMix(world.MatchSeed, teamId * 1009L + sid, citCountBySid[sid] + 1);
                float ang = (h & 0xFFFFu) * (MathF.Tau / 65536f);
                float rad = 28f + ((h >> 16) & 0xFFu) * (36f / 255f);
                float wx = Math.Clamp(ss.PosX[sid] + MathF.Cos(ang) * rad, 32f, map.WorldWidth - 32f);
                float wy = Math.Clamp(ss.PosY[sid] + MathF.Sin(ang) * rad, 32f, map.WorldHeight - 32f);
                byte age = (byte)(16 + (int)((h >> 24) % 8u));
                long salt = world.TickNumber + teamId * 131L + sid * 29L + citCountBySid[sid];
                int spawnedIdx = col.SpawnVisualCitizenRandomGender((byte)teamId, (ushort)sid, age, wx, wy, salt);
                if (spawnedIdx < 0)
                    break;

                ref VisualCitizenSlot newborn = ref col.Citizens[spawnedIdx];
                ClassId cls = (ClassId)((teamId + sid + citCountBySid[sid]) % 5);
                GenderGearResolver.ApplyClassDefaults(catalog, ref newborn.Profile, cls, newborn.Profile.GenderEnum);
                ActorProgressionSystem.AutoAllocateSkills(catalog, ref newborn.Profile, spawnedIdx * 31 + teamId);
                ActorProgressionSystem.ApplyEquipmentProgressionForLevel(
                    catalog, gearTiers, ref newborn.Profile, spawnedIdx * 31 + teamId, isCitizen: true);
                ActorProgressionSystem.RecomputeStats(ref newborn.Profile, out _);
                newborn.State = (citCountBySid[sid] & 1) == 0 ? CitizenState.FarmResource : CitizenState.AutoHuntMonster;
                newborn.PrevTaskState = newborn.State;
                newborn.StateTimerSec = 20f;

                citCountBySid[sid]++;
                totalAliveVisual++;
                LastCitizensSpawnedForAi++;
            }
        }
    }

    private static void StepArmyClassBalanceAndBossRaids(
        SimWorld world,
        int teamId,
        AetherKingdomBrain.TeamState st,
        WWIntel.TeamSnapshot own)
    {
        UnitStore store = world.Store;
        ActorProfileStore actors = world.Actors;
        RealmMasterCatalog? catalog = actors.Catalog;
        ActorGearTierTable? gearTiers = actors.GearTiers;

        Span<int> classCounts = stackalloc int[5];
        Span<int> noviceSlots = stackalloc int[16];
        Span<int> raidSlots = stackalloc int[12];
        int noviceCount = 0;
        int raidCount = 0;
        int totalCombat = 0;

        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId) continue;
            if ((store.Flags[s] & (UnitFlags.Dead | UnitFlags.Building | UnitFlags.CarriedInTransport)) != 0) continue;

            ref ActorProfileData prof = ref actors.UnitProfiles[s];
            if (prof.Enabled == 0) continue;

            int clsIdx = Math.Clamp((int)prof.ClassId, 0, 4);
            classCounts[clsIdx]++;
            totalCombat++;

            if (!prof.ManualGearLock &&
                (prof.UnspentSkillPts > 0 || NeedsEquipmentTierSync(in prof, isCitizen: false)))
            {
                ActorProgressionSystem.AutoAllocateSkills(catalog, ref prof, s * 17 + teamId);
                ActorProgressionSystem.ApplyEquipmentProgressionForLevel(
                    catalog, gearTiers, ref prof, s * 17 + teamId, isCitizen: false);
                ActorProgressionSystem.RecomputeStats(ref prof, out _);

                if (store.MoveType[s] is MovementType.Land or MovementType.Hover && prof.MountIndex >= 0)
                {
                    float mountSpd = ActorProgressionSystem.ComputeMountMoveSpeed(catalog, in prof);
                    if (mountSpd > store.MaxSpeed[s])
                        store.MaxSpeed[s] = mountSpd;
                }
            }

            bool isCmd = (store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0;
            if (!isCmd && !prof.ManualGearLock && prof.Level <= 3 && prof.Exp == 0 && noviceCount < noviceSlots.Length)
                noviceSlots[noviceCount++] = s;

            if (prof.Level >= 40 && !own.UnderMajorAttack && raidCount < raidSlots.Length &&
                (store.ControlLockFlags[s] & (uint)SimCore.Command.ControlLockFlags.ManualLock) == 0 &&
                store.Order[s] is OrderType.None or OrderType.Move or OrderType.AttackMove)
            {
                raidSlots[raidCount++] = s;
            }
        }

        if (noviceCount > 0 && totalCombat >= 5)
            RebalanceNoviceClasses(world, catalog, gearTiers, teamId, classCounts, noviceSlots[..noviceCount]);

        if (raidCount >= 4 && !own.UnderMajorAttack)
            TryDispatchWorldBossRaid(world, st, own, raidSlots[..raidCount]);
    }

    private static void RebalanceNoviceClasses(
        SimWorld world,
        RealmMasterCatalog? catalog,
        ActorGearTierTable? gearTiers,
        int teamId,
        Span<int> classCounts,
        ReadOnlySpan<int> noviceSlots)
    {
        ActorProfileStore actors = world.Actors;
        int rebalanced = 0;

        for (int n = 0; n < noviceSlots.Length && rebalanced < 2; n++)
        {
            int s = noviceSlots[n];
            ref ActorProfileData prof = ref actors.UnitProfiles[s];
            int curCls = Math.Clamp((int)prof.ClassId, 0, 4);

            int minCls = 0;
            int minVal = classCounts[0];
            for (int c = 1; c < 5; c++)
            {
                if (classCounts[c] < minVal)
                {
                    minVal = classCounts[c];
                    minCls = c;
                }
            }

            if (minCls == curCls || classCounts[curCls] <= minVal + 1)
                continue;

            GenderGearResolver.ApplyClassDefaults(catalog, ref prof, (ClassId)minCls, prof.GenderEnum);
            ActorProgressionSystem.SyncAttributesToCurrentLevel(ref prof);
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref prof, s * 17 + teamId + minCls);
            ActorProgressionSystem.ApplyEquipmentProgressionForLevel(
                catalog, gearTiers, ref prof, s * 17 + teamId + minCls, isCitizen: false);
            ActorProgressionSystem.RecomputeStats(ref prof, out int rebalMaxHp);
            var uDef = world.Registry?.GetUnitById(world.Store.TypeId[s]);
            if (catalog != null && ActorProgressionSystem.IsHumanoidSoldierDef(uDef) && rebalMaxHp > 0)
            {
                float hpRatio = world.Store.MaxHp[s] > 0f ? Math.Clamp(world.Store.Hp[s] / world.Store.MaxHp[s], 0.1f, 1f) : 1f;
                world.Store.MaxHp[s] = rebalMaxHp;
                world.Store.Hp[s] = rebalMaxHp * hpRatio;
            }

            classCounts[curCls]--;
            classCounts[minCls]++;
            rebalanced++;
            LastClassesRebalanced++;
        }
    }

    private static void TryDispatchWorldBossRaid(
        SimWorld world,
        AetherKingdomBrain.TeamState st,
        WWIntel.TeamSnapshot own,
        ReadOnlySpan<int> raidSlots)
    {
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        if (wms.ActiveCount == 0 || raidSlots.Length == 0 || world.CurrentMap == null)
            return;

        float refX = own.CenterX;
        float refY = own.CenterY;
        if (st.BaseZones.Count > 0 && !st.BaseZones[0].Destroyed)
        {
            refX = st.BaseZones[0].X;
            refY = st.BaseZones[0].Y;
        }

        int leadSlot = raidSlots[0];
        MovementType leadMove = world.Store.MoveType[leadSlot];
        float leadX = world.Store.PosX[leadSlot];
        float leadY = world.Store.PosY[leadSlot];

        float maxRange = raidSlots.Length >= 6 ? world.CurrentMap.WorldWidth * 0.75f : 3600f;
        float bestDistSq = maxRange * maxRange;
        int bestBossSlot = -1;

        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int ms = wms.ActiveSlots[i];
            if (wms.IsBoss[ms] == 0 || !wms.IsAliveSlot(ms)) continue;
            float bx = wms.PosX[ms];
            float by = wms.PosY[ms];
            float dx = bx - refX;
            float dy = by - refY;
            float dSq = dx * dx + dy * dy;
            if (dSq >= bestDistSq) continue;

            if (leadMove is not (MovementType.Air or MovementType.None) &&
                !WWMapBridge.CanReachSafe(world.Pathing, leadX, leadY, bx, by, leadMove, snapRadius: 8))
                continue;

            bestDistSq = dSq;
            bestBossSlot = ms;
        }

        if (bestBossSlot < 0)
            return;

        float targetX = wms.PosX[bestBossSlot];
        float targetY = wms.PosY[bestBossSlot];
        float dxCur = world.Store.TargetX[leadSlot] - targetX;
        float dyCur = world.Store.TargetY[leadSlot] - targetY;
        if (world.Store.Order[leadSlot] == OrderType.AttackMove && dxCur * dxCur + dyCur * dyCur <= 96f * 96f)
            return;

        if (world.IssueAttackMoveOrder(raidSlots, targetX, targetY) > 0)
            LastBossRaidsIssued++;
    }

    public static float ComputeUnitClassBalanceMultiplier(SimWorld world, int teamId, RwUnitDef candidate)
    {
        if (candidate.Core.IsBuilding) return 1.0f;

        Span<int> counts = stackalloc int[5];
        int total = 0;
        UnitStore store = world.Store;
        ActorProfileData[] profs = world.Actors.UnitProfiles;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if (store.TeamId[s] != teamId) continue;
            if ((store.Flags[s] & (UnitFlags.Dead | UnitFlags.Building)) != 0) continue;
            if (profs[s].Enabled == 0) continue;
            counts[Math.Clamp((int)profs[s].ClassId, 0, 4)]++;
            total++;
        }

        if (total < 4) return 1.0f;

        ClassId candCls = ActorProgressionSystem.ResolveClassForUnit(candidate, candidate.Movement.MovementType, world.MatchSeed, 0);
        int myCount = counts[(int)candCls];
        float ideal = total * 0.2f;
        if (myCount < ideal * 0.65f) return 1.35f;
        if (myCount > ideal * 1.65f) return 0.78f;
        return 1.0f;
    }

    private static bool NeedsEquipmentTierSync(in ActorProfileData profile, bool isCitizen)
    {
        int expectedTier = ActorProgressionSystem.ComputeGearTierForLevel(profile.Level, isCitizen);
        if (expectedTier >= 3 && profile.MountIndex < 0) return true;
        if (expectedTier >= 4 && profile.PetIndex < 0) return true;
        if (profile.EnhanceLevel < Math.Min(15, expectedTier * 2)) return true;
        return false;
    }
}
