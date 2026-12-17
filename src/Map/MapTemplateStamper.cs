using System;
using System.Collections.Generic;
using AetherCrown.RealmData;
using AetherCrown.SimCore;

namespace AetherCrown.Map;

/// <summary>
/// Stamps real map architecture (ground tiles, props, effects) from <c>map_*.json</c>
/// directly onto the Continent grid while preserving causeways, spawn clearings, and exact tile collision.
/// </summary>
public static class MapTemplateStamper
{
    public static void StampGroundAt(
        RwTmxMap map,
        MapTemplateLibrary lib,
        WorldMapData template,
        BiomeId compatBiome,
        int centerTileX,
        int centerTileY,
        byte[] roadMask,
        byte[] stampProtectMask,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors)
    {
        int mapW = map.Width;
        int mapH = map.Height;
        int srcW = template.WidthTiles;
        int srcH = template.HeightTiles;
        byte tsId = (byte)Math.Clamp(template.TilesetId, 0, MapTemplateLibrary.MaxTilesets - 1);
        WorldTilesetPalette? pal = lib.Palettes[tsId];
        if (pal == null) return;

        int originX = centerTileX - (srcW >> 1);
        int originY = centerTileY - (srcH >> 1);
        TileInfo ti = pal.TileInfo;

        for (int sy = 0; sy < srcH; sy++)
        {
            int dstY = originY + sy;
            if (dstY <= 2 || dstY >= mapH - 3) continue;
            int srcRow = sy * srcW;
            int dstRow = dstY * mapW;

            for (int sx = 0; sx < srcW; sx++)
            {
                int dstX = originX + sx;
                if (dstX <= 2 || dstX >= mapW - 3) continue;

                int tileVal = template.GroundTiles[srcRow + sx];
                if (tileVal <= 0) continue;

                int dstIdx = dstRow + dstX;
                if (roadMask[dstIdx] != 0) continue;
                if ((map.PassabilityGrid[dstIdx] & (1 << (int)MovementType.Water)) != 0) continue;

                if (IsInsideSpawnClearance(dstX, dstY, spawnAnchors, 18) && tileVal >= ti.WalkableMaxExclusive)
                    tileVal = pal.WalkableGroundTiles[0];

                map.ZoneTilesetIdGrid[dstIdx] = tsId;
                map.WorldGroundTileGrid[dstIdx] = (ushort)tileVal;
                map.BiomeGrid[dstIdx] = (byte)compatBiome;
                stampProtectMask[dstIdx] = 1;

                ContinentWorldGenerator.ApplyWorldTileSemantics(
                    map, dstIdx, tsId, (ushort)tileVal, ti, compatBiome, isRoad: false, isBridge: false);
            }
        }
    }

    public static void StampPropsAndEffectsAt(
        RwTmxMap map,
        MapTemplateLibrary lib,
        WorldMapData template,
        BiomeId compatBiome,
        int centerTileX,
        int centerTileY,
        byte[] roadMask,
        byte[] propOccupied,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors)
    {
        int mapW = map.Width;
        int mapH = map.Height;
        int tw = map.TileWidth;
        int th = map.TileHeight;
        int srcW = template.WidthTiles;
        int srcH = template.HeightTiles;
        byte tsId = (byte)Math.Clamp(template.TilesetId, 0, MapTemplateLibrary.MaxTilesets - 1);
        if (lib.Palettes[tsId] == null) return;

        int originX = centerTileX - (srcW >> 1);
        int originY = centerTileY - (srcH >> 1);
        const int clearRadius = 18;

        const int maxWorldProps = 48000;
        const int maxWorldEffects = 512;

        IReadOnlyList<MapPropPlacement> props = template.Props;
        for (int i = 0; i < props.Count; i++)
        {
            if (map.WorldProps.Count >= maxWorldProps) break;
            MapPropPlacement p = props[i];
            int dstX = originX + p.TileX;
            int dstY = originY + p.TileY;
            if (dstX <= 3 || dstY <= 3 || dstX >= mapW - 4 || dstY >= mapH - 4) continue;

            MapObjectProp? tpl = lib.Catalog.GetProp(p.TemplateId);
            if (tpl == null || !tpl.ImageAvailable) continue;

            if (IsInsideSpawnClearance(dstX, dstY, spawnAnchors, clearRadius)) continue;
            if (!CanPlacePropFootprint(map, tpl, dstX, dstY, roadMask, propOccupied, spawnAnchors, clearRadius))
                continue;

            WorldPropClassification cls = lib.PropClassifications[tpl.Id];
            int wx = dstX * tw;
            int wy = dstY * th;
            int drawX = wx + tpl.OffsetX;
            int drawY = wy + tpl.OffsetY;
            int sortY = (dstY + 1) * th;
            WorldPropFlags flags = cls.Flags | WorldPropFlags.FromTemplateStamp;

            var placed = new WorldPlacedProp(
                (ushort)tpl.Id, dstX, dstY, wx, wy, drawX, drawY, sortY, flags, tsId);
            map.WorldProps.Add(placed);

            if (cls.IsHarvestable && map.ProceduralProps.Count < BuildingAndPropStore.Capacity - 8192)
            {
                PropKind pk = (cls.RtsKind == PropKind.Tree && BiomeCatalog.Get(compatBiome).UsesMushrooms)
                    ? PropKind.MushroomTree
                    : cls.RtsKind;
                map.ProceduralProps.Add(new ProceduralPropSpawn(
                    pk, compatBiome, dstX, dstY, cls.DefaultResourceAmount,
                    (ushort)tpl.Id, drawX, drawY, sortY, IsHarvestable: 1));
                if (pk == PropKind.AetherDeposit)
                {
                    map.ResourcePools.Add((dstX, dstY));
                    map.TerrainGrid[dstY * mapW + dstX] |= TileTerrainFlags.ResPool;
                }
            }
            else
            {
                map.StaticDecorProps.Add(placed);
            }

            ApplyPropBlockFootprint(map, tpl, cls, dstX, dstY, propOccupied);
        }

        IReadOnlyList<MapEffectPlacement> effects = template.Effects;
        for (int i = 0; i < effects.Count && map.WorldEffects.Count < maxWorldEffects; i++)
        {
            MapEffectPlacement e = effects[i];
            int dstX = originX + e.TileX;
            int dstY = originY + e.TileY;
            if ((uint)dstX >= (uint)mapW || (uint)dstY >= (uint)mapH) continue;

            map.WorldEffects.Add(new WorldAmbientEffect(
                e.EffectId,
                dstX,
                dstY,
                e.OffsetX,
                e.OffsetY,
                dstX * tw + e.OffsetX,
                dstY * th + e.OffsetY,
                (byte)Math.Clamp(e.Layer, 0, 255),
                (short)Math.Clamp(e.Param, short.MinValue, short.MaxValue),
                e.Key ?? "eff"));
        }
    }

