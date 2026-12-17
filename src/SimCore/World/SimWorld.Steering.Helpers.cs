using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private readonly System.Collections.Generic.Dictionary<(int Layer, int Region, int GoalX, int GoalY), (int Rx, int Ry)> _drainClampCache = new(64);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float WrapAngleFast(float diff)
    {
        if (diff > MathF.PI) return diff - MathF.Tau;
        if (diff < -MathF.PI) return diff + MathF.Tau;
        return diff;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float StepHeadingWithAccel(float current, ref float turnVel, float target, float maxTurnRate, float turnAccel, float dt)
    {
        float diff = WrapAngleFast(target - current);
        float absDiff = MathF.Abs(diff);
        if (absDiff < 0.0005f)
        {
            turnVel = 0f;
            return target;
        }

        if (turnAccel <= 0f)
        {
            turnVel = 0f;
            float maxStep = maxTurnRate * dt;
            return absDiff <= maxStep ? target : WrapAngleFast(current + MathF.CopySign(maxStep, diff));
        }

        float dir = diff > 0f ? 1f : -1f;
        float tv = turnVel;
        float stopDist = (tv * tv) / (2f * turnAccel);
        float desiredTv = absDiff <= stopDist ? dir * MathF.Min(maxTurnRate, turnAccel * 0.05f) : dir * maxTurnRate;
        float tvStep = turnAccel * dt;
        float dv = desiredTv - tv;
        tv = MathF.Abs(dv) <= tvStep ? desiredTv : tv + MathF.CopySign(tvStep, dv);

        float angStep = tv * dt;
        if (MathF.Abs(angStep) >= absDiff && (angStep * diff) > 0f)
        {
            turnVel = 0f;
            return target;
        }

        turnVel = tv;
        return WrapAngleFast(current + angStep);
    }

    internal static bool TryCornerEscapeSlide(
        PathLayerGrid layer,
        int curTileX,
        int curTileY,
        float px,
        float py,
        float stepMag,
        float steerX,
        float steerY,
        float rad,
        float worldW,
        float worldH,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        out float outX,
        out float outY,
        out float outVx,
        out float outVy,
        bool checkFootprint = false)
    {
        float bestStandScore = -1e9f;
        float bestStandDx = 0f, bestStandDy = 0f;
        bool foundStand = false;
        float bestScore = -1e9f;
        float bestDx = 0f, bestDy = 0f;
        bool found = false;
        byte[] clr = layer.Clearance;
        int w = layer.Width;

        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oy == 0) continue;
                int nx = curTileX + ox;
                int ny = curTileY + oy;
                if (!layer.IsPassable(nx, ny)) continue;
                if (ox != 0 && oy != 0 && (!layer.IsPassable(nx, curTileY) || !layer.IsPassable(curTileX, ny)))
                    continue;

                float tx = (nx + 0.5f) * tileW - px;
                float ty = (ny + 0.5f) * tileH - py;
                float m = MathF.Sqrt(tx * tx + ty * ty);
                if (m < 0.001f) continue;
                float ux = tx / m;
                float uy = ty / m;
                float score = ux * steerX + uy * steerY + clr[ny * w + nx] * 0.12f;

                if (checkFootprint)
                {
                    float candX = Math.Clamp(px + ux * stepMag, rad, worldW - rad);
                    float candY = Math.Clamp(py + uy * stepMag, rad, worldH - rad);
                    if (global::AetherCrown.SimCore.Actors.ActorMotionSystem.CanStandAt(layer, candX, candY, tileW, tileH, rad, global::AetherCrown.SimCore.Actors.ActorMotionSystem.CollisionHalfHeight))
                    {
                        if (score > bestStandScore)
                        {
                            bestStandScore = score;
                            bestStandDx = ux;
                            bestStandDy = uy;
                            foundStand = true;
                        }
                    }
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    bestDx = ux;
                    bestDy = uy;
                    found = true;
                }
            }
        }

        if (foundStand || found)
        {
            float useDx = foundStand ? bestStandDx : bestDx;
            float useDy = foundStand ? bestStandDy : bestDy;
            float cx = Math.Clamp(px + useDx * stepMag, rad, worldW - rad);
            float cy = Math.Clamp(py + useDy * stepMag, rad, worldH - rad);
            int ctx = Math.Clamp((int)(cx * invTileW), 0, layer.Width - 1);
            int cty = Math.Clamp((int)(cy * invTileH), 0, layer.Height - 1);
            if (foundStand || layer.IsPassable(ctx, cty))
            {
                outX = cx;
                outY = cy;
                outVx = useDx * 40f;
                outVy = useDy * 40f;
                return true;
            }
        }

        outX = px;
        outY = py;
        outVx = 0f;
        outVy = 0f;
        return false;
    }

    private bool TryLocalAStarSteer(
        int s,
        LocalAStar localAStar,
        PathLayerGrid layer,
        float px,
        float py,
        float txWorld,
        float tyWorld,
        int curTx,
        int curTy,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        out float steerX,
        out float steerY,
        bool requireGoal = false,
        bool allowEscapeDetour = false,
        int maxExpansions = 768,
        SpatialHashGrid? spatialGrid = null,
        int gridW = 0,
        int gridH = 0,
        float cacheDetourSec = 0f)
    {
        int goalTx = Math.Clamp((int)(txWorld * invTileW), 0, layer.Width - 1);
        int goalTy = Math.Clamp((int)(tyWorld * invTileH), 0, layer.Height - 1);
        if (localAStar.TryFindDetourWaypoint(
                layer, curTx, curTy, goalTx, goalTy, out int wx, out int wy,
                requireGoal: requireGoal,
                allowEscapeDetour: allowEscapeDetour,
                maxExpansions: maxExpansions,
                spatialGrid: spatialGrid,
                gridPlaneBase: 0,
                gridW: gridW,
                gridH: gridH,
                tileW: tileW,
                tileH: tileH))
        {
            float wpWorldX = (wx + 0.5f) * tileW;
            float wpWorldY = (wy + 0.5f) * tileH;
            float wpX = wpWorldX - px;
            float wpY = wpWorldY - py;
            float wpMag = MathF.Sqrt(wpX * wpX + wpY * wpY);
            if (wpMag > 0.001f)
            {
                if (cacheDetourSec > 0f)
                {
                    Store.DetourX[s] = wpWorldX;
                    Store.DetourY[s] = wpWorldY;
                    Store.DetourTimer[s] = cacheDetourSec;
                }
                steerX = wpX / wpMag;
                steerY = wpY / wpMag;
                return true;
            }
        }
        steerX = 0f;
        steerY = 0f;
        return false;
    }

    internal static bool TryQuantizeFlowGoal(
        PathLayerGrid layer, int unitRegion, int curTx, int curTy, int goalTx, int goalTy, out int ffTx, out int ffTy)
    {
        if (layer.HpaGraph != null &&
            (Math.Abs(goalTx - curTx) > 48 || Math.Abs(goalTy - curTy) > 48) &&
            HpaPathfinder.TryFindNextSubgoal(layer.HpaGraph, curTx, curTy, goalTx, goalTy, out int subTx, out int subTy, out _))
        {
            ffTx = subTx;
            ffTy = subTy;
            return true;
        }

        int dtx = goalTx - curTx, dty = goalTy - curTy;
        int dTileSq = dtx * dtx + dty * dty;
        ffTx = goalTx;
        ffTy = goalTy;
        if (dTileSq <= 64 && FlowField.IsDirectRayClear(layer, curTx, curTy, goalTx, goalTy, 10))
            return false;

        if (dTileSq > 2500)
        {
            int qx16 = Math.Clamp((goalTx & ~15) + 8, 0, layer.Width - 1);
            int qy16 = Math.Clamp((goalTy & ~15) + 8, 0, layer.Height - 1);
            if (TrySnapQuantizedAnchor(layer, unitRegion, qx16, qy16, goalTx, goalTy, 4, out ffTx, out ffTy))
                return true;
        }

        if (dTileSq > 256)
        {
            int qx = Math.Clamp((goalTx & ~7) + 4, 0, layer.Width - 1);
            int qy = Math.Clamp((goalTy & ~7) + 4, 0, layer.Height - 1);
            if (TrySnapQuantizedAnchor(layer, unitRegion, qx, qy, goalTx, goalTy, 3, out ffTx, out ffTy))
                return true;
        }

        if (dTileSq > 64)
        {
            int qx4 = Math.Clamp((goalTx & ~3) + 2, 0, layer.Width - 1);
            int qy4 = Math.Clamp((goalTy & ~3) + 2, 0, layer.Height - 1);
            if (TrySnapQuantizedAnchor(layer, unitRegion, qx4, qy4, goalTx, goalTy, 2, out ffTx, out ffTy))
                return true;
        }
        return true;
    }

    private static bool TrySnapQuantizedAnchor(
        PathLayerGrid layer, int unitRegion, int qx, int qy, int goalTx, int goalTy, int searchRad, out int outX, out int outY)
    {
        if (layer.IsPassable(qx, qy) && (unitRegion <= 0 || layer.GetRegion(qx, qy) == unitRegion))
        {
            outX = qx;
            outY = qy;
            return true;
        }

        for (int r = 1; r <= searchRad; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    int nx = qx + dx, ny = qy + dy;
                    if (layer.IsPassable(nx, ny) && (unitRegion <= 0 || layer.GetRegion(nx, ny) == unitRegion))
                    {
                        outX = nx;
                        outY = ny;
                        return true;
                    }
                }
            }
        }

        outX = goalTx;
        outY = goalTy;
        return false;
    }

    /// <summary>
    /// Exact 1:1 port of Java units.y.a(float, l, float, float) + units.aq.a(...):
    /// segment-vs-tile-edge wall sliding at tileEdge ± 0.01f, plus impassable-tile escape
    /// when the unit's current tile is already blocked and the target tile is statically passable.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ResolveTileSlideJava(
        PathLayerGrid layer,
        float oldPx,
        float oldPy,
        float newPx,
        float newPy,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        out float outX,
        out float outY,
        out bool hitWall)
    {
        float oldXf = oldPx * invTileW;
        float oldYf = oldPy * invTileH;
        float newXf = newPx * invTileW;
        float newYf = newPy * invTileH;

        int oldTx = (int)MathF.Floor(oldXf);
        int oldTy = (int)MathF.Floor(oldYf);
        int newTx = (int)MathF.Floor(newXf);
        int newTy = (int)MathF.Floor(newYf);

        if ((oldTx == newTx && oldTy == newTy) || layer.IsPassable(newTx, newTy))
        {
            outX = newPx;
            outY = newPy;
            hitWall = false;
            return true;
        }

        // Java units.y.a lines 2027-2069: if already inside an impassable tile (e.g. pushed by crowd or building placed),
        // allow moving into any statically-passable tile (!l.b) so unit can escape cleanly.
        if (!layer.IsPassable(oldTx, oldTy) &&
            (uint)newTx < (uint)layer.Width && (uint)newTy < (uint)layer.Height &&
            layer.StaticCost[newTy * layer.Width + newTx] >= 0)
        {
            outX = newPx;
            outY = newPy;
            hitWall = false;
            return true;
        }

        bool hasSlide = false;
        float slideXf = newXf;
        float slideYf = newYf;
        bool fullBlock = false;

        if (oldTx != newTx && oldTy != newTy)
        {
            bool blockY = !layer.IsPassable(oldTx, newTy);
            bool blockX = !layer.IsPassable(newTx, oldTy);
            if (blockY && blockX)
            {
                fullBlock = true;
                slideXf = oldXf;
                slideYf = oldYf;
                hasSlide = true;
            }
            if (!hasSlide && blockY)
                hasSlide = TrySlideAgainstTileJava(layer, oldXf, oldYf, newXf, newYf, oldTx, newTy, out slideXf, out slideYf);
            if (!hasSlide && blockX)
                hasSlide = TrySlideAgainstTileJava(layer, oldXf, oldYf, newXf, newYf, newTx, oldTy, out slideXf, out slideYf);
        }

        if (!hasSlide)
            hasSlide = TrySlideAgainstTileJava(layer, oldXf, oldYf, newXf, newYf, newTx, newTy, out slideXf, out slideYf);

        if (!hasSlide)
        {
            fullBlock = true;
            slideXf = oldXf;
            slideYf = oldYf;
        }

        if (fullBlock)
        {
            outX = oldPx;
            outY = oldPy;
            hitWall = true;
            return false;
        }

        int finalTx = (int)MathF.Floor(slideXf);
        int finalTy = (int)MathF.Floor(slideYf);
        if (!layer.IsPassable(finalTx, finalTy))
        {
            outX = oldPx;
            outY = oldPy;
            hitWall = true;
            return false;
        }

        outX = slideXf * tileW;
        outY = slideYf * tileH;
        hitWall = true;
        return true;
    }

    /// <summary>
    /// Exact Java units.aq.a(ao, x0, y0, x1, y1, tx, ty, false):
    /// intersects segment (x0,y0)->(x1,y1) against the exposed faces of tile [tx..tx+1, ty..ty+1]
    /// and clamps the blocked coordinate to edge ± 0.01f while preserving the free coordinate.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TrySlideAgainstTileJava(
        PathLayerGrid layer,
        float x0, float y0, float x1, float y1,
        int tx, int ty,
        out float outXf, out float outYf)
    {
        int face = -1; // 0=right(tx+1), 1=bottom(ty+1), 2=left(tx), 3=top(ty)
        float rx0 = tx, ry0 = ty, rx1 = tx + 1, ry1 = ty + 1;

        if (y0 < y1)
        {
            if (layer.IsPassable(tx, ty - 1) && SegmentsIntersect(x0, y0, x1, y1, rx0, ry0, rx1, ry0))
                face = 3;
        }
        else if (y0 > y1)
        {
            if (layer.IsPassable(tx, ty + 1) && SegmentsIntersect(x0, y0, x1, y1, rx0, ry1, rx1, ry1))
                face = 1;
        }

        if (x0 < x1)
        {
            if (layer.IsPassable(tx - 1, ty) && SegmentsIntersect(x0, y0, x1, y1, rx0, ry0, rx0, ry1))
                face = 2;
        }
        else if (x0 > x1)
        {
            if (layer.IsPassable(tx + 1, ty) && SegmentsIntersect(x0, y0, x1, y1, rx1, ry0, rx1, ry1))
                face = 0;
        }

        if (face == -1)
        {
            outXf = x0;
            outYf = y0;
            return false;
        }

        outXf = x1;
        outYf = y1;
        if (face == 0) outXf = rx1 + 0.01f;
        else if (face == 2) outXf = rx0 - 0.01f;
        else if (face == 1) outYf = ry1 + 0.01f;
        else if (face == 3) outYf = ry0 - 0.01f;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SegmentsIntersect(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy)
    {
        float rX = bx - ax, rY = by - ay;
        float sX = dx - cx, sY = dy - cy;
        float denom = rX * sY - rY * sX;
        if (MathF.Abs(denom) < 1e-7f) return false;
        float qpx = cx - ax, qpy = cy - ay;
        float t = (qpx * sY - qpy * sX) / denom;
        float u = (qpx * rY - qpy * rX) / denom;
        return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
    }
}
