using System;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    internal bool TryResolveChaseSteer(
        int s,
        float px,
        float py,
        float dt,
        PathLayerGrid layer,
        int curTx,
        int curTy,
        int activeCount,
        long tickNumber,
        bool isSelected,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        float gridInvCell,
        int gridW,
        int gridH,
        SpatialHashGrid spatialGrid,
        LocalAStar localAStar,
        float stuck,
        float chaseDx,
        float chaseDy,
        float chaseDistSq,
        out float steerX,
        out float steerY)
    {
        int ts = Store.TargetSlot[s];

        if (Store.DetourTimer[s] > 0f && TryContinueCachedDetour(
                s, px, py, dt, layer, curTx, curTy, tileW, tileH, invTileW, invTileH,
                stuck, gridInvCell, gridW, gridH, 0, spatialGrid, out steerX, out steerY))
            return true;

        int stepDx = chaseDx > 4f ? 1 : (chaseDx < -4f ? -1 : 0);
        int stepDy = chaseDy > 4f ? 1 : (chaseDy < -4f ? -1 : 0);

        bool directSafe = (stepDx == 0 && stepDy == 0) ||
            (layer.IsPassable(curTx + stepDx, curTy + stepDy) &&
             (stepDx == 0 || stepDy == 0 || (layer.IsPassable(curTx + stepDx, curTy) && layer.IsPassable(curTx, curTy + stepDy))));
        if (directSafe && stuck <= 0.45f)
        {
            float invD = 1f / MathF.Sqrt(chaseDistSq);
            steerX = chaseDx * invD;
            steerY = chaseDy * invD;
            return true;
        }

        if (stuck > 1.25f || (Store.Order[s] == OrderType.None &&
            !FlowField.IsDirectRayClear(layer, curTx, curTy, curTx + stepDx * 6, curTy + stepDy * 6, 8)))
        {
            Store.TargetSlot[s] = -1;
            steerX = 0f;
            steerY = 0f;
            return false;
        }

        long chasePhase = (Actors.Catalog != null ? (long)(curTx * 31 + curTy * 17 + Store.TeamId[s]) : s) + tickNumber;
        if ((chasePhase & ((isSelected || activeCount <= 256) ? 7 : 15)) == 0 &&
            (uint)ts < UnitStore.Capacity &&
            (Store.Flags[ts] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active &&
            Store.Gen[ts] == Store.TargetGen[s] &&
            TryLocalAStarSteer(
                s, localAStar, layer, px, py, Store.PrevPosX[ts], Store.PrevPosY[ts], curTx, curTy,
                tileW, tileH, invTileW, invTileH, out steerX, out steerY,
                requireGoal: chaseDistSq > tileW * tileW * 256f,
                allowEscapeDetour: stuck > 0.35f,
                maxExpansions: stuck > 0.65f ? 1536 : 768,
                spatialGrid: spatialGrid, gridW: gridW, gridH: gridH,
                cacheDetourSec: 0.55f))
            return true;

        if (directSafe)
        {
            float invD = 1f / MathF.Sqrt(chaseDistSq);
            steerX = chaseDx * invD;
            steerY = chaseDy * invD;
            return true;
        }

        if (stepDx != 0 && layer.IsPassable(curTx + stepDx, curTy)) { steerX = stepDx; steerY = 0f; return true; }
        if (stepDy != 0 && layer.IsPassable(curTx, curTy + stepDy)) { steerX = 0f; steerY = stepDy; return true; }

        Store.TargetSlot[s] = -1;
        steerX = 0f;
        steerY = 0f;
        return false;
    }

    internal bool ResolveGroundSteer(
        int s,
        float px,
        float py,
        float dt,
        PathLayerGrid layer,
        int curTx,
        int curTy,
        float txWorld,
        float tyWorld,
        float toTargetX,
        float toTargetY,
        float distSq,
        int activeCount,
        long tickNumber,
        bool isSelected,
        float worldW,
        float worldH,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        float gridInvCell,
        int gridW,
        int gridH,
        SpatialHashGrid spatialGrid,
        float stuck,
        FlowFieldCache? flowCache,
        LocalAStar localAStar,
        int[] flowIdArr,
        float[] detourTimerArr,
        float[] flankTimerArr,
        ref int lastFfId,
        ref FlowField? lastFf,
        out float steerX,
        out float steerY)
    {
        if (flankTimerArr[s] > 0f)
            flankTimerArr[s] = MathF.Max(0f, flankTimerArr[s] - dt);

        if (detourTimerArr[s] > 0f && TryContinueCachedDetour(
                s, px, py, dt, layer, curTx, curTy, tileW, tileH, invTileW, invTileH,
                stuck, gridInvCell, gridW, gridH, 0, spatialGrid, out steerX, out steerY))
            return true;

        long steerPhase = (Actors.Catalog != null ? (long)(curTx * 31 + curTy * 17 + Store.TeamId[s]) : s) + tickNumber;
        bool canRunAStar = (steerPhase & ((isSelected || activeCount <= 256) ? 7 : 15)) == 0 ||
                           (activeCount <= 4096 && stuck > 0.55f && (steerPhase & 3) == 0);
        int astarBudget = activeCount > 4096 ? 512 : (stuck > 0.65f ? 1536 : 768);
        SpatialHashGrid? astarGrid = activeCount > 4096 ? null : spatialGrid;

        if (flowCache != null)
        {
            int ffId = flowIdArr[s];
            if (ffId > 0)
            {
                if (ffId != lastFfId)
                {
                    lastFf = flowCache.GetById(ffId);
                    lastFfId = ffId;
                }
                FlowField? ff = lastFf;
                if (ff == null)
                {
                    // Evicted: re-request cleanly
                    flowIdArr[s] = 0;
                    _pendingFlowReqs.Enqueue(s);
                }
                else if (ff.IsReady)
                {
                    if (flowCache.DeterministicSync && ff.LayerVersion != layer.Version)
                    {
                        ff = flowCache.RequestOrGet(ff.LayerType, ff.GoalTileX, ff.GoalTileY, waitIfPending: true);
                        flowIdArr[s] = ff.Id;
                        lastFfId = ff.Id;
                        lastFf = ff;
                    }
                    if (distSq <= 360f * 360f)
                    {
                        int goalTxNear = Math.Clamp((int)(txWorld * invTileW), 0, layer.Width - 1);
                        int goalTyNear = Math.Clamp((int)(tyWorld * invTileH), 0, layer.Height - 1);
                        int dGoalTx = Math.Abs(goalTxNear - curTx);
                        int dGoalTy = Math.Abs(goalTyNear - curTy);
                        bool nearGoal = dGoalTx <= 12 && dGoalTy <= 12;
                        bool isRealmGround = Actors.Catalog != null && !global::AetherCrown.SimCore.Titans.TitanAndRailSystem.IsTitanUnit(Store, s);
                        bool rayToGoalClear = nearGoal && FlowField.IsDirectRayClear(layer, curTx, curTy, goalTxNear, goalTyNear, 18);
                        bool safeClearanceBypass = isRealmGround
                            ? (stuck <= 0.15f && rayToGoalClear &&
                               ((dGoalTx <= 1 && dGoalTy <= 1) || layer.Clearance[curTy * layer.Width + curTx] >= 2) &&
                               !global::AetherCrown.SimCore.Actors.ActorMotionSystem.SegmentHitsSolidPropOrColony(this, px, py, txWorld, tyWorld, Store.Radius[s]))
                            : (rayToGoalClear && (dGoalTx <= 3 && dGoalTy <= 3 || Store.Radius[s] <= tileW * 0.55f || layer.Clearance[curTy * layer.Width + curTx] >= 2));

                        if (safeClearanceBypass)
                        {
                            if (activeCount <= 4096 || stuck >= 0.65f)
                            {
                                float invD = 1f / MathF.Max(0.001f, MathF.Sqrt(distSq));
                                if (TryPickCrowdFlankDetour(
                                        s, px, py, toTargetX * invD, toTargetY * invD, distSq, layer, curTx, curTy,
                                        worldW, worldH, invTileW, invTileH, stuck,
                                        gridInvCell, gridW, gridH, 0, spatialGrid, activeCount, tickNumber, out steerX, out steerY))
                                    return true;
                            }
                            steerX = 0f;
                            steerY = 0f;
                            return false;
                        }

                        // If coarse quantized FlowField target differs from true goal while close & obstructed, upgrade to precise FlowField
                        if ((ff.GoalTileX != goalTxNear || ff.GoalTileY != goalTyNear) &&
                            dGoalTx <= 16 && dGoalTy <= 16 && !rayToGoalClear)
                        {
                            flowIdArr[s] = 0;
                            _pendingFlowReqs.Enqueue(s);
                        }
                    }

                    if (curTx == ff.GoalTileX && curTy == ff.GoalTileY)
                    {
                        if (ff.IsLocalWindow && distSq > 96f * 96f)
                        {
                            flowIdArr[s] = 0;
                            _pendingFlowReqs.Enqueue(s);
                        }
                        else
                        {
                            flowIdArr[s] = -1;
                            steerX = 0f;
                            steerY = 0f;
                            return false;
                        }
                    }
                    else if (ff.IsLocalWindow && !ff.ContainsTile(curTx, curTy))
                    {
                        flowIdArr[s] = 0;
                        _pendingFlowReqs.Enqueue(s);
                    }
                    if (ff.TrySampleLookaheadDirection(layer, curTx, curTy, px, py, tileW, tileH, out float fx, out float fy, out int fStepX, out int fStepY))
                    {
                        bool ffStepClear = (fStepX == 0 && fStepY == 0) ||
                            (layer.IsPassable(curTx + fStepX, curTy + fStepY) &&
                             (fStepX == 0 || fStepY == 0 || (layer.IsPassable(curTx + fStepX, curTy) && layer.IsPassable(curTx, curTy + fStepY))));
                        if (ffStepClear)
                        {
                            // Only refresh stale FlowField if unit is actually stuck (avoids 20-AI global cache thrash)
                            if (ff.LayerVersion != layer.Version && stuck > 0.45f && (steerPhase & 15) == 0)
                                _pendingFlowReqs.Enqueue(s);

                            // Forward-cone (±45°) normally; allow wider local escape only after 1.2s real jam
                            if (activeCount <= 4096 &&
                                TryPickCrowdFlankDetour(
                                    s, px, py, fx, fy, distSq, layer, curTx, curTy,
                                    worldW, worldH, invTileW, invTileH, stuck,
                                    gridInvCell, gridW, gridH, 0, spatialGrid, activeCount, tickNumber, out steerX, out steerY,
                                    forwardConeOnly: stuck < 1.2f))
                                return true;

                            float localStuckMin = Actors.Catalog != null ? 0.25f : 1.5f;
                            if (activeCount <= 4096 && stuck >= localStuckMin && (canRunAStar || (Actors.Catalog != null && stuck >= 0.25f)) && TryLocalAStarSteer(
                                    s, localAStar, layer, px, py, txWorld, tyWorld, curTx, curTy,
                                    tileW, tileH, invTileW, invTileH, out steerX, out steerY,
                                    requireGoal: false, allowEscapeDetour: true, maxExpansions: astarBudget,
                                    spatialGrid: astarGrid, gridW: gridW, gridH: gridH, cacheDetourSec: 0.85f))
                                return true;

                            steerX = fx;
                            steerY = fy;
                            return true;
                        }

                        // Next FlowField tile was dynamically blocked (new building): refresh FlowField & detour locally
                        if (ff.LayerVersion != layer.Version)
                            _pendingFlowReqs.Enqueue(s);

                        if (canRunAStar && TryLocalAStarSteer(
                                s, localAStar, layer, px, py, txWorld, tyWorld, curTx, curTy,
                                tileW, tileH, invTileW, invTileH, out steerX, out steerY,
                                requireGoal: false, allowEscapeDetour: true, maxExpansions: astarBudget,
                                spatialGrid: astarGrid, gridW: gridW, gridH: gridH, cacheDetourSec: 0.85f))
                            return true;
                        if (fStepX != 0 && layer.IsPassable(curTx + fStepX, curTy)) { steerX = fStepX; steerY = 0f; return true; }
                        if (fStepY != 0 && layer.IsPassable(curTx, curTy + fStepY)) { steerX = 0f; steerY = fStepY; return true; }
                    }
                    else
                    {
                        // Unit's tile has DirPacked == 0 (unreachable from stale/wrong-region FlowField): re-request cleanly
                        if ((steerPhase & 15) == 0)
                        {
                            flowIdArr[s] = 0;
                            _pendingFlowReqs.Enqueue(s);
                        }
                    }
                }
                else
                {
                    int goalTxW = Math.Clamp((int)(txWorld * invTileW), 0, layer.Width - 1);
                    int goalTyW = Math.Clamp((int)(tyWorld * invTileH), 0, layer.Height - 1);
                    bool rayClear = FlowField.IsDirectRayClear(layer, curTx, curTy, goalTxW, goalTyW, 4);
                    bool checkRealmProps = Actors.Catalog != null && !global::AetherCrown.SimCore.Titans.TitanAndRailSystem.IsTitanUnit(Store, s);
                    if (!rayClear || stuck > (checkRealmProps ? 0.15f : 0.35f) || (checkRealmProps && global::AetherCrown.SimCore.Actors.ActorMotionSystem.SegmentHitsSolidPropOrColony(this, px, py, txWorld, tyWorld, Store.Radius[s])))
                    {
                        if ((canRunAStar || (checkRealmProps && stuck > 0.15f)) && TryLocalAStarSteer(
                                s, localAStar, layer, px, py, txWorld, tyWorld, curTx, curTy,
                                tileW, tileH, invTileW, invTileH, out steerX, out steerY,
                                requireGoal: false, allowEscapeDetour: true, maxExpansions: 768,
                                spatialGrid: astarGrid, gridW: gridW, gridH: gridH, cacheDetourSec: 0.55f))
                            return true;

                        int sdx = toTargetX > 4f ? 1 : (toTargetX < -4f ? -1 : 0);
                        int sdy = toTargetY > 4f ? 1 : (toTargetY < -4f ? -1 : 0);
                        if (sdx != 0 && layer.IsPassable(curTx + sdx, curTy)) { steerX = sdx; steerY = 0f; return true; }
                        if (sdy != 0 && layer.IsPassable(curTx, curTy + sdy)) { steerX = 0f; steerY = sdy; return true; }
                        if (sdx == 0 && sdy != 0)
                        {
                            int pref = toTargetX >= 0f ? 1 : -1;
                            if (layer.IsPassable(curTx + pref, curTy)) { steerX = pref; steerY = 0f; return true; }
                            if (layer.IsPassable(curTx - pref, curTy)) { steerX = -pref; steerY = 0f; return true; }
                        }
                        else if (sdy == 0 && sdx != 0)
                        {
                            int pref = toTargetY >= 0f ? 1 : -1;
                            if (layer.IsPassable(curTx, curTy + pref)) { steerX = 0f; steerY = pref; return true; }
                            if (layer.IsPassable(curTx, curTy - pref)) { steerX = 0f; steerY = -pref; return true; }
                        }
                        steerX = 0f;
                        steerY = 0f;
                        return true;
                    }
                    steerX = 0f;
                    steerY = 0f;
                    return false;
                }
            }
            else if (ffId == 0)
            {
                if ((steerPhase & 7) == 0)
                    _pendingFlowReqs.Enqueue(s);
            }
            else if (ffId < 0)
            {
                int goalTxN = Math.Clamp((int)(txWorld * invTileW), 0, layer.Width - 1);
                int goalTyN = Math.Clamp((int)(tyWorld * invTileH), 0, layer.Height - 1);
                if (distSq > tileW * tileW * 64f || stuck > 0.45f || !FlowField.IsDirectRayClear(layer, curTx, curTy, goalTxN, goalTyN, 8))
                {
                    flowIdArr[s] = 0;
                    _pendingFlowReqs.Enqueue(s);
                }
            }
        }

        int stepDx = toTargetX > 4f ? 1 : (toTargetX < -4f ? -1 : 0);
        int stepDy = toTargetY > 4f ? 1 : (toTargetY < -4f ? -1 : 0);
        bool directClear = (stepDx == 0 && stepDy == 0) ||
            (layer.IsPassable(curTx + stepDx, curTy + stepDy) &&
             (stepDx == 0 || stepDy == 0 || (layer.IsPassable(curTx + stepDx, curTy) && layer.IsPassable(curTx, curTy + stepDy))));

        bool ray5Clear = directClear;
        if (directClear && distSq > tileW * tileW * 2.25f)
        {
            float invRay = 1f / MathF.Sqrt(distSq);
            int lookGoalTx = Math.Clamp(curTx + (int)MathF.Round(toTargetX * invRay * 5f), 0, layer.Width - 1);
            int lookGoalTy = Math.Clamp(curTy + (int)MathF.Round(toTargetY * invRay * 5f), 0, layer.Height - 1);
            int trueGoalTx = Math.Clamp((int)(txWorld * invTileW), 0, layer.Width - 1);
            int trueGoalTy = Math.Clamp((int)(tyWorld * invTileH), 0, layer.Height - 1);
            if (Math.Abs(trueGoalTx - curTx) < 5 && Math.Abs(trueGoalTy - curTy) < 5)
            {
                lookGoalTx = trueGoalTx;
                lookGoalTy = trueGoalTy;
            }
            ray5Clear = FlowField.IsDirectRayClear(layer, curTx, curTy, lookGoalTx, lookGoalTy, 6);
        }

        bool isRealmSteer = Actors.Catalog != null && !global::AetherCrown.SimCore.Titans.TitanAndRailSystem.IsTitanUnit(Store, s);
        float stuckAStarGate = isRealmSteer ? 0.18f : 0.5f;
        bool needEarlyAStar = !ray5Clear && activeCount <= 2048 && ((isRealmSteer && stuck > 0.18f) || (((curTx + curTy + tickNumber) & 3) == 0));
        if (!directClear || stuck > stuckAStarGate || needEarlyAStar)
        {
            if ((canRunAStar || (isRealmSteer && stuck > 0.18f) || needEarlyAStar) && TryLocalAStarSteer(
                    s, localAStar, layer, px, py, txWorld, tyWorld, curTx, curTy,
                    tileW, tileH, invTileW, invTileH, out steerX, out steerY,
                    requireGoal: false, allowEscapeDetour: true, maxExpansions: astarBudget,
                    spatialGrid: astarGrid, gridW: gridW, gridH: gridH, cacheDetourSec: 0.85f))
                return true;

            if (!directClear)
            {
                if (stepDx != 0 && layer.IsPassable(curTx + stepDx, curTy)) { steerX = stepDx; steerY = 0f; return true; }
                if (stepDy != 0 && layer.IsPassable(curTx, curTy + stepDy)) { steerX = 0f; steerY = stepDy; return true; }
                if (stepDx == 0 && stepDy != 0)
                {
                    int pref = toTargetX >= 0f ? 1 : -1;
                    if (layer.IsPassable(curTx + pref, curTy)) { steerX = pref; steerY = 0f; return true; }
                    if (layer.IsPassable(curTx - pref, curTy)) { steerX = -pref; steerY = 0f; return true; }
                }
                else if (stepDy == 0 && stepDx != 0)
                {
                    int pref = toTargetY >= 0f ? 1 : -1;
                    if (layer.IsPassable(curTx, curTy + pref)) { steerX = 0f; steerY = pref; return true; }
                    if (layer.IsPassable(curTx, curTy - pref)) { steerX = 0f; steerY = -pref; return true; }
                }
            }
        }
        else if (distSq > 54f * 54f)
        {
            float invD = 1f / MathF.Sqrt(distSq);
            if (TryPickCrowdFlankDetour(
                    s, px, py, toTargetX * invD, toTargetY * invD, distSq, layer, curTx, curTy,
                    worldW, worldH, invTileW, invTileH, stuck,
                    gridInvCell, gridW, gridH, 0, spatialGrid, activeCount, tickNumber, out steerX, out steerY))
                return true;
        }

        steerX = 0f;
        steerY = 0f;
        return false;
    }
}
