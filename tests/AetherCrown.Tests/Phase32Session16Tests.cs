using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Exploration;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

public static class Phase32Session16Tests
{
    public static int Run()
    {
        Console.WriteLine("[Phase32] Testing 100% Vietnamese Localization, Colony Building Selection/Commands & Production Flow (Session 16)...");

        VerifyLocalizationParityAndVietnamese();
        VerifyColonyBuildingSelectionPlacementAndActions();
        VerifyFactoryProductionWaygateAndTerraSelection();
        VerifyOnboardingTickZeroObjectivesAndSettings();

        Console.WriteLine("[Phase32] PASS: All Session 16 checks passed!");
        return 0;
    }

    private static void VerifyLocalizationParityAndVietnamese()
    {
        string root = FindRepoRoot();
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(root, "game_data"));

        string enJson = vfs.ReadAllText("assets/localization/ac_en.json");
        string viJson = vfs.ReadAllText("assets/localization/ac_vi.json");

        var enDoc = JsonSerializer.Deserialize<Dictionary<string, string>>(enJson) ?? new();
        var viDoc = JsonSerializer.Deserialize<Dictionary<string, string>>(viJson) ?? new();

        Assert(enDoc.Count >= 250, $"ac_en.json should have >= 250 keys (got {enDoc.Count})");
        Assert(viDoc.Count == enDoc.Count, $"ac_vi.json key count ({viDoc.Count}) must equal ac_en.json ({enDoc.Count})");

        foreach (string key in enDoc.Keys)
        {
            Assert(!key.StartsWith("ac.key.", StringComparison.OrdinalIgnoreCase), $"Placeholder key must not exist: {key}");
            Assert(viDoc.TryGetValue(key, out string? viVal) && !string.IsNullOrWhiteSpace(viVal), $"Missing/empty Vietnamese key: {key}");
        }

        var sl = new StringsLoader();
        sl.Load(vfs, "vi");
        Assert(sl.ActiveLocaleCode == "vi", "ActiveLocaleCode should be 'vi'");
        Assert(sl.KeyCount >= 250, $"Loaded VI strings count should be >= 250 (got {sl.KeyCount})");
        Assert(sl.T("menu.new_conquest") != "menu.new_conquest", "Title localization key should resolve");
        Assert(sl.T("colony.bld.0").Contains("Thị Chính", StringComparison.OrdinalIgnoreCase),
            $"Expected Vietnamese SettlementHall name, got '{sl.T("colony.bld.0")}'");
        Assert(sl.Tf("colony.village_name", "Fallback {0}", 2).Contains("2"), "Tf should format arguments cleanly");