    internal static bool IsInsideSpawnClearance(
        int tx, int ty, (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors, int radiusTiles)
    {
        int r2 = radiusTiles * radiusTiles;
        for (int s = 0; s < spawnAnchors.Length; s++)
        {
            int dx = tx - spawnAnchors[s].SpawnX;
            int dy = ty - spawnAnchors[s].SpawnY;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }

    internal static bool CanPlacePropFootprint(
        RwTmxMap map,
        MapObjectProp tpl,
        int tileX,
        int tileY,
        byte[] roadMask,
        byte[] propOccupied,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        int spawnClearRadius)
    {
        int w = map.Width;
        int h = map.Height;
        int originIdx = tileY * w + tileX;
        if (roadMask[originIdx] != 0 || propOccupied[originIdx] != 0) return false;

        IReadOnlyList<TileOffset>? blocks = tpl.Blocks;
        if (blocks == null || blocks.Count == 0)
            return true;

        for (int i = 0; i < blocks.Count; i++)
        {
            int bx = tileX + blocks[i].Dx;
            int by = tileY + blocks[i].Dy;
            if (bx <= 2 || by <= 2 || bx >= w - 3 || by >= h - 3) return false;
            int bIdx = by * w + bx;
            if (roadMask[bIdx] != 0 || propOccupied[bIdx] != 0) return false;
            if ((map.PassabilityGrid[bIdx] & (1 << (int)MovementType.Land)) == 0) return false;
            if (IsInsideSpawnClearance(bx, by, spawnAnchors, spawnClearRadius)) return false;
        }
        return true;
    }

    internal static void ApplyPropBlockFootprint(
        RwTmxMap map,
        MapObjectProp tpl,
        WorldPropClassification cls,
        int tileX,
        int tileY,
        byte[] propOccupied)
    {
        int w = map.Width;
        int h = map.Height;
        propOccupied[tileY * w + tileX] = 1;

        IReadOnlyList<TileOffset>? blocks = tpl.Blocks;
        if (blocks == null || blocks.Count == 0) return;

        TileTerrainFlags propFlag = cls.Category switch
        {
            WorldPropCategory.Tree => TileTerrainFlags.Tree,
            WorldPropCategory.Rock => TileTerrainFlags.LargeRock,
            WorldPropCategory.ResourceDeposit => TileTerrainFlags.ResPool,
            _ => TileTerrainFlags.Cliff | TileTerrainFlags.BlockBuildings
        };

        for (int i = 0; i < blocks.Count; i++)
        {
            int bx = tileX + blocks[i].Dx;
            int by = tileY + blocks[i].Dy;
            if ((uint)bx >= (uint)w || (uint)by >= (uint)h) continue;
            int bIdx = by * w + bx;
            propOccupied[bIdx] = 1;

            if (cls.Category == WorldPropCategory.ResourceDeposit)
            {
                map.TerrainGrid[bIdx] |= TileTerrainFlags.ResPool;
                continue;
            }

            map.TerrainGrid[bIdx] |= propFlag;
            map.PassabilityGrid[bIdx] = OpenWorldGenerator.ComputePassabilityMask(map.TerrainGrid[bIdx]);
        }
    }
}
