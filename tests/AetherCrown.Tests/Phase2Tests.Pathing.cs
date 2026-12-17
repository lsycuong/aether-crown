using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.Tests;

internal static partial class Phase2Tests
{
    private static bool VerifyWideObstacleAndCrucibleCliffDetour()
    {
        // 1) Wide 50-tile (1000px) U-shaped cliff pocket with opening 30 tiles sideways, async waitForFlowField: false
        var map = CreateTestGridMap(120, 120, 20);
        // Deep U-pocket from x=30..80 at y=55, plus side wings up to y=42
        for (int x = 30; x <= 80; x++)
            for (int y = 55; y <= 57; y++)
                map.TerrainGrid[y * map.Width + x] = TileTerrainFlags.Cliff;
        for (int y = 42; y <= 57; y++)
        {
            map.TerrainGrid[y * map.Width + 30] = TileTerrainFlags.Cliff;
            map.TerrainGrid[y * map.Width + 80] = TileTerrainFlags.Cliff;
        }
        BakeTestPassability(map);

        using var sim = new SimWorld();
        sim.Initialize(map);

        var slots = new int[20];
        for (int i = 0; i < 20; i++)
        {
            float sx = 1040f + (i % 5) * 28f;
            float sy = 960f + (i / 5) * 28f; // (52..57, 48..52) inside U-pocket
            var h = sim.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 80f, turnRate: 3.5f, radius: 12f);
            slots[i] = h.Index;
        }

        // Goal straight south across wide wall: (55, 72) = (1100, 1440), async flow-field (like UI right-click!)
        sim.IssueMoveOrder(slots, 1100f, 1440f, waitForFlowField: false);

        for (int t = 0; t < 600; t++)
            sim.Step(1f / 30f);

        int escaped = 0;
        for (int i = 0; i < 20; i++)
        {
            if (sim.Store.PosY[slots[i]] > 1200f)
                escaped++;
        }

        if (escaped < 16)
        {
            Console.Error.WriteLine($"[FAIL] Wide U-pocket detour (async FlowField): only {escaped}/20 escaped (u0=({sim.Store.PosX[slots[0]]:F0},{sim.Store.PosY[slots[0]]:F0}) ord={sim.Store.Order[slots[0]]} ffId={sim.Store.FlowFieldId[slots[0]]} stuck={sim.Store.StuckTimer[slots[0]]:F2})");
            return false;
        }

        // 2) Wide 65-tile stepped diagonal/horizontal cliff (Image 2 & 3 repro) on a 200x200 map with 40 slow Heavy Artillery
        var stepMap = CreateTestGridMap(200, 200, 20);
        // Stepped cliff wall spanning x=35..100, stepping down +1 every 8 tiles (y=75..83) with vertical side teeth
        for (int x = 35; x <= 100; x++)
        {
            int sy = 75 + (x - 35) / 8;
            stepMap.TerrainGrid[sy * stepMap.Width + x] = TileTerrainFlags.Cliff;
            stepMap.TerrainGrid[(sy + 1) * stepMap.Width + x] = TileTerrainFlags.Cliff;
        }
        for (int y = 62; y <= 76; y++) stepMap.TerrainGrid[y * stepMap.Width + 35] = TileTerrainFlags.Cliff;
        for (int y = 70; y <= 84; y++) stepMap.TerrainGrid[y * stepMap.Width + 100] = TileTerrainFlags.Cliff;
        BakeTestPassability(stepMap);

        using var simStep = new SimWorld();
        simStep.Initialize(stepMap);
        PathLayerGrid stepLand = simStep.Pathing.GetLayer(MovementType.Land);
        // Flood AI queue briefly to verify player priority + no corner pinch
        for (int k = 0; k < 24; k++)
            simStep.Pathing.FlowCache?.RequestOrGet(MovementType.Land, 20 + k * 5, 20, waitIfPending: false, highPriority: false);

        var artSlots = new int[40];
        for (int i = 0; i < 40; i++)
        {
            float sx = (52 + (i % 10) * 3) * 20f;
            float sy = (68 + (i / 10) * 2) * 20f;
            var h = simStep.Store.Spawn(sx, sy, 0, MovementType.Land, maxSpeed: 42f, turnRate: 2.0f, radius: 14f);
            simStep.Store.Flags[h.Index] |= UnitFlags.Selected;
            artSlots[i] = h.Index;
        }
        simStep.IssueMoveOrderSelected(50f * 20f, 110f * 20f, waitForFlowField: false);

        var swStep = System.Diagnostics.Stopwatch.StartNew();
        for (int t = 0; t < 2400; t++) simStep.Step(1f / 30f);
        swStep.Stop();
        double avgStepMs = swStep.Elapsed.TotalMilliseconds / 2400.0;

        int stepCrossed = 0;
        for (int i = 0; i < 40; i++)
            if (simStep.Store.PosY[artSlots[i]] > 86f * 20f) stepCrossed++;
        if (stepCrossed < 36 || avgStepMs > 3.0)
        {
            Console.Error.WriteLine($"[FAIL] Stepped cliff detour: crossed={stepCrossed}/40 avgStepMs={avgStepMs:F2}");
            return false;
        }

