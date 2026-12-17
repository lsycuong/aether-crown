using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private const int RecentSingleTargetCapacity = 512;
    private readonly int[] _recentSingleSlots = new int[RecentSingleTargetCapacity];
    private readonly uint[] _recentSingleGens = new uint[RecentSingleTargetCapacity];
    private readonly float[] _recentSingleX = new float[RecentSingleTargetCapacity];
    private readonly float[] _recentSingleY = new float[RecentSingleTargetCapacity];
    private int _recentSingleWriteIdx;
    private readonly Dictionary<long, (int GoalTx, int GoalTy, int FlowFieldId)> _tempRegionFlowMap = new(32);

    public int IssueMoveOrderSelected(float destX, float destY, bool waitForFlowField = false)
    {
        int[] sel = CollectSelectedSlots();
        int assigned = IssueOrder(sel, OrderType.Move, destX, destY, waitForFlowField, highPriorityFlow: true);
        if (assigned > 0)
        {
            Commanders.ApplyManualLock(Store, sel);
            if (Registry != null)
                for (int i = 0; i < sel.Length; i++)
                    Economy.DispatchEvent(this, Registry, sel[i], Units.ActionEventType.NewWaypointGivenByPlayer);
        }
        return assigned;
    }

    public int IssueAttackMoveOrderSelected(float destX, float destY, bool waitForFlowField = false)
    {
        int[] sel = CollectSelectedSlots();
        int assigned = IssueOrder(sel, OrderType.AttackMove, destX, destY, waitForFlowField, highPriorityFlow: true);
        if (assigned > 0)
        {
            Commanders.ApplyManualLock(Store, sel);
            if (Registry != null)
                for (int i = 0; i < sel.Length; i++)
                    Economy.DispatchEvent(this, Registry, sel[i], Units.ActionEventType.NewWaypointGivenByPlayer);
        }
        return assigned;
    }

    public int IssuePatrolOrderSelected(float destX, float destY, bool waitForFlowField = false)
    {
        int[] sel = CollectSelectedSlots();
        int assigned = IssueOrder(sel, OrderType.Patrol, destX, destY, waitForFlowField, highPriorityFlow: true);
        if (assigned > 0) Commanders.ApplyManualLock(Store, sel);
        return assigned;
    }

    public int IssueHoldPositionSelected()
    {
        int[] sel = CollectSelectedSlots();
        int assigned = IssueHoldPositionOrder(sel);
        if (assigned > 0) Commanders.ApplyManualLock(Store, sel);
        return assigned;
    }

    public int IssueStopOrderSelected()
    {
        int[] sel = CollectSelectedSlots();
        int assigned = IssueStopOrder(sel);
        if (assigned > 0) Commanders.ApplyManualLock(Store, sel);
        return assigned;
    }

    public int IssueMoveOrderAll(float destX, float destY, bool waitForFlowField = false)
    {
        int count = Store.ActiveCount;
        var slots = new int[count];
        Array.Copy(Store.ActiveIndices, slots, count);
        return IssueMoveOrder(slots, destX, destY, waitForFlowField);
    }

    public int IssueMoveOrder(ReadOnlySpan<int> slots, float destX, float destY, bool waitForFlowField = false)
        => IssueOrder(slots, OrderType.Move, destX, destY, waitForFlowField);

    public int IssueAttackMoveOrder(ReadOnlySpan<int> slots, float destX, float destY, bool waitForFlowField = false)
        => IssueOrder(slots, OrderType.AttackMove, destX, destY, waitForFlowField);

    public int IssuePatrolOrder(ReadOnlySpan<int> slots, float destX, float destY, bool waitForFlowField = false)
        => IssueOrder(slots, OrderType.Patrol, destX, destY, waitForFlowField);

    public int IssueGuardOrder(ReadOnlySpan<int> slots, UnitHandle target, float destX, float destY, bool waitForFlowField = false)
    {
        if (CurrentMap == null || slots.Length == 0) return 0;
        bool hasTarget = Store.IsAlive(target);
        float gx = hasTarget ? Store.PosX[target.Index] : destX;
        float gy = hasTarget ? Store.PosY[target.Index] : destY;
        int assigned = IssueOrder(slots, OrderType.Guard, gx, gy, waitForFlowField);
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0) continue;
            if (hasTarget && s != target.Index)
            {
                Store.TargetSlot[s] = target.Index;
                Store.TargetGen[s] = target.Generation;
                Store.WaypointX[s] = gx;
                Store.WaypointY[s] = gy;
            }
            else
            {
                Store.TargetSlot[s] = -1;
                Store.TargetGen[s] = 0u;
            }
        }
        return assigned;
    }

    public int IssueAttackTargetOrder(ReadOnlySpan<int> slots, UnitHandle target, bool waitForFlowField = false)
    {
        if (CurrentMap == null || !Store.IsAlive(target) || slots.Length == 0)
            return 0;

        float destX = Store.PosX[target.Index];
        float destY = Store.PosY[target.Index];
        int assigned = IssueOrder(slots, OrderType.AttackTarget, destX, destY, waitForFlowField);
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0) continue;
            Store.TargetSlot[s] = target.Index;
            Store.TargetGen[s] = target.Generation;
            Store.WaypointX[s] = destX;
            Store.WaypointY[s] = destY;
        }
        return assigned;
    }

    public int IssueLoadIntoTransportOrder(ReadOnlySpan<int> slots, UnitHandle transport, bool waitForFlowField = false)
    {
        if (CurrentMap == null || !Store.IsAlive(transport) || slots.Length == 0)
            return 0;

        float destX = Store.PosX[transport.Index];
        float destY = Store.PosY[transport.Index];
        int assigned = IssueOrder(slots, OrderType.LoadCargo, destX, destY, waitForFlowField);
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0 || s == transport.Index) continue;
            Store.TargetSlot[s] = transport.Index;
            Store.TargetGen[s] = transport.Generation;
            Store.WaypointX[s] = destX;
            Store.WaypointY[s] = destY;
        }
        return assigned;
    }

    public int IssueAssistBuildOrRepairOrder(ReadOnlySpan<int> builderSlots, UnitHandle target, bool waitForFlowField = false)
    {
        if (CurrentMap == null || !Store.IsAlive(target) || builderSlots.Length == 0)
            return 0;

        bool isUnderConst = (Store.Flags[target.Index] & UnitFlags.UnderConstruction) != 0;
        OrderType ord = isUnderConst ? OrderType.Build : OrderType.Repair;
        float destX = Store.PosX[target.Index];
        float destY = Store.PosY[target.Index];
        int assigned = IssueOrder(builderSlots, ord, destX, destY, waitForFlowField);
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
        return assigned;
    }

    public int IssueReclaimUnitOrder(ReadOnlySpan<int> builderSlots, UnitHandle target, bool waitForFlowField = false)
    {
        if (CurrentMap == null || !Store.IsAlive(target) || builderSlots.Length == 0)
            return 0;

        float destX = Store.PosX[target.Index];
        float destY = Store.PosY[target.Index];
        int assigned = 0;
        Span<int> one = stackalloc int[1];
        for (int i = 0; i < builderSlots.Length; i++)
        {
            int s = builderSlots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & (UnitFlags.Active | UnitFlags.Builder)) != (UnitFlags.Active | UnitFlags.Builder)) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0 || s == target.Index) continue;

            one[0] = s;
            if (IssueOrder(one, OrderType.Reclaim, destX, destY, waitForFlowField) > 0)
            {
                Economy.ClearBuilderTileReclaim(s);
                Store.TargetSlot[s] = target.Index;
                Store.TargetGen[s] = target.Generation;
                Store.TargetX[s] = destX;
                Store.TargetY[s] = destY;
                assigned++;
            }
        }
        return assigned;
    }

    public int IssueReclaimTileOrder(ReadOnlySpan<int> builderSlots, int tileX, int tileY, bool waitForFlowField = false)
    {
        if (CurrentMap == null || builderSlots.Length == 0 || !EconomyAndBuildSystem.IsReclaimableTile(CurrentMap, tileX, tileY))
            return 0;

        float destX = Pathing.TileToWorldCenterX(tileX);
        float destY = Pathing.TileToWorldCenterY(tileY);
        int assigned = 0;
        Span<int> one = stackalloc int[1];
        for (int i = 0; i < builderSlots.Length; i++)
        {
            int s = builderSlots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & (UnitFlags.Active | UnitFlags.Builder)) != (UnitFlags.Active | UnitFlags.Builder)) continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0) continue;

            one[0] = s;
            if (IssueOrder(one, OrderType.Reclaim, destX, destY, waitForFlowField) > 0)
            {
                Store.TargetSlot[s] = -1;
                Store.TargetGen[s] = 0u;
                Store.TargetX[s] = destX;
                Store.TargetY[s] = destY;
                Economy.AssignBuilderTileReclaim(s, tileX, tileY);
                assigned++;
            }
        }
        return assigned;
    }

    public int IssueHoldPositionOrder(ReadOnlySpan<int> slots)
    {
        int assigned = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0 || (Store.Flags[s] & UnitFlags.Building) != 0) continue;

            Store.Order[s] = OrderType.HoldPosition;
            ClearUnitCombatAndTask(s, stopVelocity: true);
            Store.Flags[s] = (Store.Flags[s] & ~(UnitFlags.Moving | UnitFlags.AttackMove | UnitFlags.Patrol | UnitFlags.PatrolReturning | UnitFlags.Reversing | UnitFlags.HasQueuedWaypoint)) | UnitFlags.Holding;
            Store.CurrentThrottle[s] = 0f;
            Store.TurnVel[s] = 0f;
            Store.FlowFieldId[s] = -1;
            Store.StuckTimer[s] = 0f;
            Store.DetourTimer[s] = 0f;
            Store.FlankSide[s] = 0;
            Store.FlankTimer[s] = 0f;
            assigned++;
        }
        return assigned;
    }

    public int IssueStopOrder(ReadOnlySpan<int> slots)
    {
        int assigned = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0 || (Store.Flags[s] & UnitFlags.Building) != 0) continue;

            Store.Order[s] = OrderType.Stop;
            ClearUnitCombatAndTask(s, stopVelocity: true);
            Store.FlowFieldId[s] = -1;
            Store.StuckTimer[s] = 0f;
            Store.DetourTimer[s] = 0f;
            Store.FlankSide[s] = 0;
            Store.FlankTimer[s] = 0f;
            Store.Flags[s] &= ~(UnitFlags.Moving | UnitFlags.Holding | UnitFlags.AttackMove | UnitFlags.Patrol | UnitFlags.PatrolReturning | UnitFlags.Reversing | UnitFlags.HasQueuedWaypoint);
            assigned++;
        }
        return assigned;
    }

    private void ClearUnitCombatAndTask(int s, bool stopVelocity, bool clearQueue = true, bool clearReclaim = true)
    {
        if (clearQueue) ClearUnitOrderQueue(s);
        if (clearReclaim) Economy.ClearBuilderTileReclaim(s);
        Store.TargetSlot[s] = -1;
        Store.TargetGen[s] = 0u;
        Store.MeleeRingTargetSlot[s] = -1;
        Store.MeleeRingTier[s] = 255;
        if (stopVelocity)
        {
            Store.VelX[s] = 0f;
            Store.VelY[s] = 0f;
            Store.TargetX[s] = Store.PosX[s];
            Store.TargetY[s] = Store.PosY[s];
        }
        SkillCombatOrNull?.CancelActorCombat(this, s);
    }

    private int IssueOrder(ReadOnlySpan<int> slots, OrderType orderType, float destX, float destY, bool waitForFlowField, bool clearQueue = true, bool highPriorityFlow = false)
    {
        if (CurrentMap == null || Pathing.FlowCache == null || slots.Length == 0)
            return 0;

        destX = Math.Clamp(destX, CurrentMap.TileWidth, CurrentMap.WorldWidth - CurrentMap.TileWidth);
        destY = Math.Clamp(destY, CurrentMap.TileHeight, CurrentMap.WorldHeight - CurrentMap.TileHeight);

        int rawGoalTx = Pathing.WorldToTileX(destX);
        int rawGoalTy = Pathing.WorldToTileY(destY);

        _tempRegionFlowMap.Clear();
        int assigned = 0;
        bool realmMoveNoSpread = Actors.Catalog != null &&
            (orderType == OrderType.Move || orderType == OrderType.AttackMove || orderType == OrderType.Patrol);
        bool spreadFormation = !realmMoveNoSpread && slots.Length > 1;
        bool shouldDeOverlapSingle = !realmMoveNoSpread && slots.Length == 1 &&
            (orderType == OrderType.Move || orderType == OrderType.AttackMove || orderType == OrderType.Patrol);
        const float GoldenAngle = 2.39996323f;
        const float SingleDeOverlapRadius = 20f;
        Span<int> nearbyBuf = stackalloc int[16];
        int spiralCursor = 1;

        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s >= UnitStore.Capacity || (Store.Flags[s] & UnitFlags.Active) == 0)
                continue;
            if ((Store.Flags[s] & UnitFlags.Building) != 0)
                continue;

            MovementType m = Store.MoveType[s];
            bool isFreePlane = m == MovementType.Air || m == MovementType.None;
            PathLayerGrid? layer = isFreePlane ? null : Pathing.GetLayer(m);

            float baseDestX = destX;
            float baseDestY = destY;
            int goalTx = rawGoalTx;
            int goalTy = rawGoalTy;
            int unitRegion = 0;
            int ffId = -1;

            if (!isFreePlane && layer != null)
            {
                PathingWorld.EnsureRegionsUpToDate(layer);
                int curTx = Pathing.WorldToTileX(Store.PosX[s]);
                int curTy = Pathing.WorldToTileY(Store.PosY[s]);
                unitRegion = layer.GetRegion(curTx, curTy);
                if (unitRegion == 0 && PathingWorld.TryFindNearestPassableTile(layer, curTx, curTy, 6, out int passStartX, out int passStartY))
                    unitRegion = layer.GetRegion(passStartX, passStartY);

                int curSec = layer.HpaGraph != null
                    ? (curTy / HpaSectorGraph.SectorSize) * layer.HpaGraph.SectorsX + (curTx / HpaSectorGraph.SectorSize)
                    : unitRegion;
                long key = ((long)(int)m << 32) | (uint)curSec;
                if (!_tempRegionFlowMap.TryGetValue(key, out var cached))
                {
                    int clampedTx = rawGoalTx;
                    int clampedTy = rawGoalTy;
                    bool needClamp = !layer.IsPassable(rawGoalTx, rawGoalTy) ||
                                     (unitRegion > 0 && layer.GetRegion(rawGoalTx, rawGoalTy) != unitRegion);
                    if (needClamp && PathingWorld.TryFindNearestPassableTileInRegion(layer, unitRegion, rawGoalTx, rawGoalTy, 48, out int rx, out int ry))
                    {
                        clampedTx = rx;
                        clampedTy = ry;
                    }

                    int ffGoalTx = clampedTx, ffGoalTy = clampedTy;
                    bool needFf = waitForFlowField || layer.Width < 128 || layer.Height < 128 ||
                        TryQuantizeFlowGoal(layer, unitRegion, curTx, curTy, clampedTx, clampedTy, out ffGoalTx, out ffGoalTy);
                    int ffResolvedId = needFf
                        ? Pathing.FlowCache.RequestOrGet(m, ffGoalTx, ffGoalTy, waitIfPending: waitForFlowField, highPriority: highPriorityFlow).Id
                        : -1;
                    cached = (clampedTx, clampedTy, ffResolvedId);
                    _tempRegionFlowMap[key] = cached;
                }
                else if (cached.FlowFieldId < 0)
                {
                    int ffGoalTx = cached.GoalTx, ffGoalTy = cached.GoalTy;
                    if (waitForFlowField || TryQuantizeFlowGoal(layer, unitRegion, curTx, curTy, cached.GoalTx, cached.GoalTy, out ffGoalTx, out ffGoalTy))
                    {
                        int ffResolvedId = Pathing.FlowCache.RequestOrGet(m, ffGoalTx, ffGoalTy, waitIfPending: waitForFlowField, highPriority: highPriorityFlow).Id;
                        cached = (cached.GoalTx, cached.GoalTy, ffResolvedId);
                        _tempRegionFlowMap[key] = cached;
                    }
                }

                goalTx = cached.GoalTx;
                goalTy = cached.GoalTy;
                ffId = cached.FlowFieldId;
                if (goalTx != rawGoalTx || goalTy != rawGoalTy)
                {
                    baseDestX = (goalTx + 0.5f) * CurrentMap.TileWidth;
                    baseDestY = (goalTy + 0.5f) * CurrentMap.TileHeight;
                }
                if (realmMoveNoSpread)
                    global::AetherCrown.SimCore.Actors.ActorMotionSystem.ClampRealmMoveGoal(this, layer, unitRegion, ref baseDestX, ref baseDestY, 10f);
            }

            float slotDestX = baseDestX;
            float slotDestY = baseDestY;
            float rad = Store.Radius[s];
            float spacing = MathF.Max(28f, rad * 2.75f + 10f);
            float spreadFactor = slots.Length > 36 ? 0.84f : 0.78f;

            if (spreadFormation && i > 0)
            {
                bool foundPassableSlot = false;
                for (int probe = 0; probe < 12; probe++)
                {
                    int idx = spiralCursor++;
                    float r = spacing * MathF.Sqrt(idx) * spreadFactor;
                    float theta = idx * GoldenAngle;
                    float candX = Math.Clamp(baseDestX + MathF.Cos(theta) * r, CurrentMap.TileWidth, CurrentMap.WorldWidth - CurrentMap.TileWidth);
                    float candY = Math.Clamp(baseDestY + MathF.Sin(theta) * r, CurrentMap.TileHeight, CurrentMap.WorldHeight - CurrentMap.TileHeight);

                    if (isFreePlane)
                    {
                        slotDestX = candX;
                        slotDestY = candY;
                        foundPassableSlot = true;
                        break;
                    }
                    if (layer != null)
                    {
                        int ctx = Pathing.WorldToTileX(candX);
                        int cty = Pathing.WorldToTileY(candY);
                        if (layer.IsPassable(ctx, cty) && (unitRegion <= 0 || layer.GetRegion(ctx, cty) == unitRegion))
                        {
                            slotDestX = candX;
                            slotDestY = candY;
                            foundPassableSlot = true;
                            break;
                        }
                    }
                }

                if (!foundPassableSlot && !isFreePlane && layer != null)
                {
                    float r = spacing * MathF.Sqrt(i) * spreadFactor;
                    float theta = i * GoldenAngle;
                    int wantTx = Pathing.WorldToTileX(Math.Clamp(baseDestX + MathF.Cos(theta) * r, CurrentMap.TileWidth, CurrentMap.WorldWidth - CurrentMap.TileWidth));
                    int wantTy = Pathing.WorldToTileY(Math.Clamp(baseDestY + MathF.Sin(theta) * r, CurrentMap.TileHeight, CurrentMap.WorldHeight - CurrentMap.TileHeight));
                    if (PathingWorld.TryFindNearestPassableTileInRegion(layer, unitRegion, wantTx, wantTy, 16, out int rx, out int ry))
                    {
                        slotDestX = (rx + 0.5f) * CurrentMap.TileWidth;
                        slotDestY = (ry + 0.5f) * CurrentMap.TileHeight;
                    }
                }
            }
            else if (shouldDeOverlapSingle)
            {
                int plane = m == MovementType.Air ? SpatialHashGrid.PlaneAir : SpatialHashGrid.PlaneGround;
                if (IsSingleSlotTargetOccupied(s, slotDestX, slotDestY, SingleDeOverlapRadius, plane, nearbyBuf))
                {
                    float stepSpacing = MathF.Max(SingleDeOverlapRadius + 4f, rad * 2.3f + 4f);
                    for (int attempt = 1; attempt <= 32; attempt++)
                    {
                        float r = stepSpacing * MathF.Sqrt(attempt) * 0.75f;
                        float theta = (attempt + (s & 15)) * GoldenAngle;
                        float candX = Math.Clamp(baseDestX + MathF.Cos(theta) * r, CurrentMap.TileWidth, CurrentMap.WorldWidth - CurrentMap.TileWidth);
                        float candY = Math.Clamp(baseDestY + MathF.Sin(theta) * r, CurrentMap.TileHeight, CurrentMap.WorldHeight - CurrentMap.TileHeight);
                        if (!isFreePlane && layer != null)
                        {
                            int ctx = Pathing.WorldToTileX(candX), cty = Pathing.WorldToTileY(candY);
                            if (!layer.IsPassable(ctx, cty) || (unitRegion > 0 && layer.GetRegion(ctx, cty) != unitRegion)) continue;
                        }
                        if (!IsSingleSlotTargetOccupied(s, candX, candY, SingleDeOverlapRadius, plane, nearbyBuf))
                        {
                            slotDestX = candX; slotDestY = candY;
                            break;
                        }
                    }
                }
                int wIdx = _recentSingleWriteIdx % RecentSingleTargetCapacity;
                _recentSingleSlots[wIdx] = s; _recentSingleGens[wIdx] = Store.Gen[s];
                _recentSingleX[wIdx] = slotDestX; _recentSingleY[wIdx] = slotDestY;
                _recentSingleWriteIdx++;
            }

            Store.PatrolStartX[s] = Store.PosX[s];
            Store.PatrolStartY[s] = Store.PosY[s];
            Store.TargetX[s] = slotDestX;
            Store.TargetY[s] = slotDestY;
            Store.FlowFieldId[s] = ffId;
            Store.Order[s] = orderType;
            ClearUnitCombatAndTask(s, stopVelocity: false, clearQueue: clearQueue, clearReclaim: orderType != OrderType.Reclaim);
            Store.StuckTimer[s] = 0f;
            Store.DetourTimer[s] = 0f;
            Store.FlankSide[s] = 0;
            Store.FlankTimer[s] = 0f;
            Store.Flags[s] &= ~(UnitFlags.Holding | UnitFlags.PatrolReturning | UnitFlags.Reversing | UnitFlags.AttackMove | UnitFlags.Patrol | UnitFlags.HasQueuedWaypoint);
            if (orderType == OrderType.AttackMove) Store.Flags[s] |= UnitFlags.AttackMove;
            else if (orderType == OrderType.Patrol) Store.Flags[s] |= UnitFlags.Patrol;
            assigned++;
        }

        return assigned;
    }
}
