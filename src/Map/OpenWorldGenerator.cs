using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using AetherCrown.IO;
using AetherCrown.RealmData;

namespace AetherCrown.Map;

/// <summary>
/// Open-World Continent Generator entry point (now backed by <see cref="ContinentWorldGenerator"/>
/// with 1:1 24px tiles, 17 tilesets, 363 table_item props, waterfalls, and 121-map template stamping).
/// </summary>
public static partial class OpenWorldGenerator
{
    public const int ShowcaseWidth = ContinentWorldGenerator.ShowcaseWidth;
    public const int ShowcaseHeight = ContinentWorldGenerator.ShowcaseHeight;
    public const int StandardWidth = ContinentWorldGenerator.StandardWidth;
    public const int StandardHeight = ContinentWorldGenerator.StandardHeight;
    public const int GrandWidth = ContinentWorldGenerator.GrandWidth;
    public const int GrandHeight = ContinentWorldGenerator.GrandHeight;
    public const int TilePx = ContinentWorldGenerator.TilePx;

    public const byte VariantGround = 0;
    public const byte VariantDetail = 1;
    public const byte VariantLiquid = 2;
    public const byte VariantCliff = 3;
    public const byte VariantBridgeFlag = 0x10;
    public const byte VariantRoadFlag = 0x20;

    public static RwTmxMap Generate(
        int width = StandardWidth,
        int height = StandardHeight,
        int matchSeed = 4242,
        RwAssetVfs? vfs = null,
        RealmMasterCatalog? catalog = null)
        => ContinentWorldGenerator.Generate(width, height, matchSeed, vfs, catalog);

