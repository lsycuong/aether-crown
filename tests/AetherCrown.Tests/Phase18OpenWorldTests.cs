using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase18OpenWorldTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 18 Open-World Tests (2560x2560 Determinism, 8 Biomes, HPA* 64x64, Sparse Fog, Living Resources, Day/Night) ===");

        // 1. Deterministic OpenWorldGenerator (2560x2560)
        var sw = Stopwatch.StartNew();
        RwTmxMap mapA = OpenWorldGenerator.Generate(2560, 2560, matchSeed: 7777);
        long genMs = sw.ElapsedMilliseconds;
        RwTmxMap mapB = OpenWorldGenerator.Generate(2560, 2560, matchSeed: 7777);
        RwTmxMap mapDiff = OpenWorldGenerator.Generate(2560, 2560, matchSeed: 9999);

        if (!mapA.IsProcedural || mapA.Width != 2560 || mapA.Height != 2560)
        {
            Console.Error.WriteLine("[FAIL] Generated map dimensions mismatch.");
            return 1801;
        }

        if (mapA.ProceduralProps.Count != mapB.ProceduralProps.Count || mapA.Regions.Count != mapB.Regions.Count)
        {
            Console.Error.WriteLine("[FAIL] Determinism mismatch in props/regions count.");
            return 1802;
        }

        for (int i = 0; i < mapA.BiomeGrid.Length; i += 97)
        {
            if (mapA.BiomeGrid[i] != mapB.BiomeGrid[i] ||
                mapA.TerrainGrid[i] != mapB.TerrainGrid[i] ||
                mapA.PassabilityGrid[i] != mapB.PassabilityGrid[i] ||
                mapA.TileVariantGrid[i] != mapB.TileVariantGrid[i])
            {
                Console.Error.WriteLine($"[FAIL] Determinism mismatch at tile {i}.");
                return 1803;
            }
        }

        int diffCount = 0;
        for (int i = 0; i < mapA.BiomeGrid.Length; i += 251)
            if (mapA.BiomeGrid[i] != mapDiff.BiomeGrid[i]) diffCount++;
        if (diffCount == 0)
        {
            Console.Error.WriteLine("[FAIL] Different MatchSeed produced identical BiomeGrid.");
            return 1804;
        }

        // Verify all 8 Biomes are present
        Span<bool> seenBiomes = stackalloc bool[8];
        for (int i = 0; i < mapA.BiomeGrid.Length; i += 17)
            if (mapA.BiomeGrid[i] < 8) seenBiomes[mapA.BiomeGrid[i]] = true;
        for (int b = 0; b < 8; b++)
        {
            if (!seenBiomes[b])
            {
                Console.Error.WriteLine($"[FAIL] Biome {(BiomeId)b} missing from 2560x2560 map.");
                return 1805;
            }
        }
        Console.WriteLine($"[PASS] 2560x2560 deterministic gen in {genMs}ms | regions={mapA.Regions.Count} props={mapA.ProceduralProps.Count} all 8 biomes verified.");

        // 2. SimWorld + PathingWorld (HPA* 64x64) + Sparse Fog + BuildingAndPropStore decoupling
        using var world = new SimWorld();
        sw.Restart();
        world.Initialize(mapA, null, startingCredits: 8000, maxScorchMarks: 200, fogEnabled: true);
        long bakeMs = sw.ElapsedMilliseconds;

        if (!world.Pathing.IsHpaMode || !world.Fog.IsSparseMode)
        {
            Console.Error.WriteLine($"[FAIL] Expected IsHpaMode={world.Pathing.IsHpaMode} & IsSparseMode={world.Fog.IsSparseMode}.");
            return 1806;
        }
        if (world.Store.ActiveCount != 0 || world.Props.ActiveCount != mapA.ProceduralProps.Count)
        {
            Console.Error.WriteLine($"[FAIL] Prop decoupling failed: UnitStore={world.Store.ActiveCount}, Props={world.Props.ActiveCount}.");
            return 1807;
        }

        // Verify Living Resource 3-state (Full -> Half -> Depleted -> Regrowing -> Full)
        int treeSlot = -1;
        for (int i = 0; i < world.Props.ActiveCount; i++)
        {
            int s = world.Props.ActiveIndices[i];
            if (world.Props.Kind[s] == PropKind.Tree) { treeSlot = s; break; }
        }
        if (treeSlot < 0 || world.Props.VisualState[treeSlot] != ResourceNodeState.Full)
        {
            Console.Error.WriteLine("[FAIL] Expected initial Full tree in BuildingAndPropStore.");
            return 1808;
        }
        int ttx = world.Props.TileX[treeSlot];
        int tty = world.Props.TileY[treeSlot];

        world.Props.TryHarvestSlot(world, treeSlot, world.Props.MaxAmount[treeSlot] * 0.6f, out float cr1, out bool dep1);
        if (dep1 || cr1 <= 0f || world.Props.VisualState[treeSlot] != ResourceNodeState.Half)
        {
            Console.Error.WriteLine($"[FAIL] Expected Half state after 60% harvest, got {world.Props.VisualState[treeSlot]}.");
            return 1809;
        }
        world.Props.TryHarvestSlot(world, treeSlot, world.Props.MaxAmount[treeSlot], out float cr2, out bool dep2);
        if (!dep2 || cr2 <= 0f || world.Props.VisualState[treeSlot] != ResourceNodeState.Depleted ||
            !world.Pathing.GetLayer(MovementType.Land).IsPassable(ttx, tty))
        {
            Console.Error.WriteLine("[FAIL] Expected Depleted state & passable tile after full harvest.");
            return 1810;
        }

        // Advance regrowth
        for (int k = 0; k < 100; k++) world.Props.Step(world, 0.5f);
        if (world.Props.VisualState[treeSlot] != ResourceNodeState.Half && world.Props.VisualState[treeSlot] != ResourceNodeState.Full)
        {
            Console.Error.WriteLine($"[FAIL] Expected tree regrowth after 50s, got {world.Props.VisualState[treeSlot]}.");
            return 1811;
        }
        for (int k = 0; k < 60; k++) world.Props.Step(world, 0.5f);
        if (world.Props.VisualState[treeSlot] != ResourceNodeState.Full)
        {
            Console.Error.WriteLine($"[FAIL] Expected tree Full after regrowth, got {world.Props.VisualState[treeSlot]}.");
            return 1812;
        }
        Console.WriteLine($"[PASS] Decoupled BuildingAndPropStore (count={world.Props.ActiveCount}) & Living Resource Full->Half->Depleted->Regrow->Full verified.");

        // 3. HPA* Cross-Sector Pathing & Dirty Sector Rebuild + Real Unit March Across Chunk Boundary
        PathLayerGrid landLayer = world.Pathing.GetLayer(MovementType.Land);
        HpaSectorGraph hpa = landLayer.HpaGraph!;
        var r0 = mapA.Regions[0];
        var rFar = mapA.Regions[^1];
        if (!hpa.CanReach(r0.CenterTileX, r0.CenterTileY, rFar.CenterTileX, rFar.CenterTileY))
        {
            Console.Error.WriteLine("[FAIL] Causeway-connected Regions should be reachable via HPA*!");
            return 1813;
        }

        sw.Restart();
        bool hpaFound = HpaPathfinder.TryFindNextSubgoal(
            hpa, r0.CenterTileX, r0.CenterTileY, rFar.CenterTileX, rFar.CenterTileY,
            out int subTx, out int subTy, out int portalSteps);
        double hpaMs = sw.Elapsed.TotalMilliseconds;
        if (!hpaFound || portalSteps <= 0)
        {
            Console.Error.WriteLine("[FAIL] HpaPathfinder failed to find cross-continent portal path.");
            return 1814;
        }

        // Spawn unit near the 64-tile sector boundary east of Region 0 & march across boundary
        int bSecX = Math.Clamp(((r0.CenterTileX / 64) + 1) * 64 - 2, 62, mapA.Width - 200);
        int bSecY = r0.CenterTileY;
        if (!PathingWorld.TryFindNearestPassableTile(landLayer, bSecX, bSecY, 30, out int uTx, out int uTy))
        {
            uTx = r0.CenterTileX;
            uTy = r0.CenterTileY;
        }
        int targetSecTx = Math.Min(mapA.Width - 10, uTx + 140);
        int targetSecTy = uTy;
        if (!PathingWorld.TryFindNearestPassableTile(landLayer, targetSecTx, targetSecTy, 32, out targetSecTx, out targetSecTy) ||
            !hpa.CanReach(uTx, uTy, targetSecTx, targetSecTy))
        {
            targetSecTx = rFar.CenterTileX;
            targetSecTy = rFar.CenterTileY;
        }

        UnitHandle runner = world.Store.Spawn(
            (uTx + 0.5f) * mapA.TileWidth, (uTy + 0.5f) * mapA.TileHeight,
            teamId: 0, MovementType.Land, maxSpeed: 95f, turnRate: 6f, radius: 10f, maxHp: 250f);
        runner.CheckValid(world.Store);
        world.Store.SightRange[runner.Index] = 14f;
        world.IssueMoveOrder(new[] { runner.Index }, (targetSecTx + 0.5f) * mapA.TileWidth, (targetSecTy + 0.5f) * mapA.TileHeight, waitForFlowField: true);

        int startSector = uTx / 64;
        for (int t = 0; t < 240; t++)
            world.Step(1f / 30f);

        int endTx = world.Pathing.WorldToTileX(world.Store.PosX[runner.Index]);
        int endTy = world.Pathing.WorldToTileY(world.Store.PosY[runner.Index]);
        int endSector = endTx / 64;
        int manhattanMoved = Math.Abs(endTx - uTx) + Math.Abs(endTy - uTy);
        if (endSector == startSector || manhattanMoved < 6)
        {
            Console.Error.WriteLine($"[FAIL] Unit failed to march across chunk/sector boundary: start=({uTx},{uTy},sec={startSector}) end=({endTx},{endTy},sec={endSector}).");
            return 1815;
        }

        // Dirty sector rebuild budget check (<= 2/tick)
        world.Pathing.SetBuildingFootprint(uTx + 12, uTy, 3, 3, blocked: true);
        int rebuilt1 = world.Pathing.StepDirtySectors(2);
        if (rebuilt1 > 2)
        {
            Console.Error.WriteLine($"[FAIL] Dirty sector budget exceeded: {rebuilt1}");
            return 1816;
        }
        world.Pathing.SetBuildingFootprint(uTx + 12, uTy, 3, 3, blocked: false);
        world.Pathing.StepDirtySectors(2);

        // 4. Sparse Fog & Day/Night WorldClock check
        int allocSectors = world.Fog.AllocatedSparseSectorCount(0);
        if (allocSectors == 0 || allocSectors > 64)
        {
            Console.Error.WriteLine($"[FAIL] Unexpected sparse fog sector count: {allocSectors}");
            return 1817;
        }
        byte[] fogWin = new byte[128 * 128];
        world.Fog.FillWindowR8(0, Math.Max(0, endTx - 64), Math.Max(0, endTy - 64), 128, 128, 1, fogWin);
        if (world.Fog.GetTileState(0, endTx, endTy) != FogOfWarSystem.StateVisible)
        {
            Console.Error.WriteLine($"[FAIL] Sparse Fog did not mark active runner tile ({endTx},{endTy}) Visible (state={world.Fog.GetTileState(0, endTx, endTy)}).");
            return 1818;
        }

        world.Clock.SetTimeOfDay(0.30f);
        if (world.Clock.CurrentPhase != DayPhase.Day || world.Clock.SightRangeMultiplier < 0.99f)
        {
            Console.Error.WriteLine("[FAIL] WorldClock Day phase mismatch.");
            return 1819;
        }
        world.Clock.SetTimeOfDay(0.85f);
        if (world.Clock.CurrentPhase != DayPhase.Night || world.Clock.SightRangeMultiplier > 0.72f || world.Clock.TintB <= world.Clock.TintR)
        {
            Console.Error.WriteLine("[FAIL] WorldClock Night phase/tint mismatch.");
            return 1820;
        }

        // 5. Verify SYS_10 Pixel Art world atlases exist
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string worldAssetDir = Path.Combine(root, "game_data", "assets", "tilesets", "aether_world");
        string terrainJson = Path.Combine(worldAssetDir, "biome_terrain_manifest.json");
        string propsJson = Path.Combine(worldAssetDir, "living_resources_manifest.json");
        if (!File.Exists(Path.Combine(worldAssetDir, "biome_terrain_atlas.png")) ||
            !File.Exists(Path.Combine(worldAssetDir, "living_resources_atlas.png")) ||
            !File.Exists(terrainJson) || !File.Exists(propsJson))
        {
            Console.Error.WriteLine($"[FAIL] Missing SYS_10 world pixel art assets in {worldAssetDir}");
            return 1821;
        }
        using (var tDoc = JsonDocument.Parse(File.ReadAllText(terrainJson)))
        {
            if (!tDoc.RootElement.TryGetProperty("biomes", out var biomes) || !biomes.TryGetProperty("MycelialCanopy", out _))
            {
                Console.Error.WriteLine("[FAIL] Invalid biome_terrain_manifest.json");
                return 1822;
            }
        }
        using (var pDoc = JsonDocument.Parse(File.ReadAllText(propsJson)))
        {
            if (!pDoc.RootElement.TryGetProperty("kinds", out var kinds) || !kinds.TryGetProperty("AetherDeposit", out _))
            {
                Console.Error.WriteLine("[FAIL] Invalid living_resources_manifest.json");
                return 1823;
            }
        }

        Console.WriteLine($"[PASS] Phase 18 Open-World verified: bake2560={bakeMs}ms, hpaQuery={hpaMs:F2}ms ({portalSteps} portals), crossSectorMarch={startSector}->{endSector} ({uTx}->{endTx}), sparseFogSectors={allocSectors}/1600, Day/Night & SYS_10 atlases OK.");
        return 0;
    }

    private static void CheckValid(this UnitHandle h, UnitStore store)
    {
        if (!store.IsAlive(h)) throw new InvalidOperationException("Failed to spawn test unit");
    }
}
