using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// 0-alloc fixed hash-bucket spatial grid (64 px cell size) for O(1) per-tick rebuild and radius queries
/// across up to <see cref="WorldMonsterStore.Capacity"/> world monsters on any map size.
/// </summary>
public sealed class WorldMonsterSpatialGrid
{
    public const float CellSize = 64f;
    private const float InvCellSize = 1f / CellSize;
    private const int BucketCount = 65536;
    private const int BucketMask = BucketCount - 1;
    private const int MaxGridScanCells = 1024;

    private readonly int[] _buckets = new int[BucketCount];
    private readonly int[] _next = new int[WorldMonsterStore.Capacity];

    public WorldMonsterSpatialGrid()
    {
        Array.Fill(_buckets, -1);
        Array.Fill(_next, -1);
    }

    public void Clear() => Array.Fill(_buckets, -1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HashCell(int cx, int cy)
        => unchecked((cx * 73856093) ^ (cy * 19349663)) & BucketMask;

    public void Rebuild(WorldMonsterStore store)
    {
        Array.Fill(_buckets, -1);
        int n = store.ActiveCount;
        for (int i = 0; i < n; i++)
            InsertSlot(store, store.ActiveSlots[i]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InsertSlot(WorldMonsterStore store, int s)
    {
        if (store.Active[s] == 0 || store.State[s] == MonsterState.Dead) return;
        int cx = (int)MathF.Floor(store.PosX[s] * InvCellSize);
        int cy = (int)MathF.Floor(store.PosY[s] * InvCellSize);
        int b = HashCell(cx, cy);
        _next[s] = _buckets[b];
        _buckets[b] = s;
    }

    /// <summary>
    /// Fills <paramref name="results"/> with alive monster slot indices within <paramref name="radius"/> px.
    /// Completely zero-alloc; returns count written.
    /// </summary>
    public int QueryRadius(
        WorldMonsterStore store,
        float x,
        float y,
        float radius,
        Span<int> results,
        bool excludeDead = true)
    {
        if (results.Length == 0 || store.ActiveCount == 0 || radius <= 0f)
            return 0;

        float rSq = radius * radius;
        int minCx = (int)MathF.Floor((x - radius) * InvCellSize);
        int maxCx = (int)MathF.Floor((x + radius) * InvCellSize);
        int minCy = (int)MathF.Floor((y - radius) * InvCellSize);
        int maxCy = (int)MathF.Floor((y + radius) * InvCellSize);

        int spanW = maxCx - minCx + 1;
        int spanH = maxCy - minCy + 1;
        int written = 0;

        if (spanW <= 0 || spanH <= 0 || (long)spanW * spanH > MaxGridScanCells)
        {
            int n = store.ActiveCount;
            for (int i = 0; i < n; i++)
            {
                int s = store.ActiveSlots[i];
                if (store.Active[s] == 0) continue;
                if (excludeDead && store.State[s] == MonsterState.Dead) continue;
                float dx = store.PosX[s] - x;
                float dy = store.PosY[s] - y;
                if (dx * dx + dy * dy <= rSq)
                {
                    results[written++] = s;
                    if (written >= results.Length) return written;
                }
            }
            return written;
        }

        // Exact spatial query using hash buckets; distance check discards any hash collisions from other cells.
        for (int cy = minCy; cy <= maxCy; cy++)
        {
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                int s = _buckets[HashCell(cx, cy)];
                while (s >= 0)
                {
                    if (store.Active[s] != 0 && (!excludeDead || store.State[s] != MonsterState.Dead))
                    {
                        float dx = store.PosX[s] - x;
                        float dy = store.PosY[s] - y;
                        if (dx * dx + dy * dy <= rSq)
                        {
                            int scx = (int)MathF.Floor(store.PosX[s] * InvCellSize);
                            int scy = (int)MathF.Floor(store.PosY[s] * InvCellSize);
                            if (scx == cx && scy == cy)
                            {
                                results[written++] = s;
                                if (written >= results.Length) return written;
                            }
                        }
                    }
                    s = _next[s];
                }
            }
        }

        return written;
    }
}
