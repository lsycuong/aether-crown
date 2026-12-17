using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public readonly record struct QueuedUnitOrder(
    OrderType Order,
    float X,
    float Y,
    int TargetSlot = -1,
    uint TargetGen = 0u,
    ushort BuildTypeId = 0);

public sealed partial class SimWorld
{
    private readonly Dictionary<int, List<QueuedUnitOrder>> _queuedUnitOrders = new();
    private readonly ConcurrentQueue<int> _pendingQueueAdvance = new();
    private readonly List<int> _pendingQueueSortBuf = new(64);

    private void ClearAllOrderQueues()
    {
        _queuedUnitOrders.Clear();
        while (_pendingQueueAdvance.TryDequeue(out _)) { }
    }

    public void ClearUnitOrderQueue(int slot)
    {
        _queuedUnitOrders.Remove(slot);
        if ((uint)slot < UnitStore.Capacity)
            Store.Flags[slot] &= ~UnitFlags.HasQueuedWaypoint;
    }

    public IReadOnlyList<QueuedUnitOrder>? GetQueuedOrders(int slot)
        => _queuedUnitOrders.TryGetValue(slot, out var list) && list.Count > 0 ? list : null;

    public void ExportQueuedOrders(System.IO.BinaryWriter bw, System.Collections.Generic.Dictionary<int, int> slotToIdx)
    {
        bw.Write(_queuedUnitOrders.Count);
        foreach (var kv in _queuedUnitOrders)
        {
            bw.Write(slotToIdx.TryGetValue(kv.Key, out int idx) ? idx : -1);
            bw.Write(kv.Value.Count);
            foreach (var q in kv.Value)
            {
                bw.Write((byte)q.Order);
                bw.Write(q.X);
                bw.Write(q.Y);
                bw.Write(q.TargetSlot >= 0 && slotToIdx.TryGetValue(q.TargetSlot, out int tIdx) ? tIdx : -1);
                bw.Write(q.BuildTypeId);
            }
        }
    }

    public void ImportQueuedOrders(System.IO.BinaryReader br, UnitHandle[] spawnedHandles)
    {
        _queuedUnitOrders.Clear();
        int qSlots = br.ReadInt32();
        for (int i = 0; i < qSlots; i++)
        {
            int unitIdx = br.ReadInt32();
            int len = br.ReadInt32();
            var list = new List<QueuedUnitOrder>(Math.Max(1, len));
            for (int k = 0; k < len; k++)
            {
                var ord = (OrderType)br.ReadByte();
                float x = br.ReadSingle();
                float y = br.ReadSingle();
                int tgtIdx = br.ReadInt32();
                ushort bType = br.ReadUInt16();
                UnitHandle tgt = (uint)tgtIdx < (uint)spawnedHandles.Length ? spawnedHandles[tgtIdx] : UnitHandle.Invalid;
                list.Add(new QueuedUnitOrder(ord, x, y, tgt.IsValid ? tgt.Index : -1, tgt.IsValid ? tgt.Generation : 0u, bType));
            }
            if ((uint)unitIdx < (uint)spawnedHandles.Length && spawnedHandles[unitIdx].IsValid && list.Count > 0)
            {
                int s = spawnedHandles[unitIdx].Index;
                _queuedUnitOrders[s] = list;
                Store.Flags[s] |= UnitFlags.HasQueuedWaypoint;
            }
        }
    }

    public int[] CollectSelectedSlots()
    {
        var list = new List<int>(1024);
        int count = Store.ActiveCount;
        for (int i = 0; i < count; i++)
        {
            int s = Store.ActiveIndices[i];
            if ((Store.Flags[s] & UnitFlags.Selected) != 0)
                list.Add(s);
        }
        return list.ToArray();
    }

    public int EnqueueWaypointOrderSelected(OrderType order, float destX, float destY, int targetSlot = -1, uint targetGen = 0u, ushort buildTypeId = 0)
        => EnqueueWaypointOrder(CollectSelectedSlots(), order, destX, destY, targetSlot, targetGen, buildTypeId);

