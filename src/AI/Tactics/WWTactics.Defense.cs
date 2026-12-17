using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static void DefendAllies(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        WWIntel.TeamSnapshot? endangeredAlly = null;
        float worstThreat = 0f;

        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            if (tid == teamId) continue;
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !ts.UnderMajorAttack || !world.AreTeamsAllied(teamId, tid)) continue;
            if (ts.DistressThreat > worstThreat)
            {
                worstThreat = ts.DistressThreat;
                endangeredAlly = ts;
            }
        }
        if (endangeredAlly == null) return;

        float tx = endangeredAlly.DistressX, ty = endangeredAlly.DistressY;
        var inSquad = BuildInSquadSet(world, state);
        int squadsSent = 0;

        for (int i = 0; i < state.Squads.Count && squadsSent < 2; i++)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            if (sq.Members.Count == 0 || sq.ReissueTimerRw > 20f) continue;
            bool airWing = IsAirWing(world, sq);
            float maxD2 = airWing ? float.MaxValue : 4200f * 4200f;
            bool eligible = (sq.IsDefense && !world.Store.IsAlive(sq.TargetUnit)) || (!sq.IsDefense && sq.Launched && !sq.StagingActive);
            if (!eligible) continue;

            float dx = sq.TargetX - tx, dy = sq.TargetY - ty;
            if (dx * dx + dy * dy <= maxD2)
            {
                sq.TargetX = tx;
                sq.TargetY = ty;
                sq.ReissueTimerRw = 300f;
                IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, tx, ty);
                squadsSent++;
            }
        }

        var unitBatch = new List<int>(8);
        for (int i = 0; i < own.IdleCombatUnits.Count && unitBatch.Count < 8; i++)
        {
            UnitHandle uh = own.IdleCombatUnits[i];
            if (!world.Store.IsAlive(uh)) continue;
            int u = uh.Index;
            if (inSquad.Contains(u) || world.Store.Order[u] != OrderType.None) continue;
            float maxR = world.Store.MoveType[u] == MovementType.Air ? 6000f : 2800f;
            float dx = world.Store.PosX[u] - tx, dy = world.Store.PosY[u] - ty;
            if (dx * dx + dy * dy > maxR * maxR) continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[u], world.Store.PosY[u], tx, ty, world.Store.MoveType[u]))
                continue;
            unitBatch.Add(u);
        }
        IssueBatchOrder(world, unitBatch, OrderType.AttackMove, tx, ty);

        Span<int> one = stackalloc int[1];
        for (int c = 0; c < endangeredAlly.CommandCenters.Count; c++)
        {
            UnitHandle cc = endangeredAlly.CommandCenters[c];
            if (!world.Store.IsAlive(cc) || world.Store.Hp[cc.Index] >= world.Store.MaxHp[cc.Index] * 0.78f) continue;
            float ccx = world.Store.PosX[cc.Index], ccy = world.Store.PosY[cc.Index];
            for (int b = 0; b < own.BuildersList.Count; b++)
            {
                UnitHandle bh = own.BuildersList[b];
                if (!world.Store.IsAlive(bh)) continue;
                int eng = bh.Index;
                if (world.Store.Order[eng] != OrderType.None) continue;
                float dx = world.Store.PosX[eng] - ccx, dy = world.Store.PosY[eng] - ccy;
                if (dx * dx + dy * dy <= 1200f * 1200f &&
                    WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[eng], world.Store.PosY[eng], ccx, ccy, world.Store.MoveType[eng]))
                {
                    one[0] = eng;
                    world.IssueAssistBuildOrRepairOrder(one, cc);
                    return;
                }
            }
        }
    }

    private static void AssignSectorPatrols(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        if (own.PatrolCandidates.Count == 0 || own.IdleCombatUnits.Count < 18 || state.BaseZones.Count == 0) return;

        float enemyX = intel.MapWidth * 0.5f, enemyY = intel.MapHeight * 0.5f;
        float bestD2 = float.MaxValue;
        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(teamId, tid)) continue;
            float dx = ts.CenterX - own.CenterX, dy = ts.CenterY - own.CenterY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; enemyX = ts.CenterX; enemyY = ts.CenterY; }
        }

        AetherKingdomBrain.BaseZone? frontier = null;
        float frontierDist = -1f;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed) continue;
            float d = MathF.Sqrt((bz.X - own.CenterX) * (bz.X - own.CenterX) + (bz.Y - own.CenterY) * (bz.Y - own.CenterY));
            if (bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost) d += 600f;
            if (d > frontierDist) { frontierDist = d; frontier = bz; }
        }
        if (frontier == null) return;

        var inSquad = BuildInSquadSet(world, state);
        Span<int> one = stackalloc int[1];
        int patrollers = 0;

        for (int i = 0; i < own.PatrolCandidates.Count && patrollers < 4; i++)
        {
            UnitHandle uh = own.PatrolCandidates[i];
            if (!world.Store.IsAlive(uh)) continue;
            int u = uh.Index;
            if (inSquad.Contains(u) || world.Store.Order[u] != OrderType.None) continue;

            MovementType mt = world.Store.MoveType[u];
            float px, py;
            if (mt == MovementType.Air)
            {
                float ang = state.NextFloat(0f, MathF.PI * 2f);
                px = Math.Clamp(frontier.X + MathF.Cos(ang) * 420f, 60f, intel.MapWidth - 60f);
                py = Math.Clamp(frontier.Y + MathF.Sin(ang) * 420f, 60f, intel.MapHeight - 60f);
            }
            else if (mt == MovementType.Water)
            {
                float ang = state.NextFloat(0f, MathF.PI * 2f);
                px = Math.Clamp(world.Store.PosX[u] + MathF.Cos(ang) * 520f, 60f, intel.MapWidth - 60f);
                py = Math.Clamp(world.Store.PosY[u] + MathF.Sin(ang) * 520f, 60f, intel.MapHeight - 60f);
                if (!WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[u], world.Store.PosY[u], px, py, mt)) continue;
            }
            else
            {
                float baseAng = MathF.Atan2(enemyY - frontier.Y, enemyX - frontier.X) + state.NextFloat(-0.785f, 0.785f);
                float r = frontier.Radius * 0.85f;
                px = Math.Clamp(frontier.X + MathF.Cos(baseAng) * r, 60f, intel.MapWidth - 60f);
                py = Math.Clamp(frontier.Y + MathF.Sin(baseAng) * r, 60f, intel.MapHeight - 60f);
                if (!WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[u], world.Store.PosY[u], px, py, mt)) continue;
            }

            one[0] = u;
            world.IssuePatrolOrder(one, px, py);
            patrollers++;
        }
    }

    private static void DefendThreatenedOutposts(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        float tx = 0f, ty = 0f;
        UnitHandle attacker = UnitHandle.Invalid;
        bool hasThreat = false;
        float bestBaseThreat = -1f;

        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed || !bz.UnderAttack) continue;
            UnitHandle atk = FindEnemyNearPoint(world, intel, teamId, bz.X, bz.Y, bz.Radius + 160f);
            if (!atk.IsValid) continue;
            float ep = intel.GetEnemyPowerAt(world, teamId, bz.X, bz.Y, 1) + (bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost ? 8f : 4f);
            if (ep > bestBaseThreat)
            {
                bestBaseThreat = ep;
                attacker = atk;
                tx = world.Store.PosX[atk.Index];
                ty = world.Store.PosY[atk.Index];
                hasThreat = true;
            }
        }

        if (world.Store.IsAlive(own.AttackedBuilding) && (!hasThreat || own.AttackedBuildingScore >= 4000f))
        {
            tx = own.AttackedBuildingX;
            ty = own.AttackedBuildingY;
            attacker = own.AttackedBuildingAttacker;
            hasThreat = true;
        }
        if (!hasThreat) return;

        ScrambleDefendersToPoint(world, own, state, tx, ty, attacker);
    }

    private static void DispatchBaseDefense(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
        => ScrambleDefendersToPoint(world, own, state, own.DistressX, own.DistressY, own.AttackedBuildingAttacker);

    private static void ScrambleDefendersToPoint(
        SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, float tx, float ty, UnitHandle attacker)
    {
        var inSquad = BuildInSquadSet(world, state);
        var batch = new List<int>(10);
        int atkSlot = world.Store.IsAlive(attacker) ? attacker.Index : -1;

        for (int i = 0; i < own.CombatUnits.Count && batch.Count < 6; i++)
        {
            UnitHandle ch = own.CombatUnits[i];
            if (!world.Store.IsAlive(ch)) continue;
            int s = ch.Index;
            if (inSquad.Contains(s)) continue;
            OrderType ord = world.Store.Order[s];
            if (ord != OrderType.None && ord != OrderType.Move) continue;
            float dx = world.Store.PosX[s] - tx, dy = world.Store.PosY[s] - ty;
            float d2 = dx * dx + dy * dy;
            float maxR = world.Store.MoveType[s] == MovementType.Air ? 5400f : 2800f;
            if (d2 <= 420f * 420f || d2 > maxR * maxR) continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[s], world.Store.PosY[s], tx, ty, world.Store.MoveType[s])) continue;
            if (atkSlot >= 0 && world.Store.AttackRange[s] <= 0f) continue;
            batch.Add(s);
        }
        IssueBatchOrder(world, batch, OrderType.AttackMove, tx, ty);

        int squadsSent = 0;
        for (int i = 0; i < state.Squads.Count && squadsSent < 2; i++)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            if (sq.Members.Count == 0 || sq.ReissueTimerRw > 20f) continue;
            bool airWing = IsAirWing(world, sq);
            float dx = sq.TargetX - tx, dy = sq.TargetY - ty;
            float dist2 = dx * dx + dy * dy;

            if (sq.IsDefense && !world.Store.IsAlive(sq.TargetUnit) && (airWing || dist2 <= 4800f * 4800f))
            {
                if (CanSquadReach(world, sq, tx, ty))
                {
                    sq.TargetUnit = attacker;
                    sq.TargetX = tx;
                    sq.TargetY = ty;
                    sq.DefendTimerRw = 420f;
                    sq.ReissueTimerRw = 300f;
                    IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, tx, ty);
                    squadsSent++;
                }
            }
            else if (!sq.IsDefense && (!sq.Launched || sq.StagingActive) && sq.Members.Count >= 4 && (airWing || dist2 <= 3200f * 3200f))
            {
                if (CanSquadReach(world, sq, tx, ty))
                {
                    sq.TargetX = tx;
                    sq.TargetY = ty;
                    sq.ReissueTimerRw = 300f;
                    IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, tx, ty);
                    squadsSent++;
                }
            }
        }
    }

    private static void RetreatDamagedTitans(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
    {
        UnitStore store = world.Store;
        Span<int> one = stackalloc int[1];

        for (int i = 0; i < own.DamagedTitans.Count; i++)
        {
            UnitHandle th = own.DamagedTitans[i];
            if (!store.IsAlive(th)) continue;
            int ts = th.Index;
            if (store.Order[ts] == OrderType.Move && store.StuckTimer[ts] < 5f) continue;

            float rx = own.CenterX, ry = own.CenterY;
            float bestD2 = float.MaxValue;
            bool foundSafe = false;

            for (int r = 0; r < own.RepairBayList.Count; r++)
            {
                UnitHandle rb = own.RepairBayList[r];
                if (!store.IsAlive(rb)) continue;
                AetherKingdomBrain.BaseZone? bz = FindContainingBase(state, store.PosX[rb.Index], store.PosY[rb.Index]);
                if (bz != null && bz.UnderAttack) continue;
                float dx = store.PosX[ts] - store.PosX[rb.Index], dy = store.PosY[ts] - store.PosY[rb.Index];
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; rx = store.PosX[rb.Index]; ry = store.PosY[rb.Index]; foundSafe = true; }
            }

            if (!foundSafe)
            {
                for (int b = 0; b < state.BaseZones.Count; b++)
                {
                    AetherKingdomBrain.BaseZone bz = state.BaseZones[b];
                    if (bz.Destroyed || bz.UnderAttack) continue;
                    float d2 = bz.DistSq(store.PosX[ts], store.PosY[ts]);
                    if (d2 < bestD2) { bestD2 = d2; rx = bz.X; ry = bz.Y; foundSafe = true; }
                }
            }

            if (foundSafe && bestD2 > 340f * 340f)
            {
                one[0] = ts;
                world.IssueMoveOrder(one, rx, ry);
            }
        }
    }
}
