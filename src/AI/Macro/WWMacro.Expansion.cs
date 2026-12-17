using System;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    private static UnitHandle FindClosestBaseBuilder(SimWorld world, AetherKingdomBrain.BaseZone baseZone, float tx, float ty, bool requireIdle)
    {
        if (baseZone.BuilderCount == 0 || (requireIdle && baseZone.IdleBuilderCount == 0))
            return UnitHandle.Invalid;
        UnitHandle best = UnitHandle.Invalid;
        float bestD2 = float.MaxValue;
        UnitStore store = world.Store;

        for (int i = 0; i < baseZone.BuildersInBase.Count; i++)
        {
            UnitHandle bh = baseZone.BuildersInBase[i];
            if (!store.IsAlive(bh)) continue;
            OrderType ord = store.Order[bh.Index];
            if (ord != OrderType.None && ord != OrderType.HoldPosition && ord != OrderType.Reclaim)
                continue;
            if (requireIdle && ord != OrderType.None && ord != OrderType.HoldPosition)
                continue;
            float dx = store.PosX[bh.Index] - tx;
            float dy = store.PosY[bh.Index] - ty;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = bh;
            }
        }
        return best;
    }

    private static void ExpandTerritory(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        int teamId,
        GamePhase phase,
        float dt)
    {
        state.ExpandForwardTimerSec = MathF.Max(0f, state.ExpandForwardTimerSec - dt);
        float poolDecay = state.AiDifficulty >= 2 ? 5.0f * dt : dt;
        state.ExpandPoolTimerSec = MathF.Max(0f, state.ExpandPoolTimerSec - poolDecay);

        int preResCount = 0;
        int forwardCount = 0;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone b = state.BaseZones[i];
            if (b.Destroyed) continue;
            if (b.Stage == AetherKingdomBrain.BaseZoneStage.Expanding) preResCount++;
            if (b.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost) forwardCount++;
        }

        int maxConcurrentExpanding = phase switch
        {
            GamePhase.Early => 4,
            GamePhase.Mid => 6,
            GamePhase.Late => 10,
            _ => 14
        };

        if (state.ExpandPoolTimerSec <= 0f && preResCount < maxConcurrentExpanding)
        {
            if (TryPickBestResourcePool(world, intel, own, state, teamId, out float px, out float py))
            {
                if (FindContainingBaseZone(state, px, py) == null && IsSafeExpansionSpot(world, intel, state, teamId, px, py, 170f))
                {
                    state.ExpandPoolTimerSec = (team.Credits >= 8000.0 ? 75f : (team.Credits >= 2000.0 ? 140f : 260f)) / 60f;
                    CreateSecondaryBaseZone(world, state, cfg.BaseZoneRadiusResource,
                        AetherKingdomBrain.BaseZoneKind.ResourceOutpost, AetherKingdomBrain.BaseZoneStage.Expanding, px, py);
                    state.BaseExpansionCount++;
                }
                else
                {
                    state.ExpandPoolTimerSec = 65f / 60f;
                }
            }
            else
            {
                state.ExpandPoolTimerSec = 200f / 60f;
            }
        }

        int maxForwardBases = phase switch
        {
            GamePhase.Early => 2,
            GamePhase.Mid => 5,
            GamePhase.Late => 9,
            _ => 16
        };

        if (state.ExpandForwardTimerSec <= 0f && forwardCount < maxForwardBases && own.TotalCombatUnits >= 6)
        {
            state.ExpandForwardTimerSec = 110f / 60f;
            UnitHandle anchor = PickForwardAnchorUnit(world, catalog, intel, own, state, teamId);
            if (anchor.IsValid)
            {
                float ax = world.Store.PosX[anchor.Index];
                float ay = world.Store.PosY[anchor.Index];
                if (FindContainingBaseZone(state, ax, ay) == null && IsSafeForwardSpot(world, intel, state, teamId, ax, ay))
                {
                    state.ExpandForwardTimerSec = (team.Credits >= 15000.0 ? 450f : 950f) / 60f;
                    CreateSecondaryBaseZone(world, state, cfg.BaseZoneRadiusForward,
                        AetherKingdomBrain.BaseZoneKind.ForwardOutpost, AetherKingdomBrain.BaseZoneStage.Expanding, ax, ay);
                    state.BaseExpansionCount++;
                }
            }
        }
    }

    private static UnitHandle PickForwardAnchorUnit(
        SimWorld world,
        WWUnitCatalog catalog,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        int teamId)
    {
        UnitHandle best = UnitHandle.Invalid;
        float bestScore = -1f;
        UnitStore store = world.Store;

        for (int i = 0; i < own.CombatUnits.Count; i++)
        {
            UnitHandle uh = own.CombatUnits[i];
            if (!store.IsAlive(uh)) continue;
            int s = uh.Index;
            if ((store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
            WWUnitProfile? p = catalog.Get(store.TypeId[s]);
            if (p == null || (p.IsFlying && !p.IsExperimental)) continue;
            float ux = store.PosX[s];
            float uy = store.PosY[s];
            if (FindContainingBaseZone(state, ux, uy) != null) continue;

            float dCenter = MathF.Sqrt((ux - own.CenterX) * (ux - own.CenterX) + (uy - own.CenterY) * (uy - own.CenterY));
            float ePower = intel.GetEnemyPowerAt(world, teamId, ux, uy, 1);
            float sc = dCenter - ePower * 30f + state.NextFloat(0f, 150f);
            if (sc > bestScore)
            {
                bestScore = sc;
                best = uh;
            }
        }
        return best;
    }

    public static bool IsSafeExpansionSpot(
        SimWorld world,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int myTeamId,
        float wx,
        float wy,
        float minSpacing)
    {
        if (world.CurrentMap == null) return false;
        Span<int> hits = stackalloc int[16];
        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, 260f, plane, hits);
            for (int i = 0; i < n; i++)
            {
                int s = hits[i];
                if ((world.Store.Flags[s] & UnitFlags.Active) == 0) continue;
                int utid = world.Store.TeamId[s];
                if ((uint)utid < WWIntel.MaxTeams && world.AreTeamsHostile(myTeamId, utid))
                    return false;
            }
        }
        if (intel.GetEnemyTurretDensityAt(world, myTeamId, wx, wy) > 0.05f ||
            intel.GetEnemyPowerAt(world, myTeamId, wx, wy, 1) > 1.5f ||
            HasEnemyTurretInRange(world, myTeamId, wx, wy))
        {
            return false;
        }

        AetherKingdomBrain.BaseZone? nearest = FindNearestBaseZone(state, wx, wy);
        if (nearest != null && nearest.DistSq(wx, wy) < minSpacing * minSpacing)
            return false;

        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        if (!world.CurrentMap.InBounds(tx, ty)) return false;
        if (!world.Pathing.GetLayer(MovementType.Hover).IsPassable(tx, ty) &&
            !world.Pathing.GetLayer(MovementType.Land).IsPassable(tx, ty))
            return false;

        return true;
    }

    public static bool HasEnemyTurretInRange(SimWorld world, int myTeamId, float wx, float wy)
    {
        Span<int> hits = stackalloc int[32];
        int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, 480f, SpatialHashGrid.PlaneGround, hits);
        UnitStore store = world.Store;
        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            UnitFlags f = store.Flags[s];
            if ((f & (UnitFlags.Active | UnitFlags.Building)) != (UnitFlags.Active | UnitFlags.Building))
                continue;
            int utid = store.TeamId[s];
            if ((uint)utid >= WWIntel.MaxTeams || !world.AreTeamsHostile(myTeamId, utid))
                continue;
            float atkR = store.AttackRange[s];
            if (atkR <= 0f) continue;
            float r = atkR + 24f;
            float dx = store.PosX[s] - wx;
            float dy = store.PosY[s] - wy;
            if (dx * dx + dy * dy <= r * r)
                return true;
        }
        return false;
    }

    private static bool IsSafeForwardSpot(
        SimWorld world,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int myTeamId,
        float wx,
        float wy)
    {
        if (!IsSafeExpansionSpot(world, intel, state, myTeamId, wx, wy, 520f))
            return false;
        for (int i = 0; i < intel.PoolCount; i++)
        {
            float dx = wx - intel.PoolX[i];
            float dy = wy - intel.PoolY[i];
            if (dx * dx + dy * dy < 340f * 340f)
                return false;
        }
        return true;
    }

    public static bool TryPickBestResourcePool(
        SimWorld world,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        int myTeamId,
        out float outX,
        out float outY)
    {
        outX = 0f;
        outY = 0f;
        if (intel.PoolCount == 0) return false;

        float refX = own.CenterX;
        float refY = own.CenterY;
        if (own.CommandCenters.Count > 0 && world.Store.IsAlive(own.CommandCenters[0]))
        {
            refX = world.Store.PosX[own.CommandCenters[0].Index];
            refY = world.Store.PosY[own.CommandCenters[0].Index];
        }

        int bestIdx = -1;
        float bestScore = float.MaxValue;
        for (int idx = 0; idx < intel.PoolCount; idx++)
        {
            if (intel.PoolOwnerTeam[idx] != -1) continue;
            float px = intel.PoolX[idx];
            float py = intel.PoolY[idx];
            if (FindContainingBaseZone(state, px, py) != null) continue;
            if (!WWMapBridge.IsPoolFreeAtWorld(world, px, py)) continue;

            float minBaseDist = MathF.Sqrt((px - refX) * (px - refX) + (py - refY) * (py - refY));
            for (int b = 0; b < state.BaseZones.Count; b++)
            {
                AetherKingdomBrain.BaseZone bz = state.BaseZones[b];
                if (bz.Destroyed) continue;
                float d = MathF.Sqrt(bz.DistSq(px, py));
                if (d < minBaseDist) minBaseDist = d;
            }
            float enemyThreat = intel.GetEnemyPowerAt(world, myTeamId, px, py, 1) * 45f
                              + intel.GetEnemyTurretDensityAt(world, myTeamId, px, py) * 600f;
            float score = minBaseDist + enemyThreat + state.NextFloat(0f, 120f);
            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = idx;
            }
        }

        if (bestIdx < 0) return false;
        outX = intel.PoolX[bestIdx];
        outY = intel.PoolY[bestIdx];
        return true;
    }
}
