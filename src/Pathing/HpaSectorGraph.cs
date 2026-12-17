using System;
using System.Collections.Generic;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

public struct HpaPortal
{
    public int Id;
    public int SectorId;
    public int SectorX;
    public int SectorY;
    public int TileX;
    public int TileY;
    public int SpanLength;
    public int NeighborPortalId; // Cross-sector twin portal (-1 if none)
    public byte LocalComponent;  // Connected component inside SectorId (1..255)
    public int GlobalComponent;  // Connected component across whole PortalGraph
    public int EdgeStart;        // Intra-sector edge slice start in _intraEdges
    public int EdgeCount;
}

public readonly record struct HpaEdge(int TargetPortalId, float Cost);

/// <summary>
/// Hierarchical Pathfinding A* (HPA*) Sector Graph over 64x64 tile sectors.
/// Supports incremental dirty-sector rebuild (<= 2 sectors/tick) and O(1) portal connectivity.
/// </summary>
public sealed class HpaSectorGraph
{
    public const int SectorSize = 64;
    private const int MaxSegmentSpanForSinglePortal = 20;

    public MovementType LayerType { get; }
    public int MapWidth { get; }
    public int MapHeight { get; }
    public int SectorsX { get; }
    public int SectorsY { get; }
    public int SectorCount => SectorsX * SectorsY;

    // Flat per-tile local component inside each 64x64 sector (1 byte/tile, 0=impassable, 1..254=region)
    public readonly byte[] TileLocalComp;
    public readonly int[] SectorVersion;
    public readonly bool[] DirtySectors;

    private readonly List<int>[] _sectorPortals;
    private readonly List<HpaPortal> _portals = new(4096);
    private readonly List<HpaEdge> _intraEdges = new(16384);
    private int _dirtyQueueHead;
    private int _dirtyQueueTail;
    private readonly int[] _dirtyQueue;
    private int[] _globalQueueScratch = Array.Empty<int>();

    public int PortalCount => _portals.Count;

    public HpaSectorGraph(MovementType layerType, int mapWidth, int mapHeight)
    {
        LayerType = layerType;
        MapWidth = mapWidth;
        MapHeight = mapHeight;
        SectorsX = Math.Max(1, (mapWidth + SectorSize - 1) / SectorSize);
        SectorsY = Math.Max(1, (mapHeight + SectorSize - 1) / SectorSize);
        int sc = SectorsX * SectorsY;
        TileLocalComp = new byte[mapWidth * mapHeight];
        SectorVersion = new int[sc];
        Array.Fill(SectorVersion, 1);
        DirtySectors = new bool[sc];
        _dirtyQueue = new int[sc + 1];
        _sectorPortals = new List<int>[sc];
        for (int i = 0; i < sc; i++)
            _sectorPortals[i] = new List<int>(8);
    }

    public HpaPortal GetPortal(int portalId) => _portals[portalId];
    public IReadOnlyList<int> GetSectorPortals(int sectorId) => _sectorPortals[sectorId];
    public HpaEdge GetIntraEdge(int index) => _intraEdges[index];

    public void BakeFull(PathLayerGrid layer)
    {
        _portals.Clear();
        _intraEdges.Clear();
        for (int i = 0; i < _sectorPortals.Length; i++)
            _sectorPortals[i].Clear();
        Array.Clear(DirtySectors);
        _dirtyQueueHead = 0;
        _dirtyQueueTail = 0;

        int[] bfsBuf = new int[SectorSize * SectorSize];
        for (int sy = 0; sy < SectorsY; sy++)
        {
            for (int sx = 0; sx < SectorsX; sx++)
                ComputeSectorLocalComponents(layer, sx, sy, bfsBuf);
        }

        // Build horizontal border portals (between sx and sx+1)
        for (int sy = 0; sy < SectorsY; sy++)
        {
            for (int sx = 0; sx < SectorsX - 1; sx++)
                BuildVerticalBorderPortals(layer, sx, sy);
        }

        // Build vertical border portals (between sy and sy+1)
        for (int sy = 0; sy < SectorsY - 1; sy++)
        {
            for (int sx = 0; sx < SectorsX; sx++)
                BuildHorizontalBorderPortals(layer, sx, sy);
        }

        RebuildAllIntraEdgesAndGlobalComponents();
    }

