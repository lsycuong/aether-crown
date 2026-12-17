using System;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.AI;

/// <summary>
/// 1:1 C# counterpart of WWPathBoost.java: short-path prioritization (&lt; 120 Manhattan tiles),
/// solver concurrency budget from AetherAiConfig, and fast local reachability / clearance-aware nearest-passable clamps.
/// </summary>
public static class WWPathBoost
{
    public const int ShortPathManhattanThreshold = 120;

    public static int ComputeTargetSolverThreads(AetherAiConfig cfg, int cpuCores)
    {
        int desired = cfg.PathfindingThreads;
        if (desired <= 0)
            return Math.Clamp(cpuCores - 2, 2, 6);
        return Math.Clamp(desired, 1, 12);
    }

    public static bool IsHighPriorityShortPath(PathingWorld pathing, float x1, float y1, float x2, float y2)
    {
        int dx = Math.Abs(pathing.WorldToTileX(x1) - pathing.WorldToTileX(x2));
        int dy = Math.Abs(pathing.WorldToTileY(y1) - pathing.WorldToTileY(y2));
        return (dx + dy) < ShortPathManhattanThreshold;
    }

    public static bool TryClampToReachableTile(
        PathingWorld pathing,
        MovementType moveType,
        float originX,
        float originY,
        float destX,
        float destY,
        out float clampedX,
        out float clampedY)
    {
        clampedX = destX;
        clampedY = destY;
        if (moveType == MovementType.Air || moveType == MovementType.None)
            return true;

        PathLayerGrid layer = pathing.GetLayer(moveType);
        PathingWorld.EnsureRegionsUpToDate(layer);

        int ox = pathing.WorldToTileX(originX);
        int oy = pathing.WorldToTileY(originY);
        if (!layer.IsPassable(ox, oy) &&
            !PathingWorld.TryFindNearestPassableTile(layer, ox, oy, 8, out ox, out oy))
        {
            return false;
        }

        int requiredRegion = layer.GetRegion(ox, oy);
        int dx = pathing.WorldToTileX(destX);
        int dy = pathing.WorldToTileY(destY);
        if (PathingWorld.TryFindNearestPassableTileInRegion(layer, requiredRegion, dx, dy, 24, out int fx, out int fy))
        {
            clampedX = pathing.TileToWorldCenterX(fx);
            clampedY = pathing.TileToWorldCenterY(fy);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Finds a passable tile in the same connected component as (originX, originY) near (desiredX, desiredY)
    /// that satisfies Clearance >= minClearance (falling back to any passable tile in region if tight).
    /// </summary>
    public static bool TryFindOpenTileInRegion(
        PathingWorld pathing,
        MovementType moveType,
        float originX,
        float originY,
        float desiredX,
        float desiredY,
        byte minClearance,
        int searchRadiusTiles,
        out float outX,
        out float outY)
    {
        outX = desiredX;
        outY = desiredY;
        if (moveType == MovementType.Air || moveType == MovementType.None)
            return true;

        PathLayerGrid layer = pathing.GetLayer(moveType);
        PathingWorld.EnsureRegionsUpToDate(layer);

        int ox = pathing.WorldToTileX(originX);
        int oy = pathing.WorldToTileY(originY);
        if (!layer.IsPassable(ox, oy) &&
            !PathingWorld.TryFindNearestPassableTile(layer, ox, oy, 8, out ox, out oy))
        {
            return false;
        }

        int requiredRegion = layer.GetRegion(ox, oy);
        if (requiredRegion <= 0) return false;

        int cx = pathing.WorldToTileX(desiredX);
        int cy = pathing.WorldToTileY(desiredY);
        int w = layer.Width;
        int h = layer.Height;

        int bestX = -1;
        int bestY = -1;
        int bestDistSq = int.MaxValue;
        for (int r = 0; r <= searchRadiusTiles; r++)
        {
            if (r * r >= bestDistSq) break;
            int minX = Math.Max(0, cx - r);
            int maxX = Math.Min(w - 1, cx + r);
            int minY = Math.Max(0, cy - r);
            int maxY = Math.Min(h - 1, cy + r);
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * w;
                for (int x = minX; x <= maxX; x++)
                {
                    if (r > 0 && x != minX && x != maxX && y != minY && y != maxY) continue;
                    int idx = row + x;
                    int reg = layer.RegionId.Length > 0 ? layer.RegionId[idx] : layer.GetRegion(x, y);
                    if (!layer.IsPassableIdx(idx) || reg != requiredRegion) continue;
                    if (layer.Clearance[idx] < minClearance) continue;
                    int dSq = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestX = x;
                        bestY = y;
                    }
                }
            }
        }

        if (bestX >= 0)
        {
            outX = pathing.TileToWorldCenterX(bestX);
            outY = pathing.TileToWorldCenterY(bestY);
            return true;
        }

        if (PathingWorld.TryFindNearestPassableTileInRegion(layer, requiredRegion, cx, cy, searchRadiusTiles, out int fx, out int fy))
        {
            outX = pathing.TileToWorldCenterX(fx);
            outY = pathing.TileToWorldCenterY(fy);
            return true;
        }

        return false;
    }
}
