using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using AetherCrown.IO;
using AetherCrown.RealmData;

namespace AetherCrown.Map;

/// <summary>
/// Deterministic Continent World Generator (Standard 2048x2048 @ 24px/tile = 49,152x49,152px;
/// supports 1024x1024 Showcase, 3072x3072 / 4096x4096 Grand Map).
/// Combines macro multi-tileset Voronoi continent synthesis + micro stamping of real <c>map_*.json</c>
/// architecture, 363 <c>table_item.json</c> props, animated waterfalls, ambient effects, and 1:1 tile collision.
/// </summary>
public static partial class ContinentWorldGenerator
{
    public const int ShowcaseWidth = 1024;
    public const int ShowcaseHeight = 1024;
    public const int StandardWidth = 2048;
    public const int StandardHeight = 2048;
    public const int GrandWidth = 4096;
    public const int GrandHeight = 4096;
    public const int TilePx = 24;

    private static readonly object s_defaultCatalogLock = new();
    private static RealmMasterCatalog? s_defaultCatalog;

    public static RwTmxMap Generate(
        int width = StandardWidth,
        int height = StandardHeight,
        int matchSeed = 4242,
        RwAssetVfs? vfs = null,
        RealmMasterCatalog? catalog = null)
    {
        width = Math.Max(128, width);
        height = Math.Max(128, height);

        RealmMasterCatalog resolvedCatalog = catalog ?? ResolveDefaultCatalog(vfs);
        MapTemplateLibrary lib = MapTemplateLibrary.GetOrBuild(resolvedCatalog);
        int len = width * height;

        var map = new RwTmxMap
        {
            FilePath = $"proc://{width}x{height}?seed={matchSeed}",
            CustomDisplayName = $"Aether Đại Lục ({width}x{height} #{matchSeed})",
            IsProcedural = true,
            IsContinentWorld = true,
            MatchSeed = matchSeed,
            SectorSize = 64,
            Width = width,
            Height = height,
            TileWidth = TilePx,
            TileHeight = TilePx,
            TerrainGrid = new TileTerrainFlags[len],
            PassabilityGrid = new byte[len],
            BiomeGrid = new byte[len],
            TerrainDynamicGrid = new byte[len],
            TileVariantGrid = new byte[len],
            ZoneTilesetIdGrid = new byte[len],
            WorldGroundTileGrid = new ushort[len]
        };

        // 1. Zones (12..24) across 4 Lv rings + legacy Regions mirror
        List<WorldZoneMetadata> zones = BuildWorldZones(width, height, matchSeed, lib);
        map.WorldZones.AddRange(zones);
        map.DefaultWeatherTypeId = zones.Count > 0 ? zones[0].WeatherTypeId : 0;
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            map.Regions.Add(new ProceduralRegionInfo(
                z.ZoneId, z.CompatBiome, z.CenterTileX, z.CenterTileY, z.RingTier, z.Name));
        }

        // 2. Inter-continental MST + cross-link road network & faction spawn anchors
        byte[] roadMask = BuildIntercontinentalRoadMask(width, height, zones, matchSeed);
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors = ComputeFactionSpawnAnchors(width, height, zones);

        // 3. Pass 1 — Color-harmonized real-map quilt composer + seam welder + shoreline auto-tiler
        byte[] stampProtect = new byte[len];
        byte[] propOccupied = new byte[len];
        List<(WorldMapData Template, BiomeId Biome, int CenterX, int CenterY)> stamps =
            ComposeStitchedContinentWorld(map, lib, zones, roadMask, stampProtect, spawnAnchors, matchSeed);

        // 4. Pass 2 — Enforce guaranteed walkable causeways & 16-tile spawn clearings before placing any props
        EnforceRoadsAndSpawnClearances(map, lib, zones, roadMask, spawnAnchors);