    public int EnqueueWaypointOrder(
        ReadOnlySpan<int> slots,
        OrderType order,
        float destX,
        float destY,
        int targetSlot = -1,
        uint targetGen = 0u,
        ushort buildTypeId = 0)
    {
        if (CurrentMap == null || slots.Length == 0) return 0;
        destX = Math.Clamp(destX, CurrentMap.TileWidth, CurrentMap.WorldWidth - CurrentMap.TileWidth);
        destY = Math.Clamp(destY, CurrentMap.TileHeight, CurrentMap.WorldHeight - CurrentMap.TileHeight);

        int count = 0;
        var immediateSlots = new List<int>(slots.Length);
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0) continue;

            OrderType cur = Store.Order[s];
            if (cur == OrderType.None || cur == OrderType.Stop || cur == OrderType.HoldPosition)
            {
                immediateSlots.Add(s);
            }
            else
            {
                if (!_queuedUnitOrders.TryGetValue(s, out var q))
                {
                    q = new List<QueuedUnitOrder>(4);
                    _queuedUnitOrders[s] = q;
                }
                q.Add(new QueuedUnitOrder(order, destX, destY, targetSlot, targetGen, buildTypeId));
                if (q.Count == 1)
                {
                    Store.WaypointX[s] = destX;
                    Store.WaypointY[s] = destY;
                }
                Store.Flags[s] |= UnitFlags.HasQueuedWaypoint;
                count++;
            }
        }

        if (immediateSlots.Count > 0)
        {
            int[] arr = immediateSlots.ToArray();
            if (order == OrderType.AttackMove) count += IssueAttackMoveOrder(arr, destX, destY);
            else if (order == OrderType.Patrol) count += IssuePatrolOrder(arr, destX, destY);
            else if (order == OrderType.Build && targetSlot >= 0)
                count += IssueAssistBuildOrRepairOrder(arr, new UnitHandle(targetSlot, targetGen));
            else count += IssueMoveOrder(arr, destX, destY);
        }
        return count;
    }

    public bool TryPopNextQueuedOrder(int s)
    {
        if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0)
            return false;
        if (!_queuedUnitOrders.TryGetValue(s, out var q) || q.Count == 0)
        {
            Store.Flags[s] &= ~UnitFlags.HasQueuedWaypoint;
            return false;
        }

        while (q.Count > 0)
        {
            QueuedUnitOrder next = q[0];
            q.RemoveAt(0);
            if (q.Count > 0)
            {
                Store.WaypointX[s] = q[0].X;
                Store.WaypointY[s] = q[0].Y;
                Store.Flags[s] |= UnitFlags.HasQueuedWaypoint;
            }
            else
            {
                Store.Flags[s] &= ~UnitFlags.HasQueuedWaypoint;
            }

            Span<int> one = stackalloc int[1] { s };
            if (next.Order == OrderType.Build || next.Order == OrderType.Repair)
            {
                var th = new UnitHandle(next.TargetSlot, next.TargetGen);
                if (!Store.IsAlive(th)) continue;
                if (next.Order == OrderType.Build && (Store.Flags[th.Index] & UnitFlags.UnderConstruction) == 0) continue;
                IssueAssistBuildOrRepairOrderInternal(one, th, clearQueue: false);
                PreserveQueueAfterInternalIssue(s, q);
                return true;
            }
            if (next.Order == OrderType.Reclaim)
            {
                var th = new UnitHandle(next.TargetSlot, next.TargetGen);
                if (th.IsValid && Store.IsAlive(th))
                {
                    IssueReclaimUnitOrder(one, th);
                    PreserveQueueAfterInternalIssue(s, q);
                    return true;
                }
                continue;
            }
            if (next.Order == OrderType.LoadCargo)
            {
                var th = new UnitHandle(next.TargetSlot, next.TargetGen);
                if (!Store.IsAlive(th)) continue;
                IssueLoadIntoTransportOrder(one, th);
                PreserveQueueAfterInternalIssue(s, q);
                return true;
            }
            if (next.Order == OrderType.AttackTarget)
            {
                var th = new UnitHandle(next.TargetSlot, next.TargetGen);
                if (!Store.IsAlive(th)) continue;
                IssueAttackTargetOrder(one, th);
                PreserveQueueAfterInternalIssue(s, q);
                return true;
            }

            OrderType moveOrd = next.Order is OrderType.AttackMove or OrderType.Patrol ? next.Order : OrderType.Move;
            IssueOrder(one, moveOrd, next.X, next.Y, waitForFlowField: false, clearQueue: false);
            PreserveQueueAfterInternalIssue(s, q);
            return true;
        }

        _queuedUnitOrders.Remove(s);
        Store.Order[s] = OrderType.None;
        Store.Flags[s] &= ~(UnitFlags.AttackMove | UnitFlags.Patrol | UnitFlags.HasQueuedWaypoint);
        return false;
    }

    private void PreserveQueueAfterInternalIssue(int s, List<QueuedUnitOrder> q)
    {
        if (q.Count > 0)
        {
            _queuedUnitOrders[s] = q;
            Store.WaypointX[s] = q[0].X;
            Store.WaypointY[s] = q[0].Y;
            Store.Flags[s] |= UnitFlags.HasQueuedWaypoint;
        }
        else
        {
            _queuedUnitOrders.Remove(s);
            Store.Flags[s] &= ~UnitFlags.HasQueuedWaypoint;
        }
    }

    private void IssueAssistBuildOrRepairOrderInternal(ReadOnlySpan<int> builderSlots, UnitHandle target, bool clearQueue)
    {
        if (CurrentMap == null || !Store.IsAlive(target) || builderSlots.Length == 0) return;
        bool isUnderConst = (Store.Flags[target.Index] & UnitFlags.UnderConstruction) != 0;
        OrderType ord = isUnderConst ? OrderType.Build : OrderType.Repair;
        float destX = Store.PosX[target.Index], destY = Store.PosY[target.Index];
        IssueOrder(builderSlots, ord, destX, destY, false, clearQueue);
        for (int i = 0; i < builderSlots.Length; i++)
        {
            int s = builderSlots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & (UnitFlags.Active | UnitFlags.Builder)) != (UnitFlags.Active | UnitFlags.Builder)) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0 || s == target.Index) continue;
            Economy.ClearBuilderTileReclaim(s);
            Store.TargetSlot[s] = target.Index;
            Store.TargetGen[s] = target.Generation;
            Store.TargetX[s] = destX;
            Store.TargetY[s] = destY;
        }
    }

    private void DrainPendingQueueAdvances()
    {
        if (_pendingQueueAdvance.IsEmpty) return;

        _pendingQueueSortBuf.Clear();
        while (_pendingQueueAdvance.TryDequeue(out int s))
            _pendingQueueSortBuf.Add(s);

        if (_pendingQueueSortBuf.Count > 1)
            _pendingQueueSortBuf.Sort();

        for (int i = 0; i < _pendingQueueSortBuf.Count; i++)
        {
            int s = _pendingQueueSortBuf[i];
            if (!TryPopNextQueuedOrder(s))
            {
                if ((uint)s < UnitStore.Capacity && (Store.Flags[s] & UnitFlags.Active) != 0)
                {
                    Store.Order[s] = OrderType.None;
                    Store.Flags[s] &= ~(UnitFlags.AttackMove | UnitFlags.HasQueuedWaypoint);
                }
            }
        }
    }

    public int SelectUnitsInWorldRectEx(
        float minX, float minY, float maxX, float maxY,
        bool additive = false,
        bool toggleOnClick = false,
        bool smartSelection = false,
        bool isBoxDrag = false,
        int restrictTeamId = -99,
        int restrictAllianceId = -99)
    {
        if (minX > maxX) (minX, maxX) = (maxX, minX);
        if (minY > maxY) (minY, maxY) = (maxY, minY);

        int count = Store.ActiveCount;
        bool AllowsTeam(int tId)
        {
            if (restrictAllianceId != -99) return Economy.GetTeam(tId).Alliance == restrictAllianceId;
            if (restrictTeamId != -99) return tId == restrictTeamId;
            return true;
        }

        if (!additive)
            for (int i = 0; i < count; i++) Store.Flags[Store.ActiveIndices[i]] &= ~UnitFlags.Selected;

        bool preferCombatOnly = false;
        if (smartSelection && isBoxDrag)
        {
            for (int i = 0; i < count; i++)
            {
                int s = Store.ActiveIndices[i];
                if (!AllowsTeam(Store.TeamId[s])) continue;
                UnitFlags f = Store.Flags[s];
                if ((f & (UnitFlags.Building | UnitFlags.CarriedInTransport)) != 0) continue;
                float x = Store.PosX[s], y = Store.PosY[s];
                if (x < minX || x > maxX || y < minY || y > maxY) continue;
                bool isWorkerBuilder = (f & UnitFlags.Builder) != 0 && Store.AttackRange[s] <= 48f;
                if (!isWorkerBuilder) { preferCombatOnly = true; break; }
            }
        }

        int selected = 0;
        for (int i = 0; i < count; i++)
        {
            int s = Store.ActiveIndices[i];
            if (!AllowsTeam(Store.TeamId[s])) continue;
            UnitFlags f = Store.Flags[s];
            if ((f & (UnitFlags.Building | UnitFlags.CarriedInTransport)) != 0) continue;
            float x = Store.PosX[s], y = Store.PosY[s];
            if (x < minX || x > maxX || y < minY || y > maxY) continue;
            if (preferCombatOnly && (f & UnitFlags.Builder) != 0 && Store.AttackRange[s] <= 48f) continue;

            if (toggleOnClick && additive && !isBoxDrag && (f & UnitFlags.Selected) != 0)
                Store.Flags[s] &= ~UnitFlags.Selected;
            else
            {
                Store.Flags[s] |= UnitFlags.Selected;
                selected++;
            }
        }

        if (selected == 0 && !isBoxDrag && (maxX - minX) <= 44f && (maxY - minY) <= 44f)
        {
            float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f;
            for (int i = 0; i < count; i++)
            {
                int s = Store.ActiveIndices[i];
                if (!AllowsTeam(Store.TeamId[s]) || (Store.Flags[s] & UnitFlags.Building) == 0) continue;
                float dx = Store.PosX[s] - cx, dy = Store.PosY[s] - cy;
                float r = Store.Radius[s] + 8f;
                if (dx * dx + dy * dy <= r * r)
                {
                    if (toggleOnClick && additive && (Store.Flags[s] & UnitFlags.Selected) != 0)
                        Store.Flags[s] &= ~UnitFlags.Selected;
                    else
                    {
                        Store.Flags[s] |= UnitFlags.Selected;
                        return 1;
                    }
                    return 0;
                }
            }
        }

        return selected;
    }

    public int SelectUnitsOfType(
        ushort typeId,
        int restrictTeamId = -99,
        int restrictAllianceId = -99,
        bool additive = false,
        bool clampToRect = false,
        float minX = 0f, float minY = 0f, float maxX = 0f, float maxY = 0f)
    {
        int count = Store.ActiveCount;
        int selected = 0;
        for (int i = 0; i < count; i++)
        {
            int s = Store.ActiveIndices[i];
            if (!additive) Store.Flags[s] &= ~UnitFlags.Selected;
            if ((Store.Flags[s] & (UnitFlags.Dead | UnitFlags.CarriedInTransport)) != 0) continue;
            if (Store.TypeId[s] != typeId) continue;

            int tId = Store.TeamId[s];
            if (restrictAllianceId != -99 && Economy.GetTeam(tId).Alliance != restrictAllianceId) continue;
            if (restrictTeamId != -99 && tId != restrictTeamId) continue;

            if (clampToRect)
            {
                float x = Store.PosX[s], y = Store.PosY[s];
                if (x < minX || x > maxX || y < minY || y > maxY) continue;
            }
            Store.Flags[s] |= UnitFlags.Selected;
            selected++;
        }
        return selected;
    }

    public void SurrenderTeam(int teamId)
    {
        TeamState ts = Economy.GetTeam(teamId);
        ts.Defeated = true;
        ts.IsSpectator = true;
        ts.AiDisabled = true;
        ClearTeamUnits(teamId, keepCommandCenter: false);
        Triggers.NotifyTeamDefeated(this, teamId);
    }

    internal void HandleArrivalTransition(
        int s,
        OrderType ord,
        bool isBuildOrder,
        bool isAir,
        MovementType moveType,
        UnitFlags flags,
        float txWorld,
        float tyWorld)
    {
        if (!isBuildOrder && (ord == OrderType.Move || ord == OrderType.AttackMove))
        {
            if ((flags & UnitFlags.HasQueuedWaypoint) != 0)
            {
                Store.Flags[s] = flags & ~UnitFlags.HasQueuedWaypoint;
                Store.Order[s] = OrderType.None;
                _pendingQueueAdvance.Enqueue(s);
            }
            else
            {
                Store.Order[s] = OrderType.None;
                Store.FlowFieldId[s] = -1;
                Store.Flags[s] &= ~UnitFlags.AttackMove;
            }
        }
        else if (ord == OrderType.Patrol)
        {
            float prevStartX = Store.PatrolStartX[s];
            float prevStartY = Store.PatrolStartY[s];
            Store.PatrolStartX[s] = txWorld;
            Store.PatrolStartY[s] = tyWorld;
            Store.TargetX[s] = prevStartX;
            Store.TargetY[s] = prevStartY;
            Store.Flags[s] = flags ^ UnitFlags.PatrolReturning;
            Store.FlowFieldId[s] = -1;
            if (!isAir && moveType != MovementType.None)
                _pendingFlowReqs.Enqueue(s);
        }
    }

    public void ExportRecentSingleTargets(System.IO.BinaryWriter bw, System.Collections.Generic.Dictionary<int, int> slotToIdx)
    {
        bw.Write(_recentSingleWriteIdx);
        int limit = Math.Min(_recentSingleWriteIdx, RecentSingleTargetCapacity);
        for (int k = 0; k < limit; k++)
        {
            int s = _recentSingleSlots[k];
            bool valid = (uint)s < UnitStore.Capacity && Store.Gen[s] == _recentSingleGens[k] && slotToIdx.ContainsKey(s);
            bw.Write(valid ? slotToIdx[s] : -1);
            bw.Write(_recentSingleX[k]);
            bw.Write(_recentSingleY[k]);
        }
    }

    public void ImportRecentSingleTargets(System.IO.BinaryReader br, UnitHandle[] spawnedHandles)
    {
        _recentSingleWriteIdx = Math.Max(0, br.ReadInt32());
        Array.Clear(_recentSingleSlots);
        Array.Clear(_recentSingleGens);
        int limit = Math.Min(_recentSingleWriteIdx, RecentSingleTargetCapacity);
        for (int k = 0; k < limit; k++)
        {
            int idx = br.ReadInt32();
            float rx = br.ReadSingle();
            float ry = br.ReadSingle();
            if ((uint)idx < (uint)spawnedHandles.Length && spawnedHandles[idx].IsValid)
            {
                _recentSingleSlots[k] = spawnedHandles[idx].Index;
                _recentSingleGens[k] = spawnedHandles[idx].Generation;
                _recentSingleX[k] = rx;
                _recentSingleY[k] = ry;
            }
            else
            {
                _recentSingleSlots[k] = -1;
            }
        }
    }
}