    public void MarkTileDirty(int tx, int ty)
    {
        int sx = Math.Clamp(tx / SectorSize, 0, SectorsX - 1);
        int sy = Math.Clamp(ty / SectorSize, 0, SectorsY - 1);
        EnqueueDirtySector(sy * SectorsX + sx);

        // If on sector border, also mark neighbor sector dirty
        int lx = tx - sx * SectorSize;
        int ly = ty - sy * SectorSize;
        if (lx == 0 && sx > 0) EnqueueDirtySector(sy * SectorsX + (sx - 1));
        else if (lx == SectorSize - 1 && sx + 1 < SectorsX) EnqueueDirtySector(sy * SectorsX + (sx + 1));
        if (ly == 0 && sy > 0) EnqueueDirtySector((sy - 1) * SectorsX + sx);
        else if (ly == SectorSize - 1 && sy + 1 < SectorsY) EnqueueDirtySector((sy + 1) * SectorsX + sx);
    }

    private void EnqueueDirtySector(int sectorId)
    {
        if (DirtySectors[sectorId]) return;
        DirtySectors[sectorId] = true;
        int nextTail = (_dirtyQueueTail + 1) % _dirtyQueue.Length;
        if (nextTail != _dirtyQueueHead)
        {
            _dirtyQueue[_dirtyQueueTail] = sectorId;
            _dirtyQueueTail = nextTail;
        }
    }

    public int ProcessDirtySectors(PathLayerGrid layer, int maxBudget = 2)
    {
        if (_dirtyQueueHead == _dirtyQueueTail) return 0;
        int processed = 0;
        int[] bfsBuf = t_localBfsScratch ??= new int[SectorSize * SectorSize];

        while (_dirtyQueueHead != _dirtyQueueTail && processed < maxBudget)
        {
            int secId = _dirtyQueue[_dirtyQueueHead];
            _dirtyQueueHead = (_dirtyQueueHead + 1) % _dirtyQueue.Length;
            DirtySectors[secId] = false;

            int sy = secId / SectorsX;
            int sx = secId - sy * SectorsX;
            ComputeSectorLocalComponents(layer, sx, sy, bfsBuf);

            // Refresh localComponent on existing portals in this sector (fast O(portals))
            var pList = _sectorPortals[secId];
            for (int i = 0; i < pList.Count; i++)
            {
                int pid = pList[i];
                HpaPortal p = _portals[pid];
                p.LocalComponent = TileLocalComp[p.TileY * MapWidth + p.TileX];
                _portals[pid] = p;
            }
            SectorVersion[secId]++;
            processed++;
        }

        if (processed > 0)
            RebuildGlobalComponentsOnly();
        return processed;
    }

    [ThreadStatic]
    private static int[]? t_localBfsScratch;

    private void ComputeSectorLocalComponents(PathLayerGrid layer, int sx, int sy, int[] bfsQueue)
    {
        int x0 = sx * SectorSize;
        int y0 = sy * SectorSize;
        int x1 = Math.Min(MapWidth, x0 + SectorSize);
        int y1 = Math.Min(MapHeight, y0 + SectorSize);
        int sw = x1 - x0;
        int sh = y1 - y0;

        for (int y = y0; y < y1; y++)
        {
            int row = y * MapWidth;
            Array.Clear(TileLocalComp, row + x0, sw);
        }

        byte nextComp = 1;
        for (int ly = 0; ly < sh; ly++)
        {
            int wy = y0 + ly;
            int row = wy * MapWidth;
            for (int lx = 0; lx < sw; lx++)
            {
                int wx = x0 + lx;
                int wIdx = row + wx;
                if (TileLocalComp[wIdx] != 0 || !layer.IsPassableIdx(wIdx)) continue;

                byte comp = nextComp < 254 ? nextComp++ : (byte)254;
                TileLocalComp[wIdx] = comp;
                int qh = 0, qt = 0;
                bfsQueue[qt++] = (ly << 6) | lx;

                while (qh < qt)
                {
                    int packed = bfsQueue[qh++];
                    int clx = packed & 63;
                    int cly = packed >> 6;

                    TryVisit(clx + 1, cly);
                    TryVisit(clx - 1, cly);
                    TryVisit(clx, cly + 1);
                    TryVisit(clx, cly - 1);
                }

                void TryVisit(int nlx, int nly)
                {
                    if ((uint)nlx >= (uint)sw || (uint)nly >= (uint)sh) return;
                    int nwIdx = (y0 + nly) * MapWidth + (x0 + nlx);
                    if (TileLocalComp[nwIdx] != 0 || !layer.IsPassableIdx(nwIdx)) return;
                    TileLocalComp[nwIdx] = comp;
                    bfsQueue[qt++] = (nly << 6) | nlx;
                }
            }
        }
    }

