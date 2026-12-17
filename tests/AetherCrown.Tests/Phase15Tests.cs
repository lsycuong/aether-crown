using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase15Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 15 Tests (Input UX, Trees, Cancel 85%, Victory/Diplomacy, GUIs, Steam Fallback) ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");
        string tempUserDir = Path.Combine(Path.GetTempPath(), $"rw_phase15_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempUserDir);

        try
        {
            AcUserPaths.SetOverrideRoot(tempUserDir);
            AcUserPaths.EnsureDirectories();

            // 1. Steam offline fallback & GameLog
            RwSteamPlatform.Instance.Initialize(root);
            if (RwSteamPlatform.Instance.IsSteamConnected)
            {
                Console.WriteLine("FAIL: Steam should be offline fallback");
                return 1501;
            }
            string exportedLog = RwGameLog.ExportToUserLog("Phase15 test header");
            if (!File.Exists(exportedLog))
            {
                Console.WriteLine("FAIL: RwGameLog export failed");
                return 1502;
            }

            // 2. Unit Registry & aether_settings.ini [settings]+[keys] roundtrip
            using RwAssetVfs vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
            RwGameSettings settings = RwGameSettings.Load(vfs);
            KeyBindingCatalog.SetSlotValue(settings, "ping_map", isAltSlot: false, "G");
            KeyBindingCatalog.SetSlotValue(settings, "attack_move", isAltSlot: true, "Q");
            settings.LeaderboardType = "totalValue";
            settings.LeaderboardGrouping = "allyGroup";
            settings.SaveToUserPaths();

            RwGameSettings reloadedSettings = RwGameSettings.Load(vfs);
            if (!KeyBindingCatalog.Matches(reloadedSettings, "ping_map", "G", false, false, false) ||
                !KeyBindingCatalog.Matches(reloadedSettings, "attack_move", "Q", false, false, false) ||
                reloadedSettings.LeaderboardType != "totalValue")
            {
                Console.WriteLine("FAIL: aether_settings.ini [settings]/[keys] roundtrip failed");
                return 1504;
            }

            var reg = new RwUnitRegistry(vfs);
            reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
            RwUnitDef? vanillaBuilder = reg.GetUnit("t1_gatherer");
            if (vanillaBuilder == null)
            {
                Console.WriteLine("FAIL: Base roster unit loading failed (t1_gatherer missing)");
                return 1505;
            }

            // 3. SimWorld: Shift waypoint queue (3 points), Shift build queue (3 sites), Cancel 85%*(1-progress), SmartBox, Double/Triple click
            RwTmxMap map = TestCompatMap.Create20TeamMap();
            using var world = new SimWorld();
            world.Initialize(map, reg, startingCredits: 10000.0, fogEnabled: false);
            world.SharedControl = true;
            world.Economy.GetTeam(0).Alliance = 0;
            world.Economy.GetTeam(1).Alliance = 0;
            world.Economy.GetTeam(2).Alliance = 1;

            RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
            RwUnitDef turretDef = reg.GetUnit("bld_watchtower")!;
            RwUnitDef expTankDef = reg.GetUnit("hum_solaris")!;

            (float bx, float by) = world.FindMapSpawnAnchor(0);
            var landLayer15 = world.Pathing.GetLayer(MovementType.Land);
            for (int ty = 20; ty < map.Height - 20; ty += 2)
            {
                bool ok = false;
                for (int tx = 20; tx < map.Width - 20; tx += 2)
                {
                    bool allLand = true;
                    for (int dy = -6; dy <= 10 && allLand; dy++)
                        for (int dx = -6; dx <= 16 && allLand; dx++)
                            if (!landLayer15.IsPassable(tx + dx, ty + dy)) allLand = false;
                    if (allLand)
                    {
                        bx = world.Pathing.TileToWorldCenterX(tx);
                        by = world.Pathing.TileToWorldCenterY(ty);
                        ok = true;
                        break;
                    }
                }
                if (ok) break;
            }

            UnitHandle t0 = world.SpawnUnitByDef(tankDef, bx, by, 0, builtInstant: true);
            UnitHandle t1 = world.SpawnUnitByDef(tankDef, bx + 40f, by, 1, builtInstant: true); // Ally team 1
            UnitHandle tFar = world.SpawnUnitByDef(tankDef, bx + 1200f, by + 1200f, 0, builtInstant: true);
            UnitHandle b0 = world.SpawnUnitByDef(vanillaBuilder, bx + 20f, by + 40f, 0, builtInstant: true);

            // SmartBox selection: mixed tank + builder -> selects tank only
            int smartCount = world.SelectUnitsInWorldRectEx(bx - 20f, by - 20f, bx + 60f, by + 60f,
                additive: false, toggleOnClick: false, smartSelection: true, isBoxDrag: true,
                restrictTeamId: -99, restrictAllianceId: 0);
            if (smartCount != 2 || (world.Store.Flags[b0.Index] & UnitFlags.Selected) != 0)
            {
                Console.WriteLine($"FAIL: smartSelection_v2 expected 2 combat tanks (excluding builder), got {smartCount}");
                return 1506;
            }

            // Double-click viewport vs Triple-click/Ctrl whole map
            int viewSel = world.SelectUnitsOfType(tankDef.RuntimeTypeId, -99, 0, false, clampToRect: true, bx - 100f, by - 100f, bx + 300f, by + 300f);
            int mapSel = world.SelectUnitsOfType(tankDef.RuntimeTypeId, -99, 0, false, clampToRect: false);
            if (viewSel != 2 || mapSel != 3 || (world.Store.Flags[tFar.Index] & UnitFlags.Selected) == 0)
            {
                Console.WriteLine($"FAIL: double/triple click type selection failed (view={viewSel}, map={mapSel})");
                return 1507;
            }

            // 3-point Shift waypoint queue
            world.IssueMoveOrder(new[] { t0.Index }, bx + 160f, by);
            world.EnqueueWaypointOrder(new[] { t0.Index }, OrderType.AttackMove, bx + 220f, by + 80f);
            world.EnqueueWaypointOrder(new[] { t0.Index }, OrderType.Move, bx + 300f, by + 80f);
            if ((world.GetQueuedOrders(t0.Index)?.Count ?? 0) != 2)
            {
                Console.WriteLine("FAIL: expected 2 queued waypoints on tank");
                return 1508;
            }
            for (int tick = 0; tick < 360; tick++) world.Step(1f / 30f);
            float distFinal = MathF.Sqrt((world.Store.PosX[t0.Index] - (bx + 300f)) * (world.Store.PosX[t0.Index] - (bx + 300f)) + (world.Store.PosY[t0.Index] - (by + 80f)) * (world.Store.PosY[t0.Index] - (by + 80f)));
            if (distFinal > 80f)
            {
                Console.WriteLine($"FAIL: tank did not complete 3-point waypoint queue (pos=({world.Store.PosX[t0.Index]:0},{world.Store.PosY[t0.Index]:0}), dist={distFinal:0})");
                return 1509;
            }

            // Shift build queue: Build A -> Build B -> Build C
            UnitHandle siteA = world.Economy.TryStartBuild(world, b0, turretDef, bx + 120f, by + 60f, appendQueue: true);
            UnitHandle siteB = world.Economy.TryStartBuild(world, b0, turretDef, bx + 200f, by + 60f, appendQueue: true);
            UnitHandle siteC = world.Economy.TryStartBuild(world, b0, turretDef, bx + 280f, by + 60f, appendQueue: true);
            if (!siteA.IsValid || !siteB.IsValid || !siteC.IsValid)
            {
                Console.WriteLine("FAIL: Shift build queue sites invalid");
                return 1510;
            }
            for (int tick = 0; tick < 600; tick++) world.Step(1f / 30f);
            if ((world.Store.Flags[siteA.Index] & UnitFlags.UnderConstruction) != 0 ||
                (world.Store.Flags[siteB.Index] & UnitFlags.UnderConstruction) != 0 ||
                (world.Store.Flags[siteC.Index] & UnitFlags.UnderConstruction) != 0)
            {
                Console.WriteLine("FAIL: builder did not complete Shift build queue A->B->C");
                return 1511;
            }

            // Cancel under-construction building: ~85% * (1 - progress) refund
            UnitHandle cancelSite = world.Economy.TryStartBuild(world, b0, turretDef, bx + 360f, by + 60f, appendQueue: false);
            world.Store.BuildProgress[cancelSite.Index] = 0.5f;
            double preCred = world.Economy.GetTeam(0).Credits;
            if (!world.Economy.TryCancelBuilding(world, reg, cancelSite))
            {
                Console.WriteLine("FAIL: TryCancelBuilding returned false");
                return 1512;
            }
            double expectedRefund = Math.Round(turretDef.Core.Price * 0.85 * 0.5);
            double gotRefund = world.Economy.GetTeam(0).Credits - preCred;
            if (Math.Abs(gotRefund - expectedRefund) > 1.0)
            {
                Console.WriteLine($"FAIL: Cancel build refund expected {expectedRefund}, got {gotRefund}");
                return 1513;
            }

            // Tree destruction by explosion + experimental crush
            int treeTx = -1, treeTy = -1;
            for (int y = 2; y < map.Height - 2 && treeTx < 0; y++)
                for (int x = 2; x < map.Width - 2; x++)
                    if ((map.GetTerrainFlags(x, y) & TileTerrainFlags.Tree) != 0) { treeTx = x; treeTy = y; break; }
            if (treeTx >= 0)
            {
                float twx = world.Pathing.TileToWorldCenterX(treeTx);
                float twy = world.Pathing.TileToWorldCenterY(treeTy);
                int cleared = world.Economy.DamageTreesInRadius(world, twx, twy, 32f, 200f);
                if (cleared < 1 || (map.GetTerrainFlags(treeTx, treeTy) & TileTerrainFlags.Tree) != 0)
                {
                    Console.WriteLine("FAIL: explosion tree destruction failed");
                    return 1514;
                }
            }

            // Experimental unit crushes trees on contact
            int treeTx2 = -1, treeTy2 = -1;
            for (int y = 2; y < map.Height - 2 && treeTx2 < 0; y++)
                for (int x = 2; x < map.Width - 2; x++)
                    if ((map.GetTerrainFlags(x, y) & TileTerrainFlags.Tree) != 0) { treeTx2 = x; treeTy2 = y; break; }
            if (treeTx2 >= 0)
            {
                float twx2 = world.Pathing.TileToWorldCenterX(treeTx2);
                float twy2 = world.Pathing.TileToWorldCenterY(treeTy2);
                UnitHandle expH = world.SpawnUnitByDef(expTankDef, twx2, twy2, 0, builtInstant: true);
                world.Store.Flags[expH.Index] |= UnitFlags.Experimental;
                world.Economy.CrushTreesNearUnit(world, expH.Index);
                if ((map.GetTerrainFlags(treeTx2, treeTy2) & TileTerrainFlags.Tree) != 0)
                {
                    Console.WriteLine("FAIL: experimental unit did not crush tree");
                    return 1514;
                }
            }

            // Idle builder auto-work (finishes nearby incomplete building automatically)
            UnitHandle idleB = world.SpawnUnitByDef(vanillaBuilder, bx + 420f, by + 60f, 0, builtInstant: true);
            UnitHandle orphanSite = world.Economy.SpawnFromDef(world, turretDef, bx + 460f, by + 60f, 0, builtInstant: false);
            for (int tick = 0; tick < 180; tick++) world.Step(1f / 30f);
            if ((world.Store.Flags[orphanSite.Index] & UnitFlags.UnderConstruction) != 0)
            {
                Console.WriteLine($"FAIL: idle builder did not auto-complete nearby site (idleB={idleB.IsValid})");
                return 1515;
            }

            // Skirmish last-team-standing Victory + Surrender + MapPing + Leaderboard
            UnitHandle enemyUnit = world.SpawnUnitByDef(tankDef, 1200f, 1200f, 2, builtInstant: true);
            world.SurrenderTeam(2);
            for (int tick = 0; tick < 35; tick++) world.Step(1f / 30f);
            if (!world.Economy.GetTeam(2).Defeated || world.Triggers.Outcome != MatchOutcome.Victory)
            {
                Console.WriteLine($"FAIL: expected Team 2 Defeated and Victory, got defeated={world.Economy.GetTeam(2).Defeated}, outcome={world.Triggers.Outcome}, enemyAlive={world.Store.IsAlive(enemyUnit)}");
                return 1516;
            }

            AcReplayLog.ApplyCommand(world, reg, new ReplayCommand(world.TickNumber + 1, ReplayCommandKind.MapPing, 0, 500f, 500f, Array.Empty<int>(), BoolArg: true));
            if (world.Triggers.RecentPings.Count == 0 || world.Triggers.RecentPings[^1].Kind != "ping_ally")
            {
                Console.WriteLine("FAIL: MapPing replay command failed");
                return 1517;
            }

            RwLeaderboardStore.Record(new LeaderboardScoreEntry("Crossing Large", "Victory", 120, 10, 5, 4, 0, "2026-11-28"));
            if (RwLeaderboardStore.Load().Count == 0)
            {
                Console.WriteLine("FAIL: RwLeaderboardStore roundtrip failed");
                return 1518;
            }

            Console.WriteLine("Phase 15 PASS: Shift queues, Cancel 85%, Trees, Auto-work, SmartBox, Double/Triple click, Victory/Surrender/Ping, Keybinds, Leaderboard, Log & Steam fallback OK.");
            return 0;
        }
        finally
        {
            AcUserPaths.ResetToDefault();
            try { if (Directory.Exists(tempUserDir)) Directory.Delete(tempUserDir, recursive: true); } catch { }
        }
    }
}
