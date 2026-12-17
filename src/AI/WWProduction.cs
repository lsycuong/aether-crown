using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// Aether Crown AI subsystem: multi-factory unit training scheduler with BaseZone threat priority,
/// FPS safeguard, dynamic unit cap, difficulty scaling, Treasury Goal execution, and econFloor cash protection.
/// </summary>
public static class WWProduction
{
    private readonly struct PrioritizedFactory : IComparable<PrioritizedFactory>
    {
        public readonly UnitHandle Handle;
        public readonly RwUnitDef Def;
        public readonly WWUnitProfile? Prof;
        public readonly bool IsCommandCenter;
        public readonly bool IsBaseUnderAttack;
        public readonly int Priority;

        public PrioritizedFactory(
            UnitHandle handle,
            RwUnitDef def,
            WWUnitProfile? prof,
            bool isCommandCenter,
            bool isBaseUnderAttack,
            int priority)
        {
            Handle = handle;
            Def = def;
            Prof = prof;
            IsCommandCenter = isCommandCenter;
            IsBaseUnderAttack = isBaseUnderAttack;
            Priority = priority;
        }

        public int CompareTo(PrioritizedFactory other)
        {
            int cmp = other.Priority.CompareTo(Priority);
            return cmp != 0 ? cmp : Handle.Index.CompareTo(other.Handle.Index);
        }
    }

    public static void ProduceUnits(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        float currentFps,
        Random rng)
        => ProduceUnits(world, registry, catalog, cfg, intel, state, teamId, currentFps);

