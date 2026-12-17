using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AetherCrown.RealmData;
using AetherCrown.SimCore;

namespace AetherCrown.Map;

public static partial class ContinentWorldGenerator
{
    private static void CarveProvinceBoundaryRidges(
        RwTmxMap map, MapTemplateLibrary lib, byte[] oceanMask, byte[] roadMask, byte[] stampProtect,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors, int seed)
    {
        int w = map.Width;
        int h = map.Height;

        Parallel.For(4, h - 4, y =>
        {
            int row = y * w;
            for (int x = 4; x < w - 4; x++)
            {
                int idx = row + x;
                if (oceanMask[idx] != 0 || roadMask[idx] != 0 || stampProtect[idx] != 0) continue;

                byte ts = map.ZoneTilesetIdGrid[idx];
                if (ts == 0) continue;

                bool nearProvinceSeam =
                    map.ZoneTilesetIdGrid[idx - 2] != ts || map.ZoneTilesetIdGrid[idx + 2] != ts ||
                    map.ZoneTilesetIdGrid[idx - w * 2] != ts || map.ZoneTilesetIdGrid[idx + w * 2] != ts;
                if (!nearProvinceSeam) continue;

                if (MapTemplateStamper.IsInsideSpawnClearance(x, y, spawnAnchors, 18)) continue;
                if (IsNearMask(roadMask, w, h, x, y, 5)) continue;

                WorldTilesetPalette pal = lib.Palettes[ts] ?? lib.Palettes[0]!;
                ushort curTile = map.WorldGroundTileGrid[idx];
                if (IsWaterfallTile(pal.TileInfo, curTile)) continue;
                if (MapTemplateLibrary.IsTilesetWaterTile(ts, pal.TileInfo, curTile)) continue;

                // Intermittent rocky outcrops with wide open valleys (~35% coverage) so units & bosses never trap
                float wave = Fbm2D(x * 0.09f, y * 0.09f, seed + 991, 2);
                if (wave < 0.06f) continue;

                map.WorldGroundTileGrid[idx] = pal.PureCliffTile;
                ApplyWorldTileSemantics(
                    map, idx, ts, pal.PureCliffTile, pal.TileInfo, (BiomeId)map.BiomeGrid[idx],
                    isRoad: false, isBridge: false, forceCliff: true);
            }
        });
    }

    private static void ApplyRoadMaskToTerrain(
        RwTmxMap map, MapTemplateLibrary lib, byte[] roadMask, byte[] oceanMask, byte[] stampProtect)
    {
        int w = map.Width;
        int h = map.Height;

        Parallel.For(2, h - 2, y =>
        {
            int row = y * w;
            for (int x = 2; x < w - 2; x++)
            {
                int idx = row + x;
                if (roadMask[idx] == 0) continue;

                byte tsId = map.ZoneTilesetIdGrid[idx];
                WorldTilesetPalette pal = lib.Palettes[tsId] ?? lib.Palettes[0]!;
                ushort cur = map.WorldGroundTileGrid[idx];
                if (IsWaterfallTile(pal.TileInfo, cur)) continue;

                bool wasWater = oceanMask[idx] != 0 ||
                                (map.TerrainGrid[idx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
                bool isLandPassable = (map.PassabilityGrid[idx] & (1 << (int)MovementType.Land)) != 0;

                // Preserve intact real town plazas, docks, stone steps & paths inside stamped maps
                if (stampProtect[idx] != 0 && isLandPassable && !wasWater)
                {
                    map.TileVariantGrid[idx] |= OpenWorldGenerator.VariantRoadFlag;
                    continue;
                }

                ushort roadTile = pal.PureRoadTile;
                map.WorldGroundTileGrid[idx] = roadTile;
                ApplyWorldTileSemantics(
                    map, idx, tsId, roadTile, pal.TileInfo, (BiomeId)map.BiomeGrid[idx],
                    isRoad: true, isBridge: wasWater, navigableWater: false);
            }
        });
    }

    private static void ApplyFourBitShoreAutoTiling(RwTmxMap map, MapTemplateLibrary lib)
    {
        int w = map.Width;
        int h = map.Height;
        var updates = new ushort[map.WorldGroundTileGrid.Length];

        Parallel.For(1, h - 1, y =>
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int idx = row + x;
                byte tsId = map.ZoneTilesetIdGrid[idx];
                WorldTilesetPalette? pal = lib.Palettes[tsId];
                if (pal == null || !pal.HasNativeWater) continue;

                ushort cur = map.WorldGroundTileGrid[idx];
                if (IsWaterfallTile(pal.TileInfo, cur)) continue;
                if ((map.TerrainGrid[idx] & TileTerrainFlags.WaterBridge) != 0) continue;
                if ((map.TerrainGrid[idx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) == 0)
                    continue;

                int mask = 0;
                if (IsLandShoreNeighbor(map, idx - w, tsId)) mask |= 1;
                if (IsLandShoreNeighbor(map, idx + 1, tsId)) mask |= 2;
                if (IsLandShoreNeighbor(map, idx + w, tsId)) mask |= 4;
                if (IsLandShoreNeighbor(map, idx - 1, tsId)) mask |= 8;
                if (mask == 0) continue;

                ushort shoreTile = pal.ShoreAutoTileByMask[mask];
                if (shoreTile != 0) updates[idx] = shoreTile;
            }
        });

        for (int i = 0; i < updates.Length; i++)
        {
            if (updates[i] != 0) map.WorldGroundTileGrid[i] = updates[i];
        }
    }

    private static bool IsLandShoreNeighbor(RwTmxMap map, int nIdx, byte waterTsId)
    {
        if (map.ZoneTilesetIdGrid[nIdx] != waterTsId) return false;
        return (map.TerrainGrid[nIdx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater | TileTerrainFlags.Lava | TileTerrainFlags.Cliff | TileTerrainFlags.LavaCliff)) == 0;
    }

    private static bool IsNearMask(byte[] mask, int w, int h, int x, int y, int r)
    {
        int minY = Math.Max(0, y - r), maxY = Math.Min(h - 1, y + r);
        int minX = Math.Max(0, x - r), maxX = Math.Min(w - 1, x + r);
        for (int py = minY; py <= maxY; py++)
        {
            int row = py * w;
            for (int px = minX; px <= maxX; px++)
            {
                if (mask[row + px] != 0) return true;
            }
        }
        return false;
    }

    private static bool IsWaterfallTile(TileInfo ti, int tileVal)
    {
        IReadOnlyList<WaterfallTileRule>? wfs = ti.Waterfalls;
        if (wfs == null || wfs.Count == 0) return false;
        for (int i = 0; i < wfs.Count; i++)
        {
            if (wfs[i].TileValue == tileVal) return true;
        }
        return false;
    }
}
