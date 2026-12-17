using System;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    internal void DrainPendingFlowRequests(FlowFieldCache? flowCache)
    {
        if (CurrentMap == null || flowCache == null || _pendingFlowReqs.IsEmpty)
            return;

        _pendingFlowSortBuf.Clear();
        while (_pendingFlowReqs.TryDequeue(out int reqSlot))
            _pendingFlowSortBuf.Add(reqSlot);

        if (_pendingFlowSortBuf.Count > 1)
            _pendingFlowSortBuf.Sort();

        _drainClampCache.Clear();
        for (int rIdx = 0; rIdx < _pendingFlowSortBuf.Count; rIdx++)
        {
            int reqSlot = _pendingFlowSortBuf[rIdx];
            if ((uint)reqSlot >= UnitStore.Capacity ||
                (Store.Flags[reqSlot] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                continue;
            MovementType m = Store.MoveType[reqSlot];
            if (m == MovementType.Air || m == MovementType.None) continue;
            PathLayerGrid layer = Pathing.GetLayer(m);
            PathingWorld.EnsureRegionsUpToDate(layer);
            int curTx = Pathing.WorldToTileX(Store.PosX[reqSlot]);
            int curTy = Pathing.WorldToTileY(Store.PosY[reqSlot]);
            int unitRegion = layer.GetRegion(curTx, curTy);
            int goalTx = Pathing.WorldToTileX(Store.TargetX[reqSlot]);
            int goalTy = Pathing.WorldToTileY(Store.TargetY[reqSlot]);
            if (!layer.IsPassable(goalTx, goalTy) || (unitRegion > 0 && layer.GetRegion(goalTx, goalTy) != unitRegion))
            {
                var cKey = ((int)m, unitRegion, goalTx, goalTy);
                if (!_drainClampCache.TryGetValue(cKey, out var resolved))
                {
                    resolved = PathingWorld.TryFindNearestPassableTileInRegion(layer, unitRegion, goalTx, goalTy, 48, out int rx, out int ry)
                        ? (rx, ry) : (goalTx, goalTy);
                    _drainClampCache[cKey] = resolved;
                }
                if (resolved.Rx != goalTx || resolved.Ry != goalTy)
                {
                    goalTx = resolved.Rx;
                    goalTy = resolved.Ry;
                    OrderType rOrd = Store.Order[reqSlot];
                    if (rOrd is not (OrderType.LoadCargo or OrderType.AttackTarget or OrderType.Build or OrderType.Repair or OrderType.Reclaim))
                    {
                        Store.TargetX[reqSlot] = (resolved.Rx + 0.5f) * CurrentMap.TileWidth;
                        Store.TargetY[reqSlot] = (resolved.Ry + 0.5f) * CurrentMap.TileHeight;
                    }
                }
            }
            if (!TryQuantizeFlowGoal(layer, unitRegion, curTx, curTy, goalTx, goalTy, out int ffTx, out int ffTy))
            {
                Store.FlowFieldId[reqSlot] = -1;
                continue;
            }
            bool isUrgent = (Store.Flags[reqSlot] & UnitFlags.Selected) != 0 || Store.TeamId[reqSlot] == 0;
            Store.FlowFieldId[reqSlot] = flowCache.RequestOrGet(m, ffTx, ffTy, waitIfPending: false, highPriority: isUrgent).Id;
        }
        if (flowCache.DeterministicSync && Store.ActiveCount <= 4096)
            flowCache.FlushPending();
    }
}
