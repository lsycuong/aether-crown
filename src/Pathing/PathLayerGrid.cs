using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

/// <summary>
/// Per-movement-type pathing layer mirroring Aether Crown's gameFramework.k.i:
/// StaticCost (terrain), DynamicCost (buildings), Clearance (0..4 distance to obstacle),
/// and Connected Component RegionId for O(1) reachability queries.
/// </summary>
public sealed partial class PathLayerGrid
{
    public MovementType LayerType { get; }
    public int Width { get; }
    public int Height { get; }
    public int TileCount => Width * Height;

    /// <summary>-1 = impassable terrain, 0 = passable terrain.</summary>
    public readonly sbyte[] StaticCost;

    /// <summary>-1 = dynamically blocked (building/obstacle), 0 = clear.</summary>
    public readonly sbyte[] DynamicCost;

    /// <summary>Chebyshev clearance 0..4 (0 = blocked tile, 1..4 = distance to nearest obstacle).</summary>
    public readonly byte[] Clearance;

    /// <summary>Connected component ID (0 = impassable, >= 1 = connected region).</summary>
    public readonly int[] RegionId;

    public readonly Dictionary<int, int> RegionSizes = new();
    public HpaSectorGraph? HpaGraph { get; internal set; }

    private byte[]? _baseClearance;
    private int[]? _baseRegionId;
    private Dictionary<int, int>? _baseRegionSizes;
    private bool _hasDynamicModifications;
    private bool _regionsModifiedSinceBake;
    private bool _inBulkUpdate;
    private bool _bulkDirty;

    public volatile int Version = 1;
    public volatile bool RegionsDirty;

    public PathLayerGrid(MovementType layerType, int width, int height, bool allocateFullRegionIds = true)
    {
        LayerType = layerType;
        Width = width;
        Height = height;
        bool freePlane = layerType == MovementType.Air || layerType == MovementType.None;
        int len = freePlane ? 0 : width * height;
        StaticCost = new sbyte[len];
        DynamicCost = new sbyte[len];
        Clearance = new byte[len];
        RegionId = (!freePlane && allocateFullRegionIds) ? new int[len] : Array.Empty<int>();
    }

    public void BakeFromMap(RwTmxMap map, int[] bfsQueueScratch, bool buildHpaInsteadOfFullRegions = false)
    {
        int w = Width;
        int h = Height;
        int len = w * h;

        if (LayerType == MovementType.Air || LayerType == MovementType.None)
        {
            HpaGraph = null;
            RegionSizes.Clear();
            RegionSizes[1] = len;
            RegionsDirty = false;
            Version++;
            return;
        }

        int bit = 1 << (int)LayerType;
        byte[] passGrid = map.PassabilityGrid;

        for (int i = 0; i < len; i++)
        {
            StaticCost[i] = (passGrid[i] & bit) != 0 ? (sbyte)0 : (sbyte)-1;
            DynamicCost[i] = 0;
        }

        RecomputeClearanceFull();
        if (buildHpaInsteadOfFullRegions || RegionId.Length != len)
        {
            var hpa = new HpaSectorGraph(LayerType, w, h);
            hpa.BakeFull(this);
            HpaGraph = hpa;
            RegionsDirty = false;
        }
        else
        {
            HpaGraph = null;
            RebuildRegions(bfsQueueScratch);
        }
        _baseClearance = null;
        _baseRegionId = null;
        _baseRegionSizes = null;
        _hasDynamicModifications = false;
        _regionsModifiedSinceBake = false;
        Version++;
    }

    private void EnsureStaticClearanceSnapshot()
    {
        if (!_hasDynamicModifications && _baseClearance == null && LayerType != MovementType.Air && LayerType != MovementType.None)
            _baseClearance = (byte[])Clearance.Clone();
        _hasDynamicModifications = true;
    }

    private void EnsureStaticRegionSnapshot()
    {
        if (!_regionsModifiedSinceBake && _baseRegionId == null && LayerType != MovementType.Air && LayerType != MovementType.None)
        {
            _baseRegionId = (int[])RegionId.Clone();
            _baseRegionSizes = new Dictionary<int, int>(RegionSizes);
        }
        _regionsModifiedSinceBake = true;
    }

