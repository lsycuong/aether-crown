using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

public sealed partial class FogOfWarSystem
{
    public const int SectorSize = 64;
    private const int SectorTileCount = SectorSize * SectorSize;

    private sealed class SparseAllianceFog
    {
        public byte[]?[] Sectors;
        public uint[]?[] SeenStamps;
        public readonly bool[] SectorInActiveList;
        public readonly List<int> ActiveVisibleSectors = new(64);
        public readonly List<uint> Stamps = new(512);
        public bool AllRevealed;

        public SparseAllianceFog(int sectorCount)
        {
            Sectors = new byte[sectorCount][];
            SeenStamps = new uint[sectorCount][];
            SectorInActiveList = new bool[sectorCount];
        }
    }

    private bool _sparseMode;
    private int _sectorsX;
    private int _sectorsY;
    private readonly Dictionary<int, SparseAllianceFog> _sparseAlliances = new();
    private readonly SparseAllianceFog?[] _teamSparseScratch = new SparseAllianceFog?[EconomyAndBuildSystem.MaxTeams];
    private readonly List<(int Alliance, SparseAllianceFog Fog)> _sparseWorkScratch = new(EconomyAndBuildSystem.MaxTeams);

    public bool IsSparseMode => _sparseMode;

    public int AllocatedSparseSectorCount(int alliance)
    {
        if (!_sparseMode || !_sparseAlliances.TryGetValue(alliance, out var fog)) return 0;
        int c = 0;
        for (int i = 0; i < fog.Sectors.Length; i++)
            if (fog.Sectors[i] != null) c++;
        return c;
    }

    private void InitSparse(int width, int height)
    {
        _sparseMode = (long)width * height > 1024L * 1024L;
        _sectorsX = Math.Max(1, (width + SectorSize - 1) / SectorSize);
        _sectorsY = Math.Max(1, (height + SectorSize - 1) / SectorSize);
        _sparseAlliances.Clear();
    }

