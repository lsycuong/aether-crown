using System;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    private static void EnsureInitialBaseZones(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        int teamId)
    {
        for (int i = state.BaseZones.Count - 1; i >= 0; i--)
        {
            if (state.BaseZones[i].Destroyed)
                state.BaseZones.RemoveAt(i);
        }

        // If Main BaseZone was lost, promote largest surviving secondary BaseZone to Main
        bool hasMain = false;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            if (state.BaseZones[i].Kind == AetherKingdomBrain.BaseZoneKind.Main)
            {
                hasMain = true;
                break;
            }
        }
        if (!hasMain && state.BaseZones.Count > 0)
        {
            int bestIdx = 0;
            int bestBuildings = -1;
            for (int i = 0; i < state.BaseZones.Count; i++)
            {
                AetherKingdomBrain.BaseZone cand = state.BaseZones[i];
                intel.RefreshBaseUnitsFromIntel(world, cand, teamId);
                if (cand.BuildingCount > bestBuildings)
                {
                    bestBuildings = cand.BuildingCount;
                    bestIdx = i;
                }
            }
            AetherKingdomBrain.BaseZone promoted = state.BaseZones[bestIdx];
            promoted.Kind = AetherKingdomBrain.BaseZoneKind.Main;
            promoted.Stage = AetherKingdomBrain.BaseZoneStage.Active;
            promoted.Radius = cfg.BaseZoneRadiusMain;
            if (bestIdx != 0)
            {
                state.BaseZones.RemoveAt(bestIdx);
                state.BaseZones.Insert(0, promoted);
            }
        }

        // Rebuild Main BaseZone from surviving CommandCenter -> Factory -> Building -> Builder
        if (state.BaseZones.Count < 1)
        {
            UnitStore store = world.Store;
            bool created = TryCreateMainFromList(world, state, cfg, store, own.CommandCenters)
                        || TryCreateMainFromList(world, state, cfg, store, own.Factories)
                        || TryCreateMainFromList(world, state, cfg, store, own.UpgradableBuildings)
                        || TryCreateMainFromList(world, state, cfg, store, own.BuildersList);
            if (!created && own.Alive)
                CreateMainBaseZone(world, state, cfg, own.CenterX, own.CenterY);
        }

        // Initial scan for safe pools right next to starting builders (<= 420px)
        if (!state.InitialPoolBasesScanned && world.CurrentMap != null)
        {
            state.InitialPoolBasesScanned = true;
            RwUnitDef? extDef = FindBuildableExtractorType(registry, catalog, own.IsBugFaction);
            if (extDef != null && own.BuildersList.Count > 0)
            {
                for (int pIdx = 0; pIdx < intel.PoolCount; pIdx++)
                {
                    float px = intel.PoolX[pIdx];
                    float py = intel.PoolY[pIdx];
                    if (FindContainingBaseZone(state, px, py) != null) continue;
                    if (!HasTeamBuilderWithin(world, own, px, py, 420f)) continue;
                    if (IsSafeExpansionSpot(world, intel, state, teamId, px, py, 170f))
                    {
                        CreateSecondaryBaseZone(world, state, cfg.BaseZoneRadiusResource,
                            AetherKingdomBrain.BaseZoneKind.ResourceOutpost, AetherKingdomBrain.BaseZoneStage.Expanding, px, py);
                    }
                }
            }
        }
    }

    private static bool TryCreateMainFromList(
        SimWorld world, AetherKingdomBrain.TeamState state, AetherAiConfig cfg, UnitStore store, System.Collections.Generic.List<UnitHandle> list)
    {
        for (int i = 0; i < list.Count; i++)
        {
            UnitHandle uh = list[i];
            if (!store.IsAlive(uh)) continue;
            CreateMainBaseZone(world, state, cfg, store.PosX[uh.Index], store.PosY[uh.Index]);
            return true;
        }
        return false;
    }

    private static bool HasTeamBuilderWithin(SimWorld world, WWIntel.TeamSnapshot own, float x, float y, float radius)
    {
        float r2 = radius * radius;
        for (int i = 0; i < own.BuildersList.Count; i++)
        {
            UnitHandle bh = own.BuildersList[i];
            if (!world.Store.IsAlive(bh)) continue;
            float dx = world.Store.PosX[bh.Index] - x;
            float dy = world.Store.PosY[bh.Index] - y;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }

    private static void CreateMainBaseZone(SimWorld world, AetherKingdomBrain.TeamState state, AetherAiConfig cfg, float x, float y)
    {
        state.BaseZones.Insert(0, new AetherKingdomBrain.BaseZone
        {
            ZoneId = state.NextBaseZoneId++,
            Kind = AetherKingdomBrain.BaseZoneKind.Main,
            Stage = AetherKingdomBrain.BaseZoneStage.Active,
            X = x,
            Y = y,
            Radius = cfg.BaseZoneRadiusMain,
            CreatedTick = world.TickNumber
        });
    }

    private static AetherKingdomBrain.BaseZone CreateSecondaryBaseZone(
        SimWorld world, AetherKingdomBrain.TeamState state, float radius, AetherKingdomBrain.BaseZoneKind kind, AetherKingdomBrain.BaseZoneStage stage, float x, float y)
    {
        var bz = new AetherKingdomBrain.BaseZone
        {
            ZoneId = state.NextBaseZoneId++,
            Kind = kind,
            Stage = stage,
            X = x,
            Y = y,
            Radius = radius,
            CreatedTick = world.TickNumber
        };
        state.BaseZones.Add(bz);
        return bz;
    }

    private static void UpdateBaseMaintenance(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        AetherKingdomBrain.BaseZone baseZone,
        int teamId,
        GamePhase phase,
        float dt)
    {
        intel.RefreshBaseUnitsFromIntel(world, baseZone, teamId);

        int builderCount = baseZone.BuilderCount;
        int buildingCount = baseZone.BuildingCount;

        bool hasFactory = HasFactoryInBase(world, catalog, baseZone);
        baseZone.HasFactory = hasFactory;
        if (hasFactory) baseZone.EverHadFactory = true;

        if (builderCount >= 1)
            RepairDamagedInBase(world, baseZone);

        int desiredBuildersHere = baseZone.Kind == AetherKingdomBrain.BaseZoneKind.Main ? 2 : 1;
        if (baseZone.Kind == AetherKingdomBrain.BaseZoneKind.Main && team.Credits >= 20000.0 && phase == GamePhase.WorldWar)
            desiredBuildersHere = 3;

        if (builderCount < desiredBuildersHere && baseZone.BuilderCheckTimerSec <= 0f)
        {
            baseZone.BuilderCheckTimerSec = 200f / 60f;
            int totalBuilders = own.Builders + own.CombatEngineers;
            int baseCnt = Math.Max(1, own.BaseCount);
            int maxGlobalBuilders = Math.Clamp(4 + baseCnt * 2 + (int)(team.Credits / 25000.0), 6, 44);
            if (totalBuilders < maxGlobalBuilders && (!baseZone.UnderAttack || totalBuilders <= 2))
            {
                if (BuildPreferredBuilder(world, registry, catalog, baseZone, team, phase, own.IsBugFaction))
                {
                    baseZone.NeedsBuilderFallback = false;
                    baseZone.BuilderCheckTimerSec = 450f / 60f;
                }
                else
                {
                    baseZone.NeedsBuilderFallback = true;
                    if (!baseZone.UnderAttack && baseZone.UnderAttackSec <= 0f && builderCount < 1 && baseZone.TransferTimerSec <= 0f)
                        TransferIdleBuilderToBase(world, intel, own, state, team, baseZone);
                }
            }
            else if (builderCount < 1 && !baseZone.UnderAttack && baseZone.TransferTimerSec <= 0f)
            {
                TransferIdleBuilderToBase(world, intel, own, state, team, baseZone);
            }
        }

        int enemiesInBase = baseZone.EnemiesInBaseCount;
        if (builderCount == 0 && buildingCount == 0)
        {
            baseZone.EmptyAbandonTimerSec += dt;
            if (enemiesInBase > 2) baseZone.EmptyAbandonTimerSec += 2f * dt;
            if (enemiesInBase > 5) baseZone.EmptyAbandonTimerSec += 4f * dt;
        }
        else
        {
            baseZone.EmptyAbandonTimerSec = MathF.Max(0f, baseZone.EmptyAbandonTimerSec - dt);
        }
        if (baseZone.EmptyAbandonTimerSec > 11000f / 60f && state.BaseZones.Count > 1)
        {
            baseZone.Destroyed = true;
            return;
        }

        if (baseZone.Stage == AetherKingdomBrain.BaseZoneStage.Expanding)
        {
            if ((builderCount > 0 || buildingCount != 0) && buildingCount > 5 && enemiesInBase == 0)
            {
                baseZone.PromoteTimerSec += dt;
                if (baseZone.PromoteTimerSec > 900f / 60f)
                    baseZone.Stage = AetherKingdomBrain.BaseZoneStage.Active;
            }
            else if (buildingCount >= 1 && enemiesInBase == 0)
            {
                baseZone.PromoteTimerSec += dt * 0.5f;
                if (baseZone.PromoteTimerSec > 1200f / 60f)
                    baseZone.Stage = AetherKingdomBrain.BaseZoneStage.Active;
            }
        }
    }

    private static bool HasFactoryInBase(SimWorld world, WWUnitCatalog catalog, AetherKingdomBrain.BaseZone baseZone)
    {
        for (int i = 0; i < baseZone.BuildingsInBase.Count; i++)
        {
            UnitHandle uh = baseZone.BuildingsInBase[i];
            if (!world.Store.IsAlive(uh) || (world.Store.Flags[uh.Index] & UnitFlags.UnderConstruction) != 0)
                continue;
            WWUnitProfile? p = catalog.Get(world.Store.TypeId[uh.Index]);
            if (WWUnitBridge.IsFactory(p)) return true;
        }
        return false;
    }

    private static bool BuildPreferredBuilder(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherKingdomBrain.BaseZone baseZone,
        TeamState team,
        GamePhase phase,
        bool isBugFaction)
    {
        if (phase != GamePhase.Early && team.Credits >= 3500.0)
        {
            foreach (WWUnitProfile p in catalog.AllProfiles)
            {
                if (!p.IsSkirmishExcluded && p.IsCombatEngineer && p.IsBug == isBugFaction &&
                    (QueueSingleUnitInBase(world, registry, catalog, baseZone, p.Def, requireConnected: true) ||
                     QueueSingleUnitInBase(world, registry, catalog, baseZone, p.Def, requireConnected: false)))
                {
                    return true;
                }
            }
        }
        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (!p.IsSkirmishExcluded && p.IsBuilder && !p.IsExperimental && p.IsBug == isBugFaction &&
                (QueueSingleUnitInBase(world, registry, catalog, baseZone, p.Def, requireConnected: true) ||
                 QueueSingleUnitInBase(world, registry, catalog, baseZone, p.Def, requireConnected: false)))
            {
                return true;
            }
        }
        return false;
    }

    public static bool QueueSingleUnitInBase(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherKingdomBrain.BaseZone baseZone,
        RwUnitDef unitDef,
        bool requireConnected)
    {
        if (unitDef.Core.Disabled) return false;
        WWUnitProfile? unitProf = catalog.Get(unitDef.RuntimeTypeId);
        bool isBuilderUnit = unitProf != null && unitProf.IsBuilder && !unitProf.IsExperimental;
        int passes = isBuilderUnit ? 2 : 1;

        for (int pass = 0; pass < passes; pass++)
        {
            for (int i = 0; i < baseZone.BuildingsInBase.Count; i++)
            {
                UnitHandle uh = baseZone.BuildingsInBase[i];
                if (!world.Store.IsAlive(uh) || (world.Store.Flags[uh.Index] & UnitFlags.UnderConstruction) != 0)
                    continue;
                WWUnitProfile? prof = catalog.Get(world.Store.TypeId[uh.Index]);
                if (prof == null || (!WWUnitBridge.IsFactory(prof) && !prof.IsCommandCenter)) continue;
                if (isBuilderUnit && pass == 0 && !prof.IsCommandCenter) continue;

                RwUnitDef? facDef = registry.GetUnitById(world.Store.TypeId[uh.Index]);
                if (facDef == null) continue;
                if (requireConnected &&
                    !WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[uh.Index], world.Store.PosY[uh.Index], baseZone.X, baseZone.Y, MovementType.Land))
                    continue;
                if (world.Economy.GetQueueCount(uh.Index) > 0) continue;

                var trainable = WWUnitBridge.GetTrainableUnits(facDef, registry, catalog);
                for (int t = 0; t < trainable.Count; t++)
                {
                    if (trainable[t].RuntimeTypeId == unitDef.RuntimeTypeId &&
                        world.Economy.TryEnqueueProduction(world, uh, unitDef))
                        return true;
                }
            }
        }
        return false;
    }

    public static void TransferIdleBuilderToBase(
        SimWorld world,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        AetherKingdomBrain.BaseZone targetBase)
    {
        bool urgentNeed = targetBase.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost || targetBase.BuilderCount == 0;
        UnitHandle bestBuilder = UnitHandle.Invalid;
        float bestD2 = float.MaxValue;
        UnitStore store = world.Store;

        for (int i = 0; i < own.BuildersList.Count; i++)
        {
            UnitHandle bh = own.BuildersList[i];
            if (!store.IsAlive(bh)) continue;
            OrderType ord = store.Order[bh.Index];
            if (ord != OrderType.None && ord != OrderType.HoldPosition) continue;
            if (targetBase.Contains(store.PosX[bh.Index], store.PosY[bh.Index])) continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, store.PosX[bh.Index], store.PosY[bh.Index], targetBase.X, targetBase.Y, store.MoveType[bh.Index]))
                continue;

            AetherKingdomBrain.BaseZone? homeBase = FindContainingBaseZone(state, store.PosX[bh.Index], store.PosY[bh.Index]);
            if (homeBase != null)
            {
                bool homeHasPool = intel.HasFreePoolInBase(world, homeBase);
                if (homeBase.Kind == AetherKingdomBrain.BaseZoneKind.Main && !homeBase.HasFactory && homeBase.BuilderCount <= 2)
                    continue;
                if (homeBase.BuilderCount <= 1 && (homeBase.BuildingCount > 0 || homeHasPool))
                    continue;
                if (!urgentNeed && homeHasPool && homeBase.BuilderCount < 2)
                    continue;
            }

            float dx = store.PosX[bh.Index] - targetBase.X;
            float dy = store.PosY[bh.Index] - targetBase.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestBuilder = bh;
            }
        }

        if (bestBuilder.IsValid)
        {
            Span<int> slot = stackalloc int[1] { bestBuilder.Index };
            world.IssueMoveOrder(slot, targetBase.X, targetBase.Y, waitForFlowField: false);
            targetBase.TransferredBuildersCount++;
            targetBase.TransferTimerSec = (team.Credits >= 15000.0 ? 120f : 220f) / 60f;
            AetherKingdomBrain.BaseZone? home = FindContainingBaseZone(state, store.PosX[bestBuilder.Index], store.PosY[bestBuilder.Index]);
            if (home != null)
            {
                if (home.BuilderCount > 0) home.BuilderCount--;
                if (home.IdleBuilderCount > 0) home.IdleBuilderCount--;
            }
        }
        else
        {
            targetBase.TransferTimerSec = 180f / 60f;
        }
    }

    private static void RepairDamagedInBase(SimWorld world, AetherKingdomBrain.BaseZone baseZone)
    {
        if (baseZone.DamagedOrIncompleteBuildings.Count == 0) return;
        UnitHandle damaged = UnitHandle.Invalid;
        for (int i = 0; i < baseZone.DamagedOrIncompleteBuildings.Count; i++)
        {
            UnitHandle uh = baseZone.DamagedOrIncompleteBuildings[i];
            if (world.Store.IsAlive(uh)) { damaged = uh; break; }
        }
        if (!damaged.IsValid) return;

        UnitHandle bld = FindClosestBaseBuilder(world, baseZone, world.Store.PosX[damaged.Index], world.Store.PosY[damaged.Index], requireIdle: true);
        if (!bld.IsValid) return;

        Span<int> slot = stackalloc int[1] { bld.Index };
        world.IssueAssistBuildOrRepairOrder(slot, damaged);
    }

    private static void UpdateBaseZone(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        AetherKingdomBrain.BaseZone baseZone,
        int teamId,
        float dt)
    {
        baseZone.UnderAttack = intel.HasEnemyNearBase(world, teamId, baseZone, 60f);
        baseZone.WasUnderAttack = baseZone.UnderAttack;
        if (baseZone.UnderAttack)
        {
            baseZone.UnderAttackSec += dt;
            baseZone.AttackDecaySec = 100f / 60f;
        }
        else
        {
            baseZone.UnderAttackSec = 0f;
        }

        baseZone.AttackDecaySec = MathF.Max(0f, baseZone.AttackDecaySec - dt);
        baseZone.BuildTimerSec = MathF.Max(0f, baseZone.BuildTimerSec - dt);
        baseZone.TransferTimerSec = MathF.Max(0f, baseZone.TransferTimerSec - dt);
        baseZone.BuilderCheckTimerSec = MathF.Max(0f, baseZone.BuilderCheckTimerSec - dt);
        baseZone.DefendTimerSec = MathF.Max(0f, baseZone.DefendTimerSec - dt);

        if (baseZone.UnderAttack && baseZone.DefendTimerSec <= 0f)
            baseZone.DefendTimerSec = (55f + (baseZone.ZoneId % 15)) / 60f;

        if (baseZone.BuildTimerSec <= 0f)
        {
            float baseDelay = (team.Credits >= 30000.0 ? 35f : (team.Credits >= 12000.0 ? 50f : (state.AiDifficulty >= 2 ? 75f : 130f))) / 60f;
            baseZone.BuildTimerSec = baseDelay + (baseZone.ZoneId % 12) / 60f;

            UnitHandle anyBuilder = FindClosestBaseBuilder(world, baseZone, baseZone.X, baseZone.Y, requireIdle: false);
            if (anyBuilder.IsValid)
            {
                int parallelBuilds = 1;
                if (team.Credits >= 80000.0 && baseZone.IdleBuilderCount >= 4) parallelBuilds = 4;
                else if (team.Credits >= 25000.0 && baseZone.IdleBuilderCount >= 3) parallelBuilds = 3;
                else if (team.Credits >= 6000.0 && baseZone.IdleBuilderCount >= 2) parallelBuilds = 2;

                System.Collections.Generic.HashSet<ushort>? failed = null;
                int builtOk = 0;
                for (int attempt = 0; attempt < parallelBuilds + 4 && builtOk < parallelBuilds; attempt++)
                {
                    RwUnitDef? nextBuild = PickBuilding(world, registry, catalog, cfg, intel, own, state, team, baseZone, teamId, failed);
                    if (nextBuild == null) break;

                    if (!IssueBuildOrder(world, registry, catalog, intel, own, state, team, baseZone, nextBuild))
                    {
                        baseZone.FailedBuilds++;
                        failed ??= new System.Collections.Generic.HashSet<ushort>();
                        failed.Add(nextBuild.RuntimeTypeId);
                        continue;
                    }
                    builtOk++;
                    baseZone.SuccessfulBuilds++;
                }
            }
        }

        baseZone.ProductionCharge = MathF.Min(6.0f, baseZone.ProductionCharge + dt * 0.28f);
    }
}