    private void BuildVerticalBorderPortals(PathLayerGrid layer, int leftSx, int sy)
    {
        int borderLeftX = (leftSx + 1) * SectorSize - 1;
        int borderRightX = borderLeftX + 1;
        if (borderRightX >= MapWidth) return;

        int y0 = sy * SectorSize;
        int y1 = Math.Min(MapHeight, y0 + SectorSize);
        int leftSec = sy * SectorsX + leftSx;
        int rightSec = leftSec + 1;

        int runStart = -1;
        for (int y = y0; y <= y1; y++)
        {
            bool open = y < y1 && layer.IsPassable(borderLeftX, y) && layer.IsPassable(borderRightX, y);
            if (open)
            {
                if (runStart < 0) runStart = y;
            }
            else if (runStart >= 0)
            {
                EmitVerticalBorderRun(leftSx, sy, leftSec, rightSec, borderLeftX, borderRightX, runStart, y - 1);
                runStart = -1;
            }
        }
    }

    private void EmitVerticalBorderRun(int leftSx, int sy, int leftSec, int rightSec, int lx, int rx, int yStart, int yEnd)
    {
        int len = yEnd - yStart + 1;
        int splits = Math.Clamp((len + MaxSegmentSpanForSinglePortal - 1) / MaxSegmentSpanForSinglePortal, 1, 4);
        for (int s = 0; s < splits; s++)
        {
            int seg0 = yStart + (s * len) / splits;
            int seg1 = yStart + ((s + 1) * len) / splits - 1;
            int midY = (seg0 + seg1) >> 1;
            int idA = _portals.Count;
            int idB = idA + 1;

            _portals.Add(new HpaPortal
            {
                Id = idA, SectorId = leftSec, SectorX = leftSx, SectorY = sy,
                TileX = lx, TileY = midY, SpanLength = seg1 - seg0 + 1,
                NeighborPortalId = idB, LocalComponent = TileLocalComp[midY * MapWidth + lx]
            });
            _portals.Add(new HpaPortal
            {
                Id = idB, SectorId = rightSec, SectorX = leftSx + 1, SectorY = sy,
                TileX = rx, TileY = midY, SpanLength = seg1 - seg0 + 1,
                NeighborPortalId = idA, LocalComponent = TileLocalComp[midY * MapWidth + rx]
            });
            _sectorPortals[leftSec].Add(idA);
            _sectorPortals[rightSec].Add(idB);
        }
    }

    private void BuildHorizontalBorderPortals(PathLayerGrid layer, int sx, int topSy)
    {
        int borderTopY = (topSy + 1) * SectorSize - 1;
        int borderBotY = borderTopY + 1;
        if (borderBotY >= MapHeight) return;

        int x0 = sx * SectorSize;
        int x1 = Math.Min(MapWidth, x0 + SectorSize);
        int topSec = topSy * SectorsX + sx;
        int botSec = topSec + SectorsX;

        int runStart = -1;
        for (int x = x0; x <= x1; x++)
        {
            bool open = x < x1 && layer.IsPassable(x, borderTopY) && layer.IsPassable(x, borderBotY);
            if (open)
            {
                if (runStart < 0) runStart = x;
            }
            else if (runStart >= 0)
            {
                EmitHorizontalBorderRun(sx, topSy, topSec, botSec, borderTopY, borderBotY, runStart, x - 1);
                runStart = -1;
            }
        }
    }

    private void EmitHorizontalBorderRun(int sx, int topSy, int topSec, int botSec, int ty, int by, int xStart, int xEnd)
    {
        int len = xEnd - xStart + 1;
        int splits = Math.Clamp((len + MaxSegmentSpanForSinglePortal - 1) / MaxSegmentSpanForSinglePortal, 1, 4);
        for (int s = 0; s < splits; s++)
        {
            int seg0 = xStart + (s * len) / splits;
            int seg1 = xStart + ((s + 1) * len) / splits - 1;
            int midX = (seg0 + seg1) >> 1;
            int idA = _portals.Count;
            int idB = idA + 1;

            _portals.Add(new HpaPortal
            {
                Id = idA, SectorId = topSec, SectorX = sx, SectorY = topSy,
                TileX = midX, TileY = ty, SpanLength = seg1 - seg0 + 1,
                NeighborPortalId = idB, LocalComponent = TileLocalComp[ty * MapWidth + midX]
            });
            _portals.Add(new HpaPortal
            {
                Id = idB, SectorId = botSec, SectorX = sx, SectorY = topSy + 1,
                TileX = midX, TileY = by, SpanLength = seg1 - seg0 + 1,
                NeighborPortalId = idA, LocalComponent = TileLocalComp[by * MapWidth + midX]
            });
            _sectorPortals[topSec].Add(idA);
            _sectorPortals[botSec].Add(idB);
        }
    }

