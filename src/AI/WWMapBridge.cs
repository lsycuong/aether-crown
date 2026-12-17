using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public readonly record struct WWConnectivityReport(
    bool CanReachLand,
    bool CanReachHover,
    bool CanReachWater,
    bool CanReachAir,
    bool HasCliffBarrier,
    bool HasWaterBarrier,
    bool HasChokepoint)
{
    public bool IsLandBlocked => !CanReachLand;
    public bool NeedsAmphibiousOrAir => !CanReachLand && (CanReachHover || CanReachWater || CanReachAir);
}

/// <summary>
/// 1:1 C# port of WWMapBridge.java + terrain connectivity, cliff/water/chokepoint detection,
/// and LandingShore beachhead search across Land, Hover, Water, and Air pathing layers.
/// </summary>
public static class WWMapBridge
{
    public static float GetMapWidth(SimWorld world)
        => world.CurrentMap != null ? MathF.Max(400f, world.CurrentMap.WorldWidth) : 2000f;

    public static float GetMapHeight(SimWorld world)
        => world.CurrentMap != null ? MathF.Max(400f, world.CurrentMap.WorldHeight) : 2000f;

    public static int GetTileSizeX(SimWorld world)
        => world.CurrentMap != null ? world.CurrentMap.TileWidth : 20;

    public static int GetTileSizeY(SimWorld world)
        => world.CurrentMap != null ? world.CurrentMap.TileHeight : 20;

    public static int GetPoolCount(SimWorld world)
        => world.CurrentMap != null ? world.CurrentMap.ResourcePools.Count : 0;

    public static float GetPoolWorldX(SimWorld world, int index)
        => world.Pathing.TileToWorldCenterX(world.CurrentMap!.ResourcePools[index].TileX);

    public static float GetPoolWorldY(SimWorld world, int index)
        => world.Pathing.TileToWorldCenterY(world.CurrentMap!.ResourcePools[index].TileY);

    public static int WorldToTileX(SimWorld world, float wx)
        => world.Pathing.WorldToTileX(wx);

    public static int WorldToTileY(SimWorld world, float wy)
        => world.Pathing.WorldToTileY(wy);

    public static bool InTileBounds(SimWorld world, int tx, int ty)
        => world.CurrentMap != null && world.CurrentMap.InBounds(tx, ty);

