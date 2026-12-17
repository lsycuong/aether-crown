using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

/// <summary>
/// Owns all 8 PathLayerGrids, the multi-threaded FlowFieldCache, and LocalAStar.
/// Provides O(1) world-to-tile conversion, connectivity queries, and dynamic obstacle updates.
/// </summary>
public sealed class PathingWorld : IDisposable
{
    public const int LayerCount = 8;

    private PathLayerGrid[] _layers = Array.Empty<PathLayerGrid>();
    private FlowFieldCache? _flowCache;
    private int[] _regionBfsScratch = Array.Empty<int>();
    private RwTmxMap? _bakedMap;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int TileWidth { get; private set; } = OpenWorldGenerator.TilePx;
    public int TileHeight { get; private set; } = OpenWorldGenerator.TilePx;
    public float WorldWidth => Width * TileWidth;
    public float WorldHeight => Height * TileHeight;

    public LocalAStar LocalAStar { get; } = new();
    public FlowFieldCache? FlowCache => _flowCache;

    public bool IsBakedFor(RwTmxMap? map)
        => map != null && ReferenceEquals(_bakedMap, map) && _layers.Length == LayerCount && Width == map.Width && Height == map.Height;

    public bool IsHpaMode { get; private set; }

    public void BakeFromMap(RwTmxMap map)
    {
        _flowCache?.Dispose();

        Width = map.Width;
        Height = map.Height;
        TileWidth = map.TileWidth;
        TileHeight = map.TileHeight;
        long totalTiles = (long)Width * Height;
        IsHpaMode = map.IsProcedural || totalTiles > 1024L * 1024L;

        _layers = new PathLayerGrid[LayerCount];
        int len = Width * Height;
        if (!IsHpaMode && _regionBfsScratch.Length < len)
            _regionBfsScratch = new int[len];

        Parallel.For(0, LayerCount, i =>
        {
            var moveType = (MovementType)i;
            var layer = new PathLayerGrid(moveType, Width, Height, allocateFullRegionIds: !IsHpaMode);
            if (moveType == MovementType.Air || moveType == MovementType.None)
            {
                layer.BakeFromMap(map, Array.Empty<int>(), buildHpaInsteadOfFullRegions: IsHpaMode);
            }
            else if (IsHpaMode)
            {
                layer.BakeFromMap(map, Array.Empty<int>(), buildHpaInsteadOfFullRegions: true);
            }
            else
            {
                int[] scratch = ArrayPool<int>.Shared.Rent(len);
                try
                {
                    layer.BakeFromMap(map, scratch, buildHpaInsteadOfFullRegions: false);
                }
                finally
                {
                    ArrayPool<int>.Shared.Return(scratch);
                }
            }
            _layers[i] = layer;
        });

        _bakedMap = map;
        _flowCache = new FlowFieldCache(_layers, localWindowSize: IsHpaMode ? 128 : 0);
    }

    public int StepDirtySectors(int maxSectorsPerTick = 2)
    {
        if (!IsHpaMode || _layers.Length != LayerCount) return 0;
        int budget = maxSectorsPerTick;
        int totalProcessed = 0;
        for (int i = 0; i < LayerCount && budget > 0; i++)
        {
            HpaSectorGraph? hpa = _layers[i].HpaGraph;
            if (hpa == null) continue;
            int done = hpa.ProcessDirtySectors(_layers[i], budget);
            totalProcessed += done;
            budget -= done;
        }
        return totalProcessed;
    }

    public void ResetDynamicObstacles()
    {
        if (_layers.Length != LayerCount) return;
        for (int i = 0; i < LayerCount; i++)
            _layers[i].ResetDynamicObstacles();
        _flowCache?.Clear();
    }

    public void BeginBulkBuildingUpdate()
    {
        for (int i = 0; i < _layers.Length; i++)
            _layers[i].BeginBulkBuildingUpdate();
    }

