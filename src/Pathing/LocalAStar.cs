using System;
using System.Threading;
using AetherCrown.SimCore;

namespace AetherCrown.Pathing;

/// <summary>
/// Bounded local A* fallback using thread-local reusable scratch buffers.
/// Routes stuck units cleanly around buildings, narrow obstacles, and congested unit clusters without allocating.
/// </summary>
public sealed class LocalAStar
{
    public const int MaxExpansions = 1536;
    private const int HashSlots = 4096;

    private sealed class ThreadScratch
    {
        public readonly int[] ClosedStamp = new int[HashSlots];
        public readonly int[] NodeTile = new int[MaxExpansions + 32];
        public readonly int[] NodeParent = new int[MaxExpansions + 32];
        public readonly int[] NodeG = new int[MaxExpansions + 32];
        public readonly int[] OpenHeap = new int[MaxExpansions * 4 + 32];
        public readonly int[] OpenF = new int[MaxExpansions * 4 + 32];

        // Small open-addressed map from tileIdx -> best G / stamp
        public readonly int[] MapKeys = new int[HashSlots];
        public readonly int[] MapStamp = new int[HashSlots];
        public readonly int[] MapG = new int[HashSlots];
        public int Stamp = 1;
    }

    private readonly ThreadLocal<ThreadScratch> _scratch = new(() => new ThreadScratch());

