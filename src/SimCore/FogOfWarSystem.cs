using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

public enum FogMode
{
    NoFog = 0,
    BasicFog = 1,
    LosFog = 2
}

public readonly record struct ExploredBuildingSnapshot(
    ulong UnitKey,
    ushort TypeId,
    int TeamId,
    float PosX,
    float PosY,
    byte ColorMode,
    bool UnderConstruction,
    float BuildProgress);

/// <summary>
/// 3-state tile Fog of War per team alliance (0 = Unexplored, 1 = Explored, 2 = Visible)
/// with 1:1 RW building snapshot memory on Explored tiles:
/// - Enemy buildings seen while Visible retain their last-known snapshot on Explored tiles even if destroyed.
/// - Re-entering Visible removes snapshots of destroyed buildings.
/// - New buildings built in Explored fog remain hidden until scouted in Visible range.
/// </summary>
public sealed partial class FogOfWarSystem
{
    public const byte StateUnexplored = 0;
    public const byte StateExplored = 1;
    public const byte StateVisible = 2;

    private readonly Dictionary<int, byte[]> _allianceGrids = new();
    private readonly Dictionary<int, uint[]> _allianceSeen = new();
    private readonly Dictionary<int, List<uint>> _allianceStamps = new();
    private readonly Dictionary<int, bool> _allianceNeedsDecay = new();
    private readonly Dictionary<int, Dictionary<ulong, ExploredBuildingSnapshot>> _exploredBuildings = new();
    private readonly List<ulong> _pruneKeys = new(64);
    private readonly List<int> _buildingSlotsScratch = new(256);
    private readonly int[] _teamAlliancesScratch = new int[EconomyAndBuildSystem.MaxTeams];
    private readonly uint[]?[] _teamSeenScratch = new uint[EconomyAndBuildSystem.MaxTeams][];
    private readonly List<uint>?[] _teamStampsScratch = new List<uint>[EconomyAndBuildSystem.MaxTeams];
    private readonly List<(int Alliance, byte[] Grid, List<uint> Stamps)> _gridWorkScratch = new(EconomyAndBuildSystem.MaxTeams);
    private int _width;
    private int _height;
    private int _tickCounter;
    private uint _stampCycle;

    private static readonly byte[][] s_circleHalfWidths = BuildCircleHalfWidthTable();

    private static byte[][] BuildCircleHalfWidthTable()
    {
        var table = new byte[33][];
        for (int r = 0; r <= 32; r++)
        {
            table[r] = new byte[r + 1];
            int rSq = r * r;
            for (int dy = 0; dy <= r; dy++)
                table[r][dy] = (byte)Math.Clamp((int)MathF.Sqrt(rSq - dy * dy), 0, r);
        }
        return table;
    }

    public FogMode Mode { get; set; } = FogMode.LosFog;
    public bool FogEnabled
    {
        get => Mode != FogMode.NoFog;
        set => Mode = value ? (Mode == FogMode.NoFog ? FogMode.LosFog : Mode) : FogMode.NoFog;
    }
    public int Width => _width;
    public int Height => _height;
    public int Version { get; private set; }