    public void EndBulkBuildingUpdate()
    {
        if (_layers.Length == 0) return;
        Parallel.For(0, _layers.Length, i => _layers[i].EndBulkBuildingUpdate());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public PathLayerGrid GetLayer(MovementType type) => _layers[(int)type];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WorldToTileX(float wx) => Math.Clamp((int)(wx / TileWidth), 0, Width - 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WorldToTileY(float wy) => Math.Clamp((int)(wy / TileHeight), 0, Height - 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float TileToWorldCenterX(int tx) => (tx + 0.5f) * TileWidth;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float TileToWorldCenterY(int ty) => (ty + 0.5f) * TileHeight;

    public bool IsWorldPassable(float wx, float wy, MovementType moveType)
    {
        if (_layers.Length == 0) return false;
        int tx = (int)(wx / TileWidth);
        int ty = (int)(wy / TileHeight);
        return _layers[(int)moveType].IsPassable(tx, ty);
    }

    public bool CanReach(float x1, float y1, float x2, float y2, MovementType moveType)
    {
        if (_layers.Length == 0) return false;
        PathLayerGrid layer = _layers[(int)moveType];
        if (layer.RegionsDirty)
        {
            EnsureRegionsUpToDate(layer);
        }
        return layer.CanReach(WorldToTileX(x1), WorldToTileY(y1), WorldToTileX(x2), WorldToTileY(y2));
    }

    public void SetBuildingFootprint(int startTileX, int startTileY, int tileW, int tileH, bool blocked)
    {
        foreach (PathLayerGrid layer in _layers)
        {
            layer.SetBuildingRect(startTileX, startTileY, tileW, tileH, blocked);
        }
    }

    public void RefreshTilePassabilityFromMask(int tx, int ty, byte passabilityMask)
    {
        for (int i = 0; i < _layers.Length; i++)
        {
            bool passable = (passabilityMask & (1 << i)) != 0;
            _layers[i].SetStaticTilePassable(tx, ty, passable);
        }
    }

    [ThreadStatic]
    private static int[]? t_regionScratch;

    public static void EnsureRegionsUpToDate(PathLayerGrid layer)
    {
        if (!layer.RegionsDirty) return;
        lock (layer)
        {
            if (layer.RegionsDirty)
            {
                int need = layer.Width * layer.Height;
                int[]? scratch = t_regionScratch;
                if (scratch == null || scratch.Length < need)
                {
                    scratch = new int[need];
                    t_regionScratch = scratch;
                }
                layer.RebuildRegions(scratch);
            }
        }
    }

    /// <summary>
    /// Clamps (originX, originY) to the nearest Euclidean passable tile belonging to requiredRegionId
    /// (matching k_o.java isolated-group nearest-tile search). Falls back to full-map scan if beyond maxRadius.
    /// </summary>
    public static bool TryFindNearestPassableTileInRegion(
        PathLayerGrid layer,
        int requiredRegionId,
        int originX,
        int originY,
        int maxRadius,
        out int foundX,
        out int foundY)
    {
        int w = layer.Width;
        int h = layer.Height;
        int cx = Math.Clamp(originX, 0, w - 1);
        int cy = Math.Clamp(originY, 0, h - 1);

        if (requiredRegionId <= 0)
        {
            if (TryFindNearestPassableTile(layer, cx, cy, maxRadius, out foundX, out foundY))
                return true;
            maxRadius = Math.Max(w, h);
        }
        else
        {
            EnsureRegionsUpToDate(layer);
            int cIdx = cy * w + cx;
            if (layer.IsPassableIdx(cIdx) && layer.GetRegion(cx, cy) == requiredRegionId)
            {
                foundX = cx;
                foundY = cy;
                return true;
            }
        }

        int bestX = -1;
        int bestY = -1;
        int bestDistSq = int.MaxValue;

        for (int r = 1; r <= maxRadius; r++)
        {
            if (r * r >= bestDistSq)
                break;

            int minX = Math.Max(0, cx - r);
            int maxX = Math.Min(w - 1, cx + r);
            int minY = Math.Max(0, cy - r);
            int maxY = Math.Min(h - 1, cy + r);

            // Top and bottom rows of ring r
            int topY = cy - r;
            int botY = cy + r;
            for (int x = minX; x <= maxX; x++)
            {
                if (topY >= 0)
                {
                    int idx = topY * w + x;
                    if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(x, topY) == requiredRegionId))
                    {
                        int dSq = (x - cx) * (x - cx) + r * r;
                        if (dSq < bestDistSq) { bestDistSq = dSq; bestX = x; bestY = topY; }
                    }
                }
                if (botY < h)
                {
                    int idx = botY * w + x;
                    if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(x, botY) == requiredRegionId))
                    {
                        int dSq = (x - cx) * (x - cx) + r * r;
                        if (dSq < bestDistSq) { bestDistSq = dSq; bestX = x; bestY = botY; }
                    }
                }
            }

            // Left and right columns of ring r (excluding corners already checked)
            int leftX = cx - r;
            int rightX = cx + r;
            int innerMinY = Math.Max(0, cy - r + 1);
            int innerMaxY = Math.Min(h - 1, cy + r - 1);
            for (int y = innerMinY; y <= innerMaxY; y++)
            {
                if (leftX >= 0)
                {
                    int idx = y * w + leftX;
                    if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(leftX, y) == requiredRegionId))
                    {
                        int dSq = r * r + (y - cy) * (y - cy);
                        if (dSq < bestDistSq) { bestDistSq = dSq; bestX = leftX; bestY = y; }
                    }
                }
                if (rightX < w)
                {
                    int idx = y * w + rightX;
                    if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(rightX, y) == requiredRegionId))
                    {
                        int dSq = r * r + (y - cy) * (y - cy);
                        if (dSq < bestDistSq) { bestDistSq = dSq; bestX = rightX; bestY = y; }
                    }
                }
            }
        }

        if (bestX >= 0)
        {
            foundX = bestX;
            foundY = bestY;
            return true;
        }

        // Coarse strided scan + local refine avoids 490K-tile main-thread stall when target lies far across cliffs/water
        const int stride = 4;
        int coarseX = -1, coarseY = -1;
        for (int y = 0; y < h; y += stride)
        {
            int rowBase = y * w;
            int dy = y - cy;
            int dySq = dy * dy;
            if (dySq >= bestDistSq) continue;

            for (int x = 0; x < w; x += stride)
            {
                int idx = rowBase + x;
                if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(x, y) == requiredRegionId))
                {
                    int dx = x - cx;
                    int dSq = dx * dx + dySq;
                    if (dSq < bestDistSq) { bestDistSq = dSq; coarseX = x; coarseY = y; bestX = x; bestY = y; }
                }
            }
        }

        if (coarseX >= 0)
        {
            int rMinY = Math.Max(0, coarseY - stride);
            int rMaxY = Math.Min(h - 1, coarseY + stride);
            int rMinX = Math.Max(0, coarseX - stride);
            int rMaxX = Math.Min(w - 1, coarseX + stride);
            for (int y = rMinY; y <= rMaxY; y++)
            {
                int rowBase = y * w;
                int dy = y - cy;
                for (int x = rMinX; x <= rMaxX; x++)
                {
                    int idx = rowBase + x;
                    if (layer.IsPassableIdx(idx) && (requiredRegionId <= 0 || layer.GetRegion(x, y) == requiredRegionId))
                    {
                        int dx = x - cx;
                        int dSq = dx * dx + dy * dy;
                        if (dSq < bestDistSq) { bestDistSq = dSq; bestX = x; bestY = y; }
                    }
                }
            }
        }

        foundX = bestX;
        foundY = bestY;
        return bestX >= 0;
    }

    public static bool TryFindNearestPassableTile(
        PathLayerGrid layer,
        int originX,
        int originY,
        int maxRadius,
        out int foundX,
        out int foundY)
    {
        if (layer.IsPassable(originX, originY))
        {
            foundX = originX;
            foundY = originY;
            return true;
        }

        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                if (layer.IsPassable(originX + dx, originY - r))
                {
                    foundX = originX + dx;
                    foundY = originY - r;
                    return true;
                }
                if (layer.IsPassable(originX + dx, originY + r))
                {
                    foundX = originX + dx;
                    foundY = originY + r;
                    return true;
                }
            }
            for (int dy = -r + 1; dy <= r - 1; dy++)
            {
                if (layer.IsPassable(originX - r, originY + dy))
                {
                    foundX = originX - r;
                    foundY = originY + dy;
                    return true;
                }
                if (layer.IsPassable(originX + r, originY + dy))
                {
                    foundX = originX + r;
                    foundY = originY + dy;
                    return true;
                }
            }
        }

        foundX = originX;
        foundY = originY;
        return false;
    }

    public void Dispose()
    {
        _flowCache?.Dispose();
        _flowCache = null;
    }
}
