using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.SimCore;

namespace AetherCrown.Map;

public static partial class ContinentWorldGenerator
{
    private static void ScatterWorldPropsAndSpawns(
        RwTmxMap map,
        MapTemplateLibrary lib,
        List<WorldZoneMetadata> zones,
        byte[] roadMask,
        byte[] stampProtect,
        byte[] propOccupied,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        int seed)
    {
        int w = map.Width;
        int h = map.Height;
        int tw = map.TileWidth;
        int th = map.TileHeight;

        // 1. Starter unit spawns for Team 0 & rival command anchors
        int starterCount = Math.Min(6, spawnAnchors.Length);
        for (int i = 0; i < starterCount; i++)
        {
            var (sx, sy, teamId) = spawnAnchors[i];
            map.UnitSpawns.Add(new UnitSpawnPoint(sx, sy, "bld_command_citadel", teamId, "Units"));
            if (teamId == 0)
            {
                map.UnitSpawns.Add(new UnitSpawnPoint(sx + 4, sy + 2, "t1_gatherer", 0, "Units"));
                map.UnitSpawns.Add(new UnitSpawnPoint(sx - 4, sy + 2, "t1_spear", 0, "Units"));
                map.UnitSpawns.Add(new UnitSpawnPoint(sx + 4, sy - 3, "t1_scout", 0, "Units"));
            }
        }

        // 2. Deterministic scatter of real table_item.json props per tileset across open land
        int step = (w * h >= 3500 * 3500 || w < 1024 || h < 1024) ? 5 : 4;
        int maxHarvestable = BuildingAndPropStore.Capacity - 8192;
        int maxStaticDecor = w * h >= 2000 * 2000 ? 64000 : 24000;

        for (int y = 4; y < h - 4; y += step)
        {
            for (int x = 4; x < w - 4; x += step)
            {
                int jx = x + (int)(HashFloat01(x, y, seed + 701) * (step - 1));
                int jy = y + (int)(HashFloat01(x, y, seed + 709) * (step - 1));
                if (jx <= 3 || jy <= 3 || jx >= w - 4 || jy >= h - 4) continue;

                int idx = jy * w + jx;
                if (roadMask[idx] != 0 || stampProtect[idx] != 0 || propOccupied[idx] != 0) continue;
                if ((map.PassabilityGrid[idx] & (1 << (int)MovementType.Land)) == 0) continue;
                if (MapTemplateStamper.IsInsideSpawnClearance(jx, jy, spawnAnchors, 18)) continue;

                byte tsId = map.ZoneTilesetIdGrid[idx];
                WorldTilesetPalette? pal = lib.Palettes[tsId];
                if (pal == null) continue;

                BiomeId biome = (BiomeId)map.BiomeGrid[idx];
                ref readonly BiomeSpec spec = ref BiomeCatalog.Get(biome);
                float roll = HashFloat01(jx, jy, seed + 719);
                uint pickHash = HashCoord(jx, jy, seed + 733);

                float aetherCutoff = spec.AetherDensity * step * step;
                float rockCutoff = aetherCutoff + spec.RockDensity * step * step;
                float treeCutoff = rockCutoff + spec.TreeDensity * step * step;
                float decorCutoff = treeCutoff + 0.012f * step * step;

                if (roll < aetherCutoff && map.ProceduralProps.Count < maxHarvestable && pal.ResourcePropIds.Length > 0)
                {
                    if (w < 256 || h < 256) continue;
                    ushort tid = pal.ResourcePropIds[pickHash % (uint)pal.ResourcePropIds.Length];
                    TryPlaceHarvestableWorldProp(map, lib, tid, PropKind.AetherDeposit, biome, tsId, jx, jy, 400f,
                        roadMask, propOccupied, spawnAnchors, WorldPropFlags.ResourceNode);
                }
                else if (roll < rockCutoff && map.ProceduralProps.Count < maxHarvestable && pal.RockPropIds.Length > 0)
                {
                    ushort tid = pal.RockPropIds[pickHash % (uint)pal.RockPropIds.Length];
                    TryPlaceHarvestableWorldProp(map, lib, tid, PropKind.Rock, biome, tsId, jx, jy, 150f,
                        roadMask, propOccupied, spawnAnchors, WorldPropFlags.HarvestableRock | WorldPropFlags.Blocking);
                }
                else if (roll < treeCutoff && map.ProceduralProps.Count < maxHarvestable && pal.TreePropIds.Length > 0)
                {
                    ushort tid = pal.TreePropIds[pickHash % (uint)pal.TreePropIds.Length];
                    PropKind tk = spec.UsesMushrooms ? PropKind.MushroomTree : PropKind.Tree;
                    TryPlaceHarvestableWorldProp(map, lib, tid, tk, biome, tsId, jx, jy, 100f,
                        roadMask, propOccupied, spawnAnchors, WorldPropFlags.HarvestableTree | WorldPropFlags.Blocking);
                }
                else if (roll < decorCutoff && map.StaticDecorProps.Count < maxStaticDecor && pal.DecorPropIds.Length > 0)
                {
                    ushort tid = pal.DecorPropIds[pickHash % (uint)pal.DecorPropIds.Length];
                    MapObjectProp? tpl = lib.Catalog.GetProp(tid);
                    if (tpl == null || !tpl.ImageAvailable) continue;
                    if (!MapTemplateStamper.CanPlacePropFootprint(map, tpl, jx, jy, roadMask, propOccupied, spawnAnchors, 18))
                        continue;

                    int wx = jx * tw;
                    int wy = jy * th;
                    int drawX = wx + tpl.OffsetX;
                    int drawY = wy + tpl.OffsetY;
                    int sortY = (jy + 1) * th;
                    WorldPropClassification cls = lib.PropClassifications[tid];
                    var placed = new WorldPlacedProp(tid, jx, jy, wx, wy, drawX, drawY, sortY, cls.Flags, tsId);
                    map.WorldProps.Add(placed);
                    map.StaticDecorProps.Add(placed);
                    MapTemplateStamper.ApplyPropBlockFootprint(map, tpl, cls, jx, jy, propOccupied);
                }
            }
        }

        // 3. Guarantee >= 2 Aether resource nodes near every Zone Center for RTS macro economy
        for (int zIdx = 0; zIdx < zones.Count; zIdx++)
        {
            WorldZoneMetadata z = zones[zIdx];
            WorldTilesetPalette pal = lib.Palettes[z.TilesetId] ?? lib.Palettes[0]!;
            ushort resTid = pal.ResourcePropIds.Length > 0 ? pal.ResourcePropIds[0] : (ushort)3;

            for (int k = 0; k < 2; k++)
            {
                int ax = Math.Clamp(z.CenterTileX + (k == 0 ? 11 : -11), 6, w - 7);
                int ay = Math.Clamp(z.CenterTileY + (k == 0 ? -7 : 9), 6, h - 7);
                int aIdx = ay * w + ax;
                if ((map.TerrainGrid[aIdx] & (TileTerrainFlags.Cliff | TileTerrainFlags.Water | TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0)
                    continue;
                if ((map.TerrainGrid[aIdx] & TileTerrainFlags.ResPool) != 0 || propOccupied[aIdx] != 0)
                    continue;

                MapObjectProp? tpl = lib.Catalog.GetProp(resTid);
                int wx = ax * tw;
                int wy = ay * th;
                int drawX = wx + (tpl?.OffsetX ?? 0);
                int drawY = wy + (tpl?.OffsetY ?? 0);
                int sortY = (ay + 1) * th;

                var placed = new WorldPlacedProp(resTid, ax, ay, wx, wy, drawX, drawY, sortY, WorldPropFlags.ResourceNode, z.TilesetId);
                map.WorldProps.Add(placed);
                map.ProceduralProps.Add(new ProceduralPropSpawn(
                    PropKind.AetherDeposit, z.CompatBiome, ax, ay, 500f,
                    resTid, drawX, drawY, sortY, IsHarvestable: 1));
                map.ResourcePools.Add((ax, ay));
                map.TerrainGrid[aIdx] |= TileTerrainFlags.ResPool;
                propOccupied[aIdx] = 1;
            }
        }
    }

    private static void TryPlaceHarvestableWorldProp(
        RwTmxMap map,
        MapTemplateLibrary lib,
        ushort templateId,
        PropKind kind,
        BiomeId biome,
        byte tilesetId,
        int tileX,
        int tileY,
        float amount,
        byte[] roadMask,
        byte[] propOccupied,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        WorldPropFlags flags)
    {
        MapObjectProp? tpl = lib.Catalog.GetProp(templateId);
        if (tpl == null || !tpl.ImageAvailable) return;
        if (!MapTemplateStamper.CanPlacePropFootprint(map, tpl, tileX, tileY, roadMask, propOccupied, spawnAnchors, 18))
            return;

        int w = map.Width;
        int tw = map.TileWidth;
        int th = map.TileHeight;
        int wx = tileX * tw;
        int wy = tileY * th;
        int drawX = wx + tpl.OffsetX;
        int drawY = wy + tpl.OffsetY;
        int sortY = (tileY + 1) * th;

        var placed = new WorldPlacedProp(templateId, tileX, tileY, wx, wy, drawX, drawY, sortY, flags, tilesetId);
        map.WorldProps.Add(placed);
        map.ProceduralProps.Add(new ProceduralPropSpawn(
            kind, biome, tileX, tileY, amount, templateId, drawX, drawY, sortY, IsHarvestable: 1));

        int idx = tileY * w + tileX;
        if (kind == PropKind.AetherDeposit)
        {
            map.ResourcePools.Add((tileX, tileY));
            map.TerrainGrid[idx] |= TileTerrainFlags.ResPool;
            propOccupied[idx] = 1;
            return;
        }

        // Mark exact template.Blocks on PassabilityGrid
        WorldPropClassification cls = lib.PropClassifications[templateId];
        MapTemplateStamper.ApplyPropBlockFootprint(map, tpl, cls, tileX, tileY, propOccupied);
    }

    private static void CollectAllWaterfallsAndZoneEffects(
        RwTmxMap map,
        MapTemplateLibrary lib,
        List<WorldZoneMetadata> zones,
        int seed)
    {
        int w = map.Width;
        int h = map.Height;
        int tw = map.TileWidth;
        int th = map.TileHeight;

        // Build fast O(1) waterfall rule lookup per tileset
        var ruleMaps = new Dictionary<ushort, WaterfallTileRule>?[MapTemplateLibrary.MaxTilesets];
        bool anyWaterfallTileset = false;
        for (int ts = 0; ts < MapTemplateLibrary.MaxTilesets; ts++)
        {
            TileInfo? ti = lib.Catalog.GetTileset(ts);
            if (ti?.Waterfalls == null || ti.Waterfalls.Count == 0) continue;
            var dict = new Dictionary<ushort, WaterfallTileRule>(ti.Waterfalls.Count);
            for (int r = 0; r < ti.Waterfalls.Count; r++)
                dict[(ushort)ti.Waterfalls[r].TileValue] = ti.Waterfalls[r];
            ruleMaps[ts] = dict;
            anyWaterfallTileset = true;
        }

        if (anyWaterfallTileset)
        {
            byte[] tsGrid = map.ZoneTilesetIdGrid;
            ushort[] gGrid = map.WorldGroundTileGrid;
            int total = w * h;
            for (int i = 0; i < total; i++)
            {
                byte ts = tsGrid[i];
                Dictionary<ushort, WaterfallTileRule>? dict = ts < ruleMaps.Length ? ruleMaps[ts] : null;
                if (dict == null) continue;

                ushort tv = gGrid[i];
                if (!dict.TryGetValue(tv, out WaterfallTileRule? rule)) continue;

                int tx = i % w;
                int ty = i / w;
                map.WorldWaterfalls.Add(new WorldWaterfallPlacement(
                    (byte)rule.WaterfallType,
                    rule.SpriteFile,
                    tx,
                    ty,
                    tx * tw,
                    ty * th));
            }
        }

        // Ensure ambient village / boss / shrine effects exist at every Zone Center
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            int effId = z.IsVillageSafeZone ? 4 : (z.RingTier >= 4 ? 34 : 6);
            int tx = Math.Clamp(z.CenterTileX + (int)(HashFloatSigned(i, 11, seed) * 4f), 4, w - 5);
            int ty = Math.Clamp(z.CenterTileY + (int)(HashFloatSigned(i, 23, seed) * 4f), 4, h - 5);
            map.WorldEffects.Add(new WorldAmbientEffect(
                effId,
                tx,
                ty,
                12,
                12,
                tx * tw + 12,
                ty * th + 12,
                Layer: 1,
                Param: (short)(z.IsVillageSafeZone ? 0 : 80),
                Key: "zone_ambient"));
        }
    }

    private static RealmMasterCatalog ResolveDefaultCatalog(RwAssetVfs? vfs)
    {
        if (vfs != null && vfs.Exists("assets/realm_pack/manifest.json"))
        {
            lock (s_defaultCatalogLock)
            {
                if (s_defaultCatalog != null && ReferenceEquals(s_defaultCatalog.Bridge.Vfs, vfs))
                    return s_defaultCatalog;
                s_defaultCatalog = RealmMasterCatalog.Load(vfs);
                return s_defaultCatalog;
            }
        }

        lock (s_defaultCatalogLock)
        {
            if (s_defaultCatalog != null) return s_defaultCatalog;

            RwAssetVfs? autoVfs = TryAutoOpenWorkspaceVfs();
            if (autoVfs == null)
                throw new DirectoryNotFoundException("Could not locate game_data/assets/realm_pack/manifest.json for ContinentWorldGenerator.");

            s_defaultCatalog = RealmMasterCatalog.Load(autoVfs);
            return s_defaultCatalog;
        }
    }

    private static RwAssetVfs? TryAutoOpenWorkspaceVfs()
    {
        string[] roots = { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        for (int r = 0; r < roots.Length; r++)
        {
            DirectoryInfo? dir = new DirectoryInfo(roots[r]);
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                string gd = Path.Combine(dir.FullName, "game_data");
                if (File.Exists(Path.Combine(gd, "assets", "realm_pack", "manifest.json")))
                    return RwAssetVfs.OpenFromDirectory(gd);

                string pack = Path.Combine(dir.FullName, "game_data.acpack");
                if (File.Exists(pack))
                    return RwAssetVfs.OpenFromPack(pack);
            }
        }
        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashCoord(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)seed * 374761393u + (uint)x * 668265263u + (uint)y * 2147483647u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float HashFloat01(int x, int y, int seed)
        => (HashCoord(x, y, seed) & 0x00FFFFFFu) / 16777215f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float HashFloatSigned(int x, int y, int seed)
        => HashFloat01(x, y, seed) * 2f - 1f;

    private static float ValueNoise2D(float x, float y, int seed)
    {
        int xi = (int)MathF.Floor(x);
        int yi = (int)MathF.Floor(y);
        float fx = x - xi;
        float fy = y - yi;
        float ux = fx * fx * (3f - 2f * fx);
        float uy = fy * fy * (3f - 2f * fy);

        float v00 = HashFloatSigned(xi, yi, seed);
        float v10 = HashFloatSigned(xi + 1, yi, seed);
        float v01 = HashFloatSigned(xi, yi + 1, seed);
        float v11 = HashFloatSigned(xi + 1, yi + 1, seed);

        float a = v00 + (v10 - v00) * ux;
        float b = v01 + (v11 - v01) * ux;
        return a + (b - a) * uy;
    }

    private static float Fbm2D(float x, float y, int seed, int octaves)
    {
        float sum = 0f;
        float amp = 0.55f;
        float freq = 1f;
        float norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            sum += ValueNoise2D(x * freq, y * freq, seed + o * 131) * amp;
            norm += amp;
            amp *= 0.5f;
            freq *= 2.02f;
        }
        return norm > 0f ? sum / norm : 0f;
    }
}
