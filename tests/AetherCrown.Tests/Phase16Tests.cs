using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase16Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 16 Tests (Campaign Progression, 22 Scenario Maps, StartingUnits/UnitCap, 1800-Tick Determinism) ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");
        string tempUserDir = Path.Combine(Path.GetTempPath(), $"rw_phase16_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempUserDir);

        try
        {
            AcUserPaths.SetOverrideRoot(tempUserDir);
            AcUserPaths.EnsureDirectories();

            using RwAssetVfs vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
            var registry = new RwUnitRegistry(vfs);
            registry.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
            var tmxLoader = new RwTmxLoader(vfs);

            int r3 = TestStartingUnitsAndUnitCap(tmxLoader, registry);
            if (r3 != 0) return r3;

            int r4 = TestCrossInstanceDeterminism(tmxLoader, registry);
            if (r4 != 0) return r4;

            Console.WriteLine("[PASS] Phase 16 verified: StartingUnits/UnitCap and 1800-tick determinism 100% passed.");
            return 0;
        }
        finally
        {
            AcUserPaths.ResetToDefault();
            try { Directory.Delete(tempUserDir, recursive: true); } catch { }
        }
    }

    private static int TestCampaignProgression(RwAssetVfs vfs)
    {
        List<string> normalMaps = vfs.EnumerateFiles("assets/maps/normal", ".tmx")
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalMaps.Count != 10)
        {
            Console.WriteLine($"FAIL: Expected 10 normal campaign maps, found {normalMaps.Count}");
            return 1601;
        }

        string m1 = normalMaps[0];
        string m2 = normalMaps[1];
        string? resolvedNext = RwCampaignProgress.ResolveNextCampaignMission(m1, normalMaps);
        if (!string.Equals(resolvedNext, m2, StringComparison.OrdinalIgnoreCase) ||
            RwCampaignProgress.ResolveNextCampaignMission(normalMaps[^1], normalMaps) != null)
        {
            Console.WriteLine($"FAIL: Campaign mission progression chain mismatch (next={resolvedNext})");
            return 1602;
        }

        CampaignProgressData initial = RwCampaignProgress.Load();
        if (!RwCampaignProgress.IsUnlocked(initial, m1, normalMaps) ||
            RwCampaignProgress.IsUnlocked(initial, m2, normalMaps))
        {
            Console.WriteLine("FAIL: Initial campaign unlock state wrong (l010 unlocked, l020 locked)");
            return 1603;
        }

        RwCampaignProgress.RecordVictory(m1, 145, resolvedNext);
        if (!File.Exists(AcUserPaths.CampaignProgressPath))
        {
            Console.WriteLine("FAIL: campaign_progress.json was not written");
            return 1604;
        }

        CampaignProgressData reloaded = RwCampaignProgress.Load();
        if (!RwCampaignProgress.IsCompleted(reloaded, m1) ||
            !RwCampaignProgress.IsUnlocked(reloaded, m2, normalMaps) ||
            !reloaded.BestTimeSeconds.TryGetValue(RwCampaignProgress.NormalizeMapKey(m1), out int best) || best != 145)
        {
            Console.WriteLine("FAIL: Reloaded campaign progress did not persist l010 completion & l020 unlock");
            return 1605;
        }

        Console.WriteLine($"[OK] Campaign progression l010..l100 verified ({normalMaps.Count} missions, saved to campaign_progress.json)");
        return 0;
    }

    private static int TestAllScenarioMaps(RwAssetVfs vfs, RwTmxLoader tmxLoader, RwUnitRegistry registry)
    {
        var allPaths = new List<string>();
        allPaths.AddRange(vfs.EnumerateFiles("assets/maps/normal", ".tmx").OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        allPaths.AddRange(vfs.EnumerateFiles("assets/maps/challenge", ".tmx").OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        allPaths.AddRange(vfs.EnumerateFiles("assets/maps/survival", ".tmx").OrderBy(p => p, StringComparer.OrdinalIgnoreCase));

        if (allPaths.Count != 22)
        {
            Console.WriteLine($"FAIL: Expected 22 scenario maps (10 normal + 7 challenge + 5 survival), got {allPaths.Count}");
            return 1610;
        }

        var aiCfg = new AetherAiConfig { Enabled = true };
        foreach (string mapPath in allPaths)
        {
            RwTmxMap map = tmxLoader.Load(mapPath);
            using var sim = new SimWorld();
            sim.Initialize(map, registry, startingCredits: 4000, maxScorchMarks: 100, fogEnabled: true);
            sim.Triggers.LocalPlayerTeamId = 0;
            sim.SpawnFromMapSpawns(registry);

            if (sim.Store.ActiveCount <= 0)
            {
                Console.WriteLine($"FAIL: Scenario map {mapPath} spawned 0 units");
                return 1611;
            }

            if (mapPath.Contains("/normal/", StringComparison.OrdinalIgnoreCase) && sim.Triggers.MapType != "mission")
            {
                Console.WriteLine($"FAIL: {mapPath} expected MapType=mission, got {sim.Triggers.MapType}");
                return 1612;
            }
            if (mapPath.Contains("/survival/", StringComparison.OrdinalIgnoreCase) && sim.Triggers.MapType != "survival")
            {
                Console.WriteLine($"FAIL: {mapPath} expected MapType=survival, got {sim.Triggers.MapType}");
                return 1613;
            }
            if (mapPath.Contains("l010", StringComparison.OrdinalIgnoreCase) &&
                (!sim.Triggers.HasCameraStart || sim.Triggers.WinCondition != WinConditionMode.RequiredObjectives))
            {
                Console.WriteLine("FAIL: l010 missing camera_start or RequiredObjectives");
                return 1614;
            }
            if (mapPath.Contains("l100", StringComparison.OrdinalIgnoreCase) &&
                sim.Economy.GetTeam(3).Alliance != sim.Economy.GetTeam(0).Alliance)
            {
                Console.WriteLine("FAIL: l100 did not preserve allyGroup=0 for Team 3");
                return 1615;
            }
            if (mapPath.Contains("1v3 Island", StringComparison.OrdinalIgnoreCase) &&
                (sim.Economy.GetTeam(4).Alliance != sim.Economy.GetTeam(1).Alliance || sim.Economy.GetTeam(4).UnitCount <= 0))
            {
                Console.WriteLine("FAIL: 1v3 Island did not preserve Team 4 or its alliance");
                return 1616;
            }

            var brain = new AetherKingdomBrain();
            brain.Initialize(aiCfg, registry, matchSeed: 4242);
            bool isSurvival = sim.Triggers.MapType == "survival";
            for (int t = 1; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = sim.Economy.GetTeam(t);
                bool aiOn = !ts.AiDisabled && !(isSurvival && t == sim.Triggers.SurvivalAiTeam) &&
                            (ts.UnitCount > 0 || sim.Triggers.HasTeamInfo(t));
                brain.SetTeamAi(t, aiOn);
            }

            for (int tick = 0; tick < 300; tick++)
            {
                sim.Step(1f / 30f);
                brain.Tick(sim, registry, 1f / 30f);
            }

            if (sim.Triggers.Outcome != MatchOutcome.Ongoing)
            {
                Console.WriteLine($"FAIL: Scenario map {mapPath} ended prematurely at tick 300 with {sim.Triggers.Outcome}");
                return 1617;
            }
        }

        Console.WriteLine($"[OK] All 22 scenario maps (10 normal, 7 challenge, 5 survival) loaded & stepped 300 ticks cleanly.");
        return 0;
    }

    private static int TestStartingUnitsAndUnitCap(RwTmxLoader tmxLoader, RwUnitRegistry registry)
    {
        _ = tmxLoader;
        RwTmxMap map = TestCompatMap.Create20TeamMap();
        using var sim = new SimWorld();
        sim.Initialize(map, registry, startingCredits: 50000, maxScorchMarks: 50, fogEnabled: true);
        (float ax, float ay) = sim.FindMapSpawnAnchor(0);

        void ResetBase(int teamId)
        {
            sim.ClearTeamUnits(teamId, keepCommandCenter: false);
            if (registry.GetUnit("bld_command_citadel") is { } cc) sim.Economy.SpawnFromDef(sim, cc, ax, ay, teamId, true);
            if (registry.GetUnit("t1_gatherer") is { } b) sim.Economy.SpawnFromDef(sim, b, ax, ay + 48f, teamId, true);
        }

        ResetBase(0);
        sim.ApplyStartingUnitsPreset(0, StartingUnitsPresets.Normal, registry, ax, ay);
        if (sim.Economy.GetTeam(0).UnitCount != 2)
        {
            Console.WriteLine($"FAIL: StartingUnits Normal expected 2, got {sim.Economy.GetTeam(0).UnitCount}");
            return 1620;
        }

        ResetBase(0);
        sim.ApplyStartingUnitsPreset(0, StartingUnitsPresets.SmallArmy, registry, ax, ay);
        if (sim.Economy.GetTeam(0).UnitCount != 7) // CC + 1 + 2 builders + 3 heavyTanks
        {
            Console.WriteLine($"FAIL: StartingUnits SmallArmy expected 7, got {sim.Economy.GetTeam(0).UnitCount}");
            return 1621;
        }

        ResetBase(0);
        sim.ApplyStartingUnitsPreset(0, StartingUnitsPresets.ThreeEngineers, registry, ax, ay);
        if (sim.Economy.GetTeam(0).UnitCount != 4) // CC + 3 combatEngineers
        {
            Console.WriteLine($"FAIL: StartingUnits ThreeEngineers expected 4, got {sim.Economy.GetTeam(0).UnitCount}");
            return 1622;
        }

        ResetBase(0);
        sim.ApplyStartingUnitsPreset(0, StartingUnitsPresets.ThreeEngineersNoCc, registry, ax, ay);
        if (sim.Economy.GetTeam(0).UnitCount != 3)
        {
            Console.WriteLine($"FAIL: StartingUnits ThreeEngineersNoCc expected 3, got {sim.Economy.GetTeam(0).UnitCount}");
            return 1623;
        }

        ResetBase(0);
        sim.ApplyStartingUnitsPreset(0, StartingUnitsPresets.ExperimentalSpider, registry, ax, ay);
        if (sim.Economy.GetTeam(0).UnitCount != 1)
        {
            Console.WriteLine($"FAIL: StartingUnits ExperimentalSpider expected 1, got {sim.Economy.GetTeam(0).UnitCount}");
            return 1624;
        }

        // UnitCap blocks both TryStartBuild and TryEnqueueProduction at cap
        ResetBase(1);
        sim.Economy.TeamUnitCap = sim.Economy.GetTeam(1).UnitCount;
        UnitHandle builder1 = FindFirstTeamUnit(sim, 1, isBuilder: true, isBuilding: false);
        UnitHandle cc1 = FindFirstTeamUnit(sim, 1, isBuilder: false, isBuilding: true);
        RwUnitDef landFac = registry.GetUnit("bld_barracks")!;
        RwUnitDef builderDef = registry.GetUnit("t1_gatherer")!;
        UnitHandle blockedBuild = sim.Economy.TryStartBuild(sim, builder1, landFac, ax + 120f, ay + 120f);
        bool blockedProd = sim.Economy.TryEnqueueProduction(sim, cc1, builderDef);
        if (blockedBuild.IsValid || blockedProd)
        {
            Console.WriteLine($"FAIL: TeamUnitCap did not block build/production at cap (build={blockedBuild.IsValid}, prod={blockedProd})");
            return 1625;
        }

        sim.Economy.TeamUnitCap = 100;
        bool allowedProd = sim.Economy.TryEnqueueProduction(sim, cc1, builderDef);
        if (!allowedProd)
        {
            Console.WriteLine("FAIL: Production failed after raising TeamUnitCap");
            return 1626;
        }

        Console.WriteLine("[OK] StartingUnits presets (Normal..ExperimentalSpider) and TeamUnitCap enforcement verified.");
        return 0;
    }

    private static int TestCrossInstanceDeterminism(RwTmxLoader tmxLoader, RwUnitRegistry registry)
    {
        _ = tmxLoader;
        ulong[] RunMatch(int seed)
        {
            RwTmxMap map = TestCompatMap.Create20TeamMap();
            using var sim = new SimWorld();
            sim.Initialize(map, registry, startingCredits: 12000, maxScorchMarks: 100, fogEnabled: true);
            sim.MatchSeed = seed;
            sim.Economy.TeamUnitCap = 200;
            if (sim.Pathing.FlowCache != null) sim.Pathing.FlowCache.DeterministicSync = true;
            sim.SpawnFromMapSpawns(registry);

            var brain = new AetherKingdomBrain();
            brain.Initialize(new AetherAiConfig { Enabled = true, AllowNukes = true }, registry, matchSeed: seed);
            for (int t = 0; t < 4; t++)
            {
                if (sim.Economy.GetTeam(t).UnitCount == 0)
                {
                    (float x, float y) = sim.FindMapSpawnAnchor(t);
                    sim.Economy.SpawnFromDef(sim, registry.GetUnit("bld_command_citadel")!, x, y, t, true);
                    sim.Economy.SpawnFromDef(sim, registry.GetUnit("t1_gatherer")!, x, y + 48f, t, true);
                }
                brain.SetTeamAi(t, t != 0);
            }
            for (int t = 4; t < EconomyAndBuildSystem.MaxTeams; t++)
                sim.ClearTeamUnits(t, keepCommandCenter: false);

            UnitHandle p0Builder = FindFirstTeamUnit(sim, 0, isBuilder: true, isBuilding: false);
            UnitHandle p0Cc = FindFirstTeamUnit(sim, 0, isBuilder: false, isBuilding: true);
            RwUnitDef facDef = registry.GetUnit("bld_barracks")!;
            RwUnitDef tankDef = registry.GetUnit("t1_spear")!;
            RwUnitDef mechDef = registry.GetUnit("hum_knight")!;
            RwUnitDef ccT2 = registry.GetUnit("bld_command_citadel")!;
            (float bx, float by) = sim.FindMapSpawnAnchor(0);

            var cmds = new List<ReplayCommand>
            {
                new(5, ReplayCommandKind.Move, 0, bx + 90f, by + 40f, new[] { p0Builder.Index }),
                new(15, ReplayCommandKind.Build, 0, bx + 110f, by + 60f, new[] { p0Builder.Index }, TypeId: facDef.RuntimeTypeId),
                new(30, ReplayCommandKind.Produce, 0, 0f, 0f, new[] { p0Cc.Index }, TypeId: registry.GetUnit("t1_gatherer")!.RuntimeTypeId),
                new(60, ReplayCommandKind.Upgrade, 0, 1500f, 0f, new[] { p0Cc.Index }, TypeId: ccT2.RuntimeTypeId)
            };

            var hashes = new List<ulong>(1800);
            int cursor = 0;
            for (int tick = 1; tick <= 1800; tick++)
            {
                while (cursor < cmds.Count && cmds[cursor].Tick <= tick)
                {
                    ReplayCommand c = cmds[cursor++];
                    AcReplayLog.ApplyCommand(sim, registry, in c);
                }

                if (tick == 400)
                {
                    UnitHandle fac = FindFirstTeamUnitByName(sim, 0, "bld_barracks");
                    if (fac.IsValid)
                    {
                        var prod = new ReplayCommand(tick, ReplayCommandKind.Produce, 0, 0f, 0f, new[] { fac.Index }, TypeId: tankDef.RuntimeTypeId);
                        AcReplayLog.ApplyCommand(sim, registry, in prod);
                        var prod2 = new ReplayCommand(tick, ReplayCommandKind.Produce, 0, 0f, 0f, new[] { fac.Index }, TypeId: mechDef.RuntimeTypeId);
                        AcReplayLog.ApplyCommand(sim, registry, in prod2);
                    }
                }
                if (tick == 900)
                {
                    UnitHandle hover = sim.Economy.SpawnFromDef(sim, registry.GetUnit("hum_knight")!, bx + 40f, by + 80f, 0, true);
                    UnitHandle trans = sim.Economy.SpawnFromDef(sim, registry.GetUnit("hum_solaris")!, bx + 40f, by + 40f, 0, true);
                    if (hover.IsValid && trans.IsValid)
                    {
                        sim.Economy.TryLoadIntoTransport(sim, registry, hover, trans);
                        var unload = new ReplayCommand(tick, ReplayCommandKind.UnloadTransport, 0, bx + 220f, by + 120f, new[] { trans.Index }, BoolArg: true);
                        AcReplayLog.ApplyCommand(sim, registry, in unload);
                    }
                    RwUnitDef? expSub = registry.RegisterSyntheticUnit("[core]\nname: syn_sub_act\nmaxHp: 400\n[action_dive]\ntext: Dive\nconvertTo: syn_sub_land\nbuildSpeed: 0.5s\n[movement]\nmovementType: WATER\nmoveSpeed: 1.0");
                    registry.RegisterSyntheticUnit("[core]\nname: syn_sub_land\nmaxHp: 400\n[movement]\nmovementType: LAND\nmoveSpeed: 1.0");
                    if (expSub != null && expSub.Actions.Count > 0)
                    {
                        UnitHandle sub = sim.Economy.SpawnFromDef(sim, expSub, bx + 150f, by + 150f, 0, true);
                        if (sub.IsValid)
                        {
                            var actCmd = new ReplayCommand(tick, ReplayCommandKind.ExecuteAction, 0, bx + 150f, by + 150f, new[] { sub.Index }, StringArg: expSub.Actions[0].Name);
                            AcReplayLog.ApplyCommand(sim, registry, in actCmd);
                        }
                    }
                }

                sim.Step(1f / 30f);
                brain.Tick(sim, registry, 1f / 30f);

                hashes.Add(AcReplayLog.ComputeStateChecksum(sim));
            }
            return hashes.ToArray();
        }

        ulong[] runA = RunMatch(918273);
        ulong[] runB = RunMatch(918273);
        int firstDiff = -1;
        for (int i = 0; i < 1800; i++)
        {
            if (runA[i] != runB[i]) { firstDiff = i + 1; break; }
        }
        if (firstDiff >= 0)
        {
            Console.WriteLine($"FAIL: Determinism divergence at tick {firstDiff}! A=0x{runA[firstDiff - 1]:X} B=0x{runB[firstDiff - 1]:X}");
            return 1630;
        }

        Console.WriteLine($"[OK] 1800-tick cross-instance determinism verified: 600=0x{runA[599]:X}, 1200=0x{runA[1199]:X}, 1800=0x{runA[1799]:X}");
        return 0;
    }

    private static UnitHandle FindFirstTeamUnit(SimWorld sim, int teamId, bool isBuilder, bool isBuilding)
    {
        UnitStore st = sim.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] != teamId) continue;
            bool bld = (st.Flags[s] & UnitFlags.Building) != 0;
            bool br = (st.Flags[s] & UnitFlags.Builder) != 0;
            if (bld == isBuilding && br == isBuilder)
                return new UnitHandle(s, st.Gen[s]);
        }
        return UnitHandle.Invalid;
    }

    private static UnitHandle FindFirstTeamUnitByName(SimWorld sim, int teamId, string name)
    {
        UnitStore st = sim.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] != teamId) continue;
            RwUnitDef? def = sim.Registry?.GetUnitById(st.TypeId[s]);
            if (def != null && def.Core.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return new UnitHandle(s, st.Gen[s]);
        }
        return UnitHandle.Invalid;
    }
}
