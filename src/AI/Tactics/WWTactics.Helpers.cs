using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static int FindBaseZoneIndexNeedingBuilder(SimWorld world, AetherKingdomBrain.TeamState state, int builderSlot)
    {
        float bx = world.Store.PosX[builderSlot];
        float by = world.Store.PosY[builderSlot];
        MovementType mt = world.Store.MoveType[builderSlot];

        int bestIdx = -1;
        int bestScore = -1;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed || bz.UnderAttack || bz.BuilderCount > 0) continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, bx, by, bz.X, bz.Y, mt)) continue;

            int sc = (bz.Kind == AetherKingdomBrain.BaseZoneKind.Main ? 30 : (bz.Kind == AetherKingdomBrain.BaseZoneKind.ResourceOutpost ? 20 : 10))
                     + (bz.DamagedOrIncompleteBuildings.Count > 0 ? 5 : 0);
            if (sc > bestScore)
            {
                bestScore = sc;
                bestIdx = i;
            }
        }
        if (bestIdx >= 0) return bestIdx;

        float bestD2 = float.MaxValue;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, bx, by, bz.X, bz.Y, mt)) continue;
            float d2 = bz.DistSq(bx, by);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    internal static bool IsAirWing(SimWorld world, AetherKingdomBrain.AiSquad sq)
    {
        if (sq.Domain == AetherKingdomBrain.SquadDomain.AirWing) return true;
        if (sq.Members.Count > 0)
        {
            for (int i = 0; i < sq.Members.Count; i++)
            {
                UnitHandle h = sq.Members[i];
                if (world.Store.IsAlive(h) && world.Store.MoveType[h.Index] != MovementType.Air)
                    return false;
            }
            return true;
        }
        return !sq.IsNaval && (sq.Id % 4 == 2);
    }

    internal static AetherKingdomBrain.SquadDomain InferSquadDomain(SimWorld world, AetherKingdomBrain.AiSquad sq)
    {
        if (sq.IsNaval) return AetherKingdomBrain.SquadDomain.Naval;
        int air = 0, water = 0, hover = 0, land = 0;
        for (int i = 0; i < sq.Members.Count; i++)
        {
            UnitHandle h = sq.Members[i];
            if (!world.Store.IsAlive(h)) continue;
            switch (world.Store.MoveType[h.Index])
            {
                case MovementType.Air: air++; break;
                case MovementType.Water: water++; break;
                case MovementType.Hover or MovementType.OverCliffWater: hover++; break;
                default: land++; break;
            }
        }
        if (air > 0 && land == 0 && hover == 0 && water == 0) return AetherKingdomBrain.SquadDomain.AirWing;
        if (water > 0 && land == 0 && air == 0) return AetherKingdomBrain.SquadDomain.Naval;
        if (hover > 0 && land == 0) return AetherKingdomBrain.SquadDomain.Hover;
        return AetherKingdomBrain.SquadDomain.Ground;
    }

    internal static bool IsSeaCapableGround(WWUnitProfile? p)
        => p != null && (p.IsHover || p.MoveType is MovementType.Hover or MovementType.OverCliffWater || p.LowerName.Contains("amphibious"));

    internal static bool CanVipOperateAcrossMap(SimWorld world, AetherKingdomBrain.TeamState state, WWUnitCatalog catalog, int slot)
    {
        if (state.LandConnectedToEnemy) return true;
        MovementType mt = world.Store.MoveType[slot];
        if (mt is MovementType.Air or MovementType.Water) return true;
        WWUnitProfile? p = catalog.Get(world.Store.TypeId[slot]);
        return state.HoverConnectedToEnemy && IsSeaCapableGround(p);
    }

    private static bool CanVipOperateWithoutCatalog(SimWorld world, AetherKingdomBrain.TeamState state, int slot)
    {
        if (state.LandConnectedToEnemy) return true;
        MovementType mt = world.Store.MoveType[slot];
        if (mt is MovementType.Air or MovementType.Water) return true;
        if (!state.HoverConnectedToEnemy) return false;
        if (mt is MovementType.Hover or MovementType.OverCliffWater) return true;
        var def = world.Registry?.GetUnitById(world.Store.TypeId[slot]);
        return def != null && def.Core.Name.Contains("amphibious", StringComparison.OrdinalIgnoreCase);
    }

    internal static void ComputeCentroid(SimWorld world, List<UnitHandle> members, out float cx, out float cy)
    {
        float sx = 0f, sy = 0f;
        int n = 0;
        for (int i = 0; i < members.Count; i++)
        {
            UnitHandle h = members[i];
            if (!world.Store.IsAlive(h)) continue;
            sx += world.Store.PosX[h.Index];
            sy += world.Store.PosY[h.Index];
            n++;
        }
        cx = n > 0 ? sx / n : 0f;
        cy = n > 0 ? sy / n : 0f;
    }

    private static AetherKingdomBrain.BaseZone? FindContainingBase(AetherKingdomBrain.TeamState state, float wx, float wy)
    {
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (!bz.Destroyed && bz.Contains(wx, wy)) return bz;
        }
        return null;
    }

    private static AetherKingdomBrain.BaseZone? FindBestDefaultBase(AetherKingdomBrain.TeamState state)
    {
        for (int i = 0; i < state.BaseZones.Count; i++)
            if (!state.BaseZones[i].Destroyed) return state.BaseZones[i];
        return null;
    }

    private static AetherKingdomBrain.BaseZone? FindUncoveredFrontBase(AetherKingdomBrain.TeamState state)
    {
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            if (bz.Kind != AetherKingdomBrain.BaseZoneKind.ForwardOutpost && !bz.UnderAttack) continue;
            bool covered = false;
            for (int s = 0; s < state.Squads.Count; s++)
            {
                AetherKingdomBrain.AiSquad sq = state.Squads[s];
                if (sq.IsDefense && sq.AnchorBaseZoneId == bz.ZoneId)
                {
                    covered = true;
                    break;
                }
            }
            if (!covered) return bz;
        }
        return null;
    }

    private static AetherKingdomBrain.BaseZone? FindBestFrontRallyBase(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        if (own.AvailableCombatUnits.Count == 0 || state.BaseZones.Count == 0) return null;

        float enemyX = intel.MapWidth * 0.5f;
        float enemyY = intel.MapHeight * 0.5f;
        float bestED2 = float.MaxValue;
        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(teamId, tid)) continue;
            float dx = ts.CenterX - own.CenterX;
            float dy = ts.CenterY - own.CenterY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestED2) { bestED2 = d2; enemyX = ts.CenterX; enemyY = ts.CenterY; }
        }

        AetherKingdomBrain.BaseZone? bestBase = null;
        float bestScore = float.MinValue;
        int availSize = own.AvailableCombatUnits.Count;
        int stride = availSize > 80 ? availSize / 60 : 1;

        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            int nearbyAvail = 0;
            for (int u = 0; u < availSize; u += stride)
            {
                UnitHandle uh = own.AvailableCombatUnits[u];
                if (!world.Store.IsAlive(uh)) continue;
                float dx = world.Store.PosX[uh.Index] - bz.X;
                float dy = world.Store.PosY[uh.Index] - bz.Y;
                if (dx * dx + dy * dy <= 2000f * 2000f) nearbyAvail += stride;
            }
            if (nearbyAvail < 3) continue;
            float dEnemy = MathF.Sqrt((bz.X - enemyX) * (bz.X - enemyX) + (bz.Y - enemyY) * (bz.Y - enemyY));
            float sc = nearbyAvail * 80f - dEnemy * 0.35f + (bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost ? 450f : 0f);
            if (sc > bestScore) { bestScore = sc; bestBase = bz; }
        }
        return bestBase;
    }

    private static void CountSquadBreakdown(
        AetherKingdomBrain.TeamState state,
        out int defCount,
        out int recruitingLandAir,
        out int totalLandAirAtk,
        out int totalSeaAtk,
        out int activeAirWings,
        out int recruitingSea)
    {
        defCount = 0;
        recruitingLandAir = 0;
        totalLandAirAtk = 0;
        totalSeaAtk = 0;
        activeAirWings = 0;
        recruitingSea = 0;

        for (int i = 0; i < state.Squads.Count; i++)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            if (sq.IsDefense) { defCount++; continue; }
            if (sq.IsNaval || sq.Domain == AetherKingdomBrain.SquadDomain.Naval)
            {
                totalSeaAtk++;
                if (!sq.Launched) recruitingSea++;
            }
            else
            {
                totalLandAirAtk++;
                if (!sq.Launched) recruitingLandAir++;
                if (sq.Domain == AetherKingdomBrain.SquadDomain.AirWing) activeAirWings++;
            }
        }
    }

    private static UnitHandle FindEnemyNearPoint(SimWorld world, WWIntel intel, int myTeamId, float wx, float wy, float radius)
    {
        float r2 = radius * radius;
        int gx0 = WWIntel.ClampGrid((int)((wx - radius) / intel.CellW));
        int gx1 = WWIntel.ClampGrid((int)((wx + radius) / intel.CellW));
        int gy0 = WWIntel.ClampGrid((int)((wy - radius) / intel.CellH));
        int gy1 = WWIntel.ClampGrid((int)((wy + radius) / intel.CellH));
        for (int gy = gy0; gy <= gy1; gy++)
        {
            for (int gx = gx0; gx <= gx1; gx++)
            {
                var list = intel.Grid[gy * WWIntel.GridN + gx].Units;
                for (int i = 0; i < list.Count; i++)
                {
                    int s = list[i];
                    if ((world.Store.Flags[s] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active) continue;
                    if (!world.AreTeamsHostile(myTeamId, world.Store.TeamId[s])) continue;
                    float dx = world.Store.PosX[s] - wx, dy = world.Store.PosY[s] - wy;
                    if (dx * dx + dy * dy <= r2) return new UnitHandle(s, world.Store.Gen[s]);
                }
            }
        }
        return UnitHandle.Invalid;
    }

    internal static HashSet<int> BuildInSquadSet(SimWorld world, AetherKingdomBrain.TeamState state)
    {
        var set = new HashSet<int>();
        for (int i = 0; i < state.Squads.Count; i++)
        {
            var members = state.Squads[i].Members;
            for (int m = 0; m < members.Count; m++)
                if (world.Store.IsAlive(members[m])) set.Add(members[m].Index);
        }
        return set;
    }

    private static Dictionary<int, AetherKingdomBrain.AiSquad> BuildInSquadMap(SimWorld world, AetherKingdomBrain.TeamState state)
    {
        var map = new Dictionary<int, AetherKingdomBrain.AiSquad>();
        for (int i = 0; i < state.Squads.Count; i++)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            for (int m = 0; m < sq.Members.Count; m++)
                if (world.Store.IsAlive(sq.Members[m])) map[sq.Members[m].Index] = sq;
        }
        return map;
    }

    internal static List<int> CollectAliveSlots(SimWorld world, List<UnitHandle> members)
    {
        var batch = new List<int>(members.Count);
        for (int i = 0; i < members.Count; i++)
            if (world.Store.IsAlive(members[i])) batch.Add(members[i].Index);
        return batch;
    }
}
