using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorMotionSystem
{
    internal static bool SegmentHitsSolidPropOrColony(
        SimWorld world, float x0, float y0, float x1, float y1, float bodyRad)
    {
        ColonySimulationSystem col = world.Colony;
        int bc = col._colonyBlockingBoxCount;
        if (bc > 0)
        {
            float minX = MathF.Min(x0, x1) - bodyRad - 4f;
            float maxX = MathF.Max(x0, x1) + bodyRad + 4f;
            float minY = MathF.Min(y0, y1) - bodyRad - 4f;
            float maxY = MathF.Max(y0, y1) + bodyRad + 4f;
            if (maxX >= col._blockMinX && minX <= col._blockMaxX &&
                maxY >= col._blockMinY && minY <= col._blockMaxY)
            {
                for (int i = 0; i < bc; i++)
                {
                    ref readonly var b = ref col._blockingBoxes[i];
                    float ex = b.HalfW + bodyRad;
                    float ey = b.HalfH + bodyRad;
                    if (SegmentIntersectsAabb(x0, y0, x1, y1, b.PosX - ex, b.PosY - ey, b.PosX + ex, b.PosY + ey))
                        return true;
                }
            }
        }

        BuildingAndPropStore props = world.Props;
        RwTmxMap? map = world.CurrentMap;
        if (props.ActiveCount <= 0 || props.SectorsX <= 0 || map == null)
            return false;

        int tw = map.TileWidth;
        int th = map.TileHeight;
        int minTx = (int)((MathF.Min(x0, x1) - 36f) / tw);
        int maxTx = (int)((MathF.Max(x0, x1) + 36f) / tw);
        int minTy = (int)((MathF.Min(y0, y1) - 36f) / th);
        int maxTy = (int)((MathF.Max(y0, y1) + 36f) / th);
        props.GetSectorBounds(minTx, minTy, maxTx, maxTy, out int sx0, out int sx1, out int sy0, out int sy1);

        float segDx = x1 - x0;
        float segDy = y1 - y0;
        float segLenSq = segDx * segDx + segDy * segDy;
        if (segLenSq < 0.001f) return false;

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
                    float ox = props.WorldX[slot];
                    float oy = props.WorldY[slot];
                    float r = BuildingAndPropStore.GetPropBlockRadius(props.Kind[slot]) + bodyRad * 0.72f;
                    float t = Math.Clamp(((ox - x0) * segDx + (oy - y0) * segDy) / segLenSq, 0f, 1f);
                    float cx = x0 + segDx * t - ox;
                    float cy = y0 + segDy * t - oy;
                    if (cx * cx + cy * cy < r * r)
                        return true;
                }
            }
        }
        return false;
    }

    internal static bool IsPointBlockedBySolidObstacle(
        SimWorld world, PathLayerGrid? layer, float x, float y, float bodyRad)
    {
        RwTmxMap? map = world.CurrentMap;
        if (layer != null && map != null &&
            !CanStandAt(layer, x, y, map.TileWidth, map.TileHeight, MathF.Min(CollisionHalfWidth, bodyRad), MathF.Min(CollisionHalfHeight, bodyRad)))
            return true;

        ColonySimulationSystem col = world.Colony;
        for (int i = 0; i < col._colonyBlockingBoxCount; i++)
        {
            ref readonly var b = ref col._blockingBoxes[i];
            if (MathF.Abs(x - b.PosX) < b.HalfW + bodyRad && MathF.Abs(y - b.PosY) < b.HalfH + bodyRad)
                return true;
        }

        BuildingAndPropStore props = world.Props;
        if (props.ActiveCount > 0 && props.SectorsX > 0 && map != null)
        {
            int cx = (int)(x / map.TileWidth);
            int cy = (int)(y / map.TileHeight);
            props.GetSectorBounds(cx - 2, cy - 2, cx + 2, cy + 2, out int sx0, out int sx1, out int sy0, out int sy1);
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
                        float r = BuildingAndPropStore.GetPropBlockRadius(props.Kind[slot]) + bodyRad * 0.72f;
                        float dx = x - props.WorldX[slot];
                        float dy = y - props.WorldY[slot];
                        if (dx * dx + dy * dy < r * r)
                            return true;
                    }
                }
            }
        }
        return false;
    }

    internal static void ClampRealmMoveGoal(
        SimWorld world, PathLayerGrid? layer, int unitRegion, ref float destX, ref float destY, float rad)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || layer == null) return;
        if (!IsPointBlockedBySolidObstacle(world, layer, destX, destY, rad))
            return;

        float pushX = destX, pushY = destY;
        world.ResolveColonyAndPropAvoidance(0, destX, destY, rad + 1f, map.WorldWidth, map.WorldHeight, map.TileWidth, map.TileHeight, ref pushX, ref pushY);
        int ptx = Math.Clamp((int)(pushX / map.TileWidth), 0, layer.Width - 1);
        int pty = Math.Clamp((int)(pushY / map.TileHeight), 0, layer.Height - 1);
        if ((unitRegion <= 0 || layer.GetRegion(ptx, pty) == unitRegion) &&
            !IsPointBlockedBySolidObstacle(world, layer, pushX, pushY, rad))
        {
            destX = pushX;
            destY = pushY;
            return;
        }

        int baseTx = Math.Clamp((int)(destX / map.TileWidth), 0, layer.Width - 1);
        int baseTy = Math.Clamp((int)(destY / map.TileHeight), 0, layer.Height - 1);
        float bestDistSq = float.MaxValue;
        float bestX = destX, bestY = destY;
        for (int oy = -2; oy <= 2; oy++)
        {
            int ny = baseTy + oy;
            if ((uint)ny >= (uint)layer.Height) continue;
            for (int ox = -2; ox <= 2; ox++)
            {
                int nx = baseTx + ox;
                if ((uint)nx >= (uint)layer.Width) continue;
                if (!layer.IsPassable(nx, ny)) continue;
                if (unitRegion > 0 && layer.GetRegion(nx, ny) != unitRegion) continue;
                float cx = (nx + 0.5f) * map.TileWidth;
                float cy = (ny + 0.5f) * map.TileHeight;
                if (IsPointBlockedBySolidObstacle(world, layer, cx, cy, rad)) continue;
                float dSq = (cx - destX) * (cx - destX) + (cy - destY) * (cy - destY);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestX = cx;
                    bestY = cy;
                }
            }
        }
        if (bestDistSq < float.MaxValue)
        {
            destX = bestX;
            destY = bestY;
        }
    }

    internal static void ApplyRealmPropSteering(
        SimWorld world,
        int slot,
        PathLayerGrid? gLayer,
        float px,
        float py,
        float rad,
        float lookDist,
        float fx,
        float fy,
        ref float steerX,
        ref float steerY,
        sbyte[] flankSideArr,
        float[] flankTimerArr)
    {
        BuildingAndPropStore props = world.Props;
        RwTmxMap? map = world.CurrentMap;
        if (props.ActiveCount <= 0 || props.SectorsX <= 0 || map == null)
            return;

        int minTx = (int)((MathF.Min(px, fx) - 36f) / map.TileWidth);
        int maxTx = (int)((MathF.Max(px, fx) + 36f) / map.TileWidth);
        int minTy = (int)((MathF.Min(py, fy) - 36f) / map.TileHeight);
        int maxTy = (int)((MathF.Max(py, fy) + 36f) / map.TileHeight);
        props.GetSectorBounds(minTx, minTy, maxTx, maxTy, out int sx0, out int sx1, out int sy0, out int sy1);

        int bestProp = -1;
        float bestScore = float.MaxValue;
        float bestMinR = 0f;
        for (int sy = sy0; sy <= sy1; sy++)
        {
            for (int sx = sx0; sx <= sx1; sx++)
            {
                int sec = sy * props.SectorsX + sx;
                int start = props.SectorStart[sec];
                int end = props.SectorStart[sec + 1];
                for (int k = start; k < end; k++)
                {
                    int pSlot = props.SectorPropSlots[k];
                    if (!props.IsPropSolidForUnit(pSlot)) continue;
                    float baseR = BuildingAndPropStore.GetPropBlockRadius(props.Kind[pSlot]);
                    if (baseR <= 0f) continue;

                    float ox = props.WorldX[pSlot];
                    float oy = props.WorldY[pSlot];
                    float minR = baseR + rad * 0.72f;
                    float avoidR = minR + 5f;
                    float dx = ox - px;
                    float dy = oy - py;
                    float dSq = dx * dx + dy * dy;
                    if (dSq > (avoidR + lookDist) * (avoidR + lookDist) || dSq < 0.001f) continue;

                    float proj = dx * steerX + dy * steerY;
                    bool grazing = dSq <= (avoidR + 4f) * (avoidR + 4f);
                    if (!grazing && (proj <= 0f || proj > lookDist + avoidR)) continue;
                    if (grazing && proj < -minR * 0.45f) continue;

                    float clampedProj = Math.Clamp(proj, 0f, lookDist + avoidR);
                    float perpX = px + steerX * clampedProj - ox;
                    float perpY = py + steerY * clampedProj - oy;
                    if (perpX * perpX + perpY * perpY >= avoidR * avoidR && !grazing) continue;

                    float score = grazing ? dSq * 0.25f : proj;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestProp = pSlot;
                        bestMinR = avoidR;
                    }
                }
            }
        }

        if (bestProp < 0) return;

        float bx = props.WorldX[bestProp];
        float by = props.WorldY[bestProp];
        float rdx = px - bx;
        float rdy = py - by;
        float dist = MathF.Sqrt(MathF.Max(0.001f, rdx * rdx + rdy * rdy));
        float nx = rdx / dist;
        float ny = rdy / dist;

        float side = flankTimerArr[slot] > 0f && flankSideArr[slot] != 0
            ? flankSideArr[slot]
            : ((steerX * (-rdy) + steerY * rdx) >= 0f ? -1f : 1f);
        if (gLayer != null && flankTimerArr[slot] <= 0f)
        {
            float cxA = px + (-ny * side) * 20f;
            float cyA = py + (nx * side) * 20f;
            float cxB = px + (ny * side) * 20f;
            float cyB = py + (-nx * side) * 20f;
            if (!CanStandAt(gLayer, cxA, cyA, map.TileWidth, map.TileHeight) &&
                CanStandAt(gLayer, cxB, cyB, map.TileWidth, map.TileHeight))
                side = -side;
        }
        flankSideArr[slot] = (sbyte)side;
        flankTimerArr[slot] = 0.70f;

        float tx = -ny * side;
        float ty = nx * side;
        if (tx * steerX + ty * steerY < -0.35f)
        {
            tx = -steerY * side;
            ty = steerX * side;
        }

        bool pressingInward = dist <= bestMinR + 4f && (steerX * (-nx) + steerY * (-ny)) > 0f;
        if (pressingInward)
        {
            steerX = tx + nx * 0.12f;
            steerY = ty + ny * 0.12f;
        }
        else
        {
            float w = Math.Clamp(1f - MathF.Abs(px + steerX * lookDist * 0.5f - bx) / (bestMinR + 6f), 0.35f, 1f);
            steerX = steerX * (1f - 0.55f * w) + tx * (1.05f * w);
            steerY = steerY * (1f - 0.55f * w) + ty * (1.05f * w);
        }
        NormalizeDirectionDelta(steerX, steerY, out steerX, out steerY);
    }

    internal static bool TryCornerClipNudgeSlide(
        PathLayerGrid layer,
        float x,
        float y,
        float dx,
        float dy,
        int tileW,
        int tileH,
        ref float outX,
        ref float outY,
        float halfW = CollisionHalfWidth,
        float halfH = CollisionHalfHeight)
    {
        bool anyMoved = false;
        if (dx != 0f && MathF.Abs(outX - x) < 0.01f && MathF.Abs(dx) >= MathF.Abs(dy) * 0.4f)
        {
            ReadOnlySpan<float> nudges = stackalloc float[4] { 1.8f, 3.8f, 6.0f, 7.8f };
            float prefSign = dy != 0f ? MathF.CopySign(1f, dy) : (((((int)MathF.Floor(y / tileH) + 0.5f) * tileH - y) >= 0f) ? 1f : -1f);
            for (int n = 0; n < nudges.Length; n++)
            {
                float off = nudges[n] * prefSign;
                if (CanStandAt(layer, x + dx, outY + off, tileW, tileH, halfW, halfH))
                {
                    outX = x + dx;
                    outY += off;
                    anyMoved = true;
                    break;
                }
                if (CanStandAt(layer, x + dx, outY - off, tileW, tileH, halfW, halfH))
                {
                    outX = x + dx;
                    outY -= off;
                    anyMoved = true;
                    break;
                }
            }
        }

        if (dy != 0f && MathF.Abs(outY - y) < 0.01f && MathF.Abs(dy) >= MathF.Abs(dx) * 0.4f)
        {
            ReadOnlySpan<float> nudges = stackalloc float[5] { 1.8f, 3.8f, 6.0f, 8.0f, 9.8f };
            float prefSign = dx != 0f ? MathF.CopySign(1f, dx) : (((((int)MathF.Floor(x / tileW) + 0.5f) * tileW - x) >= 0f) ? 1f : -1f);
            for (int n = 0; n < nudges.Length; n++)
            {
                float off = nudges[n] * prefSign;
                if (CanStandAt(layer, outX + off, y + dy, tileW, tileH, halfW, halfH))
                {
                    outX += off;
                    outY = y + dy;
                    anyMoved = true;
                    break;
                }
                if (CanStandAt(layer, outX - off, y + dy, tileW, tileH, halfW, halfH))
                {
                    outX -= off;
                    outY = y + dy;
                    anyMoved = true;
                    break;
                }
            }
        }
        return anyMoved;
    }
}
