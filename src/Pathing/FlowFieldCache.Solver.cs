using System;
using System.Runtime.CompilerServices;
using System.Threading;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

public sealed partial class FlowFieldCache
{
    /// <summary>
    /// Exact Java gameFramework.k.o.b(int, int) turn penalty between 8-direction indices (0..7).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TurnPenaltyJava(int prevDir, int newDir)
    {
        if (prevDir == newDir) return 0;
        int diff = prevDir - newDir;
        if (diff < 0) diff = -diff;
        if (diff > 4) diff = 8 - diff;
        if (diff == 1) return 4;
        if (diff == 2) return 21;
        return 25;
    }

    /// <summary>
    /// Exact 1:1 port of Aether Crown's gameFramework.k.o.g() flow-field Dijkstra solver:
    /// - Expands outward from goal using exact 8-direction parent pointers (DirPacked = dir + 1)
    /// - Uses Java's step costs (10+1 cardinal, 14+1 diagonal), turn penalty (0/4/21/25),
    ///   clearance penalty ((4 - clr) * 7), diagonal anti-corner-cutting, and fan pruning
    ///   (dir ± 1 when clr > 1, dir ± 2 when clr <= 1).
    /// </summary>
    private void SolveField(FlowField field, PathLayerGrid layer, WorkerScratch scratch)
    {
        Interlocked.Increment(ref _totalSolved);
        int ox = field.OriginX;
        int oy = field.OriginY;
        int fw = field.Width;
        int fh = field.Height;
        int len = fw * fh;
        int mapW = layer.Width;
        byte[] dirOut = field.DirPacked;

        if (field.LayerType == MovementType.Air || field.LayerType == MovementType.None)
        {
            int gx = field.GoalTileX - ox;
            int gy = field.GoalTileY - oy;
            for (int ly = 0; ly < fh; ly++)
            {
                int row = ly * fw;
                float dy = gy - ly;
                for (int lx = 0; lx < fw; lx++)
                {
                    float dx = gx - lx;
                    dirOut[row + lx] = (lx == gx && ly == gy) ? (byte)0 : FlowField.EncodeVector(dx, dy);
                }
            }
            field.IsReady = true;
            return;
        }

        scratch.EnsureCapacity(len);
        int[] dist = scratch.Dist;
        const int inf = int.MaxValue / 4;
        Array.Fill(dist, inf, 0, len);
        Array.Clear(dirOut, 0, len);

        int goalMapX = field.GoalTileX;
        int goalMapY = field.GoalTileY;
        if (!layer.IsPassable(goalMapX, goalMapY))
        {
            if (PathingWorld.TryFindNearestPassableTile(layer, goalMapX, goalMapY, 32, out int altX, out int altY) &&
                field.ContainsTile(altX, altY))
            {
                goalMapX = altX;
                goalMapY = altY;
            }
            else
            {
                field.IsReady = true;
                return;
            }
        }

        int goalLocalIdx = (goalMapY - oy) * fw + (goalMapX - ox);
        sbyte[] sCost = layer.StaticCost;
        sbyte[] dCost = layer.DynamicCost;
        byte[] clearance = layer.Clearance;
        int[] expandDx = FlowField.ExpandDx;
        int[] expandDy = FlowField.ExpandDy;

        int heapSize = 0;
        int pops = 0;

        dist[goalLocalIdx] = 0;
        HeapPush(scratch, ref heapSize, goalLocalIdx, 0);

        while (heapSize > 0)
        {
            if ((++pops & 4095) == 0 && (_disposed || !_byId.ContainsKey(field.Id)))
                return;

            int curLocal = HeapPop(scratch.HeapNodes, scratch.HeapCosts, ref heapSize, out int curDist);
            if (curDist != dist[curLocal]) continue;

            int lcx = curLocal % fw;
            int lcy = curLocal / fw;
            int gcx = ox + lcx;
            int gcy = oy + lcy;
            int gCurIdx = gcy * mapW + gcx;
            byte prevCode = dirOut[curLocal];

            int dirStart, dirEnd;
            int prevDir;
            if (prevCode == 0)
            {
                // Goal node: expand all 8 directions (Java k.o.g() line 1431)
                prevDir = 0;
                dirStart = 0;
                dirEnd = 7;
            }
            else
            {
                prevDir = prevCode - 1;
                int span = clearance[gCurIdx] > 1 ? 1 : 2;
                dirStart = prevDir - span;
                dirEnd = prevDir + span;
            }

            for (int dRaw = dirStart; dRaw <= dirEnd; dRaw++)
            {
                int dir = dRaw & 7;
                int lnx = lcx + expandDx[dir];
                int lny = lcy + expandDy[dir];
                if ((uint)lnx >= (uint)fw || (uint)lny >= (uint)fh) continue;

                int gnx = ox + lnx;
                int gny = oy + lny;
                int gNIdx = gny * mapW + gnx;
                sbyte sc = sCost[gNIdx];
                sbyte dc = dCost[gNIdx];
                if (sc < 0 || dc < 0) continue;

                bool isDiag = (dir & 1) != 0;
                if (isDiag)
                {
                    int card1 = gcy * mapW + gnx;
                    int card2 = gny * mapW + gcx;
                    if (sCost[card1] < 0 || dCost[card1] < 0 || sCost[card2] < 0 || dCost[card2] < 0)
                        continue;
                }

                // Exact Java k.o.g() cost: (14 or 10) + tileCost + 1 + turnPenalty + (4 - clr) * 7
                int newDist = curDist + (isDiag ? 15 : 11) + sc + dc;
                if (prevCode != 0 && prevDir != dir)
                    newDist += TurnPenaltyJava(prevDir, dir);

                int clr = clearance[gNIdx];
                if (clr < 4)
                    newDist += (4 - clr) * 7;

                int lNIdx = lny * fw + lnx;
                if (newDist < dist[lNIdx])
                {
                    dist[lNIdx] = newDist;
                    dirOut[lNIdx] = (byte)(dir + 1);
                    HeapPush(scratch, ref heapSize, lNIdx, newDist);
                }
            }
        }

        field.IsReady = true;
    }

    private static void HeapPush(WorkerScratch s, ref int size, int node, int cost)
    {
        if (size + 2 >= s.HeapNodes.Length)
        {
            int newCap = s.HeapNodes.Length * 2;
            Array.Resize(ref s.HeapNodes, newCap);
            Array.Resize(ref s.HeapCosts, newCap);
        }
        int[] nodes = s.HeapNodes, costs = s.HeapCosts;

        int i = size++;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (costs[p] <= cost) break;
            nodes[i] = nodes[p];
            costs[i] = costs[p];
            i = p;
        }
        nodes[i] = node;
        costs[i] = cost;
    }

    private static int HeapPop(int[] nodes, int[] costs, ref int size, out int outCost)
    {
        int topNode = nodes[0];
        outCost = costs[0];

        int lastIdx = --size;
        if (lastIdx > 0)
        {
            int moveNode = nodes[lastIdx];
            int moveCost = costs[lastIdx];
            int i = 0;
            int half = lastIdx >> 1;
            while (i < half)
            {
                int left = (i << 1) + 1;
                int right = left + 1;
                int smallest = (right < lastIdx && costs[right] < costs[left]) ? right : left;
                if (moveCost <= costs[smallest]) break;
                nodes[i] = nodes[smallest];
                costs[i] = costs[smallest];
                i = smallest;
            }
            nodes[i] = moveNode;
            costs[i] = moveCost;
        }

        return topNode;
    }
}