    public void ResetDynamicObstacles()
    {
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return;

        _inBulkUpdate = false;
        _bulkDirty = false;

        if (_hasDynamicModifications)
        {
            Array.Clear(DynamicCost, 0, DynamicCost.Length);
            if (_baseClearance != null && _baseClearance.Length == Clearance.Length)
                Array.Copy(_baseClearance, Clearance, Clearance.Length);
            else
                RecomputeClearanceFull();
            _hasDynamicModifications = false;
        }

        if (_regionsModifiedSinceBake)
        {
            if (_baseRegionId != null && _baseRegionId.Length == RegionId.Length)
            {
                Array.Copy(_baseRegionId, RegionId, RegionId.Length);
                RegionSizes.Clear();
                if (_baseRegionSizes != null)
                {
                    foreach (var kv in _baseRegionSizes)
                        RegionSizes[kv.Key] = kv.Value;
                }
                RegionsDirty = false;
            }
            else
            {
                RegionsDirty = true;
            }
            _regionsModifiedSinceBake = false;
        }
        else
        {
            RegionsDirty = false;
        }

        Version++;
    }

    public void BeginBulkBuildingUpdate()
    {
        _inBulkUpdate = true;
        _bulkDirty = false;
    }

    public void EndBulkBuildingUpdate()
    {
        bool dirty = _bulkDirty;
        _inBulkUpdate = false;
        _bulkDirty = false;
        if (!dirty || LayerType == MovementType.Air || LayerType == MovementType.None)
            return;

        RecomputeClearanceFull();
        RegionsDirty = true;
        Version++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPassable(int tx, int ty)
    {
        if ((uint)tx >= (uint)Width || (uint)ty >= (uint)Height)
            return false;
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return true;

        int idx = ty * Width + tx;
        return StaticCost[idx] >= 0 && DynamicCost[idx] >= 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPassableIdx(int idx)
    {
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return true;
        return StaticCost[idx] >= 0 && DynamicCost[idx] >= 0;
    }

    /// <summary>
    /// O(1) Chebyshev distance transform (radius capped at 4), matching [-3..+3] clearance window.
    /// </summary>
    public void RecomputeClearanceFull()
    {
        int w = Width;
        int h = Height;

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x;
                if (!IsPassableIdx(idx))
                {
                    Clearance[idx] = 0;
                    continue;
                }

                if (x == 0 || y == 0 || x == w - 1 || y == h - 1)
                {
                    Clearance[idx] = 1;
                    continue;
                }

                int left = Clearance[idx - 1];
                int up = Clearance[idx - w];
                int upLeft = Clearance[idx - w - 1];
                int m = Math.Min(left, Math.Min(up, upLeft)) + 1;
                Clearance[idx] = (byte)(m > 4 ? 4 : m);
            }
        }

        for (int y = h - 1; y >= 0; y--)
        {
            int row = y * w;
            for (int x = w - 1; x >= 0; x--)
            {
                int idx = row + x;
                if (Clearance[idx] == 0) continue;

                if (x == 0 || y == 0 || x == w - 1 || y == h - 1)
                {
                    Clearance[idx] = 1;
                    continue;
                }

                int right = Clearance[idx + 1];
                int down = Clearance[idx + w];
                int downRight = Clearance[idx + w + 1];
                int m = Math.Min(right, Math.Min(down, downRight)) + 1;
                if (m < Clearance[idx]) Clearance[idx] = (byte)m;
            }
        }
    }