        sl.Load(vfs, "en");
        Assert(sl.ActiveLocaleCode == "en", "Switching back to 'en' should work live");
        Assert(sl.T("colony.bld.0").Contains("Town Hall", StringComparison.OrdinalIgnoreCase),
            $"Expected English SettlementHall name, got '{sl.T("colony.bld.0")}'");
    }

    private static void VerifyColonyBuildingSelectionPlacementAndActions()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        RwTmxMap map = OpenWorldGenerator.Generate(96, 96, 16001);
        world.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);

        int sid0 = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 520f, 520f, 26, 26);
        int sid1 = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.FoundryHamlet, 1120f, 520f, 56, 26);
        Assert(sid0 >= 0 && sid1 >= 0, "Should create two friendly settlements");

        SettlementStore ss = world.Colony.Settlements;
        ss.AddBuilding(sid0, ColonyBuildingKind.Kitchen, 520f + 90f, 520f - 40f, 30, 24);
        ss.AddBuilding(sid0, ColonyBuildingKind.Farm4Season, 520f - 90f, 520f - 40f, 21, 24);
        ss.StockAlloy[sid0] = 5000f;
        ss.StockRations[sid0] = 1200f;

        // Verify clicking Town Hall & starter Kitchen/Farm/Tent hits correct building indices
        int hallIdx = -1, kitchenIdx = -1;
        for (int i = 0; i < ss.BuildingCount; i++)
        {
            ref readonly var b = ref ss.Buildings[i];
            if (b.Active == 0 || b.SettlementId != sid0) continue;
            if (b.Kind == ColonyBuildingKind.SettlementHall) hallIdx = i;
            if (b.Kind == ColonyBuildingKind.Kitchen) kitchenIdx = i;
        }
        Assert(hallIdx >= 0 && kitchenIdx >= 0, "Settlement #0 should spawn Town Hall and Kitchen");

        ref readonly var hall = ref ss.Buildings[hallIdx];
        Assert(ss.FindColonyBuildingAtWorldPoint(hall.PosX + 4f, hall.PosY - 4f, restrictTeamId: 0) == hallIdx,
            "LMB near Town Hall should select Town Hall");
        Assert(ss.FindColonyBuildingAtWorldPoint(hall.PosX, hall.PosY, restrictTeamId: 1) < 0,
            "Enemy team filter should not select team 0 Town Hall");

        ref readonly var kit = ref ss.Buildings[kitchenIdx];
        Assert(ss.FindColonyBuildingAtWorldPoint(kit.PosX, kit.PosY, restrictTeamId: 0) == kitchenIdx,
            "LMB near Kitchen should select Kitchen");

        // Place new Tent & DanceFloor via mouse world placement
        float tentX = hall.PosX + 95f, tentY = hall.PosY + 40f;
        Assert(world.Colony.CanPlaceColonyBuildingAtWorld(world, sid0, ColonyBuildingKind.Tent, tentX, tentY),
            "Should allow placing Tent within village build radius");
        int tentIdx = world.Colony.TryConstructColonyBuildingAtWorld(world, sid0, ColonyBuildingKind.Tent, tentX, tentY);
        Assert(tentIdx >= 0, "TryConstructColonyBuildingAtWorld should build Tent");
        Assert(ss.FindColonyBuildingAtWorldPoint(tentX, tentY, restrictTeamId: 0) == tentIdx,
            "Newly built Tent must immediately be clickable");

        float danceX = hall.PosX - 95f, danceY = hall.PosY + 40f;
        int danceIdx = world.Colony.TryConstructColonyBuildingAtWorld(world, sid0, ColonyBuildingKind.DanceFloor, danceX, danceY);
        Assert(danceIdx >= 0, "TryConstructColonyBuildingAtWorld should build DanceFloor");

        // Kitchen Meal Mode, Pump Rations, Upgrade, Festival, Convoy, Governor commands
        Assert(world.Colony.SetKitchenMealMode(sid0, 2) && ss.KitchenMealMode[sid0] == 2, "Meal mode should switch to Feast (2)");
        Assert(world.Colony.SetKitchenMealMode(sid0, 0) && ss.KitchenMealMode[sid0] == 0, "Meal mode should switch to Frugal (0)");
        Assert(world.Colony.TryPumpEmergencyRations(world, sid0), "Pump emergency rations should succeed");
        Assert(world.Colony.TryHoldFestival(world, sid0), "Hold Festival should succeed with DanceFloor built");
        Assert(world.Colony.TryUpgradeSettlement(world, sid0) && ss.Tier[sid0] == SettlementTier.MarketTownT2,
            "Settlement #0 should upgrade from HamletT1 to MarketTownT2");

        int routeIdx = world.Colony.CreateSupplyRoute(0, sid0, sid1, ColonyResourceKind.Rations, autoReplace: true);
        Assert(routeIdx >= 0, "CreateSupplyRoute should link Settlement #0 -> #1");

        world.Commanders.BootstrapDefaultCommanders(world, 0);
        int cmdId = -1;
        for (int i = 0; i < world.Commanders.Store.CommanderCount; i++)
            if (world.Commanders.Store.Commanders[i].Active != 0 && world.Commanders.Store.Commanders[i].TeamId == 0) { cmdId = i; break; }
        Assert(cmdId >= 0 && world.Commanders.AssignGovernor(world, cmdId, sid0), "AssignGovernor should appoint Governor to Settlement #0");
    }

    private static void VerifyFactoryProductionWaygateAndTerraSelection()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        RwTmxMap map = OpenWorldGenerator.Generate(96, 96, 16002);
        world.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);

        RwUnitDef? barracksDef = reg.GetUnit("bld_barracks");
        Assert(barracksDef != null && barracksDef.Core.CanBuildUnits.Count > 0, "bld_barracks must expose buildable units");
        UnitHandle barracks = world.SpawnUnitByDef(barracksDef!, 600f, 600f, 0, builtInstant: true);
        Assert(barracks.IsValid, "Should spawn player barracks");

        RwUnitDef? firstUnit = reg.GetUnit(barracksDef!.Core.CanBuildUnits[0]);
        Assert(firstUnit != null, "First buildable unit def must resolve");
        Assert(world.Economy.TryEnqueueProduction(world, barracks, firstUnit!), "SelectionBar production enqueue should succeed");
        Assert(world.Economy.GetQueueCount(barracks.Index) == 1, "Barracks queue count should be 1");
        world.Economy.SetFactoryRally(barracks, 780f, 760f);
        Assert(world.Economy.TryGetFactoryRally(barracks.Index, out float rx, out float ry) && MathF.Abs(rx - 780f) < 1f && MathF.Abs(ry - 760f) < 1f,
            "Factory rally point must be set");

        // Waygate & Terraforming hit-testing + commands
        if (world.Waygates.WaygateCount == 0)
            world.Waygates.Initialize(map, 16002);
        Assert(world.Waygates.WaygateCount > 0, "Should spawn natural waygates");
        ref readonly var g0 = ref world.Waygates.Waygates[0];
        int wgIdx = world.Waygates.FindWaygateAtWorldPoint((g0.TileX + 0.5f) * map.TileWidth, (g0.TileY + 0.5f) * map.TileHeight);
        Assert(wgIdx == 0, "Waygate hit-test should resolve spawned waygate");
        world.InstantBuildEnabled = true;
        if (g0.OwnerFactionId != 0)
            Assert(world.Waygates.TryActivateWaygate(world, wgIdx, 0), "Waygate activation should succeed");
        float fuelBefore = world.Waygates.Waygates[wgIdx].FuelBuffer;
        Assert(world.Waygates.TryRefuelWaygate(world, wgIdx, 0) && world.Waygates.Waygates[wgIdx].FuelBuffer > fuelBefore,
            "Waygate refuel should increase fuel buffer");

        int stIdx = world.Terraforming.TryBuildStructure(world, 0, TerraformKind.TER_12_GeoEngineSpire, 40, 40);
        Assert(stIdx >= 0, "Should spawn GeoEngineSpire structure");
        Assert(world.Terraforming.FindStructureAtWorldPoint(40.5f * map.TileWidth, 40.5f * map.TileHeight, 0) == stIdx,
            "Terraforming hit-test should resolve GeoEngineSpire");
    }

    private static void VerifyOnboardingTickZeroObjectivesAndSettings()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        RwTmxMap map = OpenWorldGenerator.Generate(128, 128, 16016);
        world.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, 0, 16016, spawnRivalSettlement: false);
        world.Ecology.SpawnInitialMapHives(world);
        world.Director.Reset(16016, AetherCrown.SimCore.Campaign.GamePlayMode.OpenConquestSeed);
        world.Director.PlayerTeamId = 0;
        world.Director.InitializeOnboardingOnMatchStart(world);

        // At tick = 0 (00:00), Objective #1 & DSP_65 must be active immediately with zero wait
        Assert(world.Director.ActiveObjectiveStep == 1, $"Expected Objective Step 1 at tick 0, got {world.Director.ActiveObjectiveStep}");
        Assert(world.Director.ObjectiveTargetBldIdx >= 0, "Objective #1 must target Town Hall index");
        Assert(world.Director.PendingDispatchCount > 0 && world.Director.PendingDispatches[0].DispatchCardId == 65,
            "DSP_65 must push immediately at tick=0");

        int sid0 = 0;
        SettlementStore ss = world.Colony.Settlements;
        ss.StockAlloy[sid0] = 5000f;
        ss.StockRations[sid0] = 2000f;

        // Complete Step 1: build 1 Farm + 1 Kitchen
        float hx = ss.PosX[sid0], hy = ss.PosY[sid0];
        static int PlaceNear(SimWorld w, int sid, ColonyBuildingKind kind, float cx, float cy, float prefDx, float prefDy)
        {
            if (w.Colony.TryConstructColonyBuildingAtWorld(w, sid, kind, cx + prefDx, cy + prefDy) is int ok && ok >= 0) return ok;
            for (int r = 96; r <= 240; r += 36)
                for (int a = 0; a < 12; a++)
                {
                    float ang = a * (MathF.PI * 2f / 12f);
                    int idx = w.Colony.TryConstructColonyBuildingAtWorld(w, sid, kind, cx + MathF.Cos(ang) * r, cy + MathF.Sin(ang) * r);
                    if (idx >= 0) return idx;
                }
            return -1;
        }
        Assert(PlaceNear(world, sid0, ColonyBuildingKind.Farm4Season, hx, hy, 140f, -140f) >= 0, "Place Farm");
        Assert(PlaceNear(world, sid0, ColonyBuildingKind.Kitchen, hx, hy, -140f, 140f) >= 0, "Place Kitchen");
        world.Director.EvaluateActiveObjective(world);
        Assert(world.Director.ActiveObjectiveStep == 2, $"Expected Objective Step 2 after Farm+Kitchen, got {world.Director.ActiveObjectiveStep}");

        // Complete Step 2: build 1 DanceFloor + Hold Festival
        Assert(PlaceNear(world, sid0, ColonyBuildingKind.DanceFloor, hx, hy, 140f, 140f) >= 0, "Place DanceFloor");
        Assert(world.Colony.TryHoldFestival(world, sid0), "Hold Festival");
        for (int t = 0; t < 31; t++) world.Step(1f / 30f);
        Assert(world.Director.ActiveObjectiveStep == 3, $"Expected Objective Step 3 after Dance+Festival, got {world.Director.ActiveObjectiveStep}");

        // Complete Step 3: build bld_watchtower + clear 1 hive
        if (reg.GetUnit("bld_watchtower") is { } twrDef)
            world.SpawnUnitByDef(twrDef, hx + 80f, hy - 120f, 0, builtInstant: true);
        if (world.Ecology.HiveCount > 0)
            world.Ecology.Hives[0].Active = 0;
        for (int t = 0; t < 31; t++) world.Step(1f / 30f);
        Assert(world.Director.ActiveObjectiveStep == 4, $"Expected Objective Step 4 after Watchtower+Hive, got {world.Director.ActiveObjectiveStep}");

        // Complete Step 4: Link convoy + Ascend Era II
        world.Director.NotifyPlayerLinkedConvoy(0);
        world.Empire.ForceAdvanceToEra(world, 0, 2);
        for (int t = 0; t < 31; t++) world.Step(1f / 30f);
        Assert(world.Director.ActiveObjectiveStep == 0, $"Expected Objective Step 0 (completed), got {world.Director.ActiveObjectiveStep}");
        Assert(world.Director.Onboarding.UnlockedDrawerMask == 0b11111, "All F6..F10 drawers should be marked unlocked at Era II");

        // Post-onboarding Campaign mode continues cleanly into Chapter steps 5..9 instead of halting
        var campWorld = new SimWorld();
        RwTmxMap campMap = OpenWorldGenerator.Generate(128, 128, 16099);
        campWorld.Initialize(campMap, reg, startingCredits: 50000, fogEnabled: true);
        campWorld.Fog.Mode = FogMode.LosFog;
        campWorld.Colony.BootstrapDefaultColonyWorld(campWorld, 0, 16099, spawnRivalSettlement: false);
        campWorld.Director.Reset(16099, AetherCrown.SimCore.Campaign.GamePlayMode.Campaign5Chapter);
        campWorld.Director.PlayerTeamId = 0;
        campWorld.Director.InitializeOnboardingOnMatchStart(campWorld);
        campWorld.Fog.Step(campWorld, forceRefresh: true);
        int hallTx = campWorld.Pathing.WorldToTileX(campWorld.Colony.Settlements.PosX[0]);
        int hallTy = campWorld.Pathing.WorldToTileY(campWorld.Colony.Settlements.PosY[0]);
        Assert(campWorld.Fog.GetTileState(0, hallTx, hallTy) == FogOfWarSystem.StateVisible,
            "Colony SettlementHall must keep village tiles StateVisible even without nearby UnitStore troops");
        campWorld.Fog.ExploreCircle(0, 10, 10, 4);
        Assert(campWorld.Fog.GetTileState(0, 10, 10) == FogOfWarSystem.StateExplored,
            "ExploreCircle must mark unexplored objective area as StateExplored");

        // Founding a new SettlementHall creates a new connected Settlement outside starter radius (legacy multi-settlement mode)
        campWorld.Colony.SingleMainHallPerTeam = false;
        campWorld.Colony.Settlements.StockAlloy[0] = 5000f;
        int preSetts = campWorld.Colony.Settlements.SettlementCount;
        var landGrid = campWorld.Pathing.GetLayer(MovementType.Building);
        int baseTx = Math.Clamp(hallTx - 30, 12, campMap.Width - 12);
        int baseTy = Math.Clamp(hallTy - 25, 12, campMap.Height - 12);
        AetherCrown.Pathing.PathingWorld.TryFindNearestPassableTile(landGrid, baseTx, baseTy, 32, out int ntx, out int nty);
        float newHx = (ntx + 0.5f) * campMap.TileWidth, newHy = (nty + 0.5f) * campMap.TileHeight;
        int newHallIdx = campWorld.Colony.TryConstructColonyBuildingAtWorld(campWorld, 0, ColonyBuildingKind.SettlementHall, newHx, newHy);
        Assert(newHallIdx >= 0 && campWorld.Colony.Settlements.SettlementCount == preSetts + 1,
            "TryConstructColonyBuildingAtWorld(SettlementHall) should found a new Settlement");

        campWorld.Director.NotifyPlayerBuiltColonyBuilding(0, ColonyBuildingKind.Farm4Season);
        campWorld.Director.NotifyPlayerBuiltColonyBuilding(0, ColonyBuildingKind.Kitchen);
        campWorld.Director.NotifyPlayerBuiltColonyBuilding(0, ColonyBuildingKind.DanceFloor);
        campWorld.Colony.TryHoldFestival(campWorld, 0);
        campWorld.Director.Onboarding.SetFlag(AetherCrown.SimCore.Campaign.OnboardingTutorialFlags.WatchtowerBuilt);
        campWorld.Director.Onboarding.SetFlag(AetherCrown.SimCore.Campaign.OnboardingTutorialFlags.Hive1Cleared);
        campWorld.Director.NotifyPlayerLinkedConvoy(0);
        campWorld.Empire.ForceAdvanceToEra(campWorld, 0, 2);
        campWorld.Director.EvaluateActiveObjective(campWorld);
        Assert(campWorld.Director.ActiveObjectiveStep >= 5 && campWorld.Director.ActiveObjectiveStep <= 9,
            $"Campaign must transition from Step 4 into Chapter step 5..9, got {campWorld.Director.ActiveObjectiveStep}");

        // QuickGuide & GuidedPointer preference fields + pointer/portrait assets
        Assert(vfs.Exists("assets/ui/aether_crown/guide_hand_pointer.png"), "Missing guide_hand_pointer.png");
        Assert(vfs.Exists("assets/realm_pack/characters/char/head/2.png"), "Missing KPAH head avatar 2.png");
        Assert(vfs.Exists("assets/realm_pack/characters/char/ui/sk31.png"), "Missing KPAH skill slot sk31.png");
        var slVi = new StringsLoader();
        slVi.Load(vfs, "vi");
        Assert(slVi.T("npc.step1") != "npc.step1" && slVi.T("ptr.train_troop") != "ptr.train_troop", "NPC & Pointer VI keys must resolve");

        var cfg = new RwGameSettings { SkipQuickGuide = true, ShowGuidedPointer = false };
        cfg.SaveToUserPaths();
        var reloaded = RwGameSettings.Load(vfs);
        Assert(reloaded.SkipQuickGuide && !reloaded.ShowGuidedPointer, "SkipQuickGuide & ShowGuidedPointer should persist cleanly");
        cfg.SkipQuickGuide = false;
        cfg.ShowGuidedPointer = true;
        cfg.SaveToUserPaths();
    }

    private static RwUnitRegistry BuildTestRegistry(RwAssetVfs vfs)
    {
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        return reg;
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AetherCrown.csproj"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        return Environment.CurrentDirectory;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException($"[Phase32 FAIL] {msg}");
    }
}