    public static void ProduceUnits(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        float currentFps)
    {
        if (world.CurrentMap == null || state.IsDefeated) return;

        TeamState team = world.Economy.GetTeam(teamId);
        if (team.AiDisabled) return;
        if (cfg.ShouldPauseProduction(currentFps)) return;

        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        if (own.Factories.Count == 0 && own.CommandCenters.Count == 0) return;

        int mapArea = world.CurrentMap.Width * world.CurrentMap.Height;
        int dynamicTeamCap = cfg.ComputeDynamicUnitCap(team, intel, mapArea, world.Economy.TeamUnitCap, isMultiplayer: false, state.AiDifficulty);
        if (world.Economy.TeamUnitCap > 0 && team.UnitCount >= world.Economy.TeamUnitCap) return;
        if (own.TotalCombatUnits >= dynamicTeamCap) return;

        GamePhase phase = cfg.GetPhase(team, own, world.TickNumber);
        EnemyThreatProfile threat = state.CachedThreat.EnemyTotalCombat > 0
            ? state.CachedThreat
            : WWDoctrine.AnalyzeThreats(world, teamId, intel);

        var factories = CollectPrioritizedFactories(world, registry, catalog, intel, own, state);
        if (factories.Count == 0) return;

        long nowTick = world.TickNumber;
        double credits = team.Credits;
        int income = own.EstimatedIncome;
        double reserve = (cfg.EnableTreasurySavings && own.TotalCombatUnits >= 4)
            ? state.GetProtectedReserve(nowTick, world)
            : 0.0;
        bool savingActive = reserve > 0.0 && credits < reserve;

        int maxQueue = credits >= 100000.0 ? Math.Min(6, cfg.MaxQueuePerFactory + 2)
            : (credits >= 25000.0 ? cfg.MaxQueuePerFactory
            : (credits >= 1000.0 ? Math.Min(2, cfg.MaxQueuePerFactory) : 1));
        int combatToQueue = credits >= 80000.0 ? factories.Count
            : (credits >= 25000.0 ? Math.Min(factories.Count, 8)
            : (credits >= 8000.0 ? 4 : (credits >= 900.0 ? 2 : 1)));
        int queuedNow = 0;

        int activeBases = CountActiveBaseZones(state, own.BaseCount);
        int totalBuildersLive = own.Builders + own.CombatEngineers;
        int maxGlobalBuilders = Math.Clamp(4 + activeBases * 2 + (int)(credits / 25000.0), 6, 44);
        int minDesiredBuilders = Math.Min(maxGlobalBuilders, Math.Max(2, activeBases + 1));

        // Stop training additional builders during major base attacks (keep >= 1 so recovery stays possible)
        bool stopBuildersUnderAttack = own.UnderMajorAttack && totalBuildersLive >= 1;
        bool needBuilder = !stopBuildersUnderAttack
                           && totalBuildersLive < maxGlobalBuilders
                           && ((own.Builders == 0 && !own.UnderMajorAttack) || totalBuildersLive < minDesiredBuilders);

        double earlyReserve = (phase == GamePhase.Early && own.Extractors < 2 && own.HasSafeNearbyPool && credits < 1500.0)
            ? 300.0
            : 0.0;

        int fabCap = cfg.ComputeDynamicFabCap(intel, mapArea);
        bool fabActivelyWanted = (nowTick - state.LastFabWantedTick) >= 0 && (nowTick - state.LastFabWantedTick) < 360;
        bool needFabCash = fabActivelyWanted
                           && own.Fabricators < fabCap
                           && !own.UnderMajorAttack
                           && !own.HasSafeNearbyPool
                           && own.TotalCombatUnits >= 14
                           && own.BuildersList.Count > 0
                           && (income >= 18 || credits >= 1200.0);

        double builderFloor = 0.0;
        if (needBuilder && (totalBuildersLive < minDesiredBuilders || own.Builders == 0)
            && totalBuildersLive < maxGlobalBuilders && credits < 2600.0
            && (income >= 12 || credits >= 450.0)
            && !(totalBuildersLive >= 2 && own.TotalCombatUnits < 8))
        {
            builderFloor = (phase == GamePhase.Early || totalBuildersLive < 2) ? 160.0 : 400.0;
        }
        double fabFloor = needFabCash ? Math.Max(750.0, state.LastFabPrice + 50.0) : 0.0;
        double econFloor = Math.Max(builderFloor, fabFloor);

        bool hasHigherTechPotential = (own.FactoriesMech + own.FactoriesExp > 0) || own.UpgradableBuildings.Count > 0;

        for (int idx = 0; idx < factories.Count && queuedNow < combatToQueue; idx++)
        {
            PrioritizedFactory pf = factories[idx];
            UnitHandle factory = pf.Handle;
            if (pf.IsCommandCenter && (!needBuilder || totalBuildersLive >= maxGlobalBuilders))
                continue;

            // Execute reserved capital-unit goal immediately on target factory once funded
            if (state.HasActiveGoal(nowTick, world) && state.Goal == AetherKingdomBrain.GoalKind.TrainCapitalUnit
                && factory == state.GoalTargetUnit && state.GoalUnitTypeId != 0 && team.Credits >= state.GoalCost)
            {
                RwUnitDef? goalUnit = registry.GetUnitById(state.GoalUnitTypeId);
                if (goalUnit != null && world.Economy.TryEnqueueProduction(world, factory, goalUnit))
                {
                    state.ClearGoal(nowTick, 150);
                    queuedNow++;
                    credits = team.Credits;
                    reserve = 0.0;
                    savingActive = false;
                    continue;
                }
            }

            bool emergencySurvival = (own.UnderMajorAttack || pf.IsBaseUnderAttack) && own.TotalCombatUnits < 14;
            bool urgentBuilderOverride = needBuilder && (own.Builders == 0 || totalBuildersLive < minDesiredBuilders);
            double effectiveReserve = (!pf.IsCommandCenter && !savingActive && own.Builders >= 1 && own.TotalCombatUnits < 10)
                ? reserve
                : Math.Max(reserve, econFloor);
            double spendable = emergencySurvival ? credits : Math.Max(0.0, credits - effectiveReserve);
            double doctrineSpendable = (emergencySurvival || (urgentBuilderOverride && pf.IsCommandCenter)) ? credits : spendable;

            if ((savingActive || effectiveReserve > 0.0) && !(urgentBuilderOverride && pf.IsCommandCenter) && !emergencySurvival && spendable < 120.0)
                continue;

            int facMaxQueue = pf.IsCommandCenter ? 1 : maxQueue;
            if (world.Economy.IsInfiniteQueue(factory.Index))
                facMaxQueue = Math.Min(facMaxQueue, 2);

            if (!WWDoctrine.IsFactoryIdleOrLowQueue(world, factory, facMaxQueue))
                continue;
            if (team.Credits - earlyReserve < 85.0 && !(urgentBuilderOverride && pf.IsCommandCenter))
                break;

            RwUnitDef? chosen = WWDoctrine.PickBestUnitForFactory(
                world, registry, catalog, own, state, cfg,
                factory, pf.Def, phase, threat,
                needBuilder, totalBuildersLive, maxGlobalBuilders, doctrineSpendable, pf.IsBaseUnderAttack);
            if (chosen == null) continue;

            WWUnitProfile? chosenProf = catalog.Get(chosen.RuntimeTypeId);
            bool isChosenBuilder = chosenProf != null && chosenProf.IsBuilder;
            if (!(urgentBuilderOverride && isChosenBuilder) && !emergencySurvival && effectiveReserve > 0.0 && chosen.Core.Price > spendable)
                continue;

            // T1 fodder throttle: stop bleeding credits into cheap T1 units once mid-game economy can tech up
            if (phase != GamePhase.Early && income >= 90 && own.TotalCombatUnits >= 18
                && credits < 3000.0 && !emergencySurvival && !isChosenBuilder
                && chosen.Core.Price <= 650f && hasHigherTechPotential)
            {
                continue;
            }

            if (world.Economy.TryEnqueueProduction(world, factory, chosen))
            {
                queuedNow++;
                credits = team.Credits;
                if (chosenProf != null && chosenProf.Role == WWRole.TRANSPORT)
                    state.LastTransportQueuedTick = nowTick;
                if (isChosenBuilder)
                {
                    totalBuildersLive++;
                    needBuilder = !stopBuildersUnderAttack
                                  && totalBuildersLive < maxGlobalBuilders
                                  && totalBuildersLive < Math.Max(2, activeBases);
                }
            }
        }
    }

