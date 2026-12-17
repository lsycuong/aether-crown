using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.Tests;

internal static class RealmPhase03WorldRenderTests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase Realm-03 Tests (14-Tick Water Parity, 0-Alloc Prop Y-Sort 300 Frames, 5 Weather Presets) ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        // 1. Exact 1:1 GetGroundTileDrawOp parity for tilesetId < 9 and tilesetId >= 9
        int errWater = VerifyWaterAnimationFormula(catalog);
        if (errWater != 0) return errWater;

        // 2. Build 1024x1024 Continent World + SimWorld and verify 0-alloc 300-frame Prop Y-Sort + Living states
        int errProps = VerifyPropSectorIndexAndZeroAlloc(vfs, catalog);
        if (errProps != 0) return errProps;

        // 3. Verify 5 weather presets from weather_presets.json, zone+season mapping, and 0-alloc stepping
        int errWeather = VerifyWeatherPresetsAndZeroAlloc(catalog);
        if (errWeather != 0) return errWeather;

        Console.WriteLine("[PASS] Phase Realm-03: 14-tick water parity (TS<9 & TS>=9), 0-alloc 300-frame Prop Y-Sort, and 5 world weather presets verified.");
        return 0;
    }

    private static int VerifyWaterAnimationFormula(RealmMasterCatalog catalog)
    {
        TileInfo? ts0 = catalog.GetTileset(0);   // < 9 (WalkableMax=36, WaterMin=26, AnimMin=26)
        TileInfo? ts9 = catalog.GetTileset(9);   // >= 9 (AnimMin=19, AnimMax=26)
        TileInfo? ts11 = catalog.GetTileset(11); // >= 9 (AnimMin=20, AnimMax=37)
        if (ts0 == null || ts9 == null || ts11 == null)
        {
            Console.Error.WriteLine("[FAIL] Realm-03: Missing expected tilesets 0, 9, or 11.");
            return 3001;
        }

        // Reference formula matching GetGroundTileDrawOp
        static (TileSheetKind Sheet, int SrcX, int SrcY)? ReferenceOp(int tileVal, TileInfo ti, int tx, int ty, int animTick)
        {
            int zeroBased = tileVal - 1;
            if (zeroBased < 0) return null;

            bool isLegacy = ti.TilesetId >= 9;
            int animMin = ti.AnimWaterMinInclusive - 1;
            int animMax = isLegacy ? ti.AnimWaterMaxExclusive : ti.WalkableMaxExclusive - 1;
            int phase = ((animTick % 14) + 14) % 14;
            bool showWater = (phase < 7 && (tx & 1) == 0) || (phase > 7 && (tx & 1) != 0);

            if (zeroBased >= animMin && zeroBased < animMax && showWater && !string.IsNullOrEmpty(ti.WaterTilesetFile))
            {
                int wIdx = zeroBased - animMin;
                return (TileSheetKind.Water, (wIdx / 10) * 24, (wIdx % 10) * 24);
            }
            return (TileSheetKind.Static, 0, zeroBased * 24);
        }

        (TileInfo Info, int[] TileVals)[] cases =
        {
            (ts0, new[] { 0, 1, 25, 26, 30, 35, 36, 40 }),
            (ts9, new[] { 0, 1, 18, 19, 20, 25, 26, 27, 30 }),
            (ts11, new[] { 0, 1, 19, 20, 21, 30, 36, 37, 38 })
        };

        for (int c = 0; c < cases.Length; c++)
        {
            TileInfo ti = cases[c].Info;
            int[] vals = cases[c].TileVals;
            for (int v = 0; v < vals.Length; v++)
            {
                int tileVal = vals[v];
                for (int tx = 0; tx < 4; tx++)
                {
                    for (int tick = 0; tick < 28; tick++)
                    {
                        GroundTileDrawOp? actual = WorldWaterAnimation.GetGroundTileDrawOp(tileVal, ti, tx, 5, tick, 24);
                        var expected = ReferenceOp(tileVal, ti, tx, 5, tick);

                        if (expected == null)
                        {
                            if (actual.HasValue)
                            {
                                Console.Error.WriteLine($"[FAIL] Realm-03: Expected null op for tileVal=0 on TS {ti.TilesetId}.");
                                return 3002;
                            }
                            continue;
                        }

                        if (!actual.HasValue ||
                            actual.Value.Sheet != expected.Value.Sheet ||
                            actual.Value.SrcX != expected.Value.SrcX ||
                            actual.Value.SrcY != expected.Value.SrcY ||
                            actual.Value.DestX != tx * 24 ||
                            actual.Value.DestY != 5 * 24)
                        {
                            Console.Error.WriteLine(
                                $"[FAIL] Realm-03: Water parity mismatch TS={ti.TilesetId} val={tileVal} tx={tx} tick={tick}: " +
                                $"got ({actual?.Sheet},{actual?.SrcX},{actual?.SrcY}) expected ({expected.Value.Sheet},{expected.Value.SrcX},{expected.Value.SrcY}).");
                            return 3003;
                        }
                    }
                }
            }
        }

        // Verify phase == 7 dead-tick parity (neither even nor odd draws water)
        GroundTileDrawOp? p7Even = WorldWaterAnimation.GetGroundTileDrawOp(27, ts0, 0, 0, 7, 24);
        GroundTileDrawOp? p7Odd = WorldWaterAnimation.GetGroundTileDrawOp(27, ts0, 1, 0, 7, 24);
        if (p7Even?.Sheet != TileSheetKind.Static || p7Odd?.Sheet != TileSheetKind.Static)
        {
            Console.Error.WriteLine("[FAIL] Realm-03: Phase 7 must fall back to Static sheet for both even and odd columns.");
            return 3004;
        }

        // Verify waterfall 2-frame toggle
        if (WorldWaterAnimation.ComputeWaterfallFrame(0) != 0 || WorldWaterAnimation.ComputeWaterfallFrame(1) != 1 ||
            WorldWaterAnimation.ComputeWaterfallFrame(2) != 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-03: Waterfall 2-frame toggle mismatch.");
            return 3005;
        }

        return 0;
    }

    private static int VerifyPropSectorIndexAndZeroAlloc(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        RwTmxMap map = ContinentWorldGenerator.Generate(1024, 1024, matchSeed: 2026, vfs: vfs, catalog: catalog);
        using var world = new SimWorld();
        world.Initialize(map, null, startingCredits: 8000, maxScorchMarks: 100, fogEnabled: false);

        var waterIdx = new WorldWaterSectorIndex();
        waterIdx.Build(map, catalog);
        var wfIdx = new WorldWaterfallSectorIndex();
        wfIdx.Build(map.WorldWaterfalls, map.Width, map.Height);
        var effIdx = new WorldAmbientEffectSectorIndex();
        effIdx.Build(map.WorldEffects, map.Width, map.Height);
        if (waterIdx.TotalWaterTiles < 100 || wfIdx.TotalCount != map.WorldWaterfalls.Count || effIdx.TotalCount != map.WorldEffects.Count)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Sector index build mismatch water={waterIdx.TotalWaterTiles}, wf={wfIdx.TotalCount}, eff={effIdx.TotalCount}.");
            return 3006;
        }

        var batcher = new WorldPropAndEffectBatcher(16384);
        batcher.BindTemplatesFromCatalogOnly(catalog);
        if (batcher.BoundTemplateCount < 300)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Expected >= 300 bound table_item templates, got {batcher.BoundTemplateCount}.");
            return 3007;
        }

        // Pick a view rect spanning several zones around center so both StaticDecorProps and BuildingAndPropStore props appear
        float centerX = map.WorldWidth * 0.5f;
        float centerY = map.WorldHeight * 0.5f;
        float vMinX = centerX - 1600f;
        float vMinY = centerY - 1200f;
        float vMaxX = centerX + 1600f;
        float vMaxY = centerY + 1200f;

        // Warmup before allocation gate
        int firstCount = 0;
        for (int w = 0; w < 4; w++)
            firstCount = batcher.CollectVisiblePropsIntoScratch(map, world.Props, vMinX, vMinY, vMaxX, vMaxY);

        if (firstCount < 20)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Too few visible world props collected in test viewRect: {firstCount}.");
            return 3008;
        }

        // Validate stable SortY ascending order
        ReadOnlySpan<WorldYSortSpriteItem> items = batcher.ScratchItems;
        for (int i = 1; i < firstCount; i++)
        {
            if (items[i].SortY < items[i - 1].SortY)
            {
                Console.Error.WriteLine($"[FAIL] Realm-03: Prop SortY out of order at {i}: {items[i - 1].SortY} -> {items[i].SortY}.");
                return 3009;
            }
            if (items[i].SortY == items[i - 1].SortY && items[i].Order < items[i - 1].Order)
            {
                Console.Error.WriteLine($"[FAIL] Realm-03: Prop Y-Sort stability violated at {i} (SortY={items[i].SortY}).");
                return 3010;
            }
        }

        // Verify Living Resource visual state transitions (Full -> Half -> Depleted)
        if (world.Props.ActiveCount > 0)
        {
            int testSlot = world.Props.ActiveIndices[0];
            float pwx = world.Props.DrawX[testSlot];
            float pwy = world.Props.DrawY[testSlot];
            world.Props.TryHarvestSlot(world, testSlot, world.Props.MaxAmount[testSlot] * 0.6f, out _, out _);
            int halfCount = batcher.CollectVisiblePropsIntoScratch(map, world.Props, pwx - 200, pwy - 200, pwx + 200, pwy + 200);
            if (halfCount == 0)
            {
                Console.Error.WriteLine("[FAIL] Realm-03: Expected Half-state live prop inside focused viewRect.");
                return 3011;
            }
            world.Props.TryHarvestSlot(world, testSlot, world.Props.MaxAmount[testSlot], out _, out bool depleted);
            if (!depleted || world.Props.VisualState[testSlot] != ResourceNodeState.Depleted)
            {
                Console.Error.WriteLine("[FAIL] Realm-03: Expected live prop to reach Depleted state.");
                return 3012;
            }
        }

        // 300-frame strict 0-allocation loop
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int checksum = 0;
        for (int frame = 0; frame < 300; frame++)
        {
            float panX = ((frame & 7) - 4) * 32f;
            float panY = (((frame >> 3) & 7) - 4) * 32f;
            int cnt = batcher.CollectVisiblePropsIntoScratch(
                map, world.Props,
                vMinX + panX, vMinY + panY, vMaxX + panX, vMaxY + panY);
            checksum += cnt;
        }
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long deltaBytes = allocAfter - allocBefore;
        if (deltaBytes != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Expected 0 bytes heap allocation across 300 frames of Prop Y-Sort, got {deltaBytes} bytes.");
            return 3013;
        }
        if (checksum <= 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-03: 300-frame prop checksum invalid.");
            return 3014;
        }

        return 0;
    }

    private static int VerifyWeatherPresetsAndZeroAlloc(RealmMasterCatalog catalog)
    {
        var weather = new WorldWeatherSimulator();
        weather.LoadPresets(catalog);
        weather.SetSeed(9001);

        if (weather.PresetCount != 5)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Expected 5 weather presets from weather_presets.json, got {weather.PresetCount}.");
            return 3015;
        }

        (int Id, string Name, string? File)[] expectedPresets =
        {
            (1, "leaf", "efleaf.png"),
            (2, "snow", "efsnow.png"),
            (3, "flower", "efhoa.png"),
            (4, "rain", null),
            (5, "storm", null)
        };

        for (int i = 0; i < expectedPresets.Length; i++)
        {
            var e = expectedPresets[i];
            WeatherEffect? p = weather.GetPreset(e.Id);
            if (p == null ||
                !string.Equals(p.Name, e.Name, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(p.SpriteFile, e.File, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FAIL] Realm-03: Weather preset {e.Id} mismatch: got ({p?.Name},{p?.SpriteFile}) expected ({e.Name},{e.File}).");
                return 3016;
            }
        }

        // Verify Zone + Season resolution & manual override
        weather.ManualOverrideTypeId = -1;
        int winterAuto = weather.ResolveWeatherForCamera(null, 0f, 0f, SeasonKind.Winter);
        int springAuto = weather.ResolveWeatherForCamera(null, 0f, 0f, SeasonKind.Spring);
        int autumnAuto = weather.ResolveWeatherForCamera(null, 0f, 0f, SeasonKind.Autumn);
        if (winterAuto != WorldWeatherSimulator.WeatherSnow ||
            springAuto != WorldWeatherSimulator.WeatherFlower ||
            autumnAuto != WorldWeatherSimulator.WeatherLeaf)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Season weather mapping mismatch winter={winterAuto}, spring={springAuto}, autumn={autumnAuto}.");
            return 3017;
        }

        weather.ManualOverrideTypeId = WorldWeatherSimulator.WeatherStorm;
        if (weather.ResolveWeatherForCamera(null, 0f, 0f, SeasonKind.Spring) != WorldWeatherSimulator.WeatherStorm)
        {
            Console.Error.WriteLine("[FAIL] Realm-03: Weather manual override failed.");
            return 3018;
        }

        // Warmup + 300-frame 0-alloc weather simulation check across all 5 presets
        for (int id = 1; id <= 5; id++)
        {
            weather.SetTargetWeather(id, 1280f, 720f, immediate: true);
            weather.Step(1f / 60f, 1280f, 720f);
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 300; f++)
        {
            weather.SetTargetWeather(WorldWeatherSimulator.WeatherStorm, 1280f, 720f);
            weather.Step(1f / 60f, 1280f, 720f);
        }
        long allocBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        if (allocBytes != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-03: Weather simulation allocated {allocBytes} bytes over 300 frames.");
            return 3019;
        }

        return 0;
    }
}
