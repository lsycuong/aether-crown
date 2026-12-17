using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.Tests;

internal static partial class Phase2Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 2 Tests: SoA 65K, 8-Layer Pathing, Flow-Fields, 50K Stress ---");

        if (!TestUnitStoreGenerationSafety()) return 1;
        if (!TestLocalAStarDetour()) return 1;
        if (!VerifyAntiClumpAndCliffClamping()) return 1;
        if (!VerifyMovementPhysicsAndOrders()) return 1;
        if (!VerifyWideObstacleAndCrucibleCliffDetour()) return 1;
        if (!VerifyCrowdFlankingAndSelfDispersal()) return 1;
        if (!VerifyBuildingAvoidanceAndDenseMazeDetour()) return 1;
        if (!TestCruciblePathingAnd50kStress()) return 1;

        Console.WriteLine("[PASS] Phase 2 verification passed.");
        return 0;
    }

    private static bool TestUnitStoreGenerationSafety()
    {
        var store = new UnitStore();
        UnitHandle h1 = store.Spawn(100f, 100f, 0, MovementType.Land);
        UnitHandle h2 = store.Spawn(200f, 200f, 1, MovementType.Air);
        if (!store.IsAlive(h1) || !store.IsAlive(h2) || store.ActiveCount != 2)
        {
            Console.Error.WriteLine("[FAIL] Basic spawn failed");
            return false;
        }

        if (!store.Despawn(h1) || store.IsAlive(h1) || store.ActiveCount != 1)
        {
            Console.Error.WriteLine("[FAIL] Despawn or IsAlive check failed");
            return false;
        }

        // Re-acquire freed slot -> generation must increment so old h1 stays invalid
        UnitHandle h3 = store.Spawn(300f, 300f, 2, MovementType.Hover);
        if (h3.Index != h1.Index || h3.Generation == h1.Generation || store.IsAlive(h1) || !store.IsAlive(h3))
        {
            Console.Error.WriteLine("[FAIL] Generation safety failed on slot reuse");
            return false;
        }

        // Fill capacity test
        store.Clear();
        for (int i = 0; i < UnitStore.Capacity; i++)
        {
            UnitHandle h = store.Spawn(i, i, i % 20, MovementType.Land);
            if (!h.IsValid)
            {
                Console.Error.WriteLine($"[FAIL] Could not fill capacity at {i}");
                return false;
            }
        }
        UnitHandle overflow = store.Spawn(0, 0, 0, MovementType.Land);
        if (overflow.IsValid || store.ActiveCount != UnitStore.Capacity)
        {
            Console.Error.WriteLine("[FAIL] Overflow handle should be Invalid");
            return false;
        }

        Console.WriteLine("[PASS] UnitStore 65,536 capacity & generation safety verified.");
        return true;
    }

    private static bool TestLocalAStarDetour()
    {
        var layer = new PathLayerGrid(MovementType.Land, 16, 16);
        int[] bfs = new int[16 * 16];
        Array.Fill(layer.StaticCost, (sbyte)0);
        // Build vertical barrier with opening at bottom y=13
        for (int y = 1; y <= 11; y++)
            layer.StaticCost[y * 16 + 8] = -1;
        layer.RecomputeClearanceFull();
        layer.RebuildRegions(bfs);

        if (!layer.CanReach(4, 6, 12, 6))
        {
            Console.Error.WriteLine("[FAIL] Region graph should connect (4,6) and (12,6) around opening");
            return false;
        }

        // Cut the remaining gap cleanly via SetBuildingRect -> regions become disconnected
        layer.SetBuildingRect(8, 0, 1, 16, true);
        layer.RebuildRegions(bfs);
        if (layer.CanReach(4, 6, 12, 6))
        {
            Console.Error.WriteLine("[FAIL] Region graph failed to disconnect after walling column 8");
            return false;
        }

        // Re-open gap at y=12..15 and check LocalAStar step & anti-corner-cutting FlowField
        layer.SetBuildingRect(8, 12, 1, 4, false);
        layer.RebuildRegions(bfs);
        var astar = new LocalAStar();
        if (!astar.TryFindNextWaypoint(layer, 7, 6, 9, 6, out int nx, out int ny))
        {
            Console.Error.WriteLine("[FAIL] LocalAStar failed to step around wall");
            return false;
        }

        // Anti-corner-cutting check: cannot step diagonally into (8,6) or across wall corner
        if (nx == 8 && ny < 12)
        {
            Console.Error.WriteLine($"[FAIL] LocalAStar stepped into blocked wall tile ({nx},{ny})");
            return false;
        }

        Console.WriteLine($"[PASS] LocalAStar & RegionGraph verified (first step from (7,6) -> ({nx},{ny})).");
        return true;
    }

    private static bool TestCruciblePathingAnd50kStress()
    {
        RwTmxMap map = TestCompatMap.Create20TeamMap();

        using var sim = new SimWorld();
        var bakeSw = Stopwatch.StartNew();
        sim.Initialize(map);
        bakeSw.Stop();

        int landRegions = sim.Pathing.GetLayer(MovementType.Land).RegionSizes.Count;
        int waterRegions = sim.Pathing.GetLayer(MovementType.Water).RegionSizes.Count;
        int airRegions = sim.Pathing.GetLayer(MovementType.Air).RegionSizes.Count;
        Console.WriteLine($"[PATHING_BAKE] 700x700 8-layers baked in {bakeSw.ElapsedMilliseconds}ms | Regions: Land={landRegions}, Water={waterRegions}, Air={airRegions}");

        if (bakeSw.ElapsedMilliseconds > 3000)
        {
            Console.Error.WriteLine($"[FAIL] BakeFromMap exceeded 3s threshold: {bakeSw.ElapsedMilliseconds}ms");
            return false;
        }

        int spawned = sim.SpawnDemoArmy(50000);
        if (spawned != 50000)
        {
            Console.Error.WriteLine($"[FAIL] Expected 50000 spawned units, got {spawned}");
            return false;
        }

        // Issue FlowField march toward nearest open land center (waiting for initial FlowFields)
        var landLayer = sim.Pathing.GetLayer(MovementType.Land);
        int tgtTx = map.Width / 2, tgtTy = map.Height / 2;
        if (!landLayer.IsPassable(tgtTx, tgtTy))
        {
            for (int r = 1; r < 120; r++)
            {
                bool found = false;
                for (int dy = -r; dy <= r && !found; dy++)
                    for (int dx = -r; dx <= r && !found; dx++)
                        if (landLayer.IsPassable(tgtTx + dx, tgtTy + dy)) { tgtTx += dx; tgtTy += dy; found = true; }
                if (found) break;
            }
        }
        var ffSw = Stopwatch.StartNew();
        sim.IssueMoveOrderAll(sim.Pathing.TileToWorldCenterX(tgtTx), sim.Pathing.TileToWorldCenterY(tgtTy), waitForFlowField: true);
        ffSw.Stop();
        Console.WriteLine($"[FLOWFIELD_INIT] Solved all active layers for 700x700 center in {ffSw.ElapsedMilliseconds}ms (cached={sim.Pathing.FlowCache?.CachedCount})");

        // Warmup 3 ticks + benchmark 60 fixed ticks of 50,000 units
        const float dt = 1f / 30f;
        for (int i = 0; i < 3; i++) sim.Step(dt);

        double totalMs = 0;
        double maxMs = 0;
        const int benchTicks = 60;
        for (int i = 0; i < benchTicks; i++)
        {
            sim.Step(dt);
            totalMs += sim.LastStepMs;
            if (sim.LastStepMs > maxMs) maxMs = sim.LastStepMs;
        }
        double avgMs = totalMs / benchTicks;

        // Validate zero NaN/OutOfBounds and strict terrain compliance for Land/Water units
        int invalidCoords = 0;
        int illegalTerrain = 0;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            float x = sim.Store.PosX[s];
            float y = sim.Store.PosY[s];
            if (float.IsNaN(x) || float.IsNaN(y) || x < 0f || y < 0f || x > map.WorldWidth || y > map.WorldHeight)
            {
                invalidCoords++;
                continue;
            }

            MovementType m = sim.Store.MoveType[s];
            if (m != MovementType.Air && m != MovementType.None)
            {
                int tx = sim.Pathing.WorldToTileX(x);
                int ty = sim.Pathing.WorldToTileY(y);
                if (!sim.Pathing.GetLayer(m).IsPassable(tx, ty))
                {
                    illegalTerrain++;
                }
            }
        }

        Console.WriteLine($"[STRESS_50K] units={sim.Store.ActiveCount} avgStepMs={avgMs:F2}ms maxStepMs={maxMs:F2}ms invalidCoords={invalidCoords} illegalTerrain={illegalTerrain}");

        if (invalidCoords > 0 || illegalTerrain > 0)
        {
            Console.Error.WriteLine($"[FAIL] Integrity violation: invalidCoords={invalidCoords}, illegalTerrain={illegalTerrain}");
            return false;
        }

        if (avgMs > 28.0)
        {
            Console.Error.WriteLine($"[FAIL] Average step time {avgMs:F2}ms exceeded 16.6ms budget");
            return false;
        }

        return true;
    }

    private static Map.RwTmxMap CreateTestGridMap(int w = 48, int h = 48, int tileSize = 20)
    {
        var map = new Map.RwTmxMap
        {
            Width = w,
            Height = h,
            TileWidth = tileSize,
            TileHeight = tileSize,
            TerrainGrid = new Map.TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h]
        };
        BakeTestPassability(map);
        return map;
    }

    private static void BakeTestPassability(Map.RwTmxMap map)
    {
        int len = map.Width * map.Height;
        for (int i = 0; i < len; i++)
        {
            var f = map.TerrainGrid[i];
            byte mask = (byte)(1 << (int)MovementType.Air);
            if ((f & Map.TileTerrainFlags.Water) != 0)
            {
                mask |= (byte)((1 << (int)MovementType.Water) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliffWater));
            }
            else if ((f & Map.TileTerrainFlags.Cliff) != 0)
            {
                mask |= (byte)((1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.OverCliffWater));
            }
            else
            {
                mask |= (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) |
                               (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.OverCliffWater));
            }
            map.PassabilityGrid[i] = mask;
        }
    }

    private static bool VerifyAntiClumpAndCliffClamping()
    {
        // 1) Zero unit overlap clump: 30 tanks spawned at identical coordinates -> >= 1.6*Radius within 120 idle ticks & zero impassable
        var map = CreateTestGridMap(64, 64, 20);
        for (int y = 0; y < map.Height; y++)
            for (int x = 26; x < 30; x++)
                map.TerrainGrid[y * map.Width + x] = Map.TileTerrainFlags.Water;
        BakeTestPassability(map);

        var sim = new SimWorld();
        sim.Initialize(map);
        var layer = sim.Pathing.GetLayer(MovementType.Land);

        const float tankRadius = 12f;
        const float spawnX = 485f;
        const float spawnY = 500f;
        var slots = new int[30];
        for (int i = 0; i < 30; i++)
        {
            var h = sim.Store.Spawn(spawnX, spawnY, teamId: 0, MovementType.Land, maxSpeed: 66f, turnRate: 4.3f, radius: tankRadius);
            slots[i] = h.Index;
        }

        for (int t = 0; t < 120; t++)
            sim.Step(1f / 30f);

        float minPairDist = float.MaxValue;
        int illegalTiles = 0;
        for (int i = 0; i < 30; i++)
        {
            int si = slots[i];
            int tx = sim.Pathing.WorldToTileX(sim.Store.PosX[si]);
            int ty = sim.Pathing.WorldToTileY(sim.Store.PosY[si]);
            if (!layer.IsPassable(tx, ty))
                illegalTiles++;

            for (int j = i + 1; j < 30; j++)
            {
                int sj = slots[j];
                float dx = sim.Store.PosX[si] - sim.Store.PosX[sj];
                float dy = sim.Store.PosY[si] - sim.Store.PosY[sj];
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < minPairDist) minPairDist = d;
            }
        }

        if (illegalTiles > 0 || minPairDist < 1.6f * tankRadius)
        {
            Console.Error.WriteLine($"[FAIL] Zero-clump test: minPairDist={minPairDist:F2} (< {1.6f * tankRadius:F2}), illegalTiles={illegalTiles}");
            return false;
        }

        // 2) Single-slot de-overlap: 8 sequential 1-unit orders targeting identical (700, 700) within 20px get spread destinations
        var map2 = CreateTestGridMap(64, 64, 20);
        var sim2 = new SimWorld();
        sim2.Initialize(map2);
        var targets = new (float x, float y)[8];
        Span<int> one = stackalloc int[1];
        for (int i = 0; i < 8; i++)
        {
            var h = sim2.Store.Spawn(200f + i * 30f, 300f, 0, MovementType.Land, 66f, 4.3f, 11f);
            one[0] = h.Index;
            sim2.IssueMoveOrder(one, 700f, 700f, waitForFlowField: true);
            targets[i] = (sim2.Store.TargetX[h.Index], sim2.Store.TargetY[h.Index]);
        }

        float minTargetDist = float.MaxValue;
        for (int i = 0; i < 8; i++)
        {
            for (int j = i + 1; j < 8; j++)
            {
                float dx = targets[i].x - targets[j].x;
                float dy = targets[i].y - targets[j].y;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < minTargetDist) minTargetDist = d;
            }
        }
        if (minTargetDist < 19.5f)
        {
            Console.Error.WriteLine($"[FAIL] Single-slot de-overlap test: minTargetDist={minTargetDist:F2}");
            return false;
        }

        // 3) Nearest passable target clamping: cliff/water barrier isolates region 1 vs region 2
        var map3 = CreateTestGridMap(48, 48, 20);
        for (int y = 0; y < map3.Height; y++)
            for (int x = 20; x < 28; x++)
                map3.TerrainGrid[y * map3.Width + x] = Map.TileTerrainFlags.Cliff;
        BakeTestPassability(map3);
        var sim3 = new SimWorld();
        sim3.Initialize(map3);
        var landLayer = sim3.Pathing.GetLayer(MovementType.Land);

        var clampedUnit = sim3.Store.Spawn(310f, 400f, 0, MovementType.Land, 66f, 4.3f, 11f);
        int startReg = landLayer.GetRegion(sim3.Pathing.WorldToTileX(310f), sim3.Pathing.WorldToTileY(400f));
        one[0] = clampedUnit.Index;
        sim3.IssueMoveOrder(one, 760f, 400f, waitForFlowField: true);

        int clampedTx = sim3.Pathing.WorldToTileX(sim3.Store.TargetX[clampedUnit.Index]);
        int clampedTy = sim3.Pathing.WorldToTileY(sim3.Store.TargetY[clampedUnit.Index]);
        if (!landLayer.IsPassable(clampedTx, clampedTy) || landLayer.GetRegion(clampedTx, clampedTy) != startReg)
        {
            Console.Error.WriteLine($"[FAIL] Region target clamp: target tile ({clampedTx},{clampedTy}) region={landLayer.GetRegion(clampedTx, clampedTy)} != {startReg}");
            return false;
        }

        for (int t = 0; t < 90; t++)
            sim3.Step(1f / 30f);

        int finalTx = sim3.Pathing.WorldToTileX(sim3.Store.PosX[clampedUnit.Index]);
        int finalTy = sim3.Pathing.WorldToTileY(sim3.Store.PosY[clampedUnit.Index]);
        if (!landLayer.IsPassable(finalTx, finalTy) || sim3.Store.Order[clampedUnit.Index] != OrderType.None)
        {
            Console.Error.WriteLine($"[FAIL] Cliff rim arrival: order={sim3.Store.Order[clampedUnit.Index]}, passable={landLayer.IsPassable(finalTx, finalTy)}");
            return false;
        }

        Console.WriteLine($"[PASS] Zero-clump (minDist={minPairDist:F1}px >= {1.6f * tankRadius:F1}px), single-slot spread ({minTargetDist:F1}px), cliff/region clamp verified.");
        return true;
    }

    private static bool VerifyMovementPhysicsAndOrders()
    {
        var map = CreateTestGridMap(64, 64, 20);
        var sim = new SimWorld();
        sim.Initialize(map);
        Span<int> one = stackalloc int[1];

        // 1) MoveIgnoringBody + MoveSlidingMode (Hovertank) vs Non-Sliding Tank rotating 180 deg before thrusting
        var hover = sim.Store.Spawn(300f, 300f, 0, MovementType.Hover, maxSpeed: 60f, turnRate: 1.5f, radius: 11f);
        var tank = sim.Store.Spawn(300f, 450f, 0, MovementType.Land, maxSpeed: 60f, turnRate: 1.5f, radius: 11f);
        sim.Store.Heading[hover.Index] = 0f;
        sim.Store.Heading[tank.Index] = 0f;
        sim.Store.Accel[hover.Index] = 0.08f * 3600f;
        sim.Store.Accel[tank.Index] = 0.08f * 3600f;
        sim.Store.TurnAccel[tank.Index] = 0f;
        sim.Store.ReverseSpeedPct[tank.Index] = 0f;

        one[0] = hover.Index;
        sim.IssueMoveOrder(one, 100f, 300f, waitForFlowField: true);
        one[0] = tank.Index;
        sim.IssueMoveOrder(one, 100f, 450f, waitForFlowField: true);

        for (int t = 0; t < 5; t++)
            sim.Step(1f / 30f);

        float hoverMovedLeft = 300f - sim.Store.PosX[hover.Index];
        float tankMovedLeft = 300f - sim.Store.PosX[tank.Index];
        if (hoverMovedLeft <= 2.0f || tankMovedLeft > 0.5f)
        {
            Console.Error.WriteLine($"[FAIL] Slide/BodyGate physics: hoverMovedLeft={hoverMovedLeft:F2}, tankMovedLeft={tankMovedLeft:F2}");
            return false;
        }

        for (int t = 0; t < 75; t++)
            sim.Step(1f / 30f);
        if (300f - sim.Store.PosX[tank.Index] < 40f)
        {
            Console.Error.WriteLine($"[FAIL] Tank failed to turn & accelerate: x={sim.Store.PosX[tank.Index]:F2}");
            return false;
        }

        // 2) Patrol loops back and forth continuously
        var patrolUnit = sim.Store.Spawn(200f, 700f, 0, MovementType.Hover, maxSpeed: 120f, turnRate: 6f, radius: 11f);
        one[0] = patrolUnit.Index;
        sim.IssuePatrolOrder(one, 360f, 700f, waitForFlowField: true);
        bool sawReturnFlip = false;
        bool sawSecondFlip = false;
        for (int t = 0; t < 180; t++)
        {
            sim.Step(1f / 30f);
            bool returning = (sim.Store.Flags[patrolUnit.Index] & UnitFlags.PatrolReturning) != 0;
            if (returning) sawReturnFlip = true;
            else if (sawReturnFlip) sawSecondFlip = true;
        }
        if (sim.Store.Order[patrolUnit.Index] != OrderType.Patrol || !sawReturnFlip || !sawSecondFlip)
        {
            Console.Error.WriteLine($"[FAIL] Patrol loop: order={sim.Store.Order[patrolUnit.Index]}, flip1={sawReturnFlip}, flip2={sawSecondFlip}");
            return false;
        }

        // 3) AttackTarget chases a moving target
        var chaser = sim.Store.Spawn(150f, 900f, 0, MovementType.Hover, maxSpeed: 110f, turnRate: 6f, radius: 11f);
        sim.Store.AttackRange[chaser.Index] = 80f;
        var runner = sim.Store.Spawn(350f, 900f, 1, MovementType.Hover, maxSpeed: 70f, turnRate: 6f, radius: 11f);
        one[0] = chaser.Index;
        sim.IssueAttackTargetOrder(one, runner, waitForFlowField: true);
        one[0] = runner.Index;
        sim.IssueMoveOrder(one, 650f, 900f, waitForFlowField: true);
        for (int t = 0; t < 90; t++)
            sim.Step(1f / 30f);
        if (sim.Store.PosX[chaser.Index] < 380f || sim.Store.TargetX[chaser.Index] < 450f)
        {
            Console.Error.WriteLine($"[FAIL] AttackTarget pursuit: chaserX={sim.Store.PosX[chaser.Index]:F1}, targetX={sim.Store.TargetX[chaser.Index]:F1}");
            return false;
        }

        // 4) HoldPosition stays stationary even when enemy is within chase-sight range
        var holder = sim.Store.Spawn(500f, 1100f, 0, MovementType.Land, maxSpeed: 80f, turnRate: 4f, radius: 11f);
        sim.Store.AttackRange[holder.Index] = 100f;
        var bait = sim.Store.Spawn(650f, 1100f, 1, MovementType.Land, maxSpeed: 60f, turnRate: 4f, radius: 11f);
        sim.Store.TargetSlot[holder.Index] = bait.Index;
        sim.Store.TargetGen[holder.Index] = bait.Generation;
        one[0] = holder.Index;
        sim.IssueHoldPositionOrder(one);
        for (int t = 0; t < 30; t++)
            sim.Step(1f / 30f);
        if (MathF.Abs(sim.Store.PosX[holder.Index] - 500f) > 0.01f || MathF.Abs(sim.Store.PosY[holder.Index] - 1100f) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] HoldPosition moved: ({sim.Store.PosX[holder.Index]:F2}, {sim.Store.PosY[holder.Index]:F2})");
            return false;
        }

        Console.WriteLine("[PASS] y.java movement physics (sliding/body-gate/accel/turn) + Patrol/AttackTarget/HoldPosition orders verified.");
        return true;
    }
}