    private SparseAllianceFog GetOrCreateSparseAlliance(int alliance)
    {
        if (!_sparseAlliances.TryGetValue(alliance, out var fog))
        {
            fog = new SparseAllianceFog(_sectorsX * _sectorsY);
            _sparseAlliances[alliance] = fog;
        }
        return fog;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte GetTileStateSparse(int alliance, int tx, int ty)
    {
        if (!_sparseAlliances.TryGetValue(alliance, out var fog)) return StateUnexplored;
        if (fog.AllRevealed) return StateVisible;
        int sx = tx / SectorSize;
        int sy = ty / SectorSize;
        byte[]? sec = fog.Sectors[sy * _sectorsX + sx];
        if (sec == null) return StateUnexplored;
        int lx = tx - sx * SectorSize;
        int ly = ty - sy * SectorSize;
        return sec[ly * SectorSize + lx];
    }

    private void RevealCircleSparse(int alliance, int cx, int cy, int r)
    {
        var fog = GetOrCreateSparseAlliance(alliance);
        StampCircleSparse(fog, cx, cy, Math.Clamp(r, 1, 32));
        Version++;
    }

    private void ExploreCircleSparse(int alliance, int cx, int cy, int r)
    {
        var fog = GetOrCreateSparseAlliance(alliance);
        if (fog.AllRevealed) return;
        byte[] half = s_circleHalfWidths[r];
        int minY = Math.Max(0, cy - r), maxY = Math.Min(_height - 1, cy + r);
        for (int y = minY; y <= maxY; y++)
        {
            int dxMax = half[Math.Abs(y - cy)];
            int minX = Math.Max(0, cx - dxMax), maxX = Math.Min(_width - 1, cx + dxMax);
            int sy = y / SectorSize, ly = y - sy * SectorSize;
            int sx0 = minX / SectorSize, sx1 = maxX / SectorSize;
            for (int sx = sx0; sx <= sx1; sx++)
            {
                int secId = sy * _sectorsX + sx;
                byte[] sec = fog.Sectors[secId] ??= new byte[SectorTileCount];
                int lx0 = Math.Max(0, minX - sx * SectorSize);
                int lx1 = Math.Min(SectorSize - 1, maxX - sx * SectorSize);
                int row = ly * SectorSize;
                for (int lx = lx0; lx <= lx1; lx++)
                    if (sec[row + lx] == StateUnexplored) sec[row + lx] = StateExplored;
            }
        }
        Version++;
    }

    private void RecordSparseVisionStamp(int team, float wx, float wy, int r, float invTw, float invTh, uint cycleTag)
    {
        if ((uint)team >= (uint)EconomyAndBuildSystem.MaxTeams) return;
        SparseAllianceFog? fog = _teamSparseScratch[team];
        if (fog == null)
        {
            fog = GetOrCreateSparseAlliance(_teamAlliancesScratch[team]);
            _teamSparseScratch[team] = fog;
        }

        int cx = Math.Clamp((int)(wx * invTw), 0, _width - 1);
        int cy = Math.Clamp((int)(wy * invTh), 0, _height - 1);
        int sx = cx / SectorSize, sy = cy / SectorSize;
        int secId = sy * _sectorsX + sx;
        uint[] secSeen = fog.SeenStamps[secId] ??= new uint[SectorTileCount];
        int localIdx = (cy - sy * SectorSize) * SectorSize + (cx - sx * SectorSize);
        uint cur = secSeen[localIdx];
        if ((cur & ~0x3Fu) == cycleTag && (int)(cur & 0x3Fu) >= r) return;
        secSeen[localIdx] = cycleTag | (uint)r;
        fog.Stamps.Add(((uint)(cy * _width + cx) << 6) | (uint)r);
    }

    private void StepSparse(SimWorld world, bool forceRefresh)
    {
        if (!FogEnabled)
        {
            foreach (var fog in _sparseAlliances.Values)
                fog.AllRevealed = true;
            _exploredBuildings.Clear();
            return;
        }

        if (!forceRefresh && (_tickCounter++ % 6) != 0)
            return;

        if (++_stampCycle == 0 || _stampCycle >= 0x03FFFFFFu)
        {
            _stampCycle = 1;
            foreach (var fog in _sparseAlliances.Values)
            {
                for (int i = 0; i < fog.SeenStamps.Length; i++)
                    if (fog.SeenStamps[i] != null) Array.Clear(fog.SeenStamps[i]!);
            }
        }
        uint cycleTag = _stampCycle << 6;

        foreach (var fog in _sparseAlliances.Values)
            fog.Stamps.Clear();

        UnitStore store = world.Store;
        int count = store.ActiveCount;
        int tw = world.CurrentMap!.TileWidth;
        int th = world.CurrentMap.TileHeight;
        float invTw = 1f / tw;
        float invTh = 1f / th;
        float sightMul = world.Clock.SightRangeMultiplier;
        _buildingSlotsScratch.Clear();

        world.Economy.FillTeamAlliances(_teamAlliancesScratch);
        Array.Clear(_teamSparseScratch, 0, EconomyAndBuildSystem.MaxTeams);

        for (int i = 0; i < count; i++)
        {
            int s = store.ActiveIndices[i];
            UnitFlags uf = store.Flags[s];
            if ((uf & UnitFlags.CarriedInTransport) != 0) continue;
            if ((uf & (UnitFlags.Building | UnitFlags.Dead)) == UnitFlags.Building)
                _buildingSlotsScratch.Add(s);

            RecordSparseVisionStamp(store.TeamId[s], store.PosX[s], store.PosY[s],
                Math.Clamp((int)MathF.Ceiling(store.SightRange[s] * sightMul), 4, 32),
                invTw, invTh, cycleTag);
        }

        var colSs = world.Colony.Settlements;
        for (int b = 0; b < colSs.BuildingCount; b++)
        {
            ref readonly var cb = ref colSs.Buildings[b];
            if (cb.Active == 0) continue;
            int baseR = GetColonyBuildingSightTiles(cb.Kind);
            if (baseR <= 0) continue;
            RecordSparseVisionStamp(cb.TeamId, cb.PosX, cb.PosY,
                Math.Clamp((int)MathF.Ceiling(baseR * sightMul), 4, 32),
                invTw, invTh, cycleTag);
        }

        bool losMode = Mode == FogMode.LosFog;
        _sparseWorkScratch.Clear();
        foreach (var kv in _sparseAlliances)
        {
            var fog = kv.Value;
            if (fog.AllRevealed) continue;
            if (fog.Stamps.Count == 0 && fog.ActiveVisibleSectors.Count == 0) continue;
            _sparseWorkScratch.Add((kv.Key, fog));
        }

        for (int w = 0; w < _sparseWorkScratch.Count; w++)
        {
            var (_, fog) = _sparseWorkScratch[w];
            if (losMode && fog.ActiveVisibleSectors.Count > 0)
            {
                for (int k = 0; k < fog.ActiveVisibleSectors.Count; k++)
                {
                    int secId = fog.ActiveVisibleSectors[k];
                    byte[]? secData = fog.Sectors[secId];
                    if (secData != null)
                        DecayVisibleToExploredSimd(secData);
                    fog.SectorInActiveList[secId] = false;
                }
                fog.ActiveVisibleSectors.Clear();
            }

            var stamps = fog.Stamps;
            for (int i = 0; i < stamps.Count; i++)
            {
                uint packed = stamps[i];
                int tIdx = (int)(packed >> 6);
                int r = (int)(packed & 0x3Fu);
                int cy = tIdx / _width;
                int cx = tIdx - cy * _width;
                StampCircleSparse(fog, cx, cy, r);
            }
        }

        RefreshExploredBuildingMemorySparse(store, tw, th);
        Version++;
    }

    private void StampCircleSparse(SparseAllianceFog fog, int cx, int cy, int r)
    {
        byte[] half = s_circleHalfWidths[r];
        int minY = Math.Max(0, cy - r);
        int maxY = Math.Min(_height - 1, cy + r);

        for (int y = minY; y <= maxY; y++)
        {
            int dy = Math.Abs(y - cy);
            int dxMax = half[dy];
            int minX = Math.Max(0, cx - dxMax);
            int maxX = Math.Min(_width - 1, cx + dxMax);

            int sy = y / SectorSize;
            int ly = y - sy * SectorSize;
            int sx0 = minX / SectorSize;
            int sx1 = maxX / SectorSize;

            for (int sx = sx0; sx <= sx1; sx++)
            {
                int secId = sy * _sectorsX + sx;
                byte[]? sec = fog.Sectors[secId];
                if (sec == null)
                {
                    sec = new byte[SectorTileCount];
                    fog.Sectors[secId] = sec;
                }
                if (!fog.SectorInActiveList[secId])
                {
                    fog.SectorInActiveList[secId] = true;
                    fog.ActiveVisibleSectors.Add(secId);
                }

                int lx0 = Math.Max(0, minX - sx * SectorSize);
                int lx1 = Math.Min(SectorSize - 1, maxX - sx * SectorSize);
                sec.AsSpan(ly * SectorSize + lx0, lx1 - lx0 + 1).Fill(StateVisible);
            }
        }
    }

    private void RefreshExploredBuildingMemorySparse(UnitStore store, int tw, int th)
    {
        for (int g = 0; g < _sparseWorkScratch.Count; g++)
        {
            var (alliance, fog) = _sparseWorkScratch[g];
            _exploredBuildings.TryGetValue(alliance, out var mem);

            if (mem != null && mem.Count > 0)
            {
                _pruneKeys.Clear();
                foreach (var mkv in mem)
                {
                    ExploredBuildingSnapshot snap = mkv.Value;
                    int tx = Math.Clamp((int)(snap.PosX / tw), 0, _width - 1);
                    int ty = Math.Clamp((int)(snap.PosY / th), 0, _height - 1);
                    if (GetTileStateSparse(alliance, tx, ty) != StateVisible)
                        continue;

                    int slot = (int)(snap.UnitKey & 0xFFFFFFFFUL);
                    uint gen = (uint)(snap.UnitKey >> 32);
                    if (!store.IsAlive(new UnitHandle(slot, gen)) ||
                        (store.Flags[slot] & UnitFlags.Building) == 0 ||
                        ((uint)store.TeamId[slot] < EconomyAndBuildSystem.MaxTeams && _teamAlliancesScratch[store.TeamId[slot]] == alliance))
                    {
                        _pruneKeys.Add(mkv.Key);
                    }
                }
                for (int p = 0; p < _pruneKeys.Count; p++)
                    mem.Remove(_pruneKeys[p]);
            }

            if (fog.Stamps.Count == 0) continue;

            for (int i = 0; i < _buildingSlotsScratch.Count; i++)
            {
                int s = _buildingSlotsScratch[i];
                UnitFlags f = store.Flags[s];
                int team = store.TeamId[s];
                if ((uint)team < EconomyAndBuildSystem.MaxTeams && _teamAlliancesScratch[team] == alliance)
                    continue;

                int tx = Math.Clamp((int)(store.PosX[s] / tw), 0, _width - 1);
                int ty = Math.Clamp((int)(store.PosY[s] / th), 0, _height - 1);
                if (GetTileStateSparse(alliance, tx, ty) != StateVisible)
                    continue;

                if (mem == null)
                {
                    mem = new Dictionary<ulong, ExploredBuildingSnapshot>();
                    _exploredBuildings[alliance] = mem;
                }

                ulong key = ((ulong)store.Gen[s] << 32) | (uint)s;
                mem[key] = new ExploredBuildingSnapshot(
                    key, store.TypeId[s], team, store.PosX[s], store.PosY[s],
                    store.ColorMode[s], (f & UnitFlags.UnderConstruction) != 0, store.BuildProgress[s]);
            }
        }
    }

    /// <summary>
    /// Zero-alloc window sampler for GPU R8 upload (supports both flat and sparse sector grids).
    /// </summary>
    public void FillWindowR8(int alliance, int startTileX, int startTileY, int winW, int winH, int stepTiles, byte[] dstBuffer)
    {
        if (!FogEnabled)
        {
            Array.Fill(dstBuffer, StateVisible, 0, winW * winH);
            return;
        }

        if (!_sparseMode)
        {
            byte[] grid = GetOrCreateAllianceGrid(alliance);
            for (int y = 0; y < winH; y++)
            {
                int ty = Math.Clamp(startTileY + y * stepTiles, 0, _height - 1);
                int srcRow = ty * _width;
                int dstRow = y * winW;
                for (int x = 0; x < winW; x++)
                {
                    int tx = Math.Clamp(startTileX + x * stepTiles, 0, _width - 1);
                    dstBuffer[dstRow + x] = grid[srcRow + tx];
                }
            }
            return;
        }

        if (!_sparseAlliances.TryGetValue(alliance, out var fog))
        {
            Array.Fill(dstBuffer, StateUnexplored, 0, winW * winH);
            return;
        }
        if (fog.AllRevealed)
        {
            Array.Fill(dstBuffer, StateVisible, 0, winW * winH);
            return;
        }

        for (int y = 0; y < winH; y++)
        {
            int ty = Math.Clamp(startTileY + y * stepTiles, 0, _height - 1);
            int sy = ty / SectorSize;
            int ly = ty - sy * SectorSize;
            int secRow = sy * _sectorsX;
            int lyOff = ly * SectorSize;
            int dstRow = y * winW;

            for (int x = 0; x < winW; x++)
            {
                int tx = Math.Clamp(startTileX + x * stepTiles, 0, _width - 1);
                int sx = tx / SectorSize;
                byte[]? sec = fog.Sectors[secRow + sx];
                dstBuffer[dstRow + x] = sec == null ? StateUnexplored : sec[lyOff + (tx - sx * SectorSize)];
            }
        }
    }

    private void ExportSparseAlliances(BinaryWriter bw)
    {
        bw.Write(-_sparseAlliances.Count - 1); // negative sentinel marks sparse format
        foreach (var kv in _sparseAlliances)
        {
            bw.Write(kv.Key);
            bw.Write(kv.Value.AllRevealed);
            int nonNull = 0;
            for (int i = 0; i < kv.Value.Sectors.Length; i++)
                if (kv.Value.Sectors[i] != null) nonNull++;
            bw.Write(nonNull);
            for (int i = 0; i < kv.Value.Sectors.Length; i++)
            {
                if (kv.Value.Sectors[i] is { } sec)
                {
                    bw.Write(i);
                    bw.Write(sec);
                }
            }
        }
    }

    private void ImportSparseAlliances(BinaryReader br, int sentinel)
    {
        int count = -(sentinel + 1);
        for (int a = 0; a < count; a++)
        {
            int alliance = br.ReadInt32();
            bool allRev = br.ReadBoolean();
            int nonNull = br.ReadInt32();
            var fog = GetOrCreateSparseAlliance(alliance);
            fog.AllRevealed = allRev;
            for (int k = 0; k < nonNull; k++)
            {
                int secId = br.ReadInt32();
                byte[] data = br.ReadBytes(SectorTileCount);
                if ((uint)secId < (uint)fog.Sectors.Length && data.Length == SectorTileCount)
                    fog.Sectors[secId] = data;
            }
        }
    }
}