    private void RebuildAllIntraEdgesAndGlobalComponents()
    {
        _intraEdges.Clear();
        for (int sec = 0; sec < _sectorPortals.Length; sec++)
        {
            var list = _sectorPortals[sec];
            for (int i = 0; i < list.Count; i++)
            {
                int pid = list[i];
                HpaPortal p = _portals[pid];
                int start = _intraEdges.Count;
                int count = 0;
                if (p.LocalComponent != 0)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        if (i == j) continue;
                        int qid = list[j];
                        HpaPortal q = _portals[qid];
                        if (q.LocalComponent != p.LocalComponent) continue;
                        float dx = q.TileX - p.TileX;
                        float dy = q.TileY - p.TileY;
                        _intraEdges.Add(new HpaEdge(qid, MathF.Sqrt(dx * dx + dy * dy)));
                        count++;
                    }
                }
                p.EdgeStart = start;
                p.EdgeCount = count;
                _portals[pid] = p;
            }
        }
        RebuildGlobalComponentsOnly();
    }

    private void RebuildGlobalComponentsOnly()
    {
        int n = _portals.Count;
        if (n == 0) return;

        for (int i = 0; i < n; i++)
        {
            var p = _portals[i];
            p.GlobalComponent = 0;
            _portals[i] = p;
        }

        if (_globalQueueScratch.Length < n)
            _globalQueueScratch = new int[n];
        int[] queue = _globalQueueScratch;
        int nextGlobal = 1;
        for (int i = 0; i < n; i++)
        {
            if (_portals[i].GlobalComponent != 0 || _portals[i].LocalComponent == 0) continue;
            int gId = nextGlobal++;
            int qh = 0, qt = 0;
            var p0 = _portals[i];
            p0.GlobalComponent = gId;
            _portals[i] = p0;
            queue[qt++] = i;

            while (qh < qt)
            {
                int pid = queue[qh++];
                HpaPortal cur = _portals[pid];

                // Inter-sector twin
                int nb = cur.NeighborPortalId;
                if (nb >= 0 && _portals[nb].LocalComponent != 0 && _portals[nb].GlobalComponent == 0)
                {
                    var np = _portals[nb];
                    np.GlobalComponent = gId;
                    _portals[nb] = np;
                    queue[qt++] = nb;
                }

                // Intra-sector peers sharing LocalComponent
                var secPortals = _sectorPortals[cur.SectorId];
                for (int k = 0; k < secPortals.Count; k++)
                {
                    int peerId = secPortals[k];
                    if (peerId == pid) continue;
                    var peer = _portals[peerId];
                    if (peer.LocalComponent == cur.LocalComponent && peer.GlobalComponent == 0)
                    {
                        peer.GlobalComponent = gId;
                        _portals[peerId] = peer;
                        queue[qt++] = peerId;
                    }
                }
            }
        }
    }

    public bool CanReach(int x1, int y1, int x2, int y2)
    {
        if ((uint)x1 >= (uint)MapWidth || (uint)y1 >= (uint)MapHeight) return false;
        if ((uint)x2 >= (uint)MapWidth || (uint)y2 >= (uint)MapHeight) return false;

        byte lc1 = TileLocalComp[y1 * MapWidth + x1];
        byte lc2 = TileLocalComp[y2 * MapWidth + x2];
        if (lc1 == 0 || lc2 == 0) return false;

        int sx1 = x1 / SectorSize, sy1 = y1 / SectorSize;
        int sx2 = x2 / SectorSize, sy2 = y2 / SectorSize;
        int sec1 = sy1 * SectorsX + sx1;
        int sec2 = sy2 * SectorsX + sx2;
        if (sec1 == sec2) return lc1 == lc2;

        var p1List = _sectorPortals[sec1];
        var p2List = _sectorPortals[sec2];
        for (int i = 0; i < p1List.Count; i++)
        {
            HpaPortal p1 = _portals[p1List[i]];
            if (p1.LocalComponent != lc1 || p1.GlobalComponent == 0) continue;
            for (int j = 0; j < p2List.Count; j++)
            {
                HpaPortal p2 = _portals[p2List[j]];
                if (p2.LocalComponent == lc2 && p2.GlobalComponent == p1.GlobalComponent)
                    return true;
            }
        }
        return false;
    }
}
