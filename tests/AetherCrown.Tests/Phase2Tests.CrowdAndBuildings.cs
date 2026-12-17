using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.Tests;

internal static partial class Phase2Tests
{
    private static bool VerifyCrowdFlankingAndSelfDispersal()
    {
        // 1) 220-unit dense ball moving top-right past water bottleneck + jammed front
        var map = CreateTestGridMap(140, 140, 20);
        // Water wall on left/top-left leaving a narrow choke at (55..62, 55) and wider open flank on bottom-right
        for (int y = 20; y <= 65; y++)
            for (int x = 20; x <= 54; x++)
                map.TerrainGrid[y * map.Width + x] = TileTerrainFlags.Water;
        // Narrow reef/cliff divider creating a bottleneck at (60..72, 52..54) while wide open lane exists around x=75..100
        for (int x = 58; x <= 74; x++)
            for (int y = 52; y <= 54; y++)
                map.TerrainGrid[y * map.Width + x] = TileTerrainFlags.Cliff;
        BakeTestPassability(map);

        using var sim = new SimWorld();
        sim.Initialize(map);
        PathLayerGrid land = sim.Pathing.GetLayer(MovementType.Land);

        const int unitCount = 220;
        var slots = new int[unitCount];
        for (int i = 0; i < unitCount; i++)
        {
            float sx = (38 + (i % 15) * 0.9f) * 20f;
            float sy = (72 + (i / 15) * 0.9f) * 20f;
            var h = sim.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 54f, turnRate: 2.5f, radius: 13f);
            slots[i] = h.Index;
        }

        sim.IssueMoveOrder(slots, 96f * 20f, 34f * 20f, waitForFlowField: false);

        for (int t = 0; t < 1400; t++)
            sim.Step(1f / 30f);

        int reachedTopRight = 0;
        int illegalTerrain = 0;
        for (int i = 0; i < unitCount; i++)
        {
            int s = slots[i];
            float px = sim.Store.PosX[s];
            float py = sim.Store.PosY[s];
            if (!land.IsPassable(sim.Pathing.WorldToTileX(px), sim.Pathing.WorldToTileY(py)))
                illegalTerrain++;
            if (px > 72f * 20f && py < 56f * 20f)
                reachedTopRight++;
        }

        if (illegalTerrain > 0 || reachedTopRight < 185)
        {
            Console.Error.WriteLine($"[FAIL] Crowd flanking 220-unit march: reached={reachedTopRight}/{unitCount}, illegal={illegalTerrain}");
            return false;
        }

        // 2) Idle blob auto-dispersal + HoldPosition invariance
        var dispMap = CreateTestGridMap(80, 80, 20);
        BakeTestPassability(dispMap);
        using var simDisp = new SimWorld();
        simDisp.Initialize(dispMap);