    public void SetBuildingRect(int startX, int startY, int rectW, int rectH, bool blocked)
    {
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return;

        int minX = Math.Clamp(startX, 0, Width - 1);
        int minY = Math.Clamp(startY, 0, Height - 1);
        int maxX = Math.Clamp(startX + rectW - 1, 0, Width - 1);
        int maxY = Math.Clamp(startY + rectH - 1, 0, Height - 1);
        bool passabilityChanged = false;

        for (int y = minY; y <= maxY; y++)
        {
            int row = y * Width;
            for (int x = minX; x <= maxX; x++)
            {
                int idx = row + x;
                sbyte prev = DynamicCost[idx];
                sbyte next = blocked
                    ? (sbyte)(prev > -120 ? prev - 1 : -120)
                    : (sbyte)(prev < 0 ? prev + 1 : 0);
                DynamicCost[idx] = next;
                if ((prev >= 0) != (next >= 0))
                    passabilityChanged = true;
            }
        }

        if (!passabilityChanged)
            return;

        EnsureStaticClearanceSnapshot();

        if (_inBulkUpdate)
        {
            _bulkDirty = true;
            return;
        }

        // Recompute clearance locally in padded neighborhood [-4..+4]
        int padMinX = Math.Max(0, minX - 4);
        int padMinY = Math.Max(0, minY - 4);
        int padMaxX = Math.Min(Width - 1, maxX + 4);
        int padMaxY = Math.Min(Height - 1, maxY + 4);

        for (int y = padMinY; y <= padMaxY; y++)
        {
            for (int x = padMinX; x <= padMaxX; x++)
            {
                int idx = y * Width + x;
                if (!IsPassableIdx(idx))
                {
                    Clearance[idx] = 0;
                    continue;
                }

                byte best = 4;
                for (int dy = -3; dy <= 3; dy++)
                {
                    int ny = y + dy;
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int nx = x + dx;
                        if (!IsPassable(nx, ny))
                        {
                            int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                            if (d < best) best = (byte)d;
                        }
                    }
                }
                Clearance[idx] = best;
            }
        }

        // Always bump Version when passability flips so open-field buildings invalidate cached FlowFields;
        // only mark RegionsDirty when obstacle touches another obstacle or map border to avoid unneeded full-map BFS.
        Version++;

        bool touchesObstacle = false;
        for (int y = padMinY; y <= padMaxY && !touchesObstacle; y++)
        {
            int row = y * Width;
            for (int x = padMinX; x <= padMaxX; x++)
            {
                if (x >= minX && x <= maxX && y >= minY && y <= maxY) continue;
                if (!IsPassableIdx(row + x))
                {
                    touchesObstacle = true;
                    break;
                }
            }
        }

        if (HpaGraph != null)
        {
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                    HpaGraph.MarkTileDirty(x, y);
        }
        else if (touchesObstacle || minX == 0 || minY == 0 || maxX == Width - 1 || maxY == Height - 1)
            RegionsDirty = true;
    }

    public void SetStaticTilePassable(int tx, int ty, bool passable)
    {
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return;
        if ((uint)tx >= (uint)Width || (uint)ty >= (uint)Height)
            return;

        int tIdx = ty * Width + tx;
        sbyte next = passable ? (sbyte)0 : (sbyte)-1;
        if (StaticCost[tIdx] == next)
            return;
        StaticCost[tIdx] = next;
        Version++;

        int padMinX = Math.Max(0, tx - 4);
        int padMinY = Math.Max(0, ty - 4);
        int padMaxX = Math.Min(Width - 1, tx + 4);
        int padMaxY = Math.Min(Height - 1, ty + 4);
        for (int y = padMinY; y <= padMaxY; y++)
        {
            for (int x = padMinX; x <= padMaxX; x++)
            {
                int idx = y * Width + x;
                if (!IsPassableIdx(idx)) { Clearance[idx] = 0; continue; }
                byte best = 4;
                for (int dy = -3; dy <= 3; dy++)
                    for (int dx = -3; dx <= 3; dx++)
                        if (!IsPassable(x + dx, y + dy))
                        {
                            int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                            if (d < best) best = (byte)d;
                        }
                Clearance[idx] = best;
            }
        }
        if (HpaGraph != null)
        {
            HpaGraph.MarkTileDirty(tx, ty);
            return;
        }
        // Check if obstacle touches any existing terrain/building so open-field placements don't trigger full-map BFS
        bool touchesObstacle = false;
        for (int y = padMinY; y <= padMaxY && !touchesObstacle; y++)
        {
            int row = y * Width;
            for (int x = padMinX; x <= padMaxX; x++)
            {
                if (x == tx && y == ty) continue;
                if (!IsPassableIdx(row + x))
                {
                    touchesObstacle = true;
                    break;
                }
            }
        }

        if (touchesObstacle || tx == 0 || ty == 0 || tx == Width - 1 || ty == Height - 1)
            RegionsDirty = true;
    }
}