    private static List<PrioritizedFactory> CollectPrioritizedFactories(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state)
    {
        var list = new List<PrioritizedFactory>(own.Factories.Count + own.CommandCenters.Count);
        var seen = new HashSet<int>();

        void AddCandidate(UnitHandle uh, bool isCcHint)
        {
            if (!world.Store.IsAlive(uh) || !seen.Add(uh.Index)) return;
            if ((world.Store.Flags[uh.Index] & UnitFlags.UnderConstruction) != 0) return;
            RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[uh.Index]);
            if (def == null) return;

            WWUnitProfile? prof = catalog.Get(def.RuntimeTypeId);
            bool isCC = isCcHint || (prof?.IsCommandCenter == true);
            float fx = world.Store.PosX[uh.Index];
            float fy = world.Store.PosY[uh.Index];

            AetherKingdomBrain.BaseZone? bz = FindZoneForFactory(state, fx, fy);
            bool baseUnderAttack = bz != null && (bz.UnderAttack || bz.EnemiesInBaseCount > 0);
            int queueDepth = world.Economy.GetQueueCount(uh.Index);

            int prio = -queueDepth * 150;
            if (baseUnderAttack) prio += 1000;
            if (bz != null)
            {
                int bzIdx = state.BaseZones.IndexOf(bz);
                if (bzIdx >= 0 && bzIdx < own.BaseZonesIntel.Count)
                {
                    var bzi = own.BaseZonesIntel[bzIdx];
                    if (bzi.NearFriendlyCombatCount < 3 ||
                        (bzi.NearEnemyGroundPower + bzi.NearEnemyAirPower) > bzi.NearFriendlyCombatPower)
                    {
                        prio += 400;
                    }
                }
            }

            if (!state.LandConnectedToEnemy && prof != null)
            {
                if (prof.Role is WWRole.FACTORY_AIR or WWRole.FACTORY_SEA or WWRole.FACTORY_EXP) prio += 120;
                else if (prof.Role == WWRole.FACTORY_LAND && !baseUnderAttack) prio -= 60;
            }
            if (isCC) prio -= 80;

            list.Add(new PrioritizedFactory(uh, def, prof, isCC, baseUnderAttack, prio));
        }

        for (int i = 0; i < own.Factories.Count; i++) AddCandidate(own.Factories[i], false);
        for (int i = 0; i < own.CommandCenters.Count; i++) AddCandidate(own.CommandCenters[i], true);
        list.Sort();
        return list;
    }

    private static AetherKingdomBrain.BaseZone? FindZoneForFactory(AetherKingdomBrain.TeamState state, float wx, float wy)
    {
        AetherKingdomBrain.BaseZone? nearest = null;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            if (bz.Contains(wx, wy)) return bz;
            float d2 = bz.DistSq(wx, wy);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                nearest = bz;
            }
        }
        return nearest;
    }

    private static int CountActiveBaseZones(AetherKingdomBrain.TeamState state, int fallbackCount)
    {
        int active = 0;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            if (!state.BaseZones[i].Destroyed) active++;
        }
        return Math.Max(1, Math.Max(fallbackCount, active));
    }
}