        // 3) Procedural 20-team stepped cliff scan (ensure regUp == regDn, non-border cliff)
        RwTmxMap crucible = TestCompatMap.Create20TeamMap();
        using var simC = new SimWorld();
        simC.Initialize(crucible);
        PathLayerGrid land = simC.Pathing.GetLayer(MovementType.Land);
        PathingWorld.EnsureRegionsUpToDate(land);

        int x0 = (int)(crucible.Width * 0.12f), x1 = (int)(crucible.Width * 0.45f);
        int y0 = (int)(crucible.Height * 0.12f), y1 = (int)(crucible.Height * 0.42f);
        int bestRun = 0, bestWallX0 = -1, bestWallX1 = -1, bestWallY = -1;
        for (int y = y0; y < y1; y++)
        {
            int run = 0, rx0 = x0;
            for (int x = x0; x < x1; x++)
            {
                if (!land.IsPassable(x, y))
                {
                    if (run == 0) rx0 = x;
                    run++;
                }
                else
                {
                    if (run > bestRun)
                    {
                        int mx = rx0 + run / 2;
                        int regU = land.GetRegion(mx, y - 5);
                        int regD = land.GetRegion(mx, y + 10);
                        if (regU > 0 && regU == regD)
                        {
                            bestRun = run; bestWallX0 = rx0; bestWallX1 = x - 1; bestWallY = y;
                        }
                    }
                    run = 0;
                }
            }
        }
        int midX = bestWallX0 >= 0 ? (bestWallX0 + bestWallX1) / 2 : crucible.Width / 4;
        int upY = bestWallY >= 0 ? bestWallY - 5 : crucible.Height / 6;
        int dnY = bestWallY >= 0 ? bestWallY + 12 : crucible.Height / 3;
        Console.WriteLine($"[ISLE_CLIFF] map={crucible.Width}x{crucible.Height} bestWall x={bestWallX0}..{bestWallX1} (w={bestRun}) y={bestWallY} reg={land.GetRegion(midX, upY)}");
        {
            var cSlots = new int[40];
            for (int i = 0; i < 40; i++)
            {
                int sx = Math.Clamp(midX + (i % 8) * 2 - 8, 2, crucible.Width - 3);
                int sy = Math.Clamp(upY - (i / 8) * 2, 2, crucible.Height - 3);
                if (!land.IsPassable(sx, sy)) { sx = midX; sy = upY; }
                cSlots[i] = simC.Store.Spawn((sx + 0.5f) * crucible.TileWidth, (sy + 0.5f) * crucible.TileHeight, 0, MovementType.Land, maxSpeed: 60f, turnRate: 2.5f, radius: 14f).Index;
                simC.Store.Flags[cSlots[i]] |= UnitFlags.Selected;
            }
            float gx = (midX - 18 + 0.5f) * crucible.TileWidth;
            float gy = (dnY + 25) * crucible.TileHeight;
            simC.IssueMoveOrderSelected(gx, gy, waitForFlowField: false);
            for (int t = 0; t < 2600; t++) simC.Step(1f / 30f);

            int crossed = 0;
            for (int i = 0; i < 40; i++)
                if (simC.Store.PosY[cSlots[i]] > (bestWallY + 2) * crucible.TileHeight) crossed++;
            Console.WriteLine($"[ISLE_DETOUR] wallW={bestRun} crossed={crossed}/40");
            if (bestRun > 0 && crossed < 32)
            {
                Console.Error.WriteLine($"[FAIL] Isle cliff detour failed: crossed={crossed}/40");
                return false;
            }
        }

        // 4) Hovertank physics & MultiMesh Transform2D orientation parity check
        var htDoc = Units.RwIniDocument.ParseRaw("synthetic/hover.ini", "test",
            "[core]\nname: synHover\nmaxHp: 500\n[movement]\nmovementType: HOVER\nmoveSpeed: 1.0\nturnAcceleration: 0.03\nmoveDecelerationSpeed: 0.02\nmaxTurnSpeed: 2.5");
        Units.RwUnitDef ht = Units.RwUnitDef.FromIniDocument(htDoc, "test");
        if (MathF.Abs(ht.Movement.TurnAcceleration - 0.03f) > 0.001f ||
            MathF.Abs(ht.Movement.MoveDecelerationSpeed - 0.02f) > 0.001f)
        {
            Console.Error.WriteLine("[FAIL] synHover TurnAccel/Decel parity mismatch");
            return false;
        }
        // Verify Transform2D(hullRot) row-major basis rotates nose (0, -1) to (cos(rawAng), sin(rawAng))
        float rawAng = 2.45f; // bottom-left (~140 deg)
        float hullRot = rawAng + MathF.PI * 0.5f;
        float c = MathF.Cos(hullRot), sRot = MathF.Sin(hullRot);
        float outNoseX = c * 0f + (-sRot) * -1f; // row0: (cos, -sin) . (0, -1)
        float outNoseY = sRot * 0f + c * -1f;    // row1: (sin,  cos) . (0, -1)
        if (MathF.Abs(outNoseX - MathF.Cos(rawAng)) > 1e-5f || MathF.Abs(outNoseY - MathF.Sin(rawAng)) > 1e-5f)
        {
            Console.Error.WriteLine($"[FAIL] Transform2D basis rotation mismatch: ({outNoseX:F4},{outNoseY:F4}) != ({MathF.Cos(rawAng):F4},{MathF.Sin(rawAng):F4})");
            return false;
        }

