using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    internal static bool CanSquadReach(SimWorld world, AetherKingdomBrain.AiSquad squad, float tx, float ty)
    {
        if (squad.Members.Count == 0)
            return squad.Domain == AetherKingdomBrain.SquadDomain.AirWing ||
                   WWMapBridge.CanReachSafe(world.Pathing, squad.StagingX, squad.StagingY, tx, ty, DomainToMoveType(squad.Domain), snapRadius: 8);

        for (int i = 0; i < squad.Members.Count; i++)
        {
            UnitHandle h = squad.Members[i];
            if (!world.Store.IsAlive(h)) continue;
            MovementType mt = world.Store.MoveType[h.Index];
            if (mt is MovementType.Air or MovementType.None) return true;
            if (WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[h.Index], world.Store.PosY[h.Index], tx, ty, mt, snapRadius: 8))
                return true;
        }
        return false;
    }

    internal static bool CanUnitEngageTarget(SimWorld world, int attackerSlot, int targetSlot)
    {
        if (targetSlot < 0 || (uint)targetSlot >= UnitStore.Capacity) return false;
        var def = world.Registry?.GetUnitById(world.Store.TypeId[attackerSlot]);
        if (def == null || !def.Attack.CanAttack) return false;
        bool targetAir = (world.Store.Flags[targetSlot] & UnitFlags.Air) != 0 || world.Store.MoveType[targetSlot] == MovementType.Air;
        bool targetSub = (world.Store.Flags[targetSlot] & UnitFlags.Submerged) != 0 || world.Store.Height[targetSlot] <= -1.0f;
        if (targetAir) return def.Attack.CanAttackFlyingUnits;
        if (targetSub) return def.Attack.CanAttackUnderwaterUnits;
        return def.Attack.CanAttackLandUnits;
    }

    internal static MovementType DomainToMoveType(AetherKingdomBrain.SquadDomain d) => d switch
    {
        AetherKingdomBrain.SquadDomain.AirWing => MovementType.Air,
        AetherKingdomBrain.SquadDomain.Naval => MovementType.Water,
        AetherKingdomBrain.SquadDomain.Hover => MovementType.Hover,
        _ => MovementType.Land
    };

    public static UnitHandle PickStrategicTarget(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        float refX = own.CenterX, refY = own.CenterY;
        if (own.CommandCenters.Count > 0 && world.Store.IsAlive(own.CommandCenters[0]))
        {
            refX = world.Store.PosX[own.CommandCenters[0].Index];
            refY = world.Store.PosY[own.CommandCenters[0].Index];
        }

        if (world.Store.IsAlive(state.PrimaryTarget) &&
            (world.Store.Flags[state.PrimaryTarget.Index] & UnitFlags.CarriedInTransport) == 0 &&
            world.AreTeamsHostile(teamId, world.Store.TeamId[state.PrimaryTarget.Index]) &&
            state.NextInt(0, 100) < 65)
        {
            return state.PrimaryTarget;
        }

        UnitHandle bestTarget = UnitHandle.Invalid;
        float bestScore = float.MinValue;
        UnitHandle secondTarget = UnitHandle.Invalid;
        float secondScore = float.MinValue;

        for (int i = 0; i < intel.Grid.Length; i++)
        {
            WWIntel.GridCell cell = intel.Grid[i];
            for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
            {
                if (!intel.Teams[tid].Alive || !world.AreTeamsHostile(teamId, tid)) continue;
                int slot = cell.TeamLandAnchorSlot[tid] >= 0 ? cell.TeamLandAnchorSlot[tid] : cell.TeamAnchorSlot[tid];
                if (slot < 0 || (world.Store.Flags[slot] & UnitFlags.Active) == 0 ||
                    (world.Store.Flags[slot] & UnitFlags.CarriedInTransport) != 0) continue;

                float bVal = cell.TeamBuildingValue[tid];
                float pVal = cell.TeamPower[tid];
                if (bVal <= 0f && pVal <= 0f) continue;

                float ax = world.Store.PosX[slot];
                float ay = world.Store.PosY[slot];
                float dist = MathF.Sqrt((ax - refX) * (ax - refX) + (ay - refY) * (ay - refY));
                float valueScore = bVal * 0.015f + pVal * 2.5f;

                var rwDef = world.Registry?.GetUnitById(world.Store.TypeId[slot]);
                if (rwDef != null)
                {
                    if (rwDef.Core.Name.Equals("bld_command_citadel", StringComparison.OrdinalIgnoreCase) ||
                        rwDef.Core.Name.Equals("commandCenter", StringComparison.OrdinalIgnoreCase)) valueScore += 420f;
                    if (rwDef.Core.Name.Contains("nuke", StringComparison.OrdinalIgnoreCase) &&
                        !rwDef.Core.Name.Contains("anti", StringComparison.OrdinalIgnoreCase)) valueScore += 550f;
                    if (rwDef.Core.IsExperimental && rwDef.Core.IsBuilding) valueScore += 340f;
                }

                float score = valueScore - dist * 0.14f + state.NextFloat(0f, 160f);
                var cand = new UnitHandle(slot, world.Store.Gen[slot]);
                if (score > bestScore)
                {
                    if (bestTarget.IsValid)
                    {
                        float bdx = world.Store.PosX[bestTarget.Index] - ax;
                        float bdy = world.Store.PosY[bestTarget.Index] - ay;
                        if (bdx * bdx + bdy * bdy > 1600f * 1600f)
                        {
                            secondScore = bestScore;
                            secondTarget = bestTarget;
                        }
                    }
                    bestScore = score;
                    bestTarget = cand;
                }
                else if (score > secondScore && bestTarget.IsValid)
                {
                    float bdx = world.Store.PosX[bestTarget.Index] - ax;
                    float bdy = world.Store.PosY[bestTarget.Index] - ay;
                    if (bdx * bdx + bdy * bdy > 1600f * 1600f)
                    {
                        secondScore = score;
                        secondTarget = cand;
                    }
                }
            }
        }

        if (bestTarget.IsValid)
        {
            state.PrimaryTarget = bestTarget;
            state.SecondaryTarget = secondTarget;
        }
        return bestTarget;
    }

    private static void InsertTopCandidate(int[] cands, float[] scores, int k, int slot, float score)
    {
        if (score <= scores[k - 1]) return;
        int pos = k - 1;
        while (pos > 0 && score > scores[pos - 1])
        {
            scores[pos] = scores[pos - 1];
            cands[pos] = cands[pos - 1];
            pos--;
        }
        scores[pos] = score;
        cands[pos] = slot;
    }

    private static UnitHandle PickFirstReachable(SimWorld world, AetherKingdomBrain.AiSquad squad, int[] cands, int k)
    {
        for (int i = 0; i < k; i++)
        {
            int slot = cands[i];
            if (slot < 0 || (world.Store.Flags[slot] & UnitFlags.Active) == 0) continue;
            if (!CanSquadReach(world, squad, world.Store.PosX[slot], world.Store.PosY[slot])) continue;
            if (squad.Members.Count == 0)
                return new UnitHandle(slot, world.Store.Gen[slot]);
            for (int m = 0; m < squad.Members.Count; m++)
            {
                UnitHandle mh = squad.Members[m];
                if (world.Store.IsAlive(mh) && CanUnitEngageTarget(world, mh.Index, slot))
                    return new UnitHandle(slot, world.Store.Gen[slot]);
            }
        }
        return UnitHandle.Invalid;
    }

    internal static UnitHandle PickTargetForSquad(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId, AetherKingdomBrain.AiSquad squad)
    {
        const int topK = 10;
        int[] topCands = new int[topK];
        float[] topScores = new float[topK];

        float refX = squad.StagingX, refY = squad.StagingY;
        if (squad.Members.Count > 0)
        {
            ComputeCentroid(world, squad.Members, out float cx, out float cy);
            if (cx > 0f || cy > 0f) { refX = cx; refY = cy; }
        }

        if (IsAirWing(world, squad))
        {
            Array.Fill(topCands, -1);
            Array.Fill(topScores, float.MinValue);
            for (int i = 0; i < intel.Grid.Length; i++)
            {
                WWIntel.GridCell cell = intel.Grid[i];
                for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
                {
                    if (!intel.Teams[tid].Alive || !world.AreTeamsHostile(teamId, tid)) continue;
                    int slot = cell.TeamAnchorSlot[tid];
                    if (slot < 0 || (world.Store.Flags[slot] & UnitFlags.Active) == 0 ||
                        (world.Store.Flags[slot] & UnitFlags.CarriedInTransport) != 0) continue;
                    float dx = world.Store.PosX[slot] - refX;
                    float dy = world.Store.PosY[slot] - refY;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    float aaPenalty = cell.TeamAA[tid] * 110f;
                    float val = cell.TeamBuildingValue[tid] * 0.015f + cell.TeamPower[tid] * 2.0f;
                    float s = val - aaPenalty - dist * 0.14f + state.NextFloat(0f, 120f);
                    InsertTopCandidate(topCands, topScores, topK, slot, s);
                }
            }
            UnitHandle bestAir = PickFirstReachable(world, squad, topCands, topK);
            if (bestAir.IsValid) return bestAir;
        }

        if (squad.IsNaval || squad.Domain == AetherKingdomBrain.SquadDomain.Naval)
        {
            Array.Fill(topCands, -1);
            Array.Fill(topScores, float.MinValue);
            for (int i = 0; i < intel.Grid.Length; i++)
            {
                WWIntel.GridCell cell = intel.Grid[i];
                for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
                {
                    if (!intel.Teams[tid].Alive || !world.AreTeamsHostile(teamId, tid)) continue;
                    int slot = cell.TeamAnchorSlot[tid];
                    if (slot < 0 || (world.Store.Flags[slot] & UnitFlags.Active) == 0 ||
                        (world.Store.Flags[slot] & UnitFlags.CarriedInTransport) != 0) continue;
                    float dx = world.Store.PosX[slot] - refX;
                    float dy = world.Store.PosY[slot] - refY;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    float val = cell.TeamBuildingValue[tid] * 0.015f + cell.TeamPower[tid] * 2.0f;
                    InsertTopCandidate(topCands, topScores, topK, slot, val - dist * 0.14f);
                }
            }
            UnitHandle bestSea = PickFirstReachable(world, squad, topCands, topK);
            if (bestSea.IsValid) return bestSea;
        }

        Array.Fill(topCands, -1);
        Array.Fill(topScores, float.MinValue);
        for (int i = 0; i < intel.Grid.Length; i++)
        {
            WWIntel.GridCell cell = intel.Grid[i];
            for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
            {
                if (!intel.Teams[tid].Alive || !world.AreTeamsHostile(teamId, tid)) continue;
                int slot = cell.TeamLandAnchorSlot[tid] >= 0 ? cell.TeamLandAnchorSlot[tid] : cell.TeamAnchorSlot[tid];
                if (slot < 0 || (world.Store.Flags[slot] & UnitFlags.Active) == 0 ||
                    (world.Store.Flags[slot] & UnitFlags.CarriedInTransport) != 0) continue;
                float dx = world.Store.PosX[slot] - refX;
                float dy = world.Store.PosY[slot] - refY;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float val = cell.TeamBuildingValue[tid] * 0.015f + cell.TeamPower[tid] * 2.4f;
                var rwDef = world.Registry?.GetUnitById(world.Store.TypeId[slot]);
                if (rwDef != null &&
                    (rwDef.Core.Name.Equals("bld_command_citadel", StringComparison.OrdinalIgnoreCase) ||
                     rwDef.Core.Name.Equals("commandCenter", StringComparison.OrdinalIgnoreCase))) val += 360f;
                float s = val - dist * 0.22f + state.NextFloat(0f, 150f);
                InsertTopCandidate(topCands, topScores, topK, slot, s);
            }
        }
        UnitHandle bestLand = PickFirstReachable(world, squad, topCands, topK);
        if (bestLand.IsValid) return bestLand;

        UnitHandle primary = PickStrategicTarget(world, intel, own, state, teamId);
        if (primary.IsValid && CanSquadReach(world, squad, world.Store.PosX[primary.Index], world.Store.PosY[primary.Index]))
            return primary;

        if (world.Store.IsAlive(state.SecondaryTarget) &&
            world.AreTeamsHostile(teamId, world.Store.TeamId[state.SecondaryTarget.Index]) &&
            CanSquadReach(world, squad, world.Store.PosX[state.SecondaryTarget.Index], world.Store.PosY[state.SecondaryTarget.Index]))
        {
            return state.SecondaryTarget;
        }

        // Bounded nearest-enemy fallback across active units
        const int candCap = 8;
        int[] nearCands = new int[candCap];
        float[] nearD2 = new float[candCap];
        Array.Fill(nearCands, -1);
        Array.Fill(nearD2, float.MaxValue);

        int active = world.Store.ActiveCount;
        for (int idx = 0; idx < active; idx++)
        {
            int s = world.Store.ActiveIndices[idx];
            if ((world.Store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
            if (!world.AreTeamsHostile(teamId, world.Store.TeamId[s])) continue;
            float dx = world.Store.PosX[s] - refX;
            float dy = world.Store.PosY[s] - refY;
            float d2 = dx * dx + dy * dy;
            if (d2 < nearD2[candCap - 1])
            {
                int pos = candCap - 1;
                while (pos > 0 && d2 < nearD2[pos - 1])
                {
                    nearD2[pos] = nearD2[pos - 1];
                    nearCands[pos] = nearCands[pos - 1];
                    pos--;
                }
                nearD2[pos] = d2;
                nearCands[pos] = s;
            }
        }
        return PickFirstReachable(world, squad, nearCands, candCap);
    }

    internal static bool TryPickStrategicTarget(
        SimWorld world,
        int myTeamId,
        WWIntel.TeamSnapshot own,
        WWIntel intel,
        MovementType reachLayer,
        out float outX,
        out float outY)
    {
        outX = 0f;
        outY = 0f;
        if (world.CurrentMap == null) return false;

        float bestScore = float.MinValue;
        bool found = false;
        bool checkReach = reachLayer != MovementType.Air;

        for (int i = 0; i < intel.Grid.Length; i++)
        {
            WWIntel.GridCell cell = intel.Grid[i];
            for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
            {
                if (!intel.Teams[tid].Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
                if (cell.TeamBuildingValue[tid] <= 0f && cell.TeamPower[tid] <= 0f) continue;

                int anchor = reachLayer == MovementType.Land && cell.TeamLandAnchorSlot[tid] >= 0
                    ? cell.TeamLandAnchorSlot[tid]
                    : cell.TeamAnchorSlot[tid];
                if (anchor < 0 || (world.Store.Flags[anchor] & UnitFlags.Active) == 0) continue;

                float tx = world.Store.PosX[anchor];
                float ty = world.Store.PosY[anchor];
                if (checkReach && !WWMapBridge.CanReachSafe(world.Pathing, own.CenterX, own.CenterY, tx, ty, reachLayer))
                    continue;

                float dist = MathF.Sqrt((tx - own.CenterX) * (tx - own.CenterX) + (ty - own.CenterY) * (ty - own.CenterY));
                float score = cell.TeamBuildingValue[tid] * 0.015f + cell.TeamPower[tid] * 2.4f - dist * 0.22f;
                if (score > bestScore)
                {
                    bestScore = score;
                    outX = tx;
                    outY = ty;
                    found = true;
                }
            }
        }
        if (found) return true;

        float bestDistSq = float.MaxValue;
        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot enemy = intel.Teams[tid];
            if (!enemy.Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
            float ex = enemy.CommandCenters.Count > 0 && world.Store.IsAlive(enemy.CommandCenters[0])
                ? world.Store.PosX[enemy.CommandCenters[0].Index] : enemy.CenterX;
            float ey = enemy.CommandCenters.Count > 0 && world.Store.IsAlive(enemy.CommandCenters[0])
                ? world.Store.PosY[enemy.CommandCenters[0].Index] : enemy.CenterY;
            if (checkReach && !WWMapBridge.CanReachSafe(world.Pathing, own.CenterX, own.CenterY, ex, ey, reachLayer))
                continue;
            float dx = ex - own.CenterX, dy = ey - own.CenterY;
            float dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                outX = ex;
                outY = ey;
                found = true;
            }
        }
        return found;
    }

    internal static UnitHandle FindReachableTargetForUnit(
        SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState state, int myTeamId, int unitSlot, UnitHandle cachedPrimary)
    {
        float ux = world.Store.PosX[unitSlot];
        float uy = world.Store.PosY[unitSlot];
        MovementType mt = world.Store.MoveType[unitSlot];

        if (world.Store.IsAlive(cachedPrimary) &&
            WWMapBridge.CanReachSafe(world.Pathing, ux, uy, world.Store.PosX[cachedPrimary.Index], world.Store.PosY[cachedPrimary.Index], mt))
        {
            return cachedPrimary;
        }

        UnitHandle[] bestCands = new UnitHandle[3];
        float[] bestD2 = { float.MaxValue, float.MaxValue, float.MaxValue };

        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.teamsSafe(tid);
            if (!ts.Alive || !world.AreTeamsHostile(myTeamId, tid)) continue;
            if (ts.CommandCenters.Count == 0) continue;
            UnitHandle cc = ts.CommandCenters[0];
            if (!world.Store.IsAlive(cc)) continue;
            float dx = world.Store.PosX[cc.Index] - ux;
            float dy = world.Store.PosY[cc.Index] - uy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2[2])
            {
                int pos = 2;
                while (pos > 0 && d2 < bestD2[pos - 1])
                {
                    bestD2[pos] = bestD2[pos - 1];
                    bestCands[pos] = bestCands[pos - 1];
                    pos--;
                }
                bestD2[pos] = d2;
                bestCands[pos] = cc;
            }
        }

        for (int i = 0; i < 3; i++)
        {
            UnitHandle h = bestCands[i];
            if (world.Store.IsAlive(h) &&
                WWMapBridge.CanReachSafe(world.Pathing, ux, uy, world.Store.PosX[h.Index], world.Store.PosY[h.Index], mt))
            {
                return h;
            }
        }
        return UnitHandle.Invalid;
    }

    private static WWIntel.TeamSnapshot teamsSafe(this WWIntel intel, int tid) => intel.Teams[tid];
}
