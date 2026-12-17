using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    public static void TryExecuteReadyGoal(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        float currentFps = 60f)
    {
        if (!cfg.EnableTreasurySavings || state.IsDefeated) return;
        long nowTick = world.TickNumber;
        if (!state.HasActiveGoal(nowTick, world)) return;

        TeamState team = world.Economy.GetTeam(teamId);
        if (team.Credits < state.GoalCost) return;

        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(world, teamId, intel);

        if (state.Goal == AetherKingdomBrain.GoalKind.UpgradeBuilding)
        {
            UnitHandle bld = state.GoalTargetUnit;
            if (!bld.IsValid) return;
            if (!world.Store.IsAlive(bld) || (world.Store.Flags[bld.Index] & UnitFlags.UnderConstruction) != 0)
            {
                state.ClearGoal(nowTick, 45);
                return;
            }
            RwUnitDef? bldDef = registry.GetUnitById(world.Store.TypeId[bld.Index]);
            WWUnitProfile? p = bldDef != null ? catalog.Get(bldDef.RuntimeTypeId) : null;
            if (bldDef == null || p == null)
            {
                state.ClearGoal(nowTick, 45);
                return;
            }

            bool isFront = IsUnitFrontline(world, intel, state, teamId, bld);
            WWUpgradeCandidate? uc = WWUnitBridge.PickBestUpgradeAction(
                world, bld, bldDef, p.Role, isFront, team.Credits,
                threat.AirRatio, threat.GroundSwarmRatio, registry, state: state, requireAffordable: true);

            if (uc != null && WWUnitBridge.RunUpgradeAction(world, registry, bld, uc))
            {
                bool isEcoUpg = p.Role is WWRole.ECON_FABRICATOR or WWRole.ECON_EXTRACTOR;
                if (isEcoUpg && state.ConsecutiveUpgradeGoals < 3 && !own.UnderMajorAttack)
                {
                    state.ConsecutiveUpgradeGoals++;
                    state.ClearGoal(nowTick, 0);
                    PlanTreasuryGoal(world, registry, catalog, cfg, intel, own, state, team, teamId, cfg.GetPhase(team, own, nowTick));
                }
                else
                {
                    state.ConsecutiveUpgradeGoals = 0;
                    state.ClearGoal(nowTick, isEcoUpg ? 60 : 105);
                }
            }
            else
            {
                state.ConsecutiveUpgradeGoals = 0;
                state.ClearGoal(nowTick, 60);
            }
        }
        else if (state.Goal == AetherKingdomBrain.GoalKind.TrainCapitalUnit)
        {
            if (cfg.ShouldPauseProduction(currentFps)) return;
            UnitHandle fac = state.GoalTargetUnit;
            if (!fac.IsValid) return;
            RwUnitDef? unitDef = registry.GetUnitById(state.GoalUnitTypeId);
            if (!world.Store.IsAlive(fac) || (world.Store.Flags[fac.Index] & UnitFlags.UnderConstruction) != 0 || unitDef == null)
            {
                state.ClearGoal(nowTick, 45);
                return;
            }
            if (world.Economy.TryEnqueueProduction(world, fac, unitDef))
                state.ClearGoal(nowTick, 150);
        }
        else if (state.Goal == AetherKingdomBrain.GoalKind.BuildStructure)
        {
            RwUnitDef? bType = registry.GetUnitById(state.GoalUnitTypeId);
            if (bType == null)
            {
                state.ClearGoal(nowTick, 45);
                return;
            }
            WWUnitProfile? goalProf = catalog.Get(bType.RuntimeTypeId);
            bool needSafeRear = goalProf != null && (goalProf.IsFabricator || goalProf.IsNukeSilo);

            for (int pass = 0; pass < 2; pass++)
            {
                for (int idx = 0; idx < state.BaseZones.Count; idx++)
                {
                    AetherKingdomBrain.BaseZone bz = state.BaseZones[idx];
                    if (bz.Destroyed || bz.BuilderCount == 0) continue;
                    if (!WWUnitBridge.CanBaseBuild(world, bz, bType, registry, catalog)) continue;

                    if (needSafeRear)
                    {
                        if (bz.UnderAttack || bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost) continue;
                        if (pass == 0)
                        {
                            bool safe = intel.GetNearestEnemyDistance(world, teamId, bz.X, bz.Y) >= 3200f ||
                                        HasOuterShieldBase(world, intel, state, bz, teamId);
                            if (!safe) continue;
                        }
                        else if (CountTurretsInBase(world, catalog, bz) < 3)
                        {
                            continue;
                        }
                    }
                    else
                    {
                        if (pass == 0 && (bz.UnderAttack || bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost)) continue;
                        if (pass == 1 && bz.UnderAttack && bz.IdleBuilderCount <= 0) continue;
                    }

                    if (IssueBuildOrder(world, registry, catalog, intel, own, state, team, bz, bType))
                    {
                        state.ClearGoal(nowTick, 150);
                        return;
                    }
                }
            }
        }
    }

    private static void PlanTreasuryGoal(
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
        if (!cfg.EnableTreasurySavings || state.IsDefeated) return;
        long nowTick = world.TickNumber;
        if (state.HasActiveGoal(nowTick, world) || nowTick < state.GoalCooldownUntilTick) return;

        int income = own.EstimatedIncome;
        int ownFacsTotal = own.FactoriesLand + own.FactoriesAir + own.FactoriesSea + own.FactoriesMech + own.FactoriesExp;
        if (ownFacsTotal == 0 && own.TotalCombatUnits < 6) return;
        int minCombatForGoal = (ownFacsTotal >= 1 && income >= 50 && team.Credits < 3000.0) ? 3 : 4;
        if (own.TotalCombatUnits < minCombatForGoal && team.Credits < 12000.0) return;
        if (own.TotalCombatUnits < 6 && income < 40) return;

        double horizonSec = phase == GamePhase.Early ? 28.0 : (phase == GamePhase.Mid ? 45.0 : 75.0);
        double maxSaveBudget = team.Credits + Math.Max(20, income) * horizonSec;
        double minWorthSaving = Math.Max(900.0, team.Credits * 0.85);
        bool noNukes = !cfg.AllowNukesForDifficulty(state.AiDifficulty);
        bool allowExp = AetherAiConfig.AllowExperimentalForDifficulty(state.AiDifficulty);
        int maxTechTier = AetherAiConfig.GetMaxTechTierForDifficulty(state.AiDifficulty);
        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(world, teamId, intel);

        AetherKingdomBrain.GoalKind bestKind = AetherKingdomBrain.GoalKind.None;
        UnitHandle bestTarget = UnitHandle.Invalid;
        ushort bestTypeId = 0;
        float bestCost = 0f;
        float bestScore = -1f;

        // Tiers 1, 2, 4: Upgrades across Economy, Factories, Defenses & Modular Spider
        int upgTotal = own.UpgradableBuildings.Count;
        int upgBudgetCount = Math.Min(upgTotal, 64);
        int upgStart = upgTotal > 0 ? Math.Abs(state.UpgradeScanCursor) % upgTotal : 0;
        HashSet<int> scannedUpgrades = new(upgBudgetCount + 16);
        int ecoScanned = 0;

        for (int pass = 0; pass < 2; pass++)
        {
            int limit = pass == 0 ? upgBudgetCount : upgTotal;
            for (int step = 0; step < limit; step++)
            {
                int idx = pass == 0 ? ((upgStart + step) % upgTotal) : step;
                UnitHandle bld = own.UpgradableBuildings[idx];
                if (!world.Store.IsAlive(bld) || (world.Store.Flags[bld.Index] & UnitFlags.UnderConstruction) != 0)
                    continue;
                RwUnitDef? bldDef = registry.GetUnitById(world.Store.TypeId[bld.Index]);
                WWUnitProfile? p = bldDef != null ? catalog.Get(bldDef.RuntimeTypeId) : null;
                if (bldDef == null || p == null) continue;

                if (pass == 1)
                {
                    if (p.Role is not (WWRole.ECON_EXTRACTOR or WWRole.ECON_FABRICATOR)) continue;
                    if (scannedUpgrades.Contains(bld.Index)) continue;
                    if (++ecoScanned > 16) break;
                }
                else
                {
                    scannedUpgrades.Add(bld.Index);
                }

                bool isFront = IsUnitFrontline(world, intel, state, teamId, bld);
                WWUpgradeCandidate? uc = WWUnitBridge.PickBestUpgradeAction(
                    world, bld, bldDef, p.Role, isFront, maxSaveBudget,
                    threat.AirRatio, threat.GroundSwarmRatio, registry, state: state, requireAffordable: false);
                if (uc == null || uc.Price <= 0) continue;
                if (uc.TargetDef != null)
                {
                    WWUnitProfile? tp = catalog.Get(uc.TargetDef.RuntimeTypeId);
                    if (tp != null && tp.TechTier > maxTechTier) continue;
                }

                float gScore = -1f;
                if (p.Role == WWRole.ECON_EXTRACTOR)
                    gScore = (uc.Price <= 2000 && income < 220) ? 145f : (income < 220 ? 124f : 126f);
                else if (p.Role == WWRole.ECON_FABRICATOR && (income >= 40 || team.Credits >= 3500.0))
                    gScore = income < 350 ? 128f : ((uc.Price <= 5000 || p.TechTier <= 1) ? 125f : 121f);
                else if (p.Role is WWRole.FACTORY_LAND or WWRole.FACTORY_AIR or WWRole.FACTORY_MECH or WWRole.FACTORY_SEA)
                {
                    if (phase != GamePhase.Early || income >= 50)
                        gScore = (p.TechTier <= 1 && uc.Price <= 3000) ? 136f : 108f;
                }
                else if (p.IsModularSpider)
                    gScore = 100f;
                else if (p.Role == WWRole.TURRET_AA)
                {
                    gScore = isFront ? (threat.AirRatio > 0.16f ? 110f : 96f) : 82f;
                    if (uc.Price >= 8000) gScore += 10f;
                }
                else if (p.Role is WWRole.TURRET_GROUND or WWRole.DEFENSE_LASER)
                {
                    AetherKingdomBrain.BaseZone? bz = FindContainingBaseZone(state, world.Store.PosX[bld.Index], world.Store.PosY[bld.Index]);
                    gScore = isFront ? ((bz != null && bz.UnderAttack) ? 102f : 94f) : 72f;
                    if (uc.Price >= 8000 && p.Role == WWRole.TURRET_GROUND) gScore += 6f;
                }

                if (gScore > 0f && (uc.Price >= minWorthSaving || team.Credits < uc.Price))
                {
                    gScore *= state.NextFloat(0.88f, 1.12f);
                    if (gScore > bestScore)
                    {
                        bestScore = gScore;
                        bestKind = AetherKingdomBrain.GoalKind.UpgradeBuilding;
                        bestTarget = bld;
                        bestTypeId = uc.TargetDef?.RuntimeTypeId ?? 0;
                        bestCost = uc.Price;
                    }
                }
            }
        }

        // Tier 2.5: Fabricator Economic Boom Goal
        int mapAreaTiles = world.CurrentMap != null ? world.CurrentMap.Width * world.CurrentMap.Height : 40000;
        int desiredFabsGoal = Math.Clamp(10 + own.BaseCount * 8 + income / 22, 12, cfg.ComputeDynamicFabCap(intel, mapAreaTiles));
        bool poolsFreeNear = own.HasSafeNearbyPool;
        if ((own.Extractors >= 3 || income >= 45 || !poolsFreeNear) &&
            (!poolsFreeNear || team.Credits >= 6000.0) &&
            own.Fabricators < desiredFabsGoal)
        {
            RwUnitDef? fabType = FindBuildableFabricatorType(world, registry, catalog, state);
            if (fabType != null)
            {
                int fabPrice = fabType.Core.Price > 0 ? (int)fabType.Core.Price : 2200;
                if (fabPrice <= maxSaveBudget && team.Credits < fabPrice + 400.0)
                {
                    float sc = ((own.Fabricators < 4 + own.BaseCount * 2 || income < 260) ? 112f : 98f) * state.NextFloat(0.92f, 1.08f);
                    if (poolsFreeNear) sc *= 0.72f;
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestKind = AetherKingdomBrain.GoalKind.BuildStructure;
                        bestTarget = UnitHandle.Invalid;
                        bestTypeId = fabType.RuntimeTypeId;
                        bestCost = fabPrice;
                    }
                }
            }
        }

        // Tier 3: Strategic Structures resolved dynamically
        if (allowExp && own.FactoriesExp == 0 && income >= 85 && 12000.0 <= maxSaveBudget)
        {
            RwUnitDef? expFac = FindBuildableRoleType(world, registry, catalog, state, WWRole.FACTORY_EXP);
            if (expFac != null && expFac.Core.Price <= maxSaveBudget)
            {
                float sc = 104f * state.NextFloat(0.90f, 1.10f);
                if (sc > bestScore) { bestScore = sc; bestKind = AetherKingdomBrain.GoalKind.BuildStructure; bestTarget = UnitHandle.Invalid; bestTypeId = expFac.RuntimeTypeId; bestCost = expFac.Core.Price; }
            }
        }
        if (!noNukes && own.AntiNukes == 0 && (threat.NukeThreat > 0 || (phase != GamePhase.Early && income >= 100)) && 15000.0 <= maxSaveBudget)
        {
            RwUnitDef? antiDef = FindBuildableRoleType(world, registry, catalog, state, WWRole.SUPER_ANTINUKE);
            if (antiDef != null && antiDef.Core.Price <= maxSaveBudget)
            {
                float sc = 116f * state.NextFloat(0.92f, 1.08f);
                if (sc > bestScore) { bestScore = sc; bestKind = AetherKingdomBrain.GoalKind.BuildStructure; bestTarget = UnitHandle.Invalid; bestTypeId = antiDef.RuntimeTypeId; bestCost = antiDef.Core.Price; }
            }
        }
        if (!noNukes && own.AntiNukes >= 1 && own.NukeSilos == 0 && income >= cfg.NukeMinIncome && 45000.0 <= maxSaveBudget)
        {
            RwUnitDef? nukeDef = FindBuildableRoleType(world, registry, catalog, state, WWRole.SUPER_NUKE);
            if (nukeDef != null && nukeDef.Core.Price <= maxSaveBudget)
            {
                float sc = 96f * state.NextFloat(0.90f, 1.10f);
                if (sc > bestScore) { bestScore = sc; bestKind = AetherKingdomBrain.GoalKind.BuildStructure; bestTarget = UnitHandle.Invalid; bestTypeId = nukeDef.RuntimeTypeId; bestCost = nukeDef.Core.Price; }
            }
        }

        // Tier 5: Capital / Heavy Units (including Void Leviathans & custom mod units in right phase)
        int minCapPrice = phase == GamePhase.Early ? 2800 : (phase == GamePhase.Mid ? 2400 : (phase == GamePhase.Late ? 5800 : 12000));
        for (int fIdx = 0; fIdx < own.Factories.Count; fIdx++)
        {
            UnitHandle fac = own.Factories[fIdx];
            if (!world.Store.IsAlive(fac) || !WWUnitBridge.IsFactoryIdleOrLowQueue(world, fac, 2)) continue;
            RwUnitDef? facDef = registry.GetUnitById(world.Store.TypeId[fac.Index]);
            if (facDef == null) continue;

            List<RwUnitDef> list = WWUnitBridge.GetTrainableUnits(facDef, registry, catalog, maxSaveBudget);
            for (int uIdx = 0; uIdx < list.Count; uIdx++)
            {
                RwUnitDef cand = list[uIdx];
                WWUnitProfile? up = catalog.Get(cand.RuntimeTypeId);
                if (up == null || up.IsSkirmishExcluded || up.IsBuilder || up.Price < minCapPrice) continue;
                if (!cfg.IsUnitAllowedForDifficulty(state.AiDifficulty, up)) continue;
                if (up.Price < minWorthSaving && team.Credits >= up.Price) continue;
                if (!state.LandConnectedToEnemy && !up.IsFlying && !up.IsNaval && !up.IsHover &&
                    up.MoveType != Map.MovementType.OverCliffWater && !up.LowerName.Contains("amphibious"))
                    continue;

                float sc = 85f + MathF.Min(25f, up.Price / 3000f);
                if (up.IsModUnit && phase >= GamePhase.Mid)
                    sc += 12f;
                if (own.Experimentals < 2 && up.Price >= 12000 && (income >= 1200 || team.Credits >= 15000.0))
                    sc += 15f;
                sc *= state.NextFloat(0.88f, 1.12f);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestKind = AetherKingdomBrain.GoalKind.TrainCapitalUnit;
                    bestTarget = fac;
                    bestTypeId = cand.RuntimeTypeId;
                    bestCost = up.Price;
                }
            }
        }

        if (bestKind != AetherKingdomBrain.GoalKind.None && bestCost > 0f)
        {
            if (bestKind != AetherKingdomBrain.GoalKind.UpgradeBuilding)
                state.ConsecutiveUpgradeGoals = 0;
            double deficit = Math.Max(0.0, bestCost - team.Credits);
            int durTicks = (int)Math.Clamp((deficit / Math.Max(15.0, income)) * 45.0 + 240.0, 360.0, 1350.0);
            state.SetGoal(bestKind, bestTarget, bestTypeId, bestCost, nowTick, durTicks);
        }
    }
}
