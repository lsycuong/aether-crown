using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

/// <summary>
/// Dedicated SoA store for static props, landmarks, and Living Resources
/// (Trees, MushroomTrees, Rocks, AetherDeposits) decoupled completely from UnitStore
/// so Steering, Separation, and Combat target scans never iterate world props.
/// </summary>
public sealed partial class BuildingAndPropStore
{
    public const int Capacity = 131072;
    public const int SectorSize = 64;

    public readonly uint[] Gen = new uint[Capacity];
    public readonly PropKind[] Kind = new PropKind[Capacity];
    public readonly BiomeId[] Biome = new BiomeId[Capacity];
    public readonly ResourceNodeState[] VisualState = new ResourceNodeState[Capacity];
    public readonly int[] TileX = new int[Capacity];
    public readonly int[] TileY = new int[Capacity];
    public readonly float[] WorldX = new float[Capacity];
    public readonly float[] WorldY = new float[Capacity];
    public readonly float[] Amount = new float[Capacity];
    public readonly float[] MaxAmount = new float[Capacity];
    public readonly float[] RegrowTimer = new float[Capacity];
    public readonly float[] RegrowDuration = new float[Capacity];
    public readonly bool[] BlocksLand = new bool[Capacity];
    public readonly int[] SectorId = new int[Capacity];
    public readonly ushort[] WorldTemplateId = new ushort[Capacity];
    public readonly int[] DrawX = new int[Capacity];
    public readonly int[] DrawY = new int[Capacity];
    public readonly int[] SortY = new int[Capacity];
    public readonly byte[] IsHarvestable = new byte[Capacity];

    public readonly int[] ActiveIndices = new int[Capacity];
    private readonly int[] _activeToDense = new int[Capacity];
    private readonly int[] _freeStack = new int[Capacity];
    private int _freeTop;

    // Sector-bucket spatial index for O(1) visible-chunk culling & tile lookup (zero-alloc query)
    public int SectorsX { get; private set; }
    public int SectorsY { get; private set; }
    public int[] SectorStart { get; private set; } = Array.Empty<int>();
    public int[] SectorPropSlots { get; private set; } = Array.Empty<int>();
    private int[] _sectorCursor = Array.Empty<int>();
    private int _subCellsX;
    private int _subCellsY;
    private byte[] _subCellHasProp = Array.Empty<byte>();

    // Track only currently regrowing slots so StepRegrowth is O(Depleted) and 0-alloc
    private readonly int[] _regrowingSlots = new int[Capacity];
    private readonly bool[] _inRegrowList = new bool[Capacity];
    private int _regrowingCount;
    private float _regrowAccumSec;

    public int ActiveCount { get; private set; }
    public int RegrowingCount => _regrowingCount;
    public int Version { get; private set; }