        var idleSlots = new int[80];
        for (int i = 0; i < 80; i++)
        {
            float sx = 800f + (i % 8) * 6f;
            float sy = 800f + (i / 8) * 6f;
            idleSlots[i] = simDisp.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 65f, turnRate: 4.0f, radius: 10f).Index;
        }
        var holdH = simDisp.Store.Spawn(400f, 400f, 0, MovementType.Land, maxSpeed: 65f, turnRate: 4.0f, radius: 10f);
        Span<int> holdOne = stackalloc int[1] { holdH.Index };
        simDisp.IssueHoldPositionOrder(holdOne);

        for (int t = 0; t < 180; t++)
            simDisp.Step(1f / 30f);

        float holdDrift = MathF.Sqrt(MathF.Pow(simDisp.Store.PosX[holdH.Index] - 400f, 2f) + MathF.Pow(simDisp.Store.PosY[holdH.Index] - 400f, 2f));
        if (holdDrift > 2.0f)
        {
            Console.Error.WriteLine($"[FAIL] HoldPosition unit drifted during dispersal: drift={holdDrift:F2}px");
            return false;
        }

        int maxPerCell = 0;
        for (int cy = 0; cy < simDisp.SpatialGrid.GridHeight; cy++)
        {
            for (int cx = 0; cx < simDisp.SpatialGrid.GridWidth; cx++)
            {
                int c = simDisp.SpatialGrid.GetCellCount(SpatialHashGrid.PlaneGround, cx, cy);
                if (c > maxPerCell) maxPerCell = c;
            }
        }
        if (maxPerCell > 5)
        {
            Console.Error.WriteLine($"[FAIL] Idle crowd failed to auto-disperse: maxPerCell={maxPerCell} (expected <= 5)");
            return false;
        }

        Console.WriteLine($"[PASS] Crowd flanking ({reachedTopRight}/{unitCount} top-right) & auto-dispersal (maxPerCell={maxPerCell}, holdDrift={holdDrift:F2}px) verified.");
        return true;
    }

    private static bool VerifyBuildingAvoidanceAndDenseMazeDetour()
    {
        // 1) Open-field building wall placed MID-MARCH must bump Version, invalidate FlowField, and reroute cleanly
        var map = CreateTestGridMap(110, 110, 20);
        BakeTestPassability(map);
        using var sim = new SimWorld();
        sim.Initialize(map);
        PathLayerGrid land = sim.Pathing.GetLayer(MovementType.Land);

        var slots = new int[24];
        for (int i = 0; i < 24; i++)
        {
            float sx = (18 + (i % 4) * 2) * 20f;
            float sy = (47 + (i / 4) * 1.6f) * 20f;
            slots[i] = sim.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 70f, turnRate: 3.5f, radius: 14f).Index;
        }
        sim.IssueMoveOrder(slots, 84f * 20f, 52f * 20f, waitForFlowField: true);
        for (int t = 0; t < 20; t++) sim.Step(1f / 30f);

        int verBefore = land.Version;
        var bldSlots = new System.Collections.Generic.List<int>();
        // Place 6 buildings vertically in open field (x=45, y=42..57, separated slightly from map borders)
        for (int by = 42; by <= 57; by += 3)
        {
            float bx = 45.5f * 20f;
            float bwy = (by + 0.5f) * 20f;
            var bh = sim.Store.Spawn(bx, bwy, 0, MovementType.Building, maxSpeed: 0f, turnRate: 0f, radius: 28f, isBuilding: true);
            bldSlots.Add(bh.Index);
            sim.Pathing.SetBuildingFootprint(44, by - 1, 3, 3, blocked: true);
        }
        if (land.Version <= verBefore)
        {
            Console.Error.WriteLine("[FAIL] Open-field SetBuildingFootprint did not increment PathLayerGrid.Version");
            return false;
        }

        for (int t = 0; t < 650; t++)
            sim.Step(1f / 30f);

        int crossedOpen = 0;
        int overlapsBld = 0;
        for (int i = 0; i < 24; i++)
        {
            int s = slots[i];
            float px = sim.Store.PosX[s], py = sim.Store.PosY[s];
            if (px > 60f * 20f) crossedOpen++;
            foreach (int bs in bldSlots)
            {
                float dx = px - sim.Store.PosX[bs], dy = py - sim.Store.PosY[bs];
                if (dx * dx + dy * dy < MathF.Pow(14f + 28f * 0.7f, 2f))
                    overlapsBld++;
            }
        }
        if (crossedOpen < 22 || overlapsBld > 0)
        {
            Console.Error.WriteLine($"[FAIL] Open-field mid-march building detour: crossed={crossedOpen}/24, overlapsBld={overlapsBld}");
            return false;
        }

        // 2) Dense building cluster concave maze (no jittering / trapping inside dense cluster)
        var mazeMap = CreateTestGridMap(110, 110, 20);
        BakeTestPassability(mazeMap);
        using var simMaze = new SimWorld();
        simMaze.Initialize(mazeMap);
        PathLayerGrid mazeLand = simMaze.Pathing.GetLayer(MovementType.Land);

        // Build a concave U-cluster of dense buildings blocking x=44..58, y=42..58 with wings back to x=38
        void PlaceBld(int tx, int ty, int w, int h, float r)
        {
            simMaze.Store.Spawn((tx + w * 0.5f) * 20f, (ty + h * 0.5f) * 20f, 1, MovementType.Building, 0f, 0f, r, isBuilding: true);
            simMaze.Pathing.SetBuildingFootprint(tx, ty, w, h, blocked: true);
        }
        for (int y = 42; y <= 57; y += 3) PlaceBld(50, y, 3, 3, 28f);
        for (int x = 38; x <= 47; x += 3)
        {
            PlaceBld(x, 42, 3, 3, 28f);
            PlaceBld(x, 57, 3, 3, 28f);
        }
        // Extra staggered buildings inside mouth and outside flanks
        PlaceBld(45, 48, 2, 2, 18f);
        PlaceBld(56, 46, 3, 3, 28f);
        PlaceBld(56, 52, 3, 3, 28f);

        var mazeUnits = new int[20];
        for (int i = 0; i < 20; i++)
        {
            float sx = (36 + (i % 4) * 1.6f) * 20f;
            float sy = (47 + (i / 4) * 1.6f) * 20f;
            mazeUnits[i] = simMaze.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 60f, turnRate: 3.0f, radius: 14f).Index;
        }
        simMaze.IssueMoveOrder(mazeUnits, 72f * 20f, 50f * 20f, waitForFlowField: false);

        for (int t = 0; t < 900; t++)
            simMaze.Step(1f / 30f);

        int mazeCrossed = 0;
        int mazeIllegal = 0;
        for (int i = 0; i < 20; i++)
        {
            int s = mazeUnits[i];
            float px = simMaze.Store.PosX[s], py = simMaze.Store.PosY[s];
            if (!mazeLand.IsPassable(simMaze.Pathing.WorldToTileX(px), simMaze.Pathing.WorldToTileY(py)))
                mazeIllegal++;
            if (px > 63f * 20f)
                mazeCrossed++;
        }

        if (mazeIllegal > 0 || mazeCrossed < 18)
        {
            Console.Error.WriteLine($"[FAIL] Dense building cluster detour: crossed={mazeCrossed}/20, illegal={mazeIllegal}");
            return false;
        }

        Console.WriteLine($"[PASS] Open-field live building detour ({crossedOpen}/24) & dense building cluster escape ({mazeCrossed}/20) verified.");
        return true;
    }
}
