using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace AetherCrown.Map;

/// <summary>
/// Full in-memory representation of a Aether Crown .tmx map, including layer GIDs,
/// resolved tilesets, resource pools, pre-placed unit spawns, triggers, and compact
/// 1-byte-per-tile passability masks for all 8 movement domains.
/// </summary>
public sealed class RwTmxMap
{
    public const uint FlipHorizontalFlag = 0x80000000u;
    public const uint FlipVerticalFlag = 0x40000000u;
    public const uint FlipDiagonalFlag = 0x20000000u;
    public const uint GidMask = 0x1FFFFFFFu;

    public string FilePath { get; init; } = "";
    public string MapName => !string.IsNullOrEmpty(CustomDisplayName) ? CustomDisplayName : Path.GetFileNameWithoutExtension(FilePath);
    public string CustomDisplayName { get; init; } = "";
    public bool IsProcedural { get; init; }
    public bool IsContinentWorld { get; init; }
    public int MatchSeed { get; init; }
    public int SectorSize { get; init; } = 64;
    public int Width { get; init; }
    public int Height { get; init; }
    public int TileWidth { get; init; } = 24;
    public int TileHeight { get; init; } = 24;

    public float WorldWidth => Width * TileWidth;
    public float WorldHeight => Height * TileHeight;

    public List<RwTileset> Tilesets { get; } = new();
    public List<RwMapLayer> Layers { get; } = new();
    public Dictionary<string, RwMapLayer> LayerByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<MapObjectData> Objects { get; } = new();
    public List<(int TileX, int TileY)> ResourcePools { get; } = new();
    public List<UnitSpawnPoint> UnitSpawns { get; } = new();
    public List<ProceduralRegionInfo> Regions { get; } = new();
    public List<ProceduralPropSpawn> ProceduralProps { get; } = new();
    public List<WorldPlacedProp> WorldProps { get; } = new();
    public List<WorldPlacedProp> StaticDecorProps { get; } = new();
    public WorldPropSectorIndex WorldPropIndex { get; } = new();
    public WorldPropSectorIndex StaticDecorPropIndex { get; } = new();
    public List<WorldWaterfallPlacement> WorldWaterfalls { get; } = new();
    public List<WorldAmbientEffect> WorldEffects { get; } = new();
    public List<WorldZoneMetadata> WorldZones { get; } = new();
    public List<string> MissingImages { get; } = new();
    public List<string> Warnings { get; } = new();

    /// <summary>Set to true when runtime terrain edits (e.g. reclaimed trees/rocks) mutate this map instance.</summary>
    public bool HasRuntimeTerrainEdits { get; set; }

    /// <summary>Default ambient weather preset ID for this world (0=clear, 1=leaf, 2=snow, 3=flower, 4=rain, 5=storm).</summary>
    public int DefaultWeatherTypeId { get; set; }

    /// <summary>
    /// Flat Width * Height terrain flag bitmask aggregated across terrain/item layers.
    /// </summary>
    public TileTerrainFlags[] TerrainGrid { get; internal set; } = Array.Empty<TileTerrainFlags>();

    /// <summary>
    /// Flat Width * Height passability bitmask: bit (1 << (int)MovementType) == 1 means passable.
    /// Fits 700x700 in ~490 KB for cache-hot pathfinding & placement queries.
    /// </summary>
    public byte[] PassabilityGrid { get; internal set; } = Array.Empty<byte>();

    /// <summary>Procedural biome ID (0..7) per tile.</summary>
    public byte[] BiomeGrid { get; internal set; } = Array.Empty<byte>();

    /// <summary>Packed dynamic terrain state per tile (HeightTier, SurfaceState, Cover, Rail, CrushableProp).</summary>
    public byte[] TerrainDynamicGrid { get; internal set; } = Array.Empty<byte>();

    /// <summary>Procedural visual tile variant (0=ground, 1=detail, 2=liquid, 3=cliff, plus bridge/road flags).</summary>
    public byte[] TileVariantGrid { get; internal set; } = Array.Empty<byte>();

    /// <summary>Zone tileset ID (0..16) per tile across the continent world.</summary>
    public byte[] ZoneTilesetIdGrid { get; internal set; } = Array.Empty<byte>();

    /// <summary>1-based groundTiles value per tile matching ZoneTilesetIdGrid[idx].</summary>
    public ushort[] WorldGroundTileGrid { get; internal set; } = Array.Empty<ushort>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte GetZoneTilesetId(int x, int y)
    {
        if (ZoneTilesetIdGrid.Length == 0 || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return 0;
        return ZoneTilesetIdGrid[y * Width + x];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetWorldGroundTile(int x, int y)
    {
        if (WorldGroundTileGrid.Length == 0 || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return 0;
        return WorldGroundTileGrid[y * Width + x];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BiomeId GetBiome(int x, int y)
    {
        if (BiomeGrid.Length == 0 || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return BiomeId.WindmillHeartlands;
        return (BiomeId)BiomeGrid[y * Width + x];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte GetDynamicFlags(int x, int y)
    {
        if (TerrainDynamicGrid.Length == 0 || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return 0;
        return TerrainDynamicGrid[y * Width + x];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsPassable(int x, int y, MovementType movement)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return false;

        int bit = 1 << (int)movement;
        return (PassabilityGrid[y * Width + x] & bit) != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public TileTerrainFlags GetTerrainFlags(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return TileTerrainFlags.Cliff;
        return TerrainGrid[y * Width + x];
    }

    public RwTileset? ResolveGid(uint rawGid, out int localTileId)
    {
        uint gid = rawGid & GidMask;
        if (gid == 0 || Tilesets.Count == 0)
        {
            localTileId = 0;
            return null;
        }

        // Tilesets are sorted ascending by FirstGid; binary search or reverse scan.
        int lo = 0;
        int hi = Tilesets.Count - 1;
        int best = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (Tilesets[mid].FirstGid <= gid)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (best < 0)
        {
            localTileId = 0;
            return null;
        }

        RwTileset ts = Tilesets[best];
        localTileId = (int)(gid - (uint)ts.FirstGid);
        return ts;
    }

    public TmxValidationSummary ToSummary()
    {
        var summary = new TmxValidationSummary
        {
            FilePath = FilePath,
            MapName = MapName,
            Width = Width,
            Height = Height,
            TileWidth = TileWidth,
            TileHeight = TileHeight,
            LayerCount = Layers.Count,
            TilesetCount = Tilesets.Count,
            ResPoolCount = ResourcePools.Count,
            SpawnCount = UnitSpawns.Count,
            ObjectCount = Objects.Count,
            MissingImageCount = MissingImages.Count
        };
        summary.Warnings.AddRange(Warnings);
        return summary;
    }
}
