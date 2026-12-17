using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private void ResolveCitizenNavigationDirection(
        SimWorld world,
        int citizenIdx,
        in VisualCitizenSlot u,
        float tx,
        float ty,
        float dx,
        float dy,
        float dist2,
        float step,
        float dt,
        out float dirX,
        out float dirY)
    {
        ActorMotionSystem.NormalizeDirectionDelta(dx, dy, out float baseX, out float baseY);
        dirX = baseX;
        dirY = baseY;

        ActorMotionStore motions = Motions;
        float timer = motions.CitizenDetourTimer[citizenIdx];
        bool justClearedDetour = false;
        if (timer < 0f)
        {
            timer += dt;
            motions.CitizenDetourTimer[citizenIdx] = timer >= 0f ? 0f : timer;
        }
        else if (timer > 0f)
        {
            timer -= dt;
            float wdx = motions.CitizenDetourX[citizenIdx] - u.PosX;
            float wdy = motions.CitizenDetourY[citizenIdx] - u.PosY;
            float wDist2 = wdx * wdx + wdy * wdy;
            if (timer <= 0f || wDist2 <= 10f * 10f ||
                IsCitizenPointBlockedFast(world, motions.CitizenDetourX[citizenIdx], motions.CitizenDetourY[citizenIdx], CitizenCollisionRadius))
            {
                motions.CitizenDetourTimer[citizenIdx] = 0f;
                justClearedDetour = true;
            }
            else
            {
                motions.CitizenDetourTimer[citizenIdx] = timer;
                ActorMotionSystem.NormalizeDirectionDelta(wdx, wdy, out dirX, out dirY);
            }
        }

        bool enteringDoorway = u.TargetBuildingIdx >= 0 && dist2 <= 30f * 30f;
        float curTimer = motions.CitizenDetourTimer[citizenIdx];
        if (!enteringDoorway && curTimer <= 0f && dist2 > 28f * 28f)
        {
            float dist = MathF.Sqrt(dist2);
            float lookDist = MathF.Min(dist, MathF.Max(26f, step + 16f));
            float lx = u.PosX + dirX * lookDist;
            float ly = u.PosY + dirY * lookDist;
            bool boxAhead = DoesSegmentHitColonyBox(u.PosX, u.PosY, lx, ly, CitizenCollisionRadius);
            bool terrainAhead = world.CurrentMap != null && ActorMotionSystem.IsTerrainBoxBlockedForCitizen(world.CurrentMap, lx, ly);
            bool staggerTick = ((citizenIdx + (int)world.TickNumber) & 3) == 0;
            bool ray5Blocked = false;
            if (!terrainAhead && !boxAhead && curTimer == 0f && (staggerTick || justClearedDetour) && dist2 > 52f * 52f && world.CurrentMap != null)
            {
                PathLayerGrid? land = world.Pathing.GetLayer(MovementType.Land);
                if (land != null)
                {
                    float invTw = 1f / world.CurrentMap.TileWidth;
                    float invTh = 1f / world.CurrentMap.TileHeight;
                    int curTx = Math.Clamp((int)(u.PosX * invTw), 0, land.Width - 1);
                    int curTy = Math.Clamp((int)(u.PosY * invTh), 0, land.Height - 1);
                    int probeTx = Math.Clamp(curTx + (int)MathF.Round(baseX * 5f), 0, land.Width - 1);
                    int probeTy = Math.Clamp(curTy + (int)MathF.Round(baseY * 5f), 0, land.Height - 1);
                    int gTx = Math.Clamp((int)(tx * invTw), 0, land.Width - 1);
                    int gTy = Math.Clamp((int)(ty * invTh), 0, land.Height - 1);
                    if (Math.Abs(gTx - curTx) < 5 && Math.Abs(gTy - curTy) < 5) { probeTx = gTx; probeTy = gTy; }
                    ray5Blocked = !FlowField.IsDirectRayClear(land, curTx, curTy, probeTx, probeTy, 6);
                }
            }
            bool isStuck = motions.CitizenStuckTimer[citizenIdx] > 0.25f;

            if (boxAhead || terrainAhead || ray5Blocked || isStuck)
            {
                bool canCheckAStar = _citizenAStarBudget > 0 && curTimer == 0f && !boxAhead &&
                    (terrainAhead || ray5Blocked || (isStuck && staggerTick && world.Store.ActiveCount > 0));
                if (canCheckAStar)
                {
                    _citizenAStarBudget--;
                    if (TryAssignCitizenLocalAStarDetour(world, citizenIdx, u.PosX, u.PosY, tx, ty, out float aX, out float aY))
                    {
                        dirX = aX;
                        dirY = aY;
                    }
                    else
                    {
                        motions.CitizenDetourTimer[citizenIdx] = -0.75f;
                        if (TryFindObstacleTangentWithMemory(
                            world, citizenIdx, u.PosX, u.PosY, lx, ly, tx, ty, dirX, dirY, CitizenCollisionRadius,
                            out float tanX, out float tanY))
                        {
                            dirX = tanX;
                            dirY = tanY;
                        }
                    }
                }
                else if (TryFindObstacleTangentWithMemory(
                    world, citizenIdx, u.PosX, u.PosY, lx, ly, tx, ty, dirX, dirY, CitizenCollisionRadius,
                    out float tanX, out float tanY))
                {
                    dirX = tanX;
                    dirY = tanY;
                }
            }
            else
            {
                motions.CitizenFlankSide[citizenIdx] = 0;
            }
        }

        if (!enteringDoorway)
            ApplyCitizenNeighborAvoidance(world, citizenIdx, in u, dist2, ref dirX, ref dirY);
        ActorMotionSystem.NormalizeDirectionDelta(dirX, dirY, out dirX, out dirY);
    }

    private bool TryAssignCitizenLocalAStarDetour(
        SimWorld world,
        int citizenIdx,
        float curX,
        float curY,
        float goalWorldX,
        float goalWorldY,
        out float steerX,
        out float steerY)
    {
        steerX = 0f;
        steerY = 0f;
        RwTmxMap? map = world.CurrentMap;
        PathLayerGrid? layer = world.Pathing.GetLayer(MovementType.Land);
        if (map == null || layer == null) return false;

        float invTw = 1f / map.TileWidth;
        float invTh = 1f / map.TileHeight;
        int curTx = Math.Clamp((int)(curX * invTw), 0, layer.Width - 1);
        int curTy = Math.Clamp((int)(curY * invTh), 0, layer.Height - 1);
        int goalTx = Math.Clamp((int)(goalWorldX * invTw), 0, layer.Width - 1);
        int goalTy = Math.Clamp((int)(goalWorldY * invTh), 0, layer.Height - 1);
        if (curTx == goalTx && curTy == goalTy) return false;

        int gridW = world.SpatialGrid.HasCells ? world.SpatialGrid.GridWidth : 0;
        int gridH = world.SpatialGrid.HasCells ? world.SpatialGrid.GridHeight : 0;
        if (!world.Pathing.LocalAStar.TryFindDetourWaypoint(
                layer, curTx, curTy, goalTx, goalTy, out int wpTx, out int wpTy,
                requireGoal: false, allowEscapeDetour: true, maxExpansions: 384,
                spatialGrid: gridW > 0 && world.Store.ActiveCount <= 256 ? world.SpatialGrid : null,
                gridPlaneBase: 0, gridW: gridW, gridH: gridH,
                tileW: map.TileWidth, tileH: map.TileHeight))
            return false;

        float wpX = (wpTx + 0.5f) * map.TileWidth;
        float wpY = (wpTy + 0.5f) * map.TileHeight;
        if (IsCitizenPointBlockedFast(world, wpX, wpY, CitizenCollisionRadius))
            return false;

        float wdx = wpX - curX;
        float wdy = wpY - curY;
        if (wdx * wdx + wdy * wdy <= 16f)
            return false;

        Motions.CitizenDetourX[citizenIdx] = wpX;
        Motions.CitizenDetourY[citizenIdx] = wpY;
        Motions.CitizenDetourTimer[citizenIdx] = 0.70f;
        ActorMotionSystem.NormalizeDirectionDelta(wdx, wdy, out steerX, out steerY);
        return true;
    }

    private bool DoesSegmentHitColonyBox(float x0, float y0, float x1, float y1, float bodyRad)
    {
        int bc = _blockingBoxCount;
        if (bc <= 0) return false;
        float minX = MathF.Min(x0, x1) - bodyRad;
        float maxX = MathF.Max(x0, x1) + bodyRad;
        float minY = MathF.Min(y0, y1) - bodyRad;
        float maxY = MathF.Max(y0, y1) + bodyRad;
        if (maxX < _blockMinX || minX > _blockMaxX || maxY < _blockMinY || minY > _blockMaxY)
            return false;
        if (!HasBlockBloomNearPoint(x0, y0) && !HasBlockBloomNearPoint(x1, y1))
            return false;

        for (int i = 0; i < bc; i++)
        {
            ref readonly var b = ref _blockingBoxes[i];
            float minBx = b.PosX - b.HalfW - bodyRad;
            float maxBx = b.PosX + b.HalfW + bodyRad;
            if (maxX < minBx || minX > maxBx) continue;
            float minBy = b.PosY - b.HalfH - bodyRad;
            float maxBy = b.PosY + b.HalfH + bodyRad;
            if (maxY < minBy || minY > maxBy) continue;
            if (ActorMotionSystem.SegmentIntersectsAabb(x0, y0, x1, y1, minBx, minBy, maxBx, maxBy))
                return true;
        }
        return false;
    }

    private bool TryFindObstacleTangentWithMemory(
        SimWorld world,
        int citizenIdx,
        float curX, float curY,
        float probeX, float probeY,
        float tgtX, float tgtY,
        float dirX, float dirY,
        float bodyRad,
        out float tanX, out float tanY)
    {
        if (TryFindPerimeterTangentForBuildingFast(curX, curY, probeX, probeY, tgtX, tgtY, bodyRad, out tanX, out tanY))
        {
            float cross = dirX * tanY - dirY * tanX;
            Motions.CitizenFlankSide[citizenIdx] = cross >= 0f ? (sbyte)1 : (sbyte)-1;
            return true;
        }

        // Sub-tile RTS building or solid Prop tangent
        if (_hasUncachedRtsBuildings && world.Store.ActiveBuildingCount > 0 && world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells)
        {
            Span<int> hits = stackalloc int[12];
            int n = world.SpatialGrid.QueryRadius(world.Store, probeX, probeY, 64f, SpatialHashGrid.PlaneGround, hits);
            for (int i = 0; i < n; i++)
            {
                int us = hits[i];
                if ((world.Store.Flags[us] & UnitFlags.Building) == 0 || (world.Store.Flags[us] & UnitFlags.Dead) != 0)
                    continue;
                GetRtsBuildingHalfExtents(world, us, bodyRad, out float ex, out float ey);
                float bx = world.Store.PosX[us], by = world.Store.PosY[us];
                if (!ActorMotionSystem.SegmentIntersectsAabb(curX, curY, probeX, probeY, bx - ex, by - ey, bx + ex, by + ey))
                    continue;
                PickAxisTangentForBox(citizenIdx, curX, curY, bx, by, ex + 2f, ey + 2f, tgtX, tgtY, out tanX, out tanY);
                return true;
            }
        }

        BuildingAndPropStore props = world.Props;
        if (props.ActiveCount > 0 && props.SectorsX > 0 && world.CurrentMap != null)
        {
            int tw = world.CurrentMap.TileWidth;
            int th = world.CurrentMap.TileHeight;
            int minTx = (int)((probeX - 32f) / tw);
            int maxTx = (int)((probeX + 32f) / tw);
            int minTy = (int)((probeY - 32f) / th);
            int maxTy = (int)((probeY + 32f) / th);
            props.GetSectorBounds(minTx, minTy, maxTx, maxTy, out int sx0, out int sx1, out int sy0, out int sy1);
            for (int sy = sy0; sy <= sy1; sy++)
            {
                for (int sx = sx0; sx <= sx1; sx++)
                {
                    int sec = sy * props.SectorsX + sx;
                    int start = props.SectorStart[sec];
                    int end = props.SectorStart[sec + 1];
                    for (int k = start; k < end; k++)
                    {
                        int slot = props.SectorPropSlots[k];
                        if (!props.IsPropSolidForUnit(slot)) continue;
                        float ox = props.WorldX[slot], oy = props.WorldY[slot];
                        float pr = BuildingAndPropStore.GetPropBlockRadius(props.Kind[slot]) + bodyRad + 3f;
                        float pdx = probeX - ox, pdy = probeY - oy;
                        if (pdx * pdx + pdy * pdy >= pr * pr) continue;

                        sbyte side = Motions.CitizenFlankSide[citizenIdx];
                        if (side == 0)
                        {
                            float cross = dirX * (oy - curY) - dirY * (ox - curX);
                            side = cross >= 0f ? (sbyte)-1 : (sbyte)1;
                            Motions.CitizenFlankSide[citizenIdx] = side;
                        }
                        tanX = -dirY * side;
                        tanY = dirX * side;
                        return true;
                    }
                }
            }
        }

        tanX = 0f;
        tanY = 0f;
        return false;
    }

    private void PickAxisTangentForBox(
        int citizenIdx, float curX, float curY, float bx, float by, float ex, float ey, float tgtX, float tgtY,
        out float dirX, out float dirY)
    {
        float normX = MathF.Abs(curX - bx) / ex;
        float normY = MathF.Abs(curY - by) / ey;
        sbyte side = Motions.CitizenFlankSide[citizenIdx];
        if (normY >= normX)
        {
            float leftX = bx - ex, rightX = bx + ex;
            float costLeft = MathF.Abs(curX - leftX) + MathF.Sqrt((tgtX - leftX) * (tgtX - leftX) + (tgtY - curY) * (tgtY - curY));
            float costRight = MathF.Abs(rightX - curX) + MathF.Sqrt((tgtX - rightX) * (tgtX - rightX) + (tgtY - curY) * (tgtY - curY));
            float prefDir = side != 0 ? side : (costLeft <= costRight ? -1f : 1f);
            dirX = prefDir;
            dirY = 0f;
            if (side == 0) Motions.CitizenFlankSide[citizenIdx] = (sbyte)(dirX >= 0f ? 1 : -1);
        }
        else
        {
            float topY = by - ey, botY = by + ey;
            float costTop = MathF.Abs(curY - topY) + MathF.Sqrt((tgtX - curX) * (tgtX - curX) + (tgtY - topY) * (tgtY - topY));
            float costBot = MathF.Abs(botY - curY) + MathF.Sqrt((tgtX - curX) * (tgtX - curX) + (tgtY - botY) * (tgtY - botY));
            float prefDir = side != 0 ? side : (costTop <= costBot ? -1f : 1f);
            dirX = 0f;
            dirY = prefDir;
            if (side == 0) Motions.CitizenFlankSide[citizenIdx] = (sbyte)(dirY >= 0f ? 1 : -1);
        }
    }

    private void ApplyCitizenNeighborAvoidance(
        SimWorld world, int citizenIdx, in VisualCitizenSlot u, float distToGoal2, ref float dirX, ref float dirY)
    {
        if (Motions.CitizenStuckTimer[citizenIdx] > 0.12f || (u.TargetBuildingIdx >= 0 && distToGoal2 <= 44f * 44f))
        {
            Motions.CitizenAvoidX[citizenIdx] = 0f;
            Motions.CitizenAvoidY[citizenIdx] = 0f;
            return;
        }
        int mask = VisualCitizenCount <= 64 ? 0 : (VisualCitizenCount <= 192 ? 1 : 3);
        if (mask != 0 && ((citizenIdx + (int)world.TickNumber) & mask) != 0)
        {
            float cax = Motions.CitizenAvoidX[citizenIdx];
            float cay = Motions.CitizenAvoidY[citizenIdx];
            if (cax != 0f || cay != 0f) { dirX += cax; dirY += cay; }
            return;
        }

        float px = u.PosX;
        float py = u.PosY;
        float goalAtten = distToGoal2 < 32f * 32f
            ? Math.Clamp((MathF.Sqrt(distToGoal2) - 16f) / 16f, 0.20f, 1f)
            : 1f;

        float avoidX = 0f, avoidY = 0f;
        const float avoidR = 24f;
        const float avoidRSq = avoidR * avoidR;
        const float invCell = 1f / 64f;
        short[] head = Motions.CitizenGridHead;
        short[] next = Motions.CitizenGridNext;
        int minCx = (int)MathF.Floor((px - avoidR) * invCell);
        int maxCx = (int)MathF.Floor((px + avoidR) * invCell);
        int minCy = (int)MathF.Floor((py - avoidR) * invCell);
        int maxCy = (int)MathF.Floor((py + avoidR) * invCell);
        int checkedCits = 0;

        for (int cy = minCy; cy <= maxCy && checkedCits < 8; cy++)
        {
            for (int cx = minCx; cx <= maxCx && checkedCits < 8; cx++)
            {
                int bucket = ((cx * 73856093) ^ (cy * 19349663)) & (ActorMotionStore.CitizenGridBuckets - 1);
                for (short j = head[bucket]; j >= 0 && checkedCits < 8; j = next[j])
                {
                    if (j == citizenIdx || j == u.PartnerCitizenIdx || (uint)j >= (uint)VisualCitizenCount) continue;
                    ref readonly var other = ref Citizens[j];
                    if (other.Alive == 0 || other.State == CitizenState.TentHeart) continue;

                    float ndx = px - other.PosX;
                    if (ndx >= avoidR || ndx <= -avoidR) continue;
                    float ndy = py - other.PosY;
                    if (ndy >= avoidR || ndy <= -avoidR) continue;
                    checkedCits++;
                    float dSq = ndx * ndx + ndy * ndy;
                    if (dSq >= avoidRSq) continue;

                    float ahead = -(ndx * dirX + ndy * dirY);
                    if (dSq > 13f * 13f && ahead <= 0f) continue;

                    float d = dSq > 0.001f ? MathF.Sqrt(dSq) : 0.1f;
                    float nx = ndx / d, ny = ndy / d;
                    float w = ((avoidR - d) / avoidR) * goalAtten;
                    float cross = dirX * ny - dirY * nx;
                    float side = MathF.Abs(cross) > 0.12f ? (cross >= 0f ? 1f : -1f) : (((citizenIdx ^ j) & 1) == 0 ? 1f : -1f);
                    avoidX += (-dirY * side) * (w * 1.48f);
                    avoidY += (dirX * side) * (w * 1.48f);
                }
            }
        }

        if (world.Store.ActiveCount > world.Store.ActiveBuildingCount &&
            world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells)
        {
            Span<int> hits = stackalloc int[6];
            int n = world.SpatialGrid.QueryRadius(world.Store, px, py, 28f, SpatialHashGrid.PlaneGround, hits);
            for (int i = 0; i < n; i++)
            {
                int us = hits[i];
                UnitFlags uf = world.Store.Flags[us];
                if ((uf & (UnitFlags.Building | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != 0) continue;
                float uR = MathF.Max(18f, world.Store.Radius[us] + CitizenCollisionRadius + 4f);
                float ndx = px - world.Store.PosX[us];
                float ndy = py - world.Store.PosY[us];
                float dSq = ndx * ndx + ndy * ndy;
                if (dSq >= uR * uR || dSq < 0.001f) continue;

                float ahead = -(ndx * dirX + ndy * dirY);
                if (dSq > 16f * 16f && ahead <= 0f) continue;

                float d = MathF.Sqrt(dSq);
                float w = ((uR - d) / uR) * goalAtten;
                float side = (dirX * ndy - dirY * ndx) >= 0f ? 1f : -1f;
                avoidX += (-dirY * side) * (w * 0.36f);
                avoidY += (dirX * side) * (w * 0.36f);
            }
        }

        Motions.CitizenAvoidX[citizenIdx] = avoidX;
        Motions.CitizenAvoidY[citizenIdx] = avoidY;
        if (avoidX != 0f || avoidY != 0f)
        {
            dirX += avoidX;
            dirY += avoidY;
        }
    }
}