    private static readonly int[] Dx8 = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] Dy8 = { 0, 0, 1, -1, 1, -1, 1, -1 };
    private static readonly int[] StepCost8 = { 10, 10, 10, 10, 14, 14, 14, 14 };

    public bool TryFindNextWaypoint(
        PathLayerGrid layer,
        int startX,
        int startY,
        int goalX,
        int goalY,
        out int nextTileX,
        out int nextTileY,
        bool requireGoal = false)
        => TryFindDetourWaypoint(
            layer, startX, startY, goalX, goalY,
            out nextTileX, out nextTileY,
            requireGoal: requireGoal,
            allowEscapeDetour: false,
            maxExpansions: 768);

    public bool TryFindDetourWaypoint(
        PathLayerGrid layer,
        int startX,
        int startY,
        int goalX,
        int goalY,
        out int nextTileX,
        out int nextTileY,
        bool requireGoal = false,
        bool allowEscapeDetour = false,
        int maxExpansions = 768,
        SpatialHashGrid? spatialGrid = null,
        int gridPlaneBase = 0,
        int gridW = 0,
        int gridH = 0,
        int tileW = 20,
        int tileH = 20,
        int crowdWeight = 5)
    {
        nextTileX = startX;
        nextTileY = startY;

        int w = layer.Width;
        int h = layer.Height;
        if ((uint)startX >= (uint)w || (uint)startY >= (uint)h)
            return false;

        goalX = Math.Clamp(goalX, 0, w - 1);
        goalY = Math.Clamp(goalY, 0, h - 1);
        if (startX == goalX && startY == goalY)
            return false;

        int expLimit = Math.Clamp(maxExpansions, 64, MaxExpansions);
        bool useCrowd = spatialGrid != null && gridW > 0 && gridH > 0 && crowdWeight > 0;
        byte[] clearance = layer.Clearance;

        ThreadScratch s = _scratch.Value!;
        if (++s.Stamp == int.MaxValue)
        {
            Array.Clear(s.MapStamp);
            Array.Clear(s.ClosedStamp);
            s.Stamp = 1;
        }
        int stamp = s.Stamp;

        int startTile = startY * w + startX;
        int goalTile = goalY * w + goalX;

        int nodeCount = 0;
        int heapSize = 0;

        s.NodeTile[nodeCount] = startTile;
        s.NodeParent[nodeCount] = -1;
        s.NodeG[nodeCount] = 0;
        SetSeenG(s, startTile, 0, stamp);
        int startH = Octile(startX, startY, goalX, goalY);
        HeapPush(s.OpenHeap, s.OpenF, ref heapSize, nodeCount, startH);
        nodeCount++;

        int bestNode = 0;
        int bestH = startH;
        int bestEscapeNode = 0;
        int bestEscapeScore = int.MinValue;
        bool reachedGoal = false;
        int expansions = 0;

        while (heapSize > 0 && expansions < expLimit && nodeCount + 8 < s.NodeTile.Length)
        {
            int curNode = HeapPop(s.OpenHeap, s.OpenF, ref heapSize);
            int curTile = s.NodeTile[curNode];

            if (curTile == goalTile)
            {
                bestNode = curNode;
                reachedGoal = true;
                break;
            }

            if (IsClosed(s, curTile, stamp))
                continue;
            MarkClosed(s, curTile, stamp);
            expansions++;

            int cx = curTile % w;
            int cy = curTile / w;
            int curH = Octile(cx, cy, goalX, goalY);
            if (curH < bestH)
            {
                bestH = curH;
                bestNode = curNode;
            }

            if (allowEscapeDetour && curNode > 0)
            {
                int startDist = Octile(startX, startY, cx, cy);
                if (startDist >= 20)
                {
                    int clr = clearance[curTile];
                    int curCrowd = 0;
                    if (useCrowd)
                    {
                        int gcx = (cx * tileW) >> 6;
                        int gcy = (cy * tileH) >> 6;
                        if ((uint)gcx < (uint)gridW && (uint)gcy < (uint)gridH)
                        {
                            int cIdx = gridPlaneBase + gcy * gridW + gcx;
                            curCrowd = spatialGrid!.GetCellCountFast(cIdx);
                        }
                    }
                    int escScore = -curH + (startDist * 3) / 5 + clr * 14 - curCrowd * 18;
                    if (escScore > bestEscapeScore)
                    {
                        bestEscapeScore = escScore;
                        bestEscapeNode = curNode;
                    }
                }
            }

            int curG = s.NodeG[curNode];

            for (int dir = 0; dir < 8; dir++)
            {
                int nx = cx + Dx8[dir];
                int ny = cy + Dy8[dir];
                if (!layer.IsPassable(nx, ny)) continue;

                // Anti-corner-cutting
                if (dir >= 4 && (!layer.IsPassable(nx, cy) || !layer.IsPassable(cx, ny)))
                    continue;

                int nTile = ny * w + nx;
                if (IsClosed(s, nTile, stamp)) continue;

                int clr = clearance[nTile];
                int clrPenalty = clr >= 3 ? 0 : (clr == 1 ? 14 : 4);
                int crowdPenalty = 0;
                if (useCrowd)
                {
                    int gcx = (nx * tileW) >> 6;
                    int gcy = (ny * tileH) >> 6;
                    if ((uint)gcx < (uint)gridW && (uint)gcy < (uint)gridH)
                    {
                        int cIdx = gridPlaneBase + gcy * gridW + gcx;
                        int cnt = spatialGrid!.GetCellCountFast(cIdx);
                        if (cnt > 1)
                            crowdPenalty = (cnt > 12 ? 11 : cnt - 1) * crowdWeight;
                    }
                }

                int ng = curG + StepCost8[dir] + clrPenalty + crowdPenalty;
                if (TryGetSeenG(s, nTile, stamp, out int oldG) && ng >= oldG)
                    continue;

                if (nodeCount >= s.NodeTile.Length) break;

                SetSeenG(s, nTile, ng, stamp);
                int childIdx = nodeCount++;
                s.NodeTile[childIdx] = nTile;
                s.NodeParent[childIdx] = curNode;
                s.NodeG[childIdx] = ng;

                int f = ng + Octile(nx, ny, goalX, goalY);
                HeapPush(s.OpenHeap, s.OpenF, ref heapSize, childIdx, f);
            }
        }

        int chosenNode = bestNode;
        if (!reachedGoal)
        {
            if (requireGoal)
                return false;

            if (bestH >= startH - 20)
            {
                if (allowEscapeDetour && bestEscapeNode > 0)
                    chosenNode = bestEscapeNode;
                else
                    return false;
            }
        }

        if (chosenNode <= 0)
            return false;

        // Collect the first up-to-6 steps from start along chosenNode's parent chain without heap alloc
        Span<int> ring = stackalloc int[6];
        int pathCount = 0;
        int step = chosenNode;
        int safety = 0;
        while (step > 0 && safety++ < expLimit)
        {
            ring[pathCount % 6] = s.NodeTile[step];
            pathCount++;
            step = s.NodeParent[step];
        }
        if (pathCount == 0)
            return false;

        int firstSteps = Math.Min(pathCount, 6);
        int oldestIdx = pathCount >= 6 ? pathCount % 6 : 0;

        // Pick the furthest lookahead step (up to 6 tiles) with a clear direct ray from start
        int lastIdx = firstSteps - 1;
        for (int k = 0; k < lastIdx; k++)
        {
            int candTile = ring[(oldestIdx + k) % 6];
            int wx = candTile % w;
            int wy = candTile / w;
            if ((wx != startX || wy != startY) &&
                FlowField.IsDirectRayClear(layer, startX, startY, wx, wy, 8))
            {
                nextTileX = wx;
                nextTileY = wy;
                return true;
            }
        }

        int targetTile = ring[(oldestIdx + lastIdx) % 6];
        nextTileX = targetTile % w;
        nextTileY = targetTile / w;
        return nextTileX != startX || nextTileY != startY;
    }

    private static int Octile(int x1, int y1, int x2, int y2)
    {
        int dx = Math.Abs(x2 - x1);
        int dy = Math.Abs(y2 - y1);
        return dx > dy ? 14 * dy + 10 * (dx - dy) : 14 * dx + 10 * (dy - dx);
    }

    private static int HashTile(int tile) => ((tile * 73856093) ^ (tile >> 7)) & (HashSlots - 1);

    private static bool IsClosed(ThreadScratch s, int tile, int stamp)
    {
        int slot = HashTile(tile);
        for (int p = 0; p < 16; p++)
        {
            int idx = (slot + p) & (HashSlots - 1);
            if (s.MapStamp[idx] != stamp) return false;
            if (s.MapKeys[idx] == tile) return s.ClosedStamp[idx] == stamp;
        }
        return false;
    }

    private static void MarkClosed(ThreadScratch s, int tile, int stamp)
    {
        int slot = HashTile(tile);
        for (int p = 0; p < 16; p++)
        {
            int idx = (slot + p) & (HashSlots - 1);
            if (s.MapStamp[idx] != stamp || s.MapKeys[idx] == tile)
            {
                s.MapStamp[idx] = stamp;
                s.MapKeys[idx] = tile;
                s.ClosedStamp[idx] = stamp;
                return;
            }
        }
    }

    private static bool TryGetSeenG(ThreadScratch s, int tile, int stamp, out int g)
    {
        int slot = HashTile(tile);
        for (int p = 0; p < 16; p++)
        {
            int idx = (slot + p) & (HashSlots - 1);
            if (s.MapStamp[idx] != stamp)
            {
                g = 0;
                return false;
            }
            if (s.MapKeys[idx] == tile)
            {
                g = s.MapG[idx];
                return true;
            }
        }
        g = 0;
        return false;
    }

    private static void SetSeenG(ThreadScratch s, int tile, int g, int stamp)
    {
        int slot = HashTile(tile);
        for (int p = 0; p < 16; p++)
        {
            int idx = (slot + p) & (HashSlots - 1);
            if (s.MapStamp[idx] != stamp || s.MapKeys[idx] == tile)
            {
                if (s.MapStamp[idx] != stamp) s.ClosedStamp[idx] = 0;
                s.MapStamp[idx] = stamp;
                s.MapKeys[idx] = tile;
                s.MapG[idx] = g;
                return;
            }
        }
    }

    private static void HeapPush(int[] heap, int[] fArr, ref int size, int node, int f)
    {
        if (size + 1 >= heap.Length) return;
        int i = size++;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (fArr[p] <= f) break;
            heap[i] = heap[p];
            fArr[i] = fArr[p];
            i = p;
        }
        heap[i] = node;
        fArr[i] = f;
    }

    private static int HeapPop(int[] heap, int[] fArr, ref int size)
    {
        int top = heap[0];
        int last = --size;
        if (last > 0)
        {
            int moveN = heap[last];
            int moveF = fArr[last];
            int i = 0;
            int half = last >> 1;
            while (i < half)
            {
                int l = (i << 1) + 1;
                int r = l + 1;
                int s = (r < last && fArr[r] < fArr[l]) ? r : l;
                if (moveF <= fArr[s]) break;
                heap[i] = heap[s];
                fArr[i] = fArr[s];
                i = s;
            }
            heap[i] = moveN;
            fArr[i] = moveF;
        }
        return top;
    }
}
