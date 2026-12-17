using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.SimCore;

/// <summary>
/// Flat counting-sort Spatial Hash Grid with 2 separate collision planes (Ground & Air).
/// Zero per-tick heap allocations; read-only thread-safe during Parallel.For simulation passes.
/// </summary>
public sealed class SpatialHashGrid
{
    public const float CellSize = 64f;
    public const int PlaneGround = 0;
    public const int PlaneAir = 1;
    public const int PlaneCount = 2;

    private int _gridWidth;
    private int _gridHeight;
    private int _cellsPerPlane;

    private struct CellEntry
    {
        public uint Stamp;
        public int Start;
        public int End;
    }

    private CellEntry[] _cells = Array.Empty<CellEntry>();
    private uint _buildStamp = 1;
    private readonly int[] _dirtyCells = new int[UnitStore.Capacity];
    private readonly int[] _dirtyWrite = new int[UnitStore.Capacity];
    private readonly int[] _unitDirty = new int[UnitStore.Capacity];
    private readonly int[] _sortedSlots = new int[UnitStore.Capacity];

    public int GridWidth => _gridWidth;
    public int GridHeight => _gridHeight;
    public bool HasCells => _cells.Length > 0 && _gridWidth > 0;

    public SpatialHashGrid(float worldWidth = 14000f, float worldHeight = 14000f)
    {
        Resize(worldWidth, worldHeight);
    }

    public void Resize(float worldWidth, float worldHeight)
    {
        _gridWidth = Math.Max(1, (int)MathF.Ceiling(worldWidth / CellSize));
        _gridHeight = Math.Max(1, (int)MathF.Ceiling(worldHeight / CellSize));
        _cellsPerPlane = _gridWidth * _gridHeight;

        int totalCells = _cellsPerPlane * PlaneCount;
        if (_cells.Length < totalCells)
            _cells = new CellEntry[totalCells];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WorldToCellX(float x)
    {
        int cx = (int)(x * (1f / CellSize));
        return Math.Clamp(cx, 0, _gridWidth - 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int WorldToCellY(float y)
    {
        int cy = (int)(y * (1f / CellSize));
        return Math.Clamp(cy, 0, _gridHeight - 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetPlane(UnitFlags flags) => (flags & UnitFlags.Air) != 0 ? PlaneAir : PlaneGround;

    public void Build(UnitStore store)
    {
        if (++_buildStamp == 0)
        {
            _buildStamp = 1;
            Array.Clear(_cells, 0, _cellsPerPlane * PlaneCount);
        }
        uint stamp = _buildStamp;
        int dirtyCount = 0;

        int count = store.ActiveCount;
        int[] active = store.ActiveIndices;
        float[] px = store.PrevPosX;
        float[] py = store.PrevPosY;
        UnitFlags[] flags = store.Flags;

        // Pass 1: count units per occupied cell (O(activeCount), never clears empty cells)
        for (int i = 0; i < count; i++)
        {
            int slot = active[i];
            UnitFlags fl = flags[slot];
            if ((fl & UnitFlags.AttachedToParent) != 0)
            {
                _unitDirty[i] = -1;
                continue;
            }
            int plane = (fl & UnitFlags.Air) != 0 ? PlaneAir : PlaneGround;
            int cx = Math.Clamp((int)(px[slot] * (1f / CellSize)), 0, _gridWidth - 1);
            int cy = Math.Clamp((int)(py[slot] * (1f / CellSize)), 0, _gridHeight - 1);
            int cellIdx = plane * _cellsPerPlane + cy * _gridWidth + cx;
            ref CellEntry ce = ref _cells[cellIdx];
            if (ce.Stamp != stamp)
            {
                ce.Stamp = stamp;
                ce.Start = dirtyCount;
                ce.End = 1;
                _dirtyCells[dirtyCount++] = cellIdx;
            }
            else
            {
                ce.End++;
            }
            _unitDirty[i] = ce.Start;
        }

        // Pass 2: prefix sum across dirty cells only -> start & write cursors
        int sum = 0;
        for (int d = 0; d < dirtyCount; d++)
        {
            ref CellEntry ce = ref _cells[_dirtyCells[d]];
            int cCount = ce.End;
            ce.Start = sum;
            _dirtyWrite[d] = sum;
            sum += cCount;
            ce.End = sum;
        }

        // Pass 3: scatter slots into contiguous sorted buffer in exact active order
        for (int i = 0; i < count; i++)
        {
            int d = _unitDirty[i];
            if (d < 0) continue;
            int writePos = _dirtyWrite[d]++;
            _sortedSlots[writePos] = active[i];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GetCellRange(int plane, int cx, int cy, out int start, out int end)
    {
        ref readonly CellEntry ce = ref _cells[plane * _cellsPerPlane + cy * _gridWidth + cx];
        if (ce.Stamp == _buildStamp)
        {
            start = ce.Start;
            end = ce.End;
            return;
        }
        start = 0;
        end = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GetCellRangeFast(int cellIdx, out int start, out int end)
    {
        ref readonly CellEntry ce = ref _cells[cellIdx];
        if (ce.Stamp == _buildStamp)
        {
            start = ce.Start;
            end = ce.End;
            return;
        }
        start = 0;
        end = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetCellCountFast(int cellIdx)
    {
        ref readonly CellEntry ce = ref _cells[cellIdx];
        return ce.Stamp == _buildStamp ? (ce.End - ce.Start) : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetSortedSlot(int sortedIndex) => _sortedSlots[sortedIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetCellCount(int plane, int cx, int cy)
    {
        if ((uint)cx >= (uint)_gridWidth || (uint)cy >= (uint)_gridHeight)
            return 0;
        ref readonly CellEntry ce = ref _cells[plane * _cellsPerPlane + cy * _gridWidth + cx];
        return ce.Stamp == _buildStamp ? (ce.End - ce.Start) : 0;
    }

    internal int[] SortedSlotsArray => _sortedSlots;
    internal int CellsPerPlane => _cellsPerPlane;

    public int QueryRadius(
        UnitStore store,
        float x,
        float y,
        float radius,
        int plane,
        Span<int> output)
    {
        int minX = WorldToCellX(x - radius);
        int maxX = WorldToCellX(x + radius);
        int minY = WorldToCellY(y - radius);
        int maxY = WorldToCellY(y + radius);

        float rSq = radius * radius;
        float[] px = store.PrevPosX;
        float[] py = store.PrevPosY;
        int written = 0;
        int cap = output.Length;

        for (int cy = minY; cy <= maxY; cy++)
        {
            for (int cx = minX; cx <= maxX; cx++)
            {
                GetCellRange(plane, cx, cy, out int s, out int e);
                for (int idx = s; idx < e; idx++)
                {
                    int other = _sortedSlots[idx];
                    float dx = px[other] - x;
                    float dy = py[other] - y;
                    if (dx * dx + dy * dy <= rSq)
                    {
                        output[written++] = other;
                        if (written >= cap) return written;
                    }
                }
            }
        }

        return written;
    }
}