        // 5. Pass 3 — Stamp real template props/effects & scatter sparse border flora
        for (int i = 0; i < stamps.Count; i++)
        {
            var st = stamps[i];
            MapTemplateStamper.StampPropsAndEffectsAt(
                map, lib, st.Template, st.Biome, st.CenterX, st.CenterY, roadMask, propOccupied, spawnAnchors);
        }
        ScatterWorldPropsAndSpawns(map, lib, zones, roadMask, stampProtect, propOccupied, spawnAnchors, matchSeed);

        // 6. Pass 4 — Collect animated waterfalls via exact TileInfo.Waterfalls rule + ambient effects + CSR index
        CollectAllWaterfallsAndZoneEffects(map, lib, zones, matchSeed);
        map.WorldPropIndex.Build(map.WorldProps, width, height, 64);
        map.StaticDecorPropIndex.Build(map.StaticDecorProps, width, height, 64);

        return map;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ApplyWorldTileSemantics(
        RwTmxMap map,
        int idx,
        byte tsId,
        ushort tileVal,
        TileInfo ti,
        BiomeId biome,
        bool isRoad,
        bool isBridge,
        bool isCoastalSea = false,
        bool isShallowCoast = false,
        float elev = 0f,
        float detailPatch = 0f,
        uint coordHash = 0,
        bool forceWater = false,
        bool forceCliff = false,
        bool navigableWater = false)
    {
        ref readonly BiomeSpec spec = ref BiomeCatalog.Get(biome);
        TileTerrainFlags tf = TileTerrainFlags.None;
        byte variant = OpenWorldGenerator.VariantGround;
        int heightTier = elev > 0.20f ? 1 : 0;
        TileSurfaceState surf = TileSurfaceState.Dry;
        bool hasCover = false;

        if (isBridge)
        {
            tf = TileTerrainFlags.Water | TileTerrainFlags.WaterBridge | TileTerrainFlags.BlockBuildings;
            variant = OpenWorldGenerator.VariantLiquid | OpenWorldGenerator.VariantBridgeFlag;
        }
        else if (isRoad)
        {
            variant = OpenWorldGenerator.VariantDetail | OpenWorldGenerator.VariantRoadFlag;
        }
        else
        {
            // Exact 1:1 tile collision rules:
            // tileVal > 0 && tileVal < WalkableMaxExclusive -> Walkable (or Water when tsId < 9 && tileVal >= WaterMinInclusive)
            // tileVal == 0 || tileVal >= WalkableMaxExclusive -> Blocked
            bool allowWaterClass = tsId < 9;
            if (tileVal > 0 && tileVal < ti.WalkableMaxExclusive)
            {
                bool isWorldWater = allowWaterClass && tileVal >= ti.WaterMinInclusive;
                if (isWorldWater || forceWater)
                {
                    bool deep = isCoastalSea ? !isShallowCoast : (elev < spec.WaterThreshold - 0.16f);
                    tf = deep
                        ? (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.BlockBuildings)
                        : (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.BlockBuildings);
                    variant = OpenWorldGenerator.VariantLiquid;
                    surf = (biome == BiomeId.TempestArchipelago || isShallowCoast)
                        ? TileSurfaceState.TidalWater
                        : TileSurfaceState.Flooded;
                }
                else
                {
                    if (detailPatch > 0.22f) variant = OpenWorldGenerator.VariantDetail;
                    if (spec.IsFrozenIce && elev < spec.WaterThreshold)
                    {
                        variant = OpenWorldGenerator.VariantLiquid;
                        surf = TileSurfaceState.Frozen;
                    }
                    else if ((biome == BiomeId.MycelialCanopy || biome == BiomeId.WindmillHeartlands) && (coordHash & 3u) == 0)
                    {
                        hasCover = true;
                    }
                }
            }
            else
            {
                bool isLegacyAnimWater = tsId >= 9 && MapTemplateLibrary.IsTilesetWaterTile(tsId, ti, tileVal);
                if (spec.IsVolcanicLava && (isLegacyAnimWater || forceWater))
                {
                    tf = TileTerrainFlags.Lava | TileTerrainFlags.BlockBuildings;
                    variant = OpenWorldGenerator.VariantLiquid;
                    surf = TileSurfaceState.Scorched;
                }
                else if (isLegacyAnimWater && !forceCliff)
                {
                    tf = TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.BlockBuildings;
                    variant = OpenWorldGenerator.VariantLiquid;
                    surf = TileSurfaceState.Flooded;
                }
                else
                {
                    tf = spec.IsVolcanicLava
                        ? (TileTerrainFlags.LavaCliff | TileTerrainFlags.BlockBuildings)
                        : (TileTerrainFlags.Cliff | TileTerrainFlags.BlockBuildings);
                    variant = OpenWorldGenerator.VariantCliff;
                    heightTier = 2;
                }
            }
        }

        map.TerrainGrid[idx] = tf;
        map.TileVariantGrid[idx] = variant;
        map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(heightTier, surf, hasCover);
        byte passMask = OpenWorldGenerator.ComputePassabilityMask(tf);
        if (!navigableWater && (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0)
            passMask &= unchecked((byte)~(1 << (int)MovementType.Water));
        map.PassabilityGrid[idx] = passMask;
    }

    private static void EnforceRoadsAndSpawnClearances(
        RwTmxMap map,
        MapTemplateLibrary lib,
        List<WorldZoneMetadata> zones,
        byte[] roadMask,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors)
    {
        int w = map.Width;
        int h = map.Height;

        // Guarantee every road cell is passable for Land (bridge over water, paved road on land)
        Parallel.For(0, h, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x;
                if (roadMask[idx] == 0) continue;
                if ((map.PassabilityGrid[idx] & (1 << (int)MovementType.Land)) != 0) continue;

                byte tsId = map.ZoneTilesetIdGrid[idx];
                WorldTilesetPalette pal = lib.Palettes[tsId] ?? lib.Palettes[0]!;
                if (IsWaterfallTile(pal.TileInfo, map.WorldGroundTileGrid[idx])) continue;
                ushort tileVal = pal.PureRoadTile;
                map.WorldGroundTileGrid[idx] = tileVal;
                bool wasWater = (map.TerrainGrid[idx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
                ApplyWorldTileSemantics(map, idx, tsId, tileVal, pal.TileInfo, (BiomeId)map.BiomeGrid[idx], isRoad: true, isBridge: wasWater);
            }
        });

        // Guarantee clean walkable plaza around every Zone Center and Faction Spawn Anchor
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            int clearR = i < spawnAnchors.Length ? 16 : 8;
            ClearCircularPlaza(map, lib, z.CenterTileX, z.CenterTileY, clearR);
        }
    }