    public void Initialize(int width, int height, bool fogEnabled = true, FogMode? mode = null)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        Mode = mode ?? (fogEnabled ? FogMode.LosFog : FogMode.NoFog);
        _allianceGrids.Clear();
        _allianceSeen.Clear();
        _allianceStamps.Clear();
        _allianceNeedsDecay.Clear();
        _exploredBuildings.Clear();
        InitSparse(_width, _height);
        _tickCounter = 0;
        _stampCycle = 0;
        Version++;
    }

    private uint[] GetOrCreateSeen(int alliance)
    {
        if (!_allianceSeen.TryGetValue(alliance, out uint[]? seen))
        {
            seen = new uint[_width * _height];
            _allianceSeen[alliance] = seen;
        }
        return seen;
    }

    private List<uint> GetOrCreateStampList(int alliance)
    {
        if (!_allianceStamps.TryGetValue(alliance, out var list))
        {
            list = new List<uint>(1024);
            _allianceStamps[alliance] = list;
        }
        return list;
    }

    public byte[] GetOrCreateAllianceGrid(int alliance)
    {
        if (!_allianceGrids.TryGetValue(alliance, out byte[]? grid))
        {
            grid = new byte[_width * _height];
            if (!FogEnabled) Array.Fill(grid, StateVisible);
            _allianceGrids[alliance] = grid;
        }
        return grid;
    }

    public IReadOnlyCollection<ExploredBuildingSnapshot> GetExploredBuildings(int alliance)
    {
        return _exploredBuildings.TryGetValue(alliance, out var map)
            ? map.Values
            : Array.Empty<ExploredBuildingSnapshot>();
    }

    public bool TryGetExploredBuildings(int alliance, out Dictionary<ulong, ExploredBuildingSnapshot>.ValueCollection? values)
    {
        if (_exploredBuildings.TryGetValue(alliance, out var map) && map.Count > 0)
        {
            values = map.Values;
            return true;
        }
        values = null;
        return false;
    }

    public byte GetTileState(int alliance, int tx, int ty)
    {
        if (!FogEnabled) return StateVisible;
        if ((uint)tx >= (uint)_width || (uint)ty >= (uint)_height) return StateUnexplored;
        if (_sparseMode) return GetTileStateSparse(alliance, tx, ty);
        return GetOrCreateAllianceGrid(alliance)[ty * _width + tx];
    }

    public void RevealCircle(int alliance, int centerTx, int centerTy, int radiusTiles)
    {
        if (_sparseMode)
        {
            RevealCircleSparse(alliance, centerTx, centerTy, radiusTiles);
            return;
        }
        byte[] grid = GetOrCreateAllianceGrid(alliance);
        StampCircle(grid, centerTx, centerTy, Math.Max(1, radiusTiles));
        Version++;
    }

    public void ExploreCircle(int alliance, int centerTx, int centerTy, int radiusTiles)
    {
        if (!FogEnabled) return;
        int r = Math.Clamp(radiusTiles, 1, 32);
        if (_sparseMode)
        {
            ExploreCircleSparse(alliance, centerTx, centerTy, r);
            return;
        }
        byte[] grid = GetOrCreateAllianceGrid(alliance);
        byte[] half = s_circleHalfWidths[r];
        int minY = Math.Max(0, centerTy - r), maxY = Math.Min(_height - 1, centerTy + r);
        for (int y = minY; y <= maxY; y++)
        {
            int dxMax = half[Math.Abs(y - centerTy)];
            int minX = Math.Max(0, centerTx - dxMax), maxX = Math.Min(_width - 1, centerTx + dxMax);
            int row = y * _width;
            for (int x = minX; x <= maxX; x++)
                if (grid[row + x] == StateUnexplored) grid[row + x] = StateExplored;
        }
        Version++;
    }

    private static int GetColonyBuildingSightTiles(Colony.ColonyBuildingKind kind) => kind switch
    {
        Colony.ColonyBuildingKind.SettlementHall => 26,
        Colony.ColonyBuildingKind.WardBanner => 20,
        Colony.ColonyBuildingKind.GrandSanctum or Colony.ColonyBuildingKind.Wayshrine or
        Colony.ColonyBuildingKind.Hatchery or Colony.ColonyBuildingKind.BreedingPen or
        Colony.ColonyBuildingKind.EnclaveHuman or Colony.ColonyBuildingKind.EnclaveElf or
        Colony.ColonyBuildingKind.EnclaveDwarf or Colony.ColonyBuildingKind.EnclaveOrc => 18,
        Colony.ColonyBuildingKind.FlowerBush => 0,
        _ => 12
    };

    public void Step(SimWorld world, bool forceRefresh = false)
    {
        if (world.CurrentMap == null) return;
        if (_sparseMode)
        {
            StepSparse(world, forceRefresh);
            return;
        }

        if (!FogEnabled)
        {
            foreach (var grid in _allianceGrids.Values)
                Array.Fill(grid, StateVisible);
            _exploredBuildings.Clear();
            return;
        }

        // Refresh vision grid at ~5 Hz (every 6 ticks) to keep 50K unit simulation negligible (<0.4ms)
        if (!forceRefresh && (_tickCounter++ % 6) != 0)
            return;

        if (++_stampCycle == 0 || _stampCycle >= 0x03FFFFFFu)
        {
            _stampCycle = 1;
            foreach (uint[] sArr in _allianceSeen.Values) Array.Clear(sArr);
        }
        uint cycleTag = _stampCycle << 6;

        foreach (var list in _allianceStamps.Values)
            list.Clear();

        // 1. Gather unique (tileIdx, maxRadius) stamps per active alliance (lazy init so empty teams allocate 0 bytes)
        UnitStore store = world.Store;
        int count = store.ActiveCount;
        int tw = world.CurrentMap.TileWidth;
        int th = world.CurrentMap.TileHeight;
        float invTw = 1f / tw;
        float invTh = 1f / th;
        _buildingSlotsScratch.Clear();

        world.Economy.FillTeamAlliances(_teamAlliancesScratch);
        Array.Clear(_teamSeenScratch, 0, EconomyAndBuildSystem.MaxTeams);
        Array.Clear(_teamStampsScratch, 0, EconomyAndBuildSystem.MaxTeams);

        for (int i = 0; i < count; i++)
        {
            int s = store.ActiveIndices[i];
            UnitFlags uf = store.Flags[s];
            if ((uf & UnitFlags.CarriedInTransport) != 0) continue;
            if ((uf & (UnitFlags.Building | UnitFlags.Dead)) == UnitFlags.Building)
                _buildingSlotsScratch.Add(s);

            RecordFlatVisionStamp(store.TeamId[s], store.PosX[s], store.PosY[s],
                Math.Clamp((int)MathF.Ceiling(store.SightRange[s] * world.Clock.SightRangeMultiplier), 2, 32),
                invTw, invTh, cycleTag);
        }

        // Colony Settlements & Civic Buildings keep player villages illuminated cleanly
        var colSs = world.Colony.Settlements;
        for (int b = 0; b < colSs.BuildingCount; b++)
        {
            ref readonly var cb = ref colSs.Buildings[b];
            if (cb.Active == 0) continue;
            int baseR = GetColonyBuildingSightTiles(cb.Kind);
            if (baseR <= 0) continue;
            RecordFlatVisionStamp(cb.TeamId, cb.PosX, cb.PosY,
                Math.Clamp((int)MathF.Ceiling(baseR * world.Clock.SightRangeMultiplier), 4, 32),
                invTw, invTh, cycleTag);
        }

        // 2. Decay + stamp circles in parallel ONLY for alliances with active stamps or pending decay
        bool losMode = Mode == FogMode.LosFog;
        _gridWorkScratch.Clear();
        foreach (var kv in _allianceGrids)
        {
            int al = kv.Key;
            List<uint> stamps = GetOrCreateStampList(al);
            bool hadVisible = _allianceNeedsDecay.TryGetValue(al, out bool prev) && prev;
            if (stamps.Count == 0 && !hadVisible) continue;
            _allianceNeedsDecay[al] = stamps.Count > 0;
            _gridWorkScratch.Add((al, kv.Value, stamps));
        }

        void ProcessFogGrid(int idx)
        {
            var (_, grid, stamps) = _gridWorkScratch[idx];
            if (losMode)
                DecayVisibleToExploredSimd(grid);
            for (int i = 0; i < stamps.Count; i++)
            {
                uint packed = stamps[i];
                int tIdx = (int)(packed >> 6);
                int r = (int)(packed & 0x3Fu);
                int cy = tIdx / _width;
                int cx = tIdx - cy * _width;
                StampCircleFast(grid, cx, cy, r);
            }
        }

        if (_gridWorkScratch.Count <= 2)
        {
            for (int idx = 0; idx < _gridWorkScratch.Count; idx++)
                ProcessFogGrid(idx);
        }
        else
        {
            System.Threading.Tasks.Parallel.For(0, _gridWorkScratch.Count, ProcessFogGrid);
        }

        // 3. Update Explored building snapshots only for active alliances
        RefreshExploredBuildingMemory(store, tw, th);
        Version++;
    }

    private void RecordFlatVisionStamp(int team, float wx, float wy, int r, float invTw, float invTh, uint cycleTag)
    {
        if ((uint)team >= (uint)EconomyAndBuildSystem.MaxTeams) return;
        uint[]? seen = _teamSeenScratch[team];
        List<uint>? stamps;
        if (seen == null)
        {
            int al = _teamAlliancesScratch[team];
            GetOrCreateAllianceGrid(al);
            seen = GetOrCreateSeen(al);
            stamps = GetOrCreateStampList(al);
            _teamSeenScratch[team] = seen;
            _teamStampsScratch[team] = stamps;
        }
        else
        {
            stamps = _teamStampsScratch[team]!;
        }

        int cx = Math.Clamp((int)(wx * invTw), 0, _width - 1);
        int cy = Math.Clamp((int)(wy * invTh), 0, _height - 1);
        int tileIdx = cy * _width + cx;
        uint cur = seen[tileIdx];
        if ((cur & ~0x3Fu) == cycleTag && (int)(cur & 0x3Fu) >= r) return;
        seen[tileIdx] = cycleTag | (uint)r;
        stamps.Add(((uint)tileIdx << 6) | (uint)r);
    }

    private void RefreshExploredBuildingMemory(UnitStore store, int tw, int th)
    {
        for (int g = 0; g < _gridWorkScratch.Count; g++)
        {
            var (alliance, grid, stamps) = _gridWorkScratch[g];
            _exploredBuildings.TryGetValue(alliance, out var mem);

            // Evict snapshots whose tile is currently Visible and the live building is gone
            if (mem != null && mem.Count > 0)
            {
                _pruneKeys.Clear();
                foreach (var mkv in mem)
                {
                    ExploredBuildingSnapshot snap = mkv.Value;
                    int tx = Math.Clamp((int)(snap.PosX / tw), 0, _width - 1);
                    int ty = Math.Clamp((int)(snap.PosY / th), 0, _height - 1);
                    if (grid[ty * _width + tx] != StateVisible)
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

            if (stamps.Count == 0) continue;

            // Capture / refresh enemy buildings currently inside Visible tiles
            for (int i = 0; i < _buildingSlotsScratch.Count; i++)
            {
                int s = _buildingSlotsScratch[i];
                UnitFlags f = store.Flags[s];

                int team = store.TeamId[s];
                if ((uint)team < EconomyAndBuildSystem.MaxTeams && _teamAlliancesScratch[team] == alliance)
                    continue;

                int tx = Math.Clamp((int)(store.PosX[s] / tw), 0, _width - 1);
                int ty = Math.Clamp((int)(store.PosY[s] / th), 0, _height - 1);
                if (grid[ty * _width + tx] != StateVisible)
                    continue;

                if (mem == null)
                {
                    mem = new Dictionary<ulong, ExploredBuildingSnapshot>();
                    _exploredBuildings[alliance] = mem;
                }

                ulong key = ((ulong)store.Gen[s] << 32) | (uint)s;
                mem[key] = new ExploredBuildingSnapshot(
                    key,
                    store.TypeId[s],
                    team,
                    store.PosX[s],
                    store.PosY[s],
                    store.ColorMode[s],
                    (f & UnitFlags.UnderConstruction) != 0,
                    store.BuildProgress[s]);
            }
        }
    }

    private static void DecayVisibleToExploredSimd(byte[] grid)
    {
        int len = grid.Length;
        int i = 0;
        if (Vector.IsHardwareAccelerated && len >= Vector<byte>.Count)
        {
            var vVisible = new Vector<byte>(StateVisible);
            var vExplored = new Vector<byte>(StateExplored);
            var span = MemoryMarshal.Cast<byte, Vector<byte>>(grid.AsSpan(0, len - (len % Vector<byte>.Count)));
            for (int v = 0; v < span.Length; v++)
            {
                var cur = span[v];
                var mask = Vector.Equals(cur, vVisible);
                span[v] = Vector.ConditionalSelect(mask, vExplored, cur);
            }
            i = span.Length * Vector<byte>.Count;
        }
        for (; i < len; i++)
            if (grid[i] == StateVisible) grid[i] = StateExplored;
    }

    public void RevealAllForAlliance(int alliance)
    {
        if (_sparseMode)
        {
            GetOrCreateSparseAlliance(alliance).AllRevealed = true;
            Version++;
            return;
        }
        byte[] grid = GetOrCreateAllianceGrid(alliance);
        Array.Fill(grid, StateVisible);
        Version++;
    }

    public void RevealAllActiveAlliances()
    {
        if (_sparseMode)
        {
            foreach (var fog in _sparseAlliances.Values)
                fog.AllRevealed = true;
            Version++;
            return;
        }
        foreach (int alliance in _allianceGrids.Keys)
            Array.Fill(_allianceGrids[alliance], StateVisible);
        Version++;
    }

    public void StampCircle(byte[] grid, int cx, int cy, int r) => StampCircleFast(grid, cx, cy, Math.Clamp(r, 0, 32));

    private void StampCircleFast(byte[] grid, int cx, int cy, int r)
    {
        byte[] half = s_circleHalfWidths[r];
        int minY = Math.Max(0, cy - r);
        int maxY = Math.Min(_height - 1, cy + r);
        Span<byte> span = grid;

        for (int y = minY; y <= maxY; y++)
        {
            int dy = Math.Abs(y - cy);
            int dxMax = half[dy];
            int minX = Math.Max(0, cx - dxMax);
            int maxX = Math.Min(_width - 1, cx + dxMax);
            span.Slice(y * _width + minX, maxX - minX + 1).Fill(StateVisible);
        }
    }
}
