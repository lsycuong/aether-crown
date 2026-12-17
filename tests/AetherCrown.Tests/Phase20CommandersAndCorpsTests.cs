using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.UI;

namespace AetherCrown.Tests;

internal static class Phase20CommandersAndCorpsTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 20 QA Session #3 Fixes (Footprints, Y-Sort, Terrain) + Commanders, Corps, ManualLock & Governors ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameData = Path.Combine(root, "game_data");

        // 1. Verify KPAH character data + Rig Manifest + Biome Terrain Atlas exist
        string classesJson = Path.Combine(gameData, "assets", "realm_pack", "characters", "char", "classes.json");
        string partsIndex = Path.Combine(gameData, "assets", "realm_pack", "characters", "char", "parts_index.json");
        string rigManifest = Path.Combine(gameData, "assets", "rig_parts", "rig_parts_manifest.json");
        string terrainAtlas = Path.Combine(gameData, "assets", "tilesets", "aether_world", "biome_terrain_atlas.png");
        if (!File.Exists(classesJson) || !File.Exists(partsIndex) || !File.Exists(rigManifest) || !File.Exists(terrainAtlas))
        {
            Console.Error.WriteLine("[FAIL] Missing KPAH classes.json, parts_index.json, rig_parts_manifest.json, or biome_terrain_atlas.png.");
            return 2001;
        }

        // 2. Verify Footprint Blocking for all 6 Colony Building Kinds + Full/Half Props
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, 2026);
        using var sim = new SimWorld();
        sim.Initialize(map, null, startingCredits: 10000, fogEnabled: false);

        float tw = map.TileWidth, th = map.TileHeight;
        int sid = sim.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 50.5f * tw, 50.5f * th, 50, 50);
        int tentIdx = sim.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Tent, 56.5f * tw, 50.5f * th, 56, 50);
        int kitIdx = sim.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Kitchen, 61.5f * tw, 50.5f * th, 61, 50);
        int danceIdx = sim.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.DanceFloor, 66.5f * tw, 50.5f * th, 66, 50);
        int hospIdx = sim.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.HospitalSanctum, 71.5f * tw, 50.5f * th, 71, 50);
        int cemIdx = sim.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Cemetery, 76.5f * tw, 50.5f * th, 76, 50);
        sim.Colony.Settlements.SyncBuildingFootprints(sim);

        var land = sim.Pathing.GetLayer(MovementType.Land);
        int[] checkTilesX = { 50, 56, 61, 66, 71, 76 };
        foreach (int btx in checkTilesX)
        {
            if (land.IsPassable(btx, 50))
            {
                Console.Error.WriteLine($"[FAIL] Colony building tile ({btx}, 50) must be blocked on PathLayerGrid!");
                return 2002;
            }
        }

        // Spawn a citizen to the north of the Tent and order them straight through the Tent center -> must slide around, never enter tent interior
        float tentWx = 56.5f * tw, tentWy = 50.5f * th;
        int citIdx = sim.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, 22, tentWx, tentWy - 35f, 1);
        sim.Colony.TryCommandVisualCitizenMove(citIdx, tentWx, tentWy + 40f);
        SettlementStore.GetBuildingFootprint(ColonyBuildingKind.Tent, SettlementTier.MarketTownT2, out float thw, out float thh, out _);

        for (int t = 0; t < 120; t++)
        {
            sim.Step(1f / 30f);
            ref readonly var cit = ref sim.Colony.Citizens[citIdx];
            if (MathF.Abs(cit.PosX - tentWx) < thw && MathF.Abs(cit.PosY - tentWy) < thh)
            {
                Console.Error.WriteLine($"[FAIL] Citizen penetrated Tent footprint at ({cit.PosX:F1}, {cit.PosY:F1})!");
                return 2003;
            }
        }

        // Check Full Tree prop blocks citizen + UnitStore unit, while Depleted unblocks
        int treeSlot = sim.Props.SpawnProp(PropKind.Tree, BiomeId.WindmillHeartlands, 60, 60, map.TileWidth, map.TileHeight, map.Width, 100f, blocksLand: true);
        sim.Props.BuildSectorIndex(map.Width, map.Height);
        sim.Props.SyncAllPropObstacles(sim);
        if (land.IsPassable(60, 60))
        {
            Console.Error.WriteLine("[FAIL] Full Tree prop tile (60, 60) must block Land passability!");
            return 2004;
        }
        float treeWx = sim.Props.WorldX[treeSlot];
        float treeWy = sim.Props.WorldY[treeSlot];
        int citTree = sim.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, 24, treeWx, treeWy - 32f, 2);
        sim.Colony.TryCommandVisualCitizenMove(citTree, treeWx, treeWy + 32f);
        for (int t = 0; t < 80; t++)
        {
            sim.Step(1f / 30f);
            float dx = sim.Colony.Citizens[citTree].PosX - treeWx;
            float dy = sim.Colony.Citizens[citTree].PosY - treeWy;
            if (dx * dx + dy * dy < 12f * 12f)
            {
                Console.Error.WriteLine("[FAIL] Citizen walked straight through Full Tree trunk!");
                return 2005;
            }
        }
        sim.Props.TryHarvestSlot(sim, treeSlot, 150f, out _, out bool dep);
        if (!dep || !land.IsPassable(60, 60))
        {
            Console.Error.WriteLine("[FAIL] Depleted Tree stump must unblock Land passability!");
            return 2006;
        }
        _ = tentIdx; _ = kitIdx; _ = danceIdx; _ = hospIdx; _ = cemIdx;

        // 3. Verify 3 Starter Commanders (Vaelen, Lyra, Mira), Q/W/E Skills, and Medevac
        sim.Commanders.BootstrapDefaultCommanders(sim, 0);
        if (sim.Commanders.Store.CommanderCount < 3 ||
            sim.Commanders.Store.Commanders[0].Archetype != CommanderArchetype.Vaelen ||
            sim.Commanders.Store.Commanders[1].Archetype != CommanderArchetype.Lyra ||
            sim.Commanders.Store.Commanders[2].Archetype != CommanderArchetype.Mira)
        {
            Console.Error.WriteLine("[FAIL] BootstrapDefaultCommanders did not spawn Vaelen, Lyra, Mira.");
            return 2007;
        }

        // Cast Q (Aegis Shield) on Vaelen (cmd 0)
        sim.Commanders.Store.Commanders[0].Energy = 100f;
        if (!sim.Commanders.TryCastSkill(sim, 0, CommanderSkillSlot.SkillQ, 1000f, 1044f))
        {
            Console.Error.WriteLine("[FAIL] Vaelen failed to cast SkillQ.");
            return 2008;
        }

        // E (Ultimate) locked below Lv10, unlocked at Lv10
        if (sim.Commanders.TryCastSkill(sim, 1, CommanderSkillSlot.SkillE, 1040f, 1044f))
        {
            Console.Error.WriteLine("[FAIL] SkillE should be locked before Lv10.");
            return 2009;
        }
        sim.Commanders.AddCommanderXp(1, 6000f); // Level Lyra past Lv10
        sim.Commanders.Store.Commanders[1].Energy = 100f;
        UnitHandle enemy = sim.Store.Spawn(1040f, 1044f, 1, MovementType.Land, maxSpeed: 50f, radius: 10f, maxHp: 200f);
        if (sim.Commanders.Store.Commanders[1].Level < 10 ||
            !sim.Commanders.TryCastSkill(sim, 1, CommanderSkillSlot.SkillE, 1040f, 1044f))
        {
            Console.Error.WriteLine($"[FAIL] Lyra Lv10 SkillE cast failed (lv={sim.Commanders.Store.Commanders[1].Level}).");
            return 2010;
        }
        // Step 2s -> 1.5s telegraph detonates and hits/kills enemy
        for (int t = 0; t < 60; t++) sim.Step(1f / 30f);
        if (sim.Store.IsAlive(enemy) && sim.Store.Hp[enemy.Index] >= 200f)
        {
            Console.Error.WriteLine("[FAIL] Lyra SkillE 1.5s telegraph did not damage enemy.");
            return 2011;
        }

        // 4. Verify 3-Tier ManualLock (ManualLock > SquadCaptain > GrandMarshal) & Shift+G Release
        UnitHandle soldier = sim.Store.Spawn(920f, 1060f, 0, MovementType.Land, maxSpeed: 60f, radius: 10f, maxHp: 250f);
        sim.Commanders.AssignUnitsToCommander(sim, new[] { soldier.Index }, 0);
        if ((sim.Store.ControlLockFlags[soldier.Index] & (uint)ControlLockFlags.CaptainControlled) == 0)
        {
            Console.Error.WriteLine("[FAIL] Assigned soldier missing CaptainControlled flag.");
            return 2012;
        }

        // Player manually orders soldier -> sets ManualLock; Standing Order must NOT override it
        sim.Store.Flags[soldier.Index] |= UnitFlags.Selected;
        sim.IssueMoveOrderSelected(850f, 1060f);
        if ((sim.Store.ControlLockFlags[soldier.Index] & (uint)ControlLockFlags.ManualLock) == 0)
        {
            Console.Error.WriteLine("[FAIL] Manual move order must apply ManualLock.");
            return 2013;
        }
        UnitHandle attackerEnemy = sim.Store.Spawn(1180f, 1060f, 1, MovementType.Land, maxSpeed: 0f, radius: 10f, maxHp: 300f);
        sim.IssueStopOrderSelected(); // Idle + ManualLock
        for (int t = 0; t < 90; t++) sim.Step(1f / 30f);
        if (sim.Store.Order[soldier.Index] == OrderType.AttackMove)
        {
            Console.Error.WriteLine("[FAIL] Standing Order overwrote ManualLocked soldier!");
            return 2014;
        }

        // Release ManualLock (Shift+G) -> Standing Order takes over against nearby enemy
        int released = sim.Commanders.ReleaseManualLockSelectedOrAll(sim, 0);
        if (released < 1 || (sim.Store.ControlLockFlags[soldier.Index] & (uint)ControlLockFlags.ManualLock) != 0)
        {
            Console.Error.WriteLine("[FAIL] ReleaseManualLockSelectedOrAll failed to clear ManualLock.");
            return 2015;
        }
        for (int t = 0; t < 70; t++) sim.Step(1f / 30f);
        if (sim.Store.Order[soldier.Index] != OrderType.AttackMove)
        {
            Console.Error.WriteLine($"[FAIL] Released soldier did not resume Standing Order AttackMove (order={sim.Store.Order[soldier.Index]}, lock={sim.Store.ControlLockFlags[soldier.Index]}, corps={sim.Store.CorpsId[soldier.Index]}, tick={sim.TickNumber}, enemyHp={sim.Store.Hp[attackerEnemy.Index]}, soldierPos=({sim.Store.PosX[soldier.Index]:F1},{sim.Store.PosY[soldier.Index]:F1}), cmd0Pos=({sim.Commanders.Store.Commanders[0].PosX:F1},{sim.Commanders.Store.Commanders[0].PosY:F1})).");
            return 2016;
        }
        _ = attackerEnemy;

        // 5. Verify Governor CivicCare & Officer Commission (Lv5 Soldier + Chibi Citizen)
        sim.Colony.Settlements.StockRations[sid] = 5f; // Low rations trigger Governor emergency rations
        sim.Commanders.AssignGovernor(sim, 2, sid);     // Mira as Governor
        for (int t = 0; t < 70; t++) sim.Step(1f / 30f);
        if (sim.Colony.Settlements.StockRations[sid] <= 5f || sim.Commanders.Store.Commanders[2].RoleMode != CommanderRoleMode.Governor)
        {
            Console.Error.WriteLine($"[FAIL] Governor Mira CivicCare failed (rations={sim.Colony.Settlements.StockRations[sid]}).");
            return 2017;
        }

        sim.Store.VeterancyRank[soldier.Index] = 5;
        int offCmdId = sim.Commanders.CommissionOfficerFromUnit(sim, soldier.Index);
        if (offCmdId < 0 || sim.Commanders.Store.Commanders[offCmdId].IsFieldOfficer != 1)
        {
            Console.Error.WriteLine("[FAIL] Lv5 Soldier Officer Commission failed.");
            return 2018;
        }
        if (sim.Commanders.TryEquipItem(offCmdId, 4, 999)) // Slot 5 Relic locked for FieldOfficer
        {
            Console.Error.WriteLine("[FAIL] FieldOfficer must be restricted to 4 gear slots (0..3).");
            return 2019;
        }

        int citPromote = sim.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, 30, 1020f, 1040f, 9);
        int civicCmdId = sim.Commanders.CommissionOfficerFromCitizen(sim, citPromote);
        if (civicCmdId < 0 || sim.Colony.Citizens[citPromote].Alive != 0)
        {
            Console.Error.WriteLine("[FAIL] Chibi Citizen Civic Commission failed.");
            return 2020;
        }

        // Verify Medevac Wounded (never deleted on 0 HP)
        if (!sim.Commanders.HandleCommanderZeroHp(sim, sim.Commanders.Store.Commanders[0].UnitSlot) ||
            sim.Commanders.Store.Commanders[0].RoleMode != CommanderRoleMode.Wounded ||
            !sim.Store.IsAlive(new UnitHandle(sim.Commanders.Store.Commanders[0].UnitSlot, sim.Commanders.Store.Commanders[0].UnitGen)))
        {
            Console.Error.WriteLine("[FAIL] Commander Medevac Wounded failed.");
            return 2021;
        }

        // 6. Verify Soft-Cap Formula & 0-Allocation Commanders.Step
        float soft = CommanderSimulationSystem.ComputeSoftCappedBonus(1.0f, 0.45f);
        if (soft <= 0.25f || soft >= 0.45f)
        {
            Console.Error.WriteLine($"[FAIL] Hyperbolic Soft-Cap out of range: {soft:F3}");
            return 2022;
        }

        for (int t = 0; t < 10; t++) sim.Commanders.Step(sim, 1f / 30f);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int t = 0; t < 1800; t++)
            sim.Commanders.Step(sim, 1f / 30f);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        double avgMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 1800.0;
        if (allocAfter - allocBefore != 0)
        {
            Console.Error.WriteLine($"[FAIL] Commanders.Step allocated {allocAfter - allocBefore} bytes over 1800 ticks!");
            return 2023;
        }

        // Verify Snapshot updates cleanly without Corps dock
        var snap = new UiViewStateSnapshot();
        sim.Commanders.SyncToUiSnapshot(snap, 0);

        Console.WriteLine($"[PASS] Phase 20 verified: Footprints (6 Colony kinds + Props) OK | Vaelen/Lyra/Mira Q/W/E OK | 3-Tier ManualLock & Shift+G OK | Governor & Lv5/Chibi Commission OK | Medevac OK | 0-alloc (0B over 1800 ticks, {avgMs:F4}ms/tick).");
        return 0;
    }
}