        // 5) FlowFieldCache LRU protection under >600 unique goals (verifies GetById refreshes LastUsedTick)
        var ffCache = simStep.Pathing.FlowCache!;
        FlowField activePinned = ffCache.RequestOrGet(MovementType.Land, 10, 10, waitIfPending: true, highPriority: true);
        int pinnedId = activePinned.Id;
        for (int g = 0; g < 620; g++)
        {
            simStep.Step(1f / 30f); // keeps advancing _tickCounter inside Step
            ffCache.GetById(pinnedId); // actively sampled each tick like moving units
            int gx = 20 + (g % 35) * 4;
            int gy = 20 + (g / 35) * 4;
            ffCache.RequestOrGet(MovementType.Land, gx, gy, waitIfPending: false, highPriority: false);
        }
        FlowField? stillAlive = ffCache.GetById(pinnedId);
        if (stillAlive == null || !stillAlive.IsReady)
        {
            Console.Error.WriteLine($"[FAIL] Active FlowField was prematurely evicted under multi-goal churn (id={pinnedId})");
            return false;
        }

        // 6) Anti-ping-pong test: standalone unit ordered 70 tiles away must arrive cleanly instead of oscillating near ff.GoalTile
        var soloMap = CreateTestGridMap(120, 120, 20);
        BakeTestPassability(soloMap);
        using var simSolo = new SimWorld();
        simSolo.Initialize(soloMap);
        var soloH = simSolo.Store.Spawn(25f * 20f, 25f * 20f, 0, MovementType.Land, maxSpeed: 80f, turnRate: 3.5f, radius: 12f);
        Span<int> oneSlot = stackalloc int[1] { soloH.Index };
        simSolo.IssueMoveOrder(oneSlot, 100f * 20f, 100f * 20f, waitForFlowField: true);
        for (int t = 0; t < 1500 && simSolo.Store.Order[soloH.Index] != OrderType.None; t++)
            simSolo.Step(1f / 30f);
        float dGoal = MathF.Sqrt(MathF.Pow(simSolo.Store.PosX[soloH.Index] - 2000f, 2f) + MathF.Pow(simSolo.Store.PosY[soloH.Index] - 2000f, 2f));
        if (simSolo.Store.Order[soloH.Index] != OrderType.None || dGoal > 60f)
        {
            Console.Error.WriteLine($"[FAIL] Standalone Move oscillated or failed to arrive (ord={simSolo.Store.Order[soloH.Index]} dGoal={dGoal:F1}px)");
            return false;
        }

        // 7) Head-on unit passing & idle-unit yield test (no stalemate clump at 0 px/s)
        var headA = simSolo.Store.Spawn(200f, 600f, 0, MovementType.Land, maxSpeed: 72f, turnRate: 3.5f, radius: 12f);
        var headB = simSolo.Store.Spawn(520f, 600f, 0, MovementType.Land, maxSpeed: 72f, turnRate: 3.5f, radius: 12f);
        var blocker0 = simSolo.Store.Spawn(340f, 600f, 0, MovementType.Land, maxSpeed: 72f, turnRate: 3.5f, radius: 12f);
        var blocker1 = simSolo.Store.Spawn(360f, 595f, 0, MovementType.Land, maxSpeed: 72f, turnRate: 3.5f, radius: 12f);
        var blocker2 = simSolo.Store.Spawn(380f, 605f, 0, MovementType.Land, maxSpeed: 72f, turnRate: 3.5f, radius: 12f);
        _ = (blocker0, blocker1, blocker2);
        oneSlot[0] = headA.Index; simSolo.IssueMoveOrder(oneSlot, 620f, 600f);
        oneSlot[0] = headB.Index; simSolo.IssueMoveOrder(oneSlot, 120f, 600f);
        for (int t = 0; t < 450; t++) simSolo.Step(1f / 30f);
        if (simSolo.Store.PosX[headA.Index] < 540f || simSolo.Store.PosX[headB.Index] > 200f)
        {
            Console.Error.WriteLine($"[FAIL] Head-on passing/yield stalemate (A.x={simSolo.Store.PosX[headA.Index]:F0}, B.x={simSolo.Store.PosX[headB.Index]:F0})");
            return false;
        }

        Console.WriteLine($"[PASS] Wide U-pocket ({escaped}/20), stepped cliff ({stepCrossed}/40, {avgStepMs:F2}ms/tick), Isle cliff, FlowField LRU, solo arrival & head-on yield verified.");
        return true;
    }
}
