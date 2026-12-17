using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    private readonly struct PendingUpgrade : IComparable<PendingUpgrade>
    {
        public readonly UnitHandle Target;
        public readonly float Prio;
        public readonly WWUpgradeCandidate Act;
        public readonly WWRole Role;

        public PendingUpgrade(UnitHandle target, float prio, WWUpgradeCandidate act, WWRole role)
        {
            Target = target;
            Prio = prio;
            Act = act;
            Role = role;
        }

        public int CompareTo(PendingUpgrade other) => other.Prio.CompareTo(Prio);
    }

    private static void PerformBatchUpgrades(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        int teamId,
        GamePhase phase)
    {
        double credits = team.Credits;
        int income = own.EstimatedIncome;
        if (credits < 1400.0 && state.BatchUpgradeWaitSec < 1600f / 60f && own.TotalBuildings < 3)
        {
            state.BatchUpgradeTimerSec = 110f / 60f;
            return;
        }

        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(world, teamId, intel);
        int maxUpgradesPerPass = credits >= 150000.0 ? 40
            : (credits >= 60000.0 ? 24 : (credits >= 20000.0 ? 14 : (credits >= 6000.0 ? 8 : 4)));

        long nowTick = world.TickNumber;
        int ownFacsTotal = own.FactoriesLand + own.FactoriesAir + own.FactoriesSea + own.FactoriesMech + own.FactoriesExp;
        double goalReserve = phase == GamePhase.Early ? 500.0 : 0.0;
        if (ownFacsTotal == 0 && own.BuildersList.Count > 0)
            goalReserve = Math.Max(goalReserve, 750.0);
        else if (phase == GamePhase.Early && ownFacsTotal > 0 && own.TotalCombatUnits < 4)
            goalReserve = Math.Max(goalReserve, 1100.0);
        if (cfg.EnableTreasurySavings)
            goalReserve = Math.Max(goalReserve, state.GetProtectedReserve(nowTick, world));

        int mapAreaTiles = world.CurrentMap != null ? world.CurrentMap.Width * world.CurrentMap.Height : 40000;
        double fabBuildReserve = goalReserve;
        if ((nowTick - state.LastFabWantedTick) >= 0 && (nowTick - state.LastFabWantedTick) < 360 &&
            own.Fabricators < cfg.ComputeDynamicFabCap(intel, mapAreaTiles) && own.BuildersList.Count > 0)
        {
            fabBuildReserve = Math.Max(fabBuildReserve, Math.Max(1650.0, state.LastFabPrice + 100.0));
        }

        bool isGoalUpgrade = state.HasActiveGoal(nowTick, world) && state.Goal == AetherKingdomBrain.GoalKind.UpgradeBuilding;
        double maxEcoBudget = isGoalUpgrade ? credits : Math.Max(0.0, credits - goalReserve);
        double maxOtherBudget = isGoalUpgrade ? credits : Math.Max(0.0, credits - fabBuildReserve);

        List<UnitHandle> list = own.UpgradableBuildings;
        int n = list.Count;
        if (n == 0)
        {
            state.BatchUpgradeTimerSec = 160f / 60f;
            state.BatchUpgradeWaitSec = 0f;
            return;
        }

        int maxCheck = Math.Min(n, 72);
        int startOff = Math.Abs(state.UpgradeScanCursor) % n;
        state.UpgradeScanCursor = (startOff + maxCheck) % n;
        List<PendingUpgrade> cands = new(maxCheck);

        for (int step = 0; step < maxCheck; step++)
        {
            int idx = (startOff + step) % n;
            UnitHandle bld = list[idx];
            if (!world.Store.IsAlive(bld) || (world.Store.Flags[bld.Index] & UnitFlags.UnderConstruction) != 0)
                continue;
            RwUnitDef? bldDef = registry.GetUnitById(world.Store.TypeId[bld.Index]);
            WWUnitProfile? p = bldDef != null ? catalog.Get(bldDef.RuntimeTypeId) : null;
            if (bldDef == null || p == null) continue;

            bool isFront = IsUnitFrontline(world, intel, state, teamId, bld);
            bool isEco = p.Role is WWRole.ECON_EXTRACTOR or WWRole.ECON_FABRICATOR;
            double candBudget = bld == state.GoalTargetUnit ? credits : (isEco ? maxEcoBudget : maxOtherBudget);

            WWUpgradeCandidate? cand = WWUnitBridge.PickBestUpgradeAction(
                world, bld, bldDef, p.Role, isFront, candBudget,
                threat.AirRatio, threat.GroundSwarmRatio, registry, state: state, requireAffordable: true);
            if (cand == null) continue;

            float prio = ScoreUpgradePriority(world, state, bld, p, credits, income, threat, phase);
            cands.Add(new PendingUpgrade(bld, prio, cand, p.Role));
        }

        cands.Sort();
        int executed = 0;
        for (int i = 0; i < cands.Count && executed < maxUpgradesPerPass; i++)
        {
            PendingUpgrade pu = cands[i];
            int price = pu.Act.Price;
            bool isGoalTarget = pu.Target == state.GoalTargetUnit;
            bool isEco = pu.Role is WWRole.ECON_EXTRACTOR or WWRole.ECON_FABRICATOR;
            double reqReserve = isEco ? goalReserve : fabBuildReserve;
            if (!isGoalTarget && credits - price < reqReserve && price > 0)
                continue;

            if (WWUnitBridge.RunUpgradeAction(world, registry, pu.Target, pu.Act))
            {
                credits -= price;
                executed++;
            }
        }

        state.BatchUpgradeTimerSec = (credits >= 20000.0 ? 65f : (executed > 0 ? 85f : 150f)) / 60f;
        state.BatchUpgradeWaitSec = 0f;
    }

    private static float ScoreUpgradePriority(
        SimWorld world,
        AetherKingdomBrain.TeamState state,
        UnitHandle bld,
        WWUnitProfile p,
        double credits,
        int income,
        EnemyThreatProfile threat,
        GamePhase phase)
    {
        if (p.IsModularSpider) return 84f;
        AetherKingdomBrain.BaseZone? bz = FindContainingBaseZone(state, world.Store.PosX[bld.Index], world.Store.PosY[bld.Index]);
        bool isFront = bz != null && (bz.UnderAttack || bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost);

        return p.Role switch
        {
            WWRole.ECON_EXTRACTOR => (income < 160 || credits >= 3000.0) ? 98f : 76f,
            WWRole.FACTORY_LAND or WWRole.FACTORY_AIR or WWRole.FACTORY_MECH or WWRole.FACTORY_SEA
                => (p.TechTier <= 1 && (credits >= 2200.0 || phase != GamePhase.Early)) ? 100f
                   : ((credits >= 3500.0 || phase != GamePhase.Early) ? 90f : 42f),
            WWRole.ECON_FABRICATOR => p.TechTier <= 1 ? 102f : 99f,
            WWRole.TURRET_AA => ((threat.AirRatio > 0.16f || phase != GamePhase.Early) ? 88f : 64f) + ((bz != null && bz.UnderAttack) ? 14f : 0f),
            WWRole.TURRET_GROUND => isFront ? 82f : 56f,
            WWRole.DEFENSE_LASER => isFront ? 74f : 52f,
            WWRole.OUTPOST => 56f,
            _ => 45f
        };
    }

    private static bool IsUnitFrontline(SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState state, int teamId, UnitHandle unit)
    {
        float ux = world.Store.PosX[unit.Index];
        float uy = world.Store.PosY[unit.Index];
        AetherKingdomBrain.BaseZone? bz = FindContainingBaseZone(state, ux, uy);
        if (bz != null && (bz.UnderAttack || bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost))
            return true;
        return intel.GetEnemyPowerAt(world, teamId, ux, uy, 2) > 2.0f;
    }
}
