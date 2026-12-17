using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

/// <summary>
/// Aether Crown AI subsystem: dynamic building discovery, multi-BaseZone lifecycle,
/// directional scored placement, safe expansion, Treasury Goal savings, and batch upgrades.
/// </summary>
public static partial class WWMacro
{
    private static RwUnitRegistry? _cachedCatalogReg;
    private static int _cachedCatalogCount = -1;
    private static RwUnitDef? _cachedFabDef;
    private static RwUnitDef? _cachedExtDef;

    private static void EnsureTypeCacheValid(RwUnitRegistry registry)
    {
        if (ReferenceEquals(_cachedCatalogReg, registry) && _cachedCatalogCount == registry.AllUnits.Count)
            return;
        _cachedCatalogReg = registry;
        _cachedCatalogCount = registry.AllUnits.Count;
        _cachedFabDef = null;
        _cachedExtDef = null;
    }

    public static RwUnitDef? FindBuildableFabricatorType(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherKingdomBrain.TeamState? state)
    {
        EnsureTypeCacheValid(registry);
        if (state != null)
        {
            RwUnitDef? teamBest = null;
            int teamBestPrice = int.MaxValue;
            foreach (WWUnitProfile p in catalog.AllProfiles)
            {
                if (p.IsSkirmishExcluded || !p.IsBuilding || p.Role != WWRole.ECON_FABRICATOR)
                    continue;
                bool buildable = false;
                for (int b = 0; b < state.BaseZones.Count; b++)
                {
                    AetherKingdomBrain.BaseZone bz = state.BaseZones[b];
                    if (!bz.Destroyed && WWUnitBridge.CanBaseBuild(world, bz, p.Def, registry, catalog))
                    {
                        buildable = true;
                        break;
                    }
                }
                if (buildable && p.Price < teamBestPrice)
                {
                    teamBestPrice = p.Price;
                    teamBest = p.Def;
                }
            }
            if (teamBest != null) return teamBest;
        }

        if (_cachedFabDef != null) return _cachedFabDef;

        bool isBugTeam = state != null && world.Store.ActiveCount > 0 && IsBugTeam(state, world);
        RwUnitDef? best = null;
        int bestPrice = int.MaxValue;
        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (p.IsSkirmishExcluded || !p.IsBuilding || p.Role != WWRole.ECON_FABRICATOR)
                continue;
            if (p.IsBug != isBugTeam) continue;
            if (p.Price < bestPrice)
            {
                bestPrice = p.Price;
                best = p.Def;
            }
        }
        if (best != null && !isBugTeam) _cachedFabDef = best;
        return best;
    }

    private static bool IsBugTeam(AetherKingdomBrain.TeamState state, SimWorld world)
    {
        for (int b = 0; b < state.BaseZones.Count; b++)
        {
            var bz = state.BaseZones[b];
            for (int i = 0; i < bz.BuildersInBase.Count; i++)
            {
                var h = bz.BuildersInBase[i];
                if (world.Store.IsAlive(h))
                {
                    var d = world.Registry?.GetUnitById(world.Store.TypeId[h.Index]);
                    if (d != null && (d.Core.IsBug || d.Core.Name.StartsWith("bug", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
        }
        return false;
    }

    public static RwUnitDef? FindBuildableExtractorType(RwUnitRegistry registry, WWUnitCatalog catalog, bool isBugTeam = false)
    {
        EnsureTypeCacheValid(registry);
        if (!isBugTeam && _cachedExtDef != null) return _cachedExtDef;

        RwUnitDef? best = null;
        int bestPrice = int.MaxValue;
        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (p.IsSkirmishExcluded || !p.IsBuilding || p.Def.Core.ResourceRate <= 0f)
                continue;
            if (p.Role != WWRole.ECON_EXTRACTOR)
                continue;
            if (p.IsBug != isBugTeam) continue;
            if (p.Price < bestPrice)
            {
                bestPrice = p.Price;
                best = p.Def;
            }
        }
        if (!isBugTeam) _cachedExtDef = best;
        return best;
    }

    private static RwUnitDef? FindBuildableRoleType(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherKingdomBrain.TeamState state,
        WWRole role)
    {
        RwUnitDef? teamBest = null;
        int teamBestPrice = int.MaxValue;
        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (p.IsSkirmishExcluded || !p.IsBuilding || p.Role != role)
                continue;
            bool buildable = false;
            for (int b = 0; b < state.BaseZones.Count; b++)
            {
                AetherKingdomBrain.BaseZone bz = state.BaseZones[b];
                if (!bz.Destroyed && WWUnitBridge.CanBaseBuild(world, bz, p.Def, registry, catalog))
                {
                    buildable = true;
                    break;
                }
            }
            if (buildable && p.Price < teamBestPrice)
            {
                teamBestPrice = p.Price;
                teamBest = p.Def;
            }
        }
        if (teamBest != null) return teamBest;

        bool isBugTeam = IsBugTeam(state, world);
        RwUnitDef? fallback = null;
        int fallbackPrice = int.MaxValue;
        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (p.IsSkirmishExcluded || !p.IsBuilding || p.Role != role)
                continue;
            if (p.IsBug != isBugTeam) continue;
            if (p.Price < fallbackPrice)
            {
                fallbackPrice = p.Price;
                fallback = p.Def;
            }
        }
        return fallback;
    }

    public static void TickMacro(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        Random _)
        => TickMacro(world, registry, catalog, cfg, intel, state, teamId, 1.2f);

    public static void TickMacro(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        float dt)
    {
        if (world.CurrentMap == null) return;

        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        TeamState team = world.Economy.GetTeam(teamId);
        GamePhase phase = cfg.GetPhase(team, own, world.TickNumber);

        EnsureInitialBaseZones(world, registry, catalog, cfg, intel, own, state, teamId);

        // Pass 1: Maintenance (refresh intel, repair, builder training & transfer to builder-starved outposts)
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            UpdateBaseMaintenance(world, registry, catalog, cfg, intel, own, state, team, bz, teamId, phase, dt);
        }

        // Pass 2: Construction scheduling across active BaseZones
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            UpdateBaseZone(world, registry, catalog, cfg, intel, own, state, team, bz, teamId, dt);
        }

        if (own.OwnUnitCount == 0 && state.BaseZones.Count == 0)
            state.IsDefeated = true;

        // Plan next strategic savings goal (Upgrades / Strategic Structures / Capital Units)
        PlanTreasuryGoal(world, registry, catalog, cfg, intel, own, state, team, teamId, phase);

        // Expand territory: ResourceOutposts + ForwardOutposts
        ExpandTerritory(world, registry, catalog, cfg, intel, own, state, team, teamId, phase, dt);

        // Batch upgrades
        state.BatchUpgradeTimerSec = MathF.Max(0f, state.BatchUpgradeTimerSec - dt);
        state.BatchUpgradeWaitSec += dt;
        if (state.BatchUpgradeTimerSec <= 0f)
        {
            PerformBatchUpgrades(world, registry, catalog, cfg, intel, own, state, team, teamId, phase);
        }

        // Factory rally points (every ~15s)
        state.RallyTimerSec += dt;
        if (state.RallyTimerSec >= 15.0f)
        {
            state.RallyTimerSec = 0f;
            UpdateFactoryRallyPoints(world, catalog, intel, own, teamId);
        }
    }

    private static void UpdateFactoryRallyPoints(
        SimWorld world,
        WWUnitCatalog catalog,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        int teamId)
    {
        if (own.Factories.Count == 0 || world.CurrentMap == null) return;
        float enemyX = intel.MapWidth * 0.5f;
        float enemyY = intel.MapHeight * 0.5f;
        float bestD2 = float.MaxValue;

        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(teamId, tid)) continue;
            float dx = ts.CenterX - own.CenterX;
            float dy = ts.CenterY - own.CenterY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                enemyX = ts.CenterX;
                enemyY = ts.CenterY;
            }
        }

        int limit = Math.Min(own.Factories.Count, 18);
        for (int i = 0; i < limit; i++)
        {
            UnitHandle fac = own.Factories[i];
            if (!world.Store.IsAlive(fac)) continue;
            WWUnitProfile? prof = catalog.Get(world.Store.TypeId[fac.Index]);
            if (prof != null && prof.IsCommandCenter) continue;

            float fx = world.Store.PosX[fac.Index];
            float fy = world.Store.PosY[fac.Index];
            float ang = MathF.Atan2(enemyY - fy, enemyX - fx);
            float rx = Math.Clamp(fx + MathF.Cos(ang) * 220f, 60f, intel.MapWidth - 60f);
            float ry = Math.Clamp(fy + MathF.Sin(ang) * 220f, 60f, intel.MapHeight - 60f);
            world.Economy.SetFactoryRally(fac, rx, ry);
        }
    }

    private static AetherKingdomBrain.BaseZone? FindContainingBaseZone(AetherKingdomBrain.TeamState state, float wx, float wy)
    {
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (!bz.Destroyed && bz.Contains(wx, wy))
                return bz;
        }
        return null;
    }

    private static AetherKingdomBrain.BaseZone? FindNearestBaseZone(AetherKingdomBrain.TeamState state, float wx, float wy)
    {
        AetherKingdomBrain.BaseZone? best = null;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            float d2 = bz.DistSq(wx, wy);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = bz;
            }
        }
        return best;
    }
}
