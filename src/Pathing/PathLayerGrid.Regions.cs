using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

public sealed partial class PathLayerGrid
{
    public void RebuildRegions(int[] bfsQueueScratch)
    {
        if (RegionId.Length == 0)
        {
            RegionsDirty = false;
            return;
        }
        if (_hasDynamicModifications)
            EnsureStaticRegionSnapshot();
        int w = Width;
        int h = Height;
        int len = w * h;
        Array.Clear(RegionId, 0, len);
        RegionSizes.Clear();

        int nextRegion = 1;

        for (int start = 0; start < len; start++)
        {
            if (RegionId[start] != 0 || !IsPassableIdx(start))
                continue;

            int reg = nextRegion++;
            int head = 0;
            int tail = 0;
            bfsQueueScratch[tail++] = start;
            RegionId[start] = reg;

            while (head < tail)
            {
                int cur = bfsQueueScratch[head++];
                int cx = cur % w;
                int cy = cur / w;

                // 4-connected region flood (matches diagonal anti-corner-cutting connectivity)
                if (cx > 0)
                {
                    int n = cur - 1;
                    if (RegionId[n] == 0 && IsPassableIdx(n))
                    {
                        RegionId[n] = reg;
                        bfsQueueScratch[tail++] = n;
                    }
                }
                if (cx + 1 < w)
                {
                    int n = cur + 1;
                    if (RegionId[n] == 0 && IsPassableIdx(n))
                    {
                        RegionId[n] = reg;
                        bfsQueueScratch[tail++] = n;
                    }
                }
                if (cy > 0)
                {
                    int n = cur - w;
                    if (RegionId[n] == 0 && IsPassableIdx(n))
                    {
                        RegionId[n] = reg;
                        bfsQueueScratch[tail++] = n;
                    }
                }
                if (cy + 1 < h)
                {
                    int n = cur + w;
                    if (RegionId[n] == 0 && IsPassableIdx(n))
                    {
                        RegionId[n] = reg;
                        bfsQueueScratch[tail++] = n;
                    }
                }
            }

            RegionSizes[reg] = tail;
        }

        RegionsDirty = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetRegion(int tx, int ty)
    {
        if ((uint)tx >= (uint)Width || (uint)ty >= (uint)Height)
            return 0;
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return 1;
        if (HpaGraph != null)
        {
            byte lc = HpaGraph.TileLocalComp[ty * Width + tx];
            if (lc == 0) return 0;
            int sx = tx / HpaSectorGraph.SectorSize;
            int sy = ty / HpaSectorGraph.SectorSize;
            int secId = sy * HpaGraph.SectorsX + sx;
            var portals = HpaGraph.GetSectorPortals(secId);
            for (int i = 0; i < portals.Count; i++)
            {
                HpaPortal p = HpaGraph.GetPortal(portals[i]);
                if (p.LocalComponent == lc && p.GlobalComponent != 0)
                    return p.GlobalComponent;
            }
            return (secId << 8) | lc | 0x40000000;
        }
        return RegionId[ty * Width + tx];
    }

    public bool CanReach(int x1, int y1, int x2, int y2)
    {
        if (LayerType == MovementType.Air || LayerType == MovementType.None)
            return true;
        if (HpaGraph != null)
            return HpaGraph.CanReach(x1, y1, x2, y2);

        int r1 = GetRegion(x1, y1);
        int r2 = GetRegion(x2, y2);
        return r1 > 0 && r1 == r2;
    }
}
