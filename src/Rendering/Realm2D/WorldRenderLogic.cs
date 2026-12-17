using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.Map;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// Exact 1:1 ground-tile water animation (<c>GetGroundTileDrawOp</c>)
/// and 2-frame waterfall animation constants.
/// Pure C# (no Godot dependency) for headless unit tests and GPU MultiMesh renderers.
/// </summary>
public static class WorldWaterAnimation
{
    public const int DefaultTileSize = 24;
    public const int WaterAnimationCycleTicks = 14;
    public const int WaterAnimationHalfCycle = 7;
    public const float AnimationFps = 15f;

    /// <summary>
    /// Exact 1:1 parity for both <c>tilesetId &lt; 9</c> and <c>tilesetId &gt;= 9</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GroundTileDrawOp? GetGroundTileDrawOp(
        int tileVal,
        TileInfo tileInfo,
        int tileX,
        int tileY,
        int animTick,
        int tileSize = DefaultTileSize)
    {
        int zeroBased = tileVal - 1;
        if (zeroBased < 0)
            return null;

        int s = tileSize > 0 ? tileSize : DefaultTileSize;
        int destX = tileX * s;
        int destY = tileY * s;

        bool isLegacyMultiSheet = tileInfo.TilesetId >= 9;
        int animMin = tileInfo.AnimWaterMinInclusive - 1;
        int animMax = isLegacyMultiSheet
            ? tileInfo.AnimWaterMaxExclusive
            : tileInfo.WalkableMaxExclusive - 1;

        int phase = ((animTick % WaterAnimationCycleTicks) + WaterAnimationCycleTicks) % WaterAnimationCycleTicks;
        bool showWaterFrame =
            (phase < WaterAnimationHalfCycle && (tileX & 1) == 0) ||
            (phase > WaterAnimationHalfCycle && (tileX & 1) != 0);

        if (zeroBased >= animMin &&
            zeroBased < animMax &&
            showWaterFrame &&
            !string.IsNullOrEmpty(tileInfo.WaterTilesetFile))
        {
            int waterIdx = zeroBased - animMin;
            return new GroundTileDrawOp(
                Sheet: TileSheetKind.Water,
                SrcX: (waterIdx / 10) * s,
                SrcY: (waterIdx % 10) * s,
                DestX: destX,
                DestY: destY,
                Size: s
            );
        }

        return new GroundTileDrawOp(
            Sheet: TileSheetKind.Static,
            SrcX: 0,
            SrcY: zeroBased * s,
            DestX: destX,
            DestY: destY,
            Size: s
        );
    }

    /// <summary>
    /// Overload reading directly from an <see cref="RwTmxMap"/> Continent World grid.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static GroundTileDrawOp? GetGroundTileDrawOp(
        RwTmxMap map,
        RealmMasterCatalog catalog,
        int tileX,
        int tileY,
        int animTick)
    {
        if ((uint)tileX >= (uint)map.Width || (uint)tileY >= (uint)map.Height)
            return null;
        int idx = tileY * map.Width + tileX;
        if (idx >= map.WorldGroundTileGrid.Length || idx >= map.ZoneTilesetIdGrid.Length)
            return null;

        TileInfo? ti = catalog.GetTileset(map.ZoneTilesetIdGrid[idx]);
        if (ti == null)
            return null;

        return GetGroundTileDrawOp(map.WorldGroundTileGrid[idx], ti, tileX, tileY, animTick, map.TileWidth);
    }

    /// <summary>
    /// Returns true if <paramref name="tileVal"/> belongs to the animated water range of <paramref name="tileInfo"/>,
    /// outputting the <paramref name="waterIdx"/> into <c>tilewater{tsId}.png</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetAnimatedWaterIndex(int tileVal, TileInfo tileInfo, out int waterIdx)
    {
        int zeroBased = tileVal - 1;
        if (zeroBased < 0 || string.IsNullOrEmpty(tileInfo.WaterTilesetFile))
        {
            waterIdx = 0;
            return false;
        }

        bool isLegacyMultiSheet = tileInfo.TilesetId >= 9;
        int animMin = tileInfo.AnimWaterMinInclusive - 1;
        int animMax = isLegacyMultiSheet
            ? tileInfo.AnimWaterMaxExclusive
            : tileInfo.WalkableMaxExclusive - 1;

        if (zeroBased >= animMin && zeroBased < animMax)
        {
            waterIdx = zeroBased - animMin;
            return true;
        }

        waterIdx = 0;
        return false;
    }

    /// <summary>
    /// Water parity flag for column <paramref name="tileX"/> at <paramref name="animTick"/>.
    /// Note: at <c>phase == 7</c> neither even nor odd columns show the water overlay frame.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ShouldShowWaterFrame(int tileX, int animTick)
    {
        int phase = ((animTick % WaterAnimationCycleTicks) + WaterAnimationCycleTicks) % WaterAnimationCycleTicks;
        return (phase < WaterAnimationHalfCycle && (tileX & 1) == 0) ||
               (phase > WaterAnimationHalfCycle && (tileX & 1) != 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ComputeWaterfallFrame(int animTick) => (animTick & 1);
}

/// <summary>Compact 6-byte descriptor for one animated water tile cell indexed in a 64x64 sector.</summary>
public readonly struct WorldWaterTileCell
{
    public readonly ushort TileX;
    public readonly ushort TileY;
    public readonly byte TilesetId;
    public readonly byte WaterIdx;

    public WorldWaterTileCell(ushort tileX, ushort tileY, byte tilesetId, byte waterIdx)
    {
        TileX = tileX;
        TileY = tileY;
        TilesetId = tilesetId;
        WaterIdx = waterIdx;
    }
}

/// <summary>
/// Zero-allocation CSR 64x64-sector index of animated water tiles so frame rendering
/// only iterates visible sectors instead of scanning the full 2048x2048 / 4096x4096 map.
/// </summary>
public sealed class WorldWaterSectorIndex
{
    public const int DefaultSectorSize = 64;

    public int SectorSize { get; private set; } = DefaultSectorSize;
    public int SectorsX { get; private set; }
    public int SectorsY { get; private set; }
    public int[] SectorStart { get; private set; } = Array.Empty<int>();
    public WorldWaterTileCell[] Cells { get; private set; } = Array.Empty<WorldWaterTileCell>();
    public int TotalWaterTiles => Cells.Length;

    public void Build(
        RwTmxMap map,
        RealmMasterCatalog catalog,
        Func<byte, int, bool>? isWaterTileDrawable = null,
        int sectorSize = DefaultSectorSize)
    {
        SectorSize = Math.Max(8, sectorSize);
        int w = map.Width;
        int h = map.Height;
        SectorsX = Math.Max(1, (w + SectorSize - 1) / SectorSize);
        SectorsY = Math.Max(1, (h + SectorSize - 1) / SectorSize);
        int numSectors = SectorsX * SectorsY;

        if (!map.IsContinentWorld || map.WorldGroundTileGrid.Length < w * h || map.ZoneTilesetIdGrid.Length < w * h)
        {
            SectorStart = new int[numSectors + 1];
            Cells = Array.Empty<WorldWaterTileCell>();
            return;
        }

        // Cache TileInfo lookup in stack/flat array
        TileInfo?[] tsLookup = catalog.TilesetsById;
        int tsLen = tsLookup.Length;
        byte[] tsGrid = map.ZoneTilesetIdGrid;
        ushort[] gGrid = map.WorldGroundTileGrid;

        int[] counts = new int[numSectors + 1];
        int total = 0;

        // Pass 1: count animated water cells per sector
        for (int ty = 0; ty < h; ty++)
        {
            int sy = ty / SectorSize;
            int rowOff = ty * w;
            int secRow = sy * SectorsX;
            for (int tx = 0; tx < w; tx++)
            {
                int idx = rowOff + tx;
                byte tsId = tsGrid[idx];
                if (tsId >= tsLen) continue;
                TileInfo? ti = tsLookup[tsId];
                if (ti == null) continue;
                if (!WorldWaterAnimation.TryGetAnimatedWaterIndex(gGrid[idx], ti, out int waterIdx)) continue;
                if (waterIdx > 255) continue;
                if (isWaterTileDrawable != null && !isWaterTileDrawable(tsId, waterIdx)) continue;

                counts[secRow + (tx / SectorSize) + 1]++;
                total++;
            }
        }

        int[] cursor = new int[numSectors];
        for (int s = 0; s < numSectors; s++)
        {
            counts[s + 1] += counts[s];
            cursor[s] = counts[s];
        }

        var cells = new WorldWaterTileCell[total];
        if (total > 0)
        {
            for (int ty = 0; ty < h; ty++)
            {
                int sy = ty / SectorSize;
                int rowOff = ty * w;
                int secRow = sy * SectorsX;
                for (int tx = 0; tx < w; tx++)
                {
                    int idx = rowOff + tx;
                    byte tsId = tsGrid[idx];
                    if (tsId >= tsLen) continue;
                    TileInfo? ti = tsLookup[tsId];
                    if (ti == null) continue;
                    if (!WorldWaterAnimation.TryGetAnimatedWaterIndex(gGrid[idx], ti, out int waterIdx)) continue;
                    if (waterIdx > 255) continue;
                    if (isWaterTileDrawable != null && !isWaterTileDrawable(tsId, waterIdx)) continue;

                    int sec = secRow + (tx / SectorSize);
                    cells[cursor[sec]++] = new WorldWaterTileCell((ushort)tx, (ushort)ty, tsId, (byte)waterIdx);
                }
            }
        }

        SectorStart = counts;
        Cells = cells;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<WorldWaterTileCell> GetSectorCells(int sx, int sy)
    {
        if ((uint)sx >= (uint)SectorsX || (uint)sy >= (uint)SectorsY)
            return ReadOnlySpan<WorldWaterTileCell>.Empty;
        int sec = sy * SectorsX + sx;
        int s0 = SectorStart[sec];
        int s1 = SectorStart[sec + 1];
        return Cells.AsSpan(s0, s1 - s0);
    }
}

/// <summary>Zero-allocation CSR 64x64-sector index over <see cref="RwTmxMap.WorldWaterfalls"/>.</summary>
public sealed class WorldWaterfallSectorIndex
{
    public const int DefaultSectorSize = 64;

    public int SectorSize { get; private set; } = DefaultSectorSize;
    public int SectorsX { get; private set; }
    public int SectorsY { get; private set; }
    public int[] SectorStart { get; private set; } = Array.Empty<int>();
    public int[] Indices { get; private set; } = Array.Empty<int>();
    public int TotalCount => Indices.Length;

    public void Build(IReadOnlyList<WorldWaterfallPlacement> waterfalls, int mapWidth, int mapHeight, int sectorSize = DefaultSectorSize)
    {
        SectorSize = Math.Max(8, sectorSize);
        SectorsX = Math.Max(1, (mapWidth + SectorSize - 1) / SectorSize);
        SectorsY = Math.Max(1, (mapHeight + SectorSize - 1) / SectorSize);
        int numSectors = SectorsX * SectorsY;
        int count = waterfalls.Count;

        int[] start = new int[numSectors + 1];
        for (int i = 0; i < count; i++)
        {
            WorldWaterfallPlacement wf = waterfalls[i];
            int sx = Math.Clamp(wf.TileX / SectorSize, 0, SectorsX - 1);
            int sy = Math.Clamp(wf.TileY / SectorSize, 0, SectorsY - 1);
            start[sy * SectorsX + sx + 1]++;
        }

        int[] cursor = new int[numSectors];
        for (int s = 0; s < numSectors; s++)
        {
            start[s + 1] += start[s];
            cursor[s] = start[s];
        }

        int[] indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            WorldWaterfallPlacement wf = waterfalls[i];
            int sx = Math.Clamp(wf.TileX / SectorSize, 0, SectorsX - 1);
            int sy = Math.Clamp(wf.TileY / SectorSize, 0, SectorsY - 1);
            indices[cursor[sy * SectorsX + sx]++] = i;
        }

        SectorStart = start;
        Indices = indices;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<int> GetSectorIndices(int sx, int sy)
    {
        if ((uint)sx >= (uint)SectorsX || (uint)sy >= (uint)SectorsY)
            return ReadOnlySpan<int>.Empty;
        int sec = sy * SectorsX + sx;
        int s0 = SectorStart[sec];
        int s1 = SectorStart[sec + 1];
        return Indices.AsSpan(s0, s1 - s0);
    }
}

/// <summary>Zero-allocation CSR 64x64-sector index over <see cref="RwTmxMap.WorldEffects"/>.</summary>
public sealed class WorldAmbientEffectSectorIndex
{
    public const int DefaultSectorSize = 64;

    public int SectorSize { get; private set; } = DefaultSectorSize;
    public int SectorsX { get; private set; }
    public int SectorsY { get; private set; }
    public int[] SectorStart { get; private set; } = Array.Empty<int>();
    public int[] Indices { get; private set; } = Array.Empty<int>();
    public int TotalCount => Indices.Length;

    public void Build(IReadOnlyList<WorldAmbientEffect> effects, int mapWidth, int mapHeight, int sectorSize = DefaultSectorSize)
    {
        SectorSize = Math.Max(8, sectorSize);
        SectorsX = Math.Max(1, (mapWidth + SectorSize - 1) / SectorSize);
        SectorsY = Math.Max(1, (mapHeight + SectorSize - 1) / SectorSize);
        int numSectors = SectorsX * SectorsY;
        int count = effects.Count;

        int[] start = new int[numSectors + 1];
        for (int i = 0; i < count; i++)
        {
            WorldAmbientEffect e = effects[i];
            int sx = Math.Clamp(e.TileX / SectorSize, 0, SectorsX - 1);
            int sy = Math.Clamp(e.TileY / SectorSize, 0, SectorsY - 1);
            start[sy * SectorsX + sx + 1]++;
        }

        int[] cursor = new int[numSectors];
        for (int s = 0; s < numSectors; s++)
        {
            start[s + 1] += start[s];
            cursor[s] = start[s];
        }

        int[] indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            WorldAmbientEffect e = effects[i];
            int sx = Math.Clamp(e.TileX / SectorSize, 0, SectorsX - 1);
            int sy = Math.Clamp(e.TileY / SectorSize, 0, SectorsY - 1);
            indices[cursor[sy * SectorsX + sx]++] = i;
        }

        SectorStart = start;
        Indices = indices;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<int> GetSectorIndices(int sx, int sy)
    {
        if ((uint)sx >= (uint)SectorsX || (uint)sy >= (uint)SectorsY)
            return ReadOnlySpan<int>.Empty;
        int sec = sy * SectorsX + sx;
        int s0 = SectorStart[sec];
        int s1 = SectorStart[sec + 1];
        return Indices.AsSpan(s0, s1 - s0);
    }
}