    /// <summary>Legacy procedural generator kept only for diagnostic comparison.</summary>
    internal static RwTmxMap GenerateLegacy(int width = StandardWidth, int height = StandardHeight, int matchSeed = 4242)
    {
        width = Math.Max(128, width);
        height = Math.Max(128, height);
        int len = width * height;

        var map = new RwTmxMap
        {
            FilePath = $"proc://{width}x{height}?seed={matchSeed}",
            CustomDisplayName = $"Aether Reach ({width}x{height} #{matchSeed})",
            IsProcedural = true,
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
            TileVariantGrid = new byte[len]
        };

        List<ProceduralRegionInfo> regions = BuildVoronoiRegions(width, height, matchSeed);
        map.Regions.AddRange(regions);

        // Precompute road/causeway bitmask (1 byte per tile is fast, OR compact BitSet/byte[] — reuse PassabilityGrid temporarily? No, use dedicated roadMask)
        byte[] roadMask = BuildCausewayMask(width, height, regions, matchSeed);

        // Safe spawn clearance around team 0 heartland + rival regions
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors = ComputeSpawnAnchors(width, height, regions);

        // Parallel deterministic row synthesis (each (seed, x, y) is pure math)
        Parallel.For(0, height, y =>
        {
            int rowOff = y * width;
            float ny = (float)y / height;
            for (int x = 0; x < width; x++)
            {
                int idx = rowOff + x;
                float nx = (float)x / width;

                // Domain-warped biome lookup across Voronoi strategic regions
                float warpX = Fbm2D(x * 0.008f, y * 0.008f, matchSeed + 101, 2) * (width * 0.055f);
                float warpY = Fbm2D(x * 0.008f, y * 0.008f, matchSeed + 202, 2) * (height * 0.055f);
                BiomeId biome = ResolveVoronoiBiome(x + warpX, y + warpY, regions);
                map.BiomeGrid[idx] = (byte)biome;

                ref readonly BiomeSpec spec = ref BiomeCatalog.Get(biome);
                bool isRoad = roadMask[idx] != 0;

                // Multi-octave terrain features
                float elev = Fbm2D(x * 0.014f, y * 0.014f, matchSeed + 303, 3);
                float ridge = MathF.Abs(Fbm2D(x * 0.021f, y * 0.021f, matchSeed + 404, 2));
                float detailPatch = ValueNoise2D(x * 0.14f, y * 0.14f, matchSeed + 505);
                float detailN = HashFloat01(x, y, matchSeed + 509);

                // Continent-scale winding river channel
                float riverWave = MathF.Sin(nx * MathF.Tau * 2.1f + Fbm2D(nx * 4f, ny * 4f, matchSeed + 606, 2) * 2.0f) * 0.14f + 0.50f;
                bool isRiver = MathF.Abs(ny - riverWave) < (biome == BiomeId.BrimstoneMarshes ? 0.016f : 0.011f);

                // Safe zone around team anchors
                bool inSafeSpawn = false;
                for (int s = 0; s < spawnAnchors.Length; s++)
                {
                    int dx = x - spawnAnchors[s].SpawnX;
                    int dy = y - spawnAnchors[s].SpawnY;
                    if (dx * dx + dy * dy <= 16 * 16)
                    {
                        inSafeSpawn = true;
                        break;
                    }
                }

                // Map border sea / boundary ring (2 tiles solid cliff/water) + South/East unbroken Grand Ocean belt
                bool isBorder = x <= 1 || y <= 1 || x >= width - 2 || y >= height - 2;
                int coastBand = Math.Clamp(Math.Min(width, height) / 12, 12, 32);
                int coastJitter = (int)(Fbm2D(nx * 5.5f, ny * 5.5f, matchSeed + 707, 2) * 3.5f);
                int cMargin = Math.Max(6, coastBand + coastJitter);
                bool isCoastalSea = !isBorder && (x >= width - cMargin || y >= height - cMargin);
                bool isShallowCoast = isCoastalSea && (x < width - (cMargin - 4) || y < height - (cMargin - 4));

                TileTerrainFlags tf = TileTerrainFlags.None;
                byte variant = VariantGround;
                int heightTier = 0;
                TileSurfaceState surf = TileSurfaceState.Dry;
                bool hasCover = false;

                if (isBorder)
                {
                    tf = TileTerrainFlags.Cliff | TileTerrainFlags.BlockBuildings;
                    variant = VariantCliff;
                }
                else if (isCoastalSea && !inSafeSpawn && !isRoad)
                {
                    tf = isShallowCoast
                        ? (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.BlockBuildings)
                        : (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.BlockBuildings);
                    variant = VariantLiquid;
                    surf = isShallowCoast && (biome == BiomeId.TempestArchipelago || ((x + y + matchSeed) & 7) == 0)
                        ? TileSurfaceState.TidalWater
                        : TileSurfaceState.Flooded;
                }
                else if (isRoad)
                {
                    bool waterHere = isRiver || elev < spec.WaterThreshold;
                    if (waterHere && !spec.IsVolcanicLava)
                    {
                        tf = TileTerrainFlags.Water | TileTerrainFlags.WaterBridge | TileTerrainFlags.BlockBuildings;
                        variant = VariantLiquid | VariantBridgeFlag;
                    }
                    else
                    {
                        variant = VariantDetail | VariantRoadFlag;
                        heightTier = elev > 0.25f ? 1 : 0;
                    }
                }
                else if (!inSafeSpawn && ((isRiver && biome != BiomeId.CinderforgeWastes) || elev < spec.WaterThreshold))
                {
                    if (spec.IsVolcanicLava)
                    {
                        tf = TileTerrainFlags.Lava | TileTerrainFlags.BlockBuildings;
                        variant = VariantLiquid;
                        surf = TileSurfaceState.Scorched;
                    }
                    else if (spec.IsFrozenIce && elev > spec.WaterThreshold - 0.14f)
                    {
                        // Frozen river passable by land/hover in Tundra
                        variant = VariantLiquid;
                        surf = TileSurfaceState.Frozen;
                    }
                    else
                    {
                        tf = (elev < spec.WaterThreshold - 0.18f)
                            ? (TileTerrainFlags.Water | TileTerrainFlags.DeepWater | TileTerrainFlags.BlockBuildings)
                            : (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.BlockBuildings);
                        variant = VariantLiquid;
                        surf = biome == BiomeId.TempestArchipelago ? TileSurfaceState.TidalWater : TileSurfaceState.Flooded;
                    }
                }
                else if (!inSafeSpawn && (elev > spec.CliffThreshold || (biome == BiomeId.IronspineCanyons && ridge > 0.44f)))
                {
                    tf = spec.IsVolcanicLava
                        ? (TileTerrainFlags.LavaCliff | TileTerrainFlags.BlockBuildings)
                        : (TileTerrainFlags.Cliff | TileTerrainFlags.BlockBuildings);
                    variant = VariantCliff;
                    heightTier = 2;
                }
                else
                {
                    if (elev > 0.20f) heightTier = 1;
                    if (detailPatch > 0.22f) variant = VariantDetail;
                    if ((biome == BiomeId.MycelialCanopy || biome == BiomeId.WindmillHeartlands) && detailN > 0.72f)
                        hasCover = true;
                }

                map.TerrainGrid[idx] = tf;
                map.TileVariantGrid[idx] = variant;
                map.TerrainDynamicGrid[idx] = TileDynamicFlagsHelper.Pack(heightTier, surf, hasCover);
                map.PassabilityGrid[idx] = ComputePassabilityMask(tf);
            }
        });

        PopulateLivingPropsAndSpawns(map, regions, roadMask, spawnAnchors, matchSeed);
        return map;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ComputePassabilityMask(TileTerrainFlags flags)
    {
        bool water = (flags & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
        bool deepWater = (flags & TileTerrainFlags.DeepWater) != 0;
        bool bridge = (flags & TileTerrainFlags.WaterBridge) != 0;
        bool lava = (flags & TileTerrainFlags.Lava) != 0;
        bool cliff = (flags & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.CliffSoft)) != 0;
        bool lavaCliff = (flags & TileTerrainFlags.LavaCliff) != 0;
        bool largeRock = (flags & TileTerrainFlags.LargeRock) != 0;
        bool tree = (flags & TileTerrainFlags.Tree) != 0;
        bool blockBuild = (flags & TileTerrainFlags.BlockBuildings) != 0;

        int mask = (1 << (int)MovementType.None) | (1 << (int)MovementType.Air);

        if (!cliff && !lava && !lavaCliff && !largeRock && !tree && (!water || bridge))
        {
            mask |= (1 << (int)MovementType.Land);
            if (!blockBuild)
                mask |= (1 << (int)MovementType.Building);
        }

        if (water && !bridge && !cliff && !lava && !lavaCliff)
            mask |= (1 << (int)MovementType.Water);

        if (!cliff && !lavaCliff && !largeRock)
            mask |= (1 << (int)MovementType.Hover);

        if (!lava && !lavaCliff && !deepWater && !largeRock)
            mask |= (1 << (int)MovementType.OverCliff);

        if (!lavaCliff && !largeRock)
            mask |= (1 << (int)MovementType.OverCliffWater);

        return (byte)mask;
    }
}