    private static void ClearCircularPlaza(
        RwTmxMap map, MapTemplateLibrary lib, int cx, int cy, int radius)
    {
        int w = map.Width;
        int h = map.Height;
        int r2 = radius * radius;
        int minY = Math.Max(3, cy - radius);
        int maxY = Math.Min(h - 4, cy + radius);
        int minX = Math.Max(3, cx - radius);
        int maxX = Math.Min(w - 4, cx + radius);

        for (int y = minY; y <= maxY; y++)
        {
            int dy = y - cy;
            int row = y * w;
            for (int x = minX; x <= maxX; x++)
            {
                int dx = x - cx;
                if (dx * dx + dy * dy > r2) continue;
                int idx = row + x;
                if ((map.PassabilityGrid[idx] & (1 << (int)MovementType.Land)) != 0) continue;

                byte tsId = map.ZoneTilesetIdGrid[idx];
                WorldTilesetPalette pal = lib.Palettes[tsId] ?? lib.Palettes[0]!;
                if (IsWaterfallTile(pal.TileInfo, map.WorldGroundTileGrid[idx])) continue;
                ushort tileVal = pal.PureBaseGroundTile;
                map.WorldGroundTileGrid[idx] = tileVal;
                ApplyWorldTileSemantics(map, idx, tsId, tileVal, pal.TileInfo, (BiomeId)map.BiomeGrid[idx], isRoad: false, isBridge: false);
            }
        }
    }
}
