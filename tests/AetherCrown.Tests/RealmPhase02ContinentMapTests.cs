using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.Tests;

internal static class RealmPhase02ContinentMapTests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase Realm-02 Tests (ContinentWorldGenerator 1024/2048, Determinism, HPA* Connectivity, Prop Blocks) ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        // Warm library cache once before timing pure map generation
        MapTemplateLibrary lib = MapTemplateLibrary.GetOrBuild(catalog);
        if (lib.LoadedMapCount < 100)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: Expected >= 100 template maps loaded, got {lib.LoadedMapCount}");
            return 2001;
        }

        // 1. Generate 1024x1024 Showcase Map
        var sw = Stopwatch.StartNew();
        RwTmxMap map1024 = ContinentWorldGenerator.Generate(1024, 1024, matchSeed: 2026, vfs: vfs, catalog: catalog);
        long ms1024 = sw.ElapsedMilliseconds;

        if (!map1024.IsContinentWorld || !map1024.IsProcedural || map1024.TileWidth != 24 || map1024.TileHeight != 24)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: 1024 map flags/tileSize mismatch (TileWidth={map1024.TileWidth}, IsContinent={map1024.IsContinentWorld}).");
            return 2002;
        }
        if (map1024.WorldZones.Count < 12 || map1024.WorldProps.Count < 2000 || map1024.WorldWaterfalls.Count == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: 1024 map insufficient content: zones={map1024.WorldZones.Count}, props={map1024.WorldProps.Count}, waterfalls={map1024.WorldWaterfalls.Count}");
            return 2003;
        }

        // 2. Generate 2048x2048 Standard Continent World & check timing (< 3000ms)
        sw.Restart();
        RwTmxMap mapA = ContinentWorldGenerator.Generate(2048, 2048, matchSeed: 7077, vfs: vfs, catalog: catalog);
        long ms2048 = sw.ElapsedMilliseconds;

        if (ms2048 > 3000)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: 2048x2048 generation took {ms2048}ms (target < 3000ms).");
            return 2004;
        }
        if (mapA.TileWidth != 24 || mapA.TileHeight != 24 || mapA.WorldWidth != 49152f || mapA.WorldHeight != 49152f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: 2048 map dimensions/world size mismatch: {mapA.WorldWidth}x{mapA.WorldHeight}.");
            return 2005;
        }

        // Verify multiple tilesets, animated water tiles, waterfalls, effects, and valid table_item props
        var usedTilesets = new HashSet<byte>();
        int animatedWaterTiles = 0;
        for (int i = 0; i < mapA.ZoneTilesetIdGrid.Length; i++)
        {
            byte ts = mapA.ZoneTilesetIdGrid[i];
            usedTilesets.Add(ts);
            ushort tv = mapA.WorldGroundTileGrid[i];
            TileInfo? ti = catalog.GetTileset(ts);
            if (ti != null && tv > 0)
            {
                bool isAnim = (ts < 9 && tv >= ti.WaterMinInclusive && tv < ti.WalkableMaxExclusive) ||
                              (ts >= 9 && ti.AnimWaterMaxExclusive > ti.AnimWaterMinInclusive &&
                               tv >= ti.AnimWaterMinInclusive && tv < ti.AnimWaterMaxExclusive);
                if (isAnim) animatedWaterTiles++;
            }
        }
        if (mapA.WorldZones.Count < 16 || usedTilesets.Count < 10 || animatedWaterTiles < 1000 ||
            mapA.WorldWaterfalls.Count == 0 || mapA.WorldEffects.Count < 20 || mapA.WorldProps.Count < 10000)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: 2048 content check failed: zones={mapA.WorldZones.Count}, tilesets={usedTilesets.Count}, animWater={animatedWaterTiles}, waterfalls={mapA.WorldWaterfalls.Count}, effects={mapA.WorldEffects.Count}, props={mapA.WorldProps.Count}");
            return 2006;
        }

        // Validate every placed prop references a valid table_item.json template with correct 24px DrawX/DrawY/SortY
        int stampedProps = 0;
        for (int i = 0; i < mapA.WorldProps.Count; i++)
        {
            WorldPlacedProp p = mapA.WorldProps[i];
            MapObjectProp? tpl = catalog.GetProp(p.TemplateId);
            if (tpl == null || !tpl.ImageAvailable)
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: Invalid/unavailable prop TemplateId={p.TemplateId} at ({p.TileX},{p.TileY}).");
                return 2007;
            }
            if (p.WorldX != p.TileX * 24 || p.WorldY != p.TileY * 24 ||
                p.DrawX != p.WorldX + tpl.OffsetX || p.DrawY != p.WorldY + tpl.OffsetY ||
                p.SortY != (p.TileY + 1) * 24)
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: Prop coordinate formula mismatch for TemplateId={p.TemplateId}.");
                return 2008;
            }
            if ((p.Flags & WorldPropFlags.FromTemplateStamp) != 0) stampedProps++;
        }
        if (stampedProps < 200)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: Expected >= 200 props stamped from real template maps, got {stampedProps}.");
            return 2009;
        }

        // 3. Byte-for-byte Determinism check on 2048x2048
        RwTmxMap mapB = ContinentWorldGenerator.Generate(2048, 2048, matchSeed: 7077, vfs: vfs, catalog: catalog);
        if (!mapA.WorldGroundTileGrid.AsSpan().SequenceEqual(mapB.WorldGroundTileGrid) ||
            !mapA.ZoneTilesetIdGrid.AsSpan().SequenceEqual(mapB.ZoneTilesetIdGrid) ||
            !mapA.PassabilityGrid.AsSpan().SequenceEqual(mapB.PassabilityGrid))
        {
            Console.Error.WriteLine("[FAIL] Realm-02: Byte-for-byte grid determinism mismatch.");
            return 2010;
        }
        if (mapA.WorldProps.Count != mapB.WorldProps.Count || mapA.WorldZones.Count != mapB.WorldZones.Count ||
            mapA.WorldWaterfalls.Count != mapB.WorldWaterfalls.Count || mapA.WorldEffects.Count != mapB.WorldEffects.Count)
        {
            Console.Error.WriteLine("[FAIL] Realm-02: Props/Zones/Waterfalls/Effects count determinism mismatch.");
            return 2011;
        }
        for (int i = 0; i < mapA.WorldProps.Count; i++)
        {
            if (mapA.WorldProps[i] != mapB.WorldProps[i])
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: WorldProps[{i}] determinism mismatch.");
                return 2012;
            }
        }
        for (int i = 0; i < mapA.WorldZones.Count; i++)
        {
            if (mapA.WorldZones[i].CenterTileX != mapB.WorldZones[i].CenterTileX ||
                mapA.WorldZones[i].CenterTileY != mapB.WorldZones[i].CenterTileY ||
                mapA.WorldZones[i].TilesetId != mapB.WorldZones[i].TilesetId)
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: WorldZones[{i}] determinism mismatch.");
                return 2013;
            }
        }

        // 4. Prop Block Collision check: every blocking prop's template.Blocks cells must be blocked on PassabilityGrid
        int checkedBlockingProps = 0;
        int checkedBlockCells = 0;
        for (int i = 0; i < mapA.WorldProps.Count; i++)
        {
            WorldPlacedProp p = mapA.WorldProps[i];
            if ((p.Flags & WorldPropFlags.ResourceNode) != 0) continue;
            MapObjectProp? tpl = catalog.GetProp(p.TemplateId);
            if (tpl?.Blocks == null || tpl.Blocks.Count == 0) continue;

            checkedBlockingProps++;
            for (int b = 0; b < tpl.Blocks.Count; b++)
            {
                int bx = p.TileX + tpl.Blocks[b].Dx;
                int by = p.TileY + tpl.Blocks[b].Dy;
                if (!mapA.InBounds(bx, by)) continue;
                checkedBlockCells++;
                if (mapA.IsPassable(bx, by, MovementType.Land))
                {
                    Console.Error.WriteLine($"[FAIL] Realm-02: Prop tpl={p.TemplateId} at ({p.TileX},{p.TileY}) block offset ({tpl.Blocks[b].Dx},{tpl.Blocks[b].Dy}) -> ({bx},{by}) is NOT blocked on PassabilityGrid!");
                    return 2014;
                }
            }
        }
        if (checkedBlockingProps < 5000 || checkedBlockCells < 5000)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: Too few blocking props verified: props={checkedBlockingProps}, cells={checkedBlockCells}.");
            return 2015;
        }

        // 5. HPA* Connectivity across ALL Zones and ALL Faction SpawnAnchors + BuildingAndPropStore metadata sync
        using var world = new SimWorld();
        sw.Restart();
        world.Initialize(mapA, null, startingCredits: 8000, maxScorchMarks: 200, fogEnabled: true);
        long bakeMs = sw.ElapsedMilliseconds;

        if (world.Pathing.TileWidth != 24 || world.Pathing.TileHeight != 24 || !world.Pathing.IsHpaMode)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: PathingWorld TileSize/HPA mismatch: {world.Pathing.TileWidth}x{world.Pathing.TileHeight}, IsHpa={world.Pathing.IsHpaMode}.");
            return 2016;
        }

        PathLayerGrid land = world.Pathing.GetLayer(MovementType.Land);
        WorldZoneMetadata z0 = mapA.WorldZones[0];
        if (!land.IsPassable(z0.CenterTileX, z0.CenterTileY))
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: Zone 0 center ({z0.CenterTileX},{z0.CenterTileY}) is blocked!");
            return 2017;
        }

        float z0x = (z0.CenterTileX + 0.5f) * mapA.TileWidth;
        float z0y = (z0.CenterTileY + 0.5f) * mapA.TileHeight;
        for (int i = 1; i < mapA.WorldZones.Count; i++)
        {
            WorldZoneMetadata zi = mapA.WorldZones[i];
            if (!land.IsPassable(zi.CenterTileX, zi.CenterTileY))
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: Zone {i} ({zi.Name}) center ({zi.CenterTileX},{zi.CenterTileY}) is blocked!");
                return 2018;
            }
            float zix = (zi.CenterTileX + 0.5f) * mapA.TileWidth;
            float ziy = (zi.CenterTileY + 0.5f) * mapA.TileHeight;
            if (!world.Pathing.CanReach(z0x, z0y, zix, ziy, MovementType.Land))
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: HPA* CanReach failed between Zone 0 ({z0.Name}) and Zone {i} ({zi.Name})!");
                return 2019;
            }
        }

        for (int i = 0; i < mapA.UnitSpawns.Count; i++)
        {
            UnitSpawnPoint sp = mapA.UnitSpawns[i];
            if (!land.IsPassable(sp.TileX, sp.TileY))
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: UnitSpawn[{i}] ({sp.UnitName}) at ({sp.TileX},{sp.TileY}) is blocked!");
                return 2020;
            }
            float spx = (sp.TileX + 0.5f) * mapA.TileWidth;
            float spy = (sp.TileY + 0.5f) * mapA.TileHeight;
            if (!world.Pathing.CanReach(z0x, z0y, spx, spy, MovementType.Land))
            {
                Console.Error.WriteLine($"[FAIL] Realm-02: HPA* CanReach failed from Zone 0 to UnitSpawn[{i}] at ({sp.TileX},{sp.TileY})!");
                return 2021;
            }
        }

        // Verify BuildingAndPropStore has world metadata populated & CSR static decor index works
        int worldPropSlotCount = 0;
        for (int i = 0; i < world.Props.ActiveCount; i++)
        {
            int s = world.Props.ActiveIndices[i];
            if (world.Props.SortY[s] == (world.Props.TileY[s] + 1) * 24 && world.Props.IsHarvestable[s] == 1)
                worldPropSlotCount++;
        }
        if (worldPropSlotCount != world.Props.ActiveCount || mapA.WorldPropIndex.TotalIndexedCount != mapA.WorldProps.Count)
        {
            Console.Error.WriteLine($"[FAIL] Realm-02: BuildingAndPropStore metadata or CSR index mismatch: slots={worldPropSlotCount}/{world.Props.ActiveCount}, csr={mapA.WorldPropIndex.TotalIndexedCount}/{mapA.WorldProps.Count}.");
            return 2022;
        }

        Console.WriteLine(
            $"[PASS] Phase Realm-02: 1024={ms1024}ms, 2048={ms2048}ms (bakeHPA={bakeMs}ms) | " +
            $"zones={mapA.WorldZones.Count}, tilesets={usedTilesets.Count} [{string.Join(',', usedTilesets)}], " +
            $"props={mapA.WorldProps.Count} (harvestable={mapA.ProceduralProps.Count}, staticDecor={mapA.StaticDecorProps.Count}, stamped={stampedProps}), " +
            $"waterfalls={mapA.WorldWaterfalls.Count}, effects={mapA.WorldEffects.Count}, animWaterTiles={animatedWaterTiles}, " +
            $"blockedPropCells={checkedBlockCells}, all {mapA.WorldZones.Count} zones & {mapA.UnitSpawns.Count} spawns HPA*-connected.");
        return 0;
    }
}