    public BuildingAndPropStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(VisualState, 0, Capacity);
        Array.Clear(BlocksLand, 0, Capacity);
        Array.Clear(WorldTemplateId, 0, Capacity);
        Array.Clear(DrawX, 0, Capacity);
        Array.Clear(DrawY, 0, Capacity);
        Array.Clear(SortY, 0, Capacity);
        Array.Clear(IsHarvestable, 0, Capacity);
        Array.Clear(_inRegrowList, 0, Capacity);
        Array.Fill(_activeToDense, -1);
        for (int i = 0; i < Capacity; i++)
        {
            if (Gen[i] == 0) Gen[i] = 1;
            _freeStack[i] = (Capacity - 1) - i;
        }
        _freeTop = Capacity;
        ActiveCount = 0;
        _regrowingCount = 0;
        _regrowAccumSec = 0f;
        SectorsX = 0;
        SectorsY = 0;
        _subCellsX = 0;
        _subCellsY = 0;
        Version++;
    }

    public int SpawnProp(
        PropKind kind,
        BiomeId biome,
        int tileX,
        int tileY,
        int tileW,
        int tileH,
        int mapWidth,
        float maxAmount,
        bool blocksLand,
        float regrowDurationSec = 45f,
        ushort worldTemplateId = 0,
        int drawX = 0,
        int drawY = 0,
        int sortY = 0,
        byte isHarvestable = 1)
    {
        if (_freeTop <= 0) return -1;

        int slot = _freeStack[--_freeTop];
        Kind[slot] = kind;
        Biome[slot] = biome;
        VisualState[slot] = ResourceNodeState.Full;
        TileX[slot] = tileX;
        TileY[slot] = tileY;
        WorldX[slot] = (tileX + 0.5f) * tileW;
        WorldY[slot] = (tileY + 0.5f) * tileH;
        Amount[slot] = maxAmount;
        MaxAmount[slot] = maxAmount;
        RegrowTimer[slot] = 0f;
        RegrowDuration[slot] = regrowDurationSec;
        BlocksLand[slot] = blocksLand;
        WorldTemplateId[slot] = worldTemplateId;
        DrawX[slot] = (drawX == 0 && drawY == 0 && sortY == 0) ? tileX * tileW : drawX;
        DrawY[slot] = (drawX == 0 && drawY == 0 && sortY == 0) ? tileY * tileH : drawY;
        SortY[slot] = sortY > 0 ? sortY : (tileY + 1) * tileH;
        IsHarvestable[slot] = isHarvestable;

        int sx = tileX / SectorSize;
        int sy = tileY / SectorSize;
        int sectorsX = Math.Max(1, (mapWidth + SectorSize - 1) / SectorSize);
        SectorId[slot] = sy * sectorsX + sx;

        int dense = ActiveCount++;
        ActiveIndices[dense] = slot;
        _activeToDense[slot] = dense;
        if (_subCellsX > 0) MarkSubCellNeighborhood(tileX, tileY);
        Version++;
        return slot;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasAnyPropNearTile(int tx, int ty)
    {
        if (_subCellsX <= 0) return true;
        int cx = Math.Clamp(tx >> 2, 0, _subCellsX - 1);
        int cy = Math.Clamp(ty >> 2, 0, _subCellsY - 1);
        return _subCellHasProp[cy * _subCellsX + cx] != 0;
    }

    private void MarkSubCellNeighborhood(int tx, int ty)
    {
        int x0 = Math.Clamp((tx - 2) >> 2, 0, _subCellsX - 1);
        int x1 = Math.Clamp((tx + 2) >> 2, 0, _subCellsX - 1);
        int y0 = Math.Clamp((ty - 2) >> 2, 0, _subCellsY - 1);
        int y1 = Math.Clamp((ty + 2) >> 2, 0, _subCellsY - 1);
        for (int cy = y0; cy <= y1; cy++)
        {
            int row = cy * _subCellsX;
            for (int cx = x0; cx <= x1; cx++)
                _subCellHasProp[row + cx] = 1;
        }
    }

    public void BuildSectorIndex(int mapWidth, int mapHeight)
    {
        SectorsX = Math.Max(1, (mapWidth + SectorSize - 1) / SectorSize);
        SectorsY = Math.Max(1, (mapHeight + SectorSize - 1) / SectorSize);
        int numSectors = SectorsX * SectorsY;

        if (SectorStart.Length < numSectors + 1)
            SectorStart = new int[numSectors + 1];
        else
            Array.Clear(SectorStart, 0, numSectors + 1);

        if (_sectorCursor.Length < numSectors)
            _sectorCursor = new int[numSectors];

        if (SectorPropSlots.Length < ActiveCount)
            SectorPropSlots = new int[Math.Max(1024, ActiveCount)];

        for (int i = 0; i < ActiveCount; i++)
        {
            int s = ActiveIndices[i];
            int sec = Math.Clamp(SectorId[s], 0, numSectors - 1);
            SectorStart[sec + 1]++;
        }

        for (int sec = 0; sec < numSectors; sec++)
        {
            SectorStart[sec + 1] += SectorStart[sec];
            _sectorCursor[sec] = SectorStart[sec];
        }

        _subCellsX = Math.Max(1, (mapWidth + 3) >> 2);
        _subCellsY = Math.Max(1, (mapHeight + 3) >> 2);
        int subLen = _subCellsX * _subCellsY;
        if (_subCellHasProp.Length < subLen)
            _subCellHasProp = new byte[subLen];
        else
            Array.Clear(_subCellHasProp, 0, subLen);

        for (int i = 0; i < ActiveCount; i++)
        {
            int s = ActiveIndices[i];
            int sec = Math.Clamp(SectorId[s], 0, numSectors - 1);
            SectorPropSlots[_sectorCursor[sec]++] = s;
            MarkSubCellNeighborhood(TileX[s], TileY[s]);
        }
    }

    public int FindPropAtTile(int tx, int ty)
    {
        if (SectorsX <= 0 || SectorsY <= 0) return -1;
        int sx = tx / SectorSize;
        int sy = ty / SectorSize;
        if ((uint)sx >= (uint)SectorsX || (uint)sy >= (uint)SectorsY) return -1;

        int sec = sy * SectorsX + sx;
        int start = SectorStart[sec];
        int end = SectorStart[sec + 1];
        for (int i = start; i < end; i++)
        {
            int s = SectorPropSlots[i];
            if (TileX[s] == tx && TileY[s] == ty)
                return s;
        }
        return -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ResourceNodeState ComputeVisualState(float amount, float maxAmount, bool isRegrowing)
    {
        if (amount <= 0.01f)
            return isRegrowing ? ResourceNodeState.Regrowing : ResourceNodeState.Depleted;
        if (amount <= maxAmount * 0.52f)
            return ResourceNodeState.Half;
        return ResourceNodeState.Full;
    }

    public bool TryHarvestSlot(
        SimWorld world,
        int slot,
        float drainAmount,
        out float creditsGained,
        out bool becameDepleted)
    {
        creditsGained = 0f;
        becameDepleted = false;
        if ((uint)slot >= Capacity || _activeToDense[slot] < 0) return false;
        if (IsHarvestable[slot] == 0 || Amount[slot] <= 0.01f) return false;

        float actual = MathF.Min(Amount[slot], drainAmount);
        Amount[slot] -= actual;
        creditsGained = Kind[slot] == PropKind.AetherDeposit ? actual * 1.6f : actual * 0.65f;

        ResourceNodeState prevState = VisualState[slot];
        if (Amount[slot] <= 0.01f)
        {
            Amount[slot] = 0f;
            VisualState[slot] = ResourceNodeState.Depleted;
            becameDepleted = true;
            BeginRegrow(slot);
            if (BlocksLand[slot])
                SetTileObstacleState(world, TileX[slot], TileY[slot], Kind[slot], blocked: false);
        }
        else
        {
            VisualState[slot] = ComputeVisualState(Amount[slot], MaxAmount[slot], false);
        }

        if (prevState != VisualState[slot] || becameDepleted)
            Version++;
        return true;
    }

    private void BeginRegrow(int slot)
    {
        if (_inRegrowList[slot] || RegrowDuration[slot] <= 0f) return;
        _inRegrowList[slot] = true;
        RegrowTimer[slot] = RegrowDuration[slot];
        _regrowingSlots[_regrowingCount++] = slot;
    }

    public void Step(SimWorld world, float dt)
    {
        if (_regrowingCount == 0) return;
        _regrowAccumSec += dt;
        if (_regrowAccumSec < 0.5f) return; // 2 Hz regrowth step (0-alloc)
        float stepDt = _regrowAccumSec;
        _regrowAccumSec = 0f;

        bool anyVisualChange = false;
        for (int i = _regrowingCount - 1; i >= 0; i--)
        {
            int slot = _regrowingSlots[i];
            if (_activeToDense[slot] < 0)
            {
                _inRegrowList[slot] = false;
                _regrowingSlots[i] = _regrowingSlots[--_regrowingCount];
                continue;
            }

            RegrowTimer[slot] -= stepDt;
            float dur = MathF.Max(1f, RegrowDuration[slot]);
            if (RegrowTimer[slot] <= dur * 0.5f && VisualState[slot] == ResourceNodeState.Depleted)
            {
                VisualState[slot] = ResourceNodeState.Regrowing;
                anyVisualChange = true;
            }

            if (RegrowTimer[slot] <= 0f)
            {
                if (BlocksLand[slot] && IsUnitOccupyingTile(world, TileX[slot], TileY[slot]))
                {
                    RegrowTimer[slot] = 2.0f;
                    continue;
                }

                if (VisualState[slot] == ResourceNodeState.Regrowing || VisualState[slot] == ResourceNodeState.Depleted)
                {
                    Amount[slot] = MaxAmount[slot] * 0.5f;
                    VisualState[slot] = ResourceNodeState.Half;
                    RegrowTimer[slot] = dur * 0.5f;
                    if (BlocksLand[slot])
                        SetTileObstacleState(world, TileX[slot], TileY[slot], Kind[slot], blocked: true);
                    anyVisualChange = true;
                }
                else
                {
                    Amount[slot] = MaxAmount[slot];
                    VisualState[slot] = ResourceNodeState.Full;
                    RegrowTimer[slot] = 0f;
                    _inRegrowList[slot] = false;
                    _regrowingSlots[i] = _regrowingSlots[--_regrowingCount];
                    anyVisualChange = true;
                }
            }
        }

        if (anyVisualChange)
            Version++;
    }

    private static bool IsUnitOccupyingTile(SimWorld world, int tx, int ty)
    {
        if (world.CurrentMap == null) return false;
        float wx = (tx + 0.5f) * world.CurrentMap.TileWidth;
        float wy = (ty + 0.5f) * world.CurrentMap.TileHeight;
        Span<int> hits = stackalloc int[4];
        int n = world.SpatialGrid.QueryRadius(world.Store, wx, wy, world.CurrentMap.TileWidth * 0.75f, SpatialHashGrid.PlaneGround, hits);
        return n > 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsActiveSlot(int slot)
        => (uint)slot < Capacity && _activeToDense[slot] >= 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPropBlocking(int slot)
        => (uint)slot < Capacity &&
           _activeToDense[slot] >= 0 &&
           BlocksLand[slot] &&
           (VisualState[slot] == ResourceNodeState.Full || VisualState[slot] == ResourceNodeState.Half);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPropSolidForUnit(int slot)
        => (uint)slot < Capacity &&
           _activeToDense[slot] >= 0 &&
           (BlocksLand[slot] || Kind[slot] == PropKind.AetherDeposit) &&
           VisualState[slot] != ResourceNodeState.Depleted;

    public void ClearBlockingPropsInWorldRect(SimWorld world, float minX, float maxX, float minY, float maxY)
    {
        if (world.CurrentMap == null || ActiveCount == 0 || SectorsX <= 0) return;
        RwTmxMap map = world.CurrentMap;
        int tw = map.TileWidth;
        int th = map.TileHeight;
        int minSx = Math.Clamp((int)MathF.Floor(minX / (SectorSize * tw)), 0, SectorsX - 1);
        int maxSx = Math.Clamp((int)MathF.Floor(maxX / (SectorSize * tw)), 0, SectorsX - 1);
        int minSy = Math.Clamp((int)MathF.Floor(minY / (SectorSize * th)), 0, SectorsY - 1);
        int maxSy = Math.Clamp((int)MathF.Floor(maxY / (SectorSize * th)), 0, SectorsY - 1);

        bool changed = false;
        for (int sy = minSy; sy <= maxSy; sy++)
        {
            for (int sx = minSx; sx <= maxSx; sx++)
            {
                int sec = sy * SectorsX + sx;
                int start = SectorStart[sec];
                int end = SectorStart[sec + 1];
                for (int i = start; i < end; i++)
                {
                    int s = SectorPropSlots[i];
                    if (!IsActiveSlot(s) || !BlocksLand[s]) continue;
                    float wx = WorldX[s];
                    float wy = WorldY[s];
                    if (wx < minX || wx > maxX || wy < minY || wy > maxY) continue;

                    bool prevEdit = map.HasRuntimeTerrainEdits;
                    SetTileObstacleState(world, TileX[s], TileY[s], Kind[s], blocked: false);
                    map.HasRuntimeTerrainEdits = prevEdit;

                    BlocksLand[s] = false;
                    Amount[s] = 0f;
                    VisualState[s] = ResourceNodeState.Depleted;
                    RegrowTimer[s] = 0f;
                    RegrowDuration[s] = 0f;
                    changed = true;
                }
            }
        }
        if (changed) Version++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void GetSectorBounds(int minTileX, int minTileY, int maxTileX, int maxTileY, out int sx0, out int sx1, out int sy0, out int sy1)
    {
        sx0 = Math.Clamp(minTileX / SectorSize, 0, SectorsX - 1);
        sx1 = Math.Clamp(maxTileX / SectorSize, 0, SectorsX - 1);
        sy0 = Math.Clamp(minTileY / SectorSize, 0, SectorsY - 1);
        sy1 = Math.Clamp(maxTileY / SectorSize, 0, SectorsY - 1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetPropBlockRadius(PropKind kind) => kind switch
    {
        PropKind.AetherDeposit => 21f,
        PropKind.Rock => 18f,
        PropKind.Tree or PropKind.MushroomTree => 17f,
        _ => 0f
    };
}