    public static bool IsPoolFreeAtWorld(SimWorld world, float wx, float wy)
    {
        if (world.CurrentMap == null) return false;
        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        float cx = world.Pathing.TileToWorldCenterX(tx);
        float cy = world.Pathing.TileToWorldCenterY(ty);
        Span<int> hits = stackalloc int[8];
        int n = world.SpatialGrid.QueryRadius(world.Store, cx, cy, 28f, SpatialHashGrid.PlaneGround, hits);
        for (int i = 0; i < n; i++)
        {
            int s = hits[i];
            if ((world.Store.Flags[s] & (UnitFlags.Building | UnitFlags.Extractor)) == (UnitFlags.Building | UnitFlags.Extractor))
                return false;
            if ((world.Store.Flags[s] & UnitFlags.Building) != 0)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Checks connectivity between (x1, y1) and (x2, y2) on a specific layer, safely snapping
    /// out of building footprints (radius up to 6 tiles) so HQ/Extractor centers never false-negative.
    /// </summary>
    public static bool CanReachSafe(PathingWorld pathing, float x1, float y1, float x2, float y2, MovementType moveType, int snapRadius = 6)
    {
        if (pathing.Width <= 0 || pathing.Height <= 0) return false;
        if (moveType == MovementType.Air || moveType == MovementType.None) return true;

        PathLayerGrid layer = pathing.GetLayer(moveType);
        PathingWorld.EnsureRegionsUpToDate(layer);

        int tx1 = pathing.WorldToTileX(x1);
        int ty1 = pathing.WorldToTileY(y1);
        int tx2 = pathing.WorldToTileX(x2);
        int ty2 = pathing.WorldToTileY(y2);

        if (!layer.IsPassable(tx1, ty1))
        {
            if (!PathingWorld.TryFindNearestPassableTile(layer, tx1, ty1, snapRadius, out tx1, out ty1))
                return false;
        }
        if (!layer.IsPassable(tx2, ty2))
        {
            if (!PathingWorld.TryFindNearestPassableTile(layer, tx2, ty2, snapRadius, out tx2, out ty2))
                return false;
        }
        return layer.CanReach(tx1, ty1, tx2, ty2);
    }

    public static WWConnectivityReport AnalyzeConnectivity(SimWorld world, float x1, float y1, float x2, float y2)
    {
        if (world.CurrentMap == null)
            return default;

        PathingWorld p = world.Pathing;
        bool land = CanReachSafe(p, x1, y1, x2, y2, MovementType.Land);
        bool hover = CanReachSafe(p, x1, y1, x2, y2, MovementType.Hover);
        bool water = CanReachSafe(p, x1, y1, x2, y2, MovementType.Water, snapRadius: 20);
        bool air = true;

        bool overCliff = CanReachSafe(p, x1, y1, x2, y2, MovementType.OverCliff);
        bool hasWaterBarrier = !land && hover;
        bool hasCliffBarrier = !land && !hover && overCliff;

        if (!hasCliffBarrier && !land && !hover)
        {
            // Distinguish deep water island vs cliff-ringed plateau by checking straight-line terrain flags
            hasWaterBarrier = LineContainsTerrain(world.CurrentMap, p.WorldToTileX(x1), p.WorldToTileY(y1),
                p.WorldToTileX(x2), p.WorldToTileY(y2), TileTerrainFlags.Water);
            hasCliffBarrier = !hasWaterBarrier || LineContainsTerrain(world.CurrentMap, p.WorldToTileX(x1), p.WorldToTileY(y1),
                p.WorldToTileX(x2), p.WorldToTileY(y2), TileTerrainFlags.Cliff);
        }

        bool chokepoint = land && DetectChokepointAlongLine(world.CurrentMap, p, x1, y1, x2, y2);
        return new WWConnectivityReport(land, hover, water, air, hasCliffBarrier, hasWaterBarrier, chokepoint);
    }

    private static bool LineContainsTerrain(RwTmxMap map, int x0, int y0, int x1, int y1, TileTerrainFlags flag)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps <= 0) return false;
        int stride = Math.Max(1, steps / 48);
        for (int s = 0; s <= steps; s += stride)
        {
            int tx = x0 + (x1 - x0) * s / steps;
            int ty = y0 + (y1 - y0) * s / steps;
            if ((map.GetTerrainFlags(tx, ty) & flag) != 0)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Detects if the straight line between (x1, y1) and (x2, y2) crosses impassable terrain (requiring a bridge/detour)
    /// or passes through a narrow 1-2 tile Land corridor (Clearance <= 2).
    /// </summary>
    public static bool DetectChokepointAlongLine(RwTmxMap map, PathingWorld pathing, float x1, float y1, float x2, float y2)
    {
        PathLayerGrid land = pathing.GetLayer(MovementType.Land);
        int tx0 = pathing.WorldToTileX(x1);
        int ty0 = pathing.WorldToTileY(y1);
        int tx1 = pathing.WorldToTileX(x2);
        int ty1 = pathing.WorldToTileY(y2);
        int steps = Math.Max(Math.Abs(tx1 - tx0), Math.Abs(ty1 - ty0));
        if (steps < 4) return false;

        int impassableHits = 0;
        int narrowHits = 0;
        for (int s = 1; s < steps; s++)
        {
            int tx = tx0 + (tx1 - tx0) * s / steps;
            int ty = ty0 + (ty1 - ty0) * s / steps;
            if (!land.IsPassable(tx, ty))
            {
                impassableHits++;
                if (impassableHits >= 2) return true;
            }
            else if (land.Clearance[ty * land.Width + tx] <= 2)
            {
                narrowHits++;
                if (narrowHits >= 3) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Finds the closest valid amphibious landing shore tile near (targetX, targetY) that:
    /// 1) Lies in (targetX, targetY)'s Land connected component (so unloaded land units can walk to target), AND
    /// 2) Borders Water/Hover tiles reachable from (fromX, fromY) when requireWaterAccess is true (or any water shore for dropships).
    /// </summary>
    public static bool TryFindLandingShore(
        SimWorld world,
        float fromX,
        float fromY,
        float targetX,
        float targetY,
        bool requireWaterFromOrigin,
        out float shoreWorldX,
        out float shoreWorldY,
        WWIntel? intel = null,
        int teamId = -1)
    {
        shoreWorldX = 0f;
        shoreWorldY = 0f;
        if (world.CurrentMap == null) return false;

        PathingWorld p = world.Pathing;
        PathLayerGrid land = p.GetLayer(MovementType.Land);
        PathLayerGrid water = p.GetLayer(MovementType.Water);
        PathLayerGrid hover = p.GetLayer(MovementType.Hover);
        PathingWorld.EnsureRegionsUpToDate(land);
        PathingWorld.EnsureRegionsUpToDate(water);
        PathingWorld.EnsureRegionsUpToDate(hover);

        int ttx = p.WorldToTileX(targetX);
        int tty = p.WorldToTileY(targetY);
        if (!land.IsPassable(ttx, tty))
        {
            if (!PathingWorld.TryFindNearestPassableTile(land, ttx, tty, 8, out ttx, out tty))
                return false;
        }
        int targetLandRegion = land.GetRegion(ttx, tty);
        if (targetLandRegion <= 0) return false;

        int originWaterRegion = 0;
        int originHoverRegion = 0;
        if (requireWaterFromOrigin)
        {
            int ftx = p.WorldToTileX(fromX);
            int fty = p.WorldToTileY(fromY);
            if (PathingWorld.TryFindNearestPassableTile(water, ftx, fty, 35, out int wx, out int wy))
                originWaterRegion = water.GetRegion(wx, wy);
            if (PathingWorld.TryFindNearestPassableTile(hover, ftx, fty, 12, out int hx, out int hy))
                originHoverRegion = hover.GetRegion(hx, hy);
            if (originWaterRegion <= 0 && originHoverRegion <= 0)
                return false;
        }

        int ftxOrig = p.WorldToTileX(fromX);
        int ftyOrig = p.WorldToTileY(fromY);
        int w = land.Width;
        int h = land.Height;
        int maxR = Math.Min(Math.Max(w, h), 96);
        float bestScore = float.MaxValue;
        int bestX = -1, bestY = -1;

        int minX = Math.Max(1, ttx - maxR);
        int maxX = Math.Min(w - 2, ttx + maxR);
        int minY = Math.Max(1, tty - maxR);
        int maxY = Math.Min(h - 2, tty + maxR);

        for (int y = minY; y <= maxY; y++)
        {
            int row = y * w;
            for (int x = minX; x <= maxX; x++)
            {
                int idx = row + x;
                int landReg = land.RegionId.Length > 0 ? land.RegionId[idx] : land.GetRegion(x, y);
                if (!land.IsPassableIdx(idx) || landReg != targetLandRegion)
                    continue;

                // Must border passable Water or Hover-water within 1..2 tiles
                bool hasAdjacentReachableSea = false;
                for (int dy = -2; dy <= 2 && !hasAdjacentReachableSea; dy++)
                {
                    int ny = y + dy;
                    if ((uint)ny >= (uint)h) continue;
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx;
                        if ((uint)nx >= (uint)w) continue;
                        if (water.IsPassable(nx, ny))
                        {
                            if (!requireWaterFromOrigin ||
                                (originWaterRegion > 0 && water.GetRegion(nx, ny) == originWaterRegion) ||
                                (originHoverRegion > 0 && hover.GetRegion(nx, ny) == originHoverRegion))
                            {
                                hasAdjacentReachableSea = true;
                                break;
                            }
                        }
                    }
                }
                if (!hasAdjacentReachableSea) continue;

                float dtTarget = MathF.Sqrt((x - ttx) * (x - ttx) + (y - tty) * (y - tty));
                float dtOrigin = MathF.Sqrt((x - ftxOrig) * (x - ftxOrig) + (y - ftyOrig) * (y - ftyOrig));
                float score = dtTarget + 0.35f * dtOrigin;
                if (intel != null && teamId >= 0)
                {
                    float wx = p.TileToWorldCenterX(x);
                    float wy = p.TileToWorldCenterY(y);
                    float td = intel.GetEnemyTurretDensityAt(world, teamId, wx, wy);
                    var tb = intel.GetEnemyThreatBreakdownAt(world, teamId, wx, wy, cellRadius: 1);
                    score += td * 45f + tb.DefensePower * 0.08f + tb.AirPower * 0.04f;
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    bestX = x;
                    bestY = y;
                }
            }
        }

        if (bestX < 0) return false;
        shoreWorldX = p.TileToWorldCenterX(bestX);
        shoreWorldY = p.TileToWorldCenterY(bestY);
        return true;
    }
}
