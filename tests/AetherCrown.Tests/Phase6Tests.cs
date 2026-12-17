using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase6Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 6 Tests: Smooth Fog, Ghost Buildings, Full Trigger Engine & Survival ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        var loader = new RwTmxLoader(vfs);

        // 1. Shared Ally Vision + Explored Building Snapshot Memory
        RwTmxMap missionMap = TestCompatMap.Create20TeamMap();
        using var sim = new SimWorld();
        sim.Initialize(missionMap, reg, fogEnabled: true);
        sim.SpawnFromMapSpawns(reg);

        // Put Team 2 into Team 0's alliance -> Team 0 sees Team 2's t1_scout vision
        sim.Economy.GetTeam(2).Alliance = 0;
        UnitHandle allyScout = sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_scout")!, 600f, 600f, teamId: 2);
        UnitHandle seenTurret = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_watchtower")!, 620f, 600f, teamId: 1);
        sim.Fog.Step(sim, forceRefresh: true);

        int tx = sim.Pathing.WorldToTileX(600f);
        int ty = sim.Pathing.WorldToTileY(600f);
        if (sim.Fog.GetTileState(0, tx, ty) != FogOfWarSystem.StateVisible)
        {
            Console.Error.WriteLine("[FAIL] Shared ally vision did not reveal tile for Alliance 0");
            return 1;
        }

        // Despawn scout -> tile decays to Explored (state == 1)
        sim.Economy.OnUnitRemoved(sim, allyScout, reg.GetUnit("t1_scout"));
        sim.Store.Despawn(allyScout);
        sim.Fog.Step(sim, forceRefresh: true);
        if (sim.Fog.GetTileState(0, tx, ty) != FogOfWarSystem.StateExplored)
        {
            Console.Error.WriteLine($"[FAIL] Fog did not decay Visible -> Explored (state={sim.Fog.GetTileState(0, tx, ty)})");
            return 1;
        }

        // Destroy seen enemy turret & build new hidden factory inside Explored fog
        sim.Economy.OnUnitRemoved(sim, seenTurret, reg.GetUnit("bld_watchtower"));
        sim.Store.Despawn(seenTurret);
        UnitHandle secretFactory = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_barracks")!, 580f, 600f, teamId: 1);
        sim.Fog.Step(sim, forceRefresh: true);

        bool hasDestroyedGhost = false, leakedSecretFactory = false;
        foreach (ExploredBuildingSnapshot snap in sim.Fog.GetExploredBuildings(0))
        {
            if (snap.TypeId == reg.GetUnit("bld_watchtower")!.RuntimeTypeId && MathF.Abs(snap.PosX - 620f) < 1f)
                hasDestroyedGhost = true;
            if (snap.TypeId == reg.GetUnit("bld_barracks")!.RuntimeTypeId && MathF.Abs(snap.PosX - 580f) < 1f)
                leakedSecretFactory = true;
        }
        if (!hasDestroyedGhost || leakedSecretFactory)
        {
            Console.Error.WriteLine($"[FAIL] Fog building memory mismatch: ghost={hasDestroyedGhost} leaked={leakedSecretFactory}");
            return 1;
        }

        // Re-scout same area -> destroyed ghost evicted, secret factory captured
        UnitHandle reScout = sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_scout")!, 600f, 600f, teamId: 0);
        sim.Fog.Step(sim, forceRefresh: true);
        bool ghostGone = true, foundFactory = false;
        foreach (ExploredBuildingSnapshot snap in sim.Fog.GetExploredBuildings(0))
        {
            if (snap.TypeId == reg.GetUnit("bld_watchtower")!.RuntimeTypeId && MathF.Abs(snap.PosX - 620f) < 1f)
                ghostGone = false;
            if (snap.TypeId == reg.GetUnit("bld_barracks")!.RuntimeTypeId && MathF.Abs(snap.PosX - 580f) < 1f)
                foundFactory = true;
        }
        if (!ghostGone || !foundFactory)
        {
            Console.Error.WriteLine($"[FAIL] Re-scout snapshot update failed: ghostGone={ghostGone} foundFactory={foundFactory}");
            return 1;
        }
        sim.Economy.OnUnitRemoved(sim, reScout, reg.GetUnit("t1_scout"));
        sim.Store.Despawn(reScout);

        // Verify BasicFog mode does NOT decay Visible -> Explored when scout leaves
        sim.Fog.Mode = FogMode.BasicFog;
        UnitHandle basicScout = sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_scout")!, 900f, 600f, teamId: 0);
        sim.Fog.Step(sim, forceRefresh: true);
        int btx = sim.Pathing.WorldToTileX(900f), bty = sim.Pathing.WorldToTileY(600f);
        sim.Economy.OnUnitRemoved(sim, basicScout, reg.GetUnit("t1_scout"));
        sim.Store.Despawn(basicScout);
        sim.Fog.Step(sim, forceRefresh: true);
        if (sim.Fog.GetTileState(0, btx, bty) != FogOfWarSystem.StateVisible)
        {
            Console.Error.WriteLine($"[FAIL] BasicFog decayed Visible -> {sim.Fog.GetTileState(0, btx, bty)}");
            return 1;
        }
        sim.Fog.Mode = FogMode.LosFog;

        // 2. Synthetic Trigger Engine test: allToActivate, activatedBy, deactivatedBy, repeatDelay/repeatCount, changeCredits, unitRemove, teamTags, moveCamera, globalMessage textColor, requiredObjectives Victory
        if (RunSyntheticTriggerSuite(missionMap, reg) != 0)
            return 1;

        Console.WriteLine($"[PASS] Phase 6 verified: SmoothFog+GhostBuildings, BasicFog, SyntheticTriggers.");
        return 0;
    }

    private static int RunSyntheticTriggerSuite(RwTmxMap templateMap, RwUnitRegistry reg)
    {
        var syn = new RwTmxMap
        {
            FilePath = "synthetic_phase6.tmx",
            Width = 60,
            Height = 60,
            TileWidth = 20,
            TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[60 * 60],
            PassabilityGrid = new byte[60 * 60]
        };
        Array.Fill(syn.PassabilityGrid, (byte)0xFF);

        syn.Objects.Add(new MapObjectData(1, "map_info", "", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["type"] = "mission",
            ["winCondition"] = "requiredObjectives",
            ["loseCondition"] = "none"
        }));
        syn.Objects.Add(new MapObjectData(2, "t0", "team_info", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["team"] = "0",
            ["credits"] = "1000"
        }));
        syn.Objects.Add(new MapObjectData(3, "detectA", "trigger_unitDetect", 80, 80, 120, 120, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "detectA",
            ["team"] = "0",
            ["minUnits"] = "1"
        }));
        syn.Objects.Add(new MapObjectData(4, "tagSet", "event_teamTags", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "tagSet",
            ["team"] = "0",
            ["activatedBy"] = "detectA",
            ["addTeamTags"] = "alpha"
        }));
        syn.Objects.Add(new MapObjectData(5, "tagDetect", "trigger_teamTagDetect", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "tagDetect",
            ["team"] = "0",
            ["teamTag"] = "alpha"
        }));
        // Requires BOTH detectA and tagDetect (`allToActivate`), repeats 3 times with 0.5s interval adding +250 credits
        syn.Objects.Add(new MapObjectData(6, "payRepeat", "event_changeCredits", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "payRepeat",
            ["team"] = "0",
            ["activatedBy"] = "detectA,tagDetect",
            ["allToActivate"] = "true",
            ["add"] = "250",
            ["repeatDelay"] = "0.5s",
            ["repeatCount"] = "2" // initial fire + 2 repeats = 3 fires (+750 credits)
        }));
        syn.Objects.Add(new MapObjectData(7, "remEnemy", "event_unitRemove", 300, 300, 100, 100, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "remEnemy",
            ["team"] = "1",
            ["delay"] = "1s"
        }));
        syn.Objects.Add(new MapObjectData(8, "objWin", "objective", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "objWin",
            ["activatedBy"] = "remEnemy",
            ["text"] = "Clear enemy zone"
        }));
        syn.Objects.Add(new MapObjectData(9, "camPan", "moveCamera", 450, 520, 40, 40, "Triggers", new Dictionary<string, string>
        {
            ["id"] = "camPan",
            ["globalMessage"] = "Pan alert!",
            ["globalMessage_textColor"] = "#FF3344",
            ["globalMessage_delayPerChar"] = "slow"
        }));

        using var sim = new SimWorld();
        sim.Initialize(syn, reg, startingCredits: 1000, fogEnabled: false);
        sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_knight")!, 120f, 120f, teamId: 0);
        UnitHandle enemy = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_knight")!, 340f, 340f, teamId: 1);

        const float dt = 1f / 30f;
        for (int i = 0; i < 120; i++) // 4 seconds
            sim.Step(dt);

        if (sim.Triggers.ConsumeCameraPan() is not { } pan || MathF.Abs(pan.WorldX - 470f) > 1f ||
            sim.Triggers.GlobalBanners.Count == 0 || sim.Triggers.GlobalBanners[^1].ColorHex != "#FF3344")
        {
            Console.Error.WriteLine("[FAIL] moveCamera pan or colored globalMessage failed");
            return 1;
        }

        if (sim.Store.IsAlive(enemy))
        {
            Console.Error.WriteLine("[FAIL] event_unitRemove did not despawn enemy unit");
            return 1;
        }
        if (Math.Abs(sim.Economy.GetTeam(0).Credits - 1750.0) > 0.1)
        {
            Console.Error.WriteLine($"[FAIL] allToActivate + repeatCount/repeatDelay changeCredits expected 1750, got {sim.Economy.GetTeam(0).Credits}");
            return 1;
        }
        if (sim.Triggers.Outcome != MatchOutcome.Victory)
        {
            Console.Error.WriteLine($"[FAIL] requiredObjectives winCondition expected Victory, got {sim.Triggers.Outcome}");
            return 1;
        }

        // Verify scripted survivalWaves parser (+!pause / +1 wave)
        syn.Objects[0] = new MapObjectData(1, "map_info", "", 0, 0, 20, 20, "Triggers", new Dictionary<string, string>
        {
            ["type"] = "survival",
            ["winCondition"] = "none",
            ["loseCondition"] = "none",
            ["survivalWaves"] = "+0:02 Scouts - 2 t1_spear\n+0:03 Finish [win] - 1 hum_knight"
        });
        syn.Objects.Add(new MapObjectData(9, "ap", "attack_point", 400, 400, 20, 20, "Triggers", new Dictionary<string, string>()));
        sim.Initialize(syn, reg, fogEnabled: false);
        for (int i = 0; i < 180; i++) sim.Step(dt); // 6s -> wave 1 at 2s, wave 2 [win] at 5s
        if (sim.Triggers.SurvivalWave < 2 || sim.Triggers.Outcome != MatchOutcome.Victory)
        {
            Console.Error.WriteLine($"[FAIL] scripted survivalWaves failed: wave={sim.Triggers.SurvivalWave} outcome={sim.Triggers.Outcome}");
            return 1;
        }
        return 0;
    }
}
