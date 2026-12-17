using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static void ManageCargoTransportsAndFortresses(
        SimWorld world,
        int teamId,
        WWIntel.TeamSnapshot own,
        WWIntel intel,
        AetherKingdomBrain.TeamState state)
    {
        if (world.Registry == null) return;
        UnitStore store = world.Store;
        Span<int> one = stackalloc int[1];

        // 1. Ensure experimental warships (e.g., Flying Fortress) are never hijacked as passive transports
        //    and unload any accidental passengers onto passable land.
        for (int i = 0; i < own.LoadedTransports.Count; i++)
        {
            UnitHandle tr = own.LoadedTransports[i];
            if (!store.IsAlive(tr)) continue;
            int ts = tr.Index;
            RwUnitDef? def = world.Registry.GetUnitById(store.TypeId[ts]);
            if (def == null || (!def.Core.IsExperimental && def.Core.Price < 12000f)) continue;
            if ((store.Flags[ts] & UnitFlags.CarriedInTransport) != 0) continue;
            if (world.Pathing.IsWorldPassable(store.PosX[ts], store.PosY[ts], MovementType.Land))
                world.Economy.UnloadAllCargo(world, world.Registry, tr, store.PosX[ts], store.PosY[ts]);
        }

        if (own.TransportsList.Count == 0) return;

        bool hasTarget = TryPickStrategicTarget(world, teamId, own, intel, MovementType.Air, out float enemyX, out float enemyY);
        var inSquad = BuildInSquadSet(world, state);

        for (int i = 0; i < own.TransportsList.Count; i++)
        {
            UnitHandle tr = own.TransportsList[i];
            if (!store.IsAlive(tr)) continue;
            int ts = tr.Index;
            if ((store.Flags[ts] & UnitFlags.UnderConstruction) != 0) continue;

            int cargo = world.Economy.GetCargoCount(ts);
            MovementType tMove = store.MoveType[ts];
            float tx = store.PosX[ts], ty = store.PosY[ts];

            if (cargo == 0)
            {
                state.TransportDrops.Remove(ts);
                // Prefer boarding units waiting in an AmphibiousCrossing squad first, else nearby idle land-locked units
                bool loadedAny = TryBoardWaitingCrossingSquads(world, state, tr, ts, tMove);
                if (!loadedAny && !state.LandConnectedToEnemy)
                {
                    TryBoardIdleLandUnits(world, own, inSquad, tr, ts, tMove, tx, ty);
                }
                continue;
            }

            if (!hasTarget) continue;

            // Loaded transport: assign LandingShore drop target and fly there before unloading
            bool hasDrop = state.TransportDrops.TryGetValue(ts, out var drop);
            if (!hasDrop)
            {
                if (!intel.TryFindLandingShore(world, tx, ty, enemyX, enemyY, requireWaterFromOrigin: tMove != MovementType.Air, out float sx, out float sy, teamId))
                {
                    sx = enemyX;
                    sy = enemyY;
                    if (tMove != MovementType.Air)
                    {
                        PathLayerGrid layer = world.Pathing.GetLayer(tMove);
                        int etx = world.Pathing.WorldToTileX(enemyX), ety = world.Pathing.WorldToTileY(enemyY);
                        if (PathingWorld.TryFindNearestPassableTile(layer, etx, ety, 24, out int px, out int py))
                        {
                            sx = world.Pathing.TileToWorldCenterX(px);
                            sy = world.Pathing.TileToWorldCenterY(py);
                        }
                    }
                }
                drop = (sx, sy);
                state.TransportDrops[ts] = drop;
                one[0] = ts;
                world.IssueMoveOrder(one, drop.X, drop.Y);
                continue;
            }

            float ddx = drop.X - tx, ddy = drop.Y - ty;
            bool nearDrop = ddx * ddx + ddy * ddy <= 220f * 220f;
            bool arrivedIdle = store.Order[ts] == OrderType.None && nearDrop;
            bool underFire = store.LastDamagedTick[ts] >= 0 && (world.TickNumber - store.LastDamagedTick[ts]) <= 45;

            if (nearDrop || arrivedIdle || underFire)
            {
                int dropped = world.Economy.UnloadAllCargo(world, world.Registry, tr, tx, ty);
                if (dropped > 0)
                {
                    state.TransportDrops.Remove(ts);
                    one[0] = ts;
                    world.IssueMoveOrder(one, own.CenterX, own.CenterY);
                    continue;
                }
            }

            if (store.Order[ts] != OrderType.Move)
            {
                one[0] = ts;
                world.IssueMoveOrder(one, drop.X, drop.Y);
            }
        }
    }

    private static bool TryBoardWaitingCrossingSquads(
        SimWorld world, AetherKingdomBrain.TeamState state, UnitHandle tr, int ts, MovementType tMove)
    {
        UnitStore store = world.Store;
        RwUnitDef? trDef = world.Registry?.GetUnitById(store.TypeId[ts]);
        int maxSlots = trDef?.Core.MaxTransportingUnits ?? 4;
        float tx = store.PosX[ts], ty = store.PosY[ts];
        Span<int> one = stackalloc int[1];
        bool foundPassenger = false;
        var boardBatch = new List<int>(maxSlots);

        for (int sIdx = 0; sIdx < state.Squads.Count; sIdx++)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[sIdx];
            if (sq.State != AetherKingdomBrain.SquadState.AmphibiousCrossing) continue;
            for (int m = 0; m < sq.Members.Count; m++)
            {
                UnitHandle mh = sq.Members[m];
                if (!store.IsAlive(mh)) continue;
                int cs = mh.Index;
                if ((store.Flags[cs] & UnitFlags.CarriedInTransport) != 0) continue;
                if (store.MoveType[cs] != MovementType.Land) continue;

                float dx = store.PosX[cs] - tx, dy = store.PosY[cs] - ty;
                if (dx * dx + dy * dy <= 140f * 140f)
                {
                    if (world.Economy.TryLoadIntoTransport(world, world.Registry!, mh, tr))
                        foundPassenger = true;
                }
                else if (boardBatch.Count < maxSlots &&
                         (tMove == MovementType.Air || WWMapBridge.CanReachSafe(world.Pathing, tx, ty, store.PosX[cs], store.PosY[cs], tMove, 12)))
                {
                    boardBatch.Add(cs);
                    foundPassenger = true;
                }
            }

            if (boardBatch.Count > 0)
            {
                world.IssueLoadIntoTransportOrder(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(boardBatch), tr);
                if (store.Order[ts] == OrderType.None)
                {
                    int first = boardBatch[0];
                    one[0] = ts;
                    world.IssueMoveOrder(one, store.PosX[first], store.PosY[first]);
                }
                return true;
            }
        }
        return foundPassenger;
    }

    private static void TryBoardIdleLandUnits(
        SimWorld world, WWIntel.TeamSnapshot own, HashSet<int> inSquad,
        UnitHandle tr, int ts, MovementType tMove, float tx, float ty)
    {
        UnitStore store = world.Store;
        var boardBatch = new List<int>(6);
        int nearestWaiting = -1;
        float nearestWaitD2 = float.MaxValue;

        for (int c = 0; c < own.CombatUnits.Count; c++)
        {
            UnitHandle ch = own.CombatUnits[c];
            if (!store.IsAlive(ch)) continue;
            int cs = ch.Index;
            if (store.MoveType[cs] != MovementType.Land) continue;
            if ((store.Flags[cs] & UnitFlags.CarriedInTransport) != 0) continue;
            if (inSquad.Contains(cs)) continue;

            float dx = store.PosX[cs] - tx, dy = store.PosY[cs] - ty;
            float d2 = dx * dx + dy * dy;
            if (d2 <= 140f * 140f)
            {
                world.Economy.TryLoadIntoTransport(world, world.Registry!, ch, tr);
            }
            else if (store.Order[cs] == OrderType.None && d2 <= 800f * 800f)
            {
                boardBatch.Add(cs);
            }
            else if (store.Order[cs] == OrderType.None && d2 < nearestWaitD2)
            {
                nearestWaitD2 = d2;
                nearestWaiting = cs;
            }
        }

        if (boardBatch.Count > 0)
            world.IssueLoadIntoTransportOrder(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(boardBatch), tr);
        else if (nearestWaiting >= 0 && store.Order[ts] == OrderType.None && tMove == MovementType.Air)
        {
            Span<int> one = stackalloc int[1];
            one[0] = ts;
            world.IssueMoveOrder(one, store.PosX[nearestWaiting], store.PosY[nearestWaiting]);
        }
    }

    private static void StepAmphibiousCrossingSquad(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId, AetherKingdomBrain.AiSquad sq)
    {
        UnitStore store = world.Store;
        int carriedCount = 0;
        var freeSlots = new List<int>(sq.Members.Count);
        for (int i = 0; i < sq.Members.Count; i++)
        {
            UnitHandle mh = sq.Members[i];
            if (!store.IsAlive(mh)) continue;
            if ((store.Flags[mh.Index] & UnitFlags.CarriedInTransport) != 0) carriedCount++;
            else freeSlots.Add(mh.Index);
        }

        // Once unloaded near enemy shore (or no transports remain), resume Attacking / Defending
        if (carriedCount == 0 && sq.TransportDispatched)
        {
            sq.TransportDispatched = false;
            UnitHandle tgt = PickTargetForSquad(world, intel, own, state, teamId, sq);
            if (store.IsAlive(tgt))
            {
                sq.State = AetherKingdomBrain.SquadState.Attacking;
                sq.TargetUnit = tgt;
                sq.TargetX = store.PosX[tgt.Index];
                sq.TargetY = store.PosY[tgt.Index];
                sq.ReissueTimerRw = 480f;
                IssueBatchOrder(world, freeSlots, OrderType.AttackMove, sq.TargetX, sq.TargetY);
                return;
            }
        }

        if (carriedCount > 0) sq.TransportDispatched = true;

        if (own.TransportsList.Count == 0 || sq.ActiveAgeRw > 900f)
        {
            // No transport available or crossing timed out: transition to perimeter defense instead of stalling
            sq.State = AetherKingdomBrain.SquadState.Defending;
            sq.IsDefense = true;
            sq.TargetX = sq.StagingX;
            sq.TargetY = sq.StagingY;
            IssueBatchOrder(world, freeSlots, OrderType.AttackMove, sq.StagingX, sq.StagingY);
        }
    }
}
