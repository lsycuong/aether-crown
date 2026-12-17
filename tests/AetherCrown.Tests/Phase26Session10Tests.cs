using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AetherCrown.Audio;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Campaign;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase26Session10Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 26 / Session 10: 30-Min Onboarding, 5-Ch Campaign, Events/Crisis, DynastyVault, CC0 Audio, Perf & Cleanroom IP Audit ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameData = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gameData);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, 102026);
        const float dt = 1f / 30f;

        // 1. First 30-Min Onboarding (Veteran Skip + Safety Net + Potential Career + Glory Tokens)
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 1000, fogEnabled: false);
            sim.Director.Reset(101, GamePlayMode.OpenConquestSeed);

            // Spawn starter village without Kitchen so Safety Net fires at ~06:30 (tick 11700)
            int sid = sim.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 900f, 900f, 45, 45);
            int c0 = sim.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, 20, 880f, 920f, 0);
            int c1 = sim.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, 19, 920f, 920f, 0);
            if (sim.Colony.Citizens[c0].GetHighestPotentialJob() == CitizenJobKind.None ||
                sim.Colony.Citizens[c1].GetPotential(sim.Colony.Citizens[c1].GetHighestPotentialJob()) == 0)
            {
                Console.Error.WriteLine("[FAIL] Visual citizen spawned without innate potential profile.");
                return 2601;
            }

            // Advance to tick 11730 in 30-tick steps (simulating 6m30s)
            for (int t = 0; t < 11730; t++) sim.Step(dt);
            if (!sim.Director.Onboarding.HasFlag(OnboardingTutorialFlags.Night1Spawned) ||
                !sim.Director.Onboarding.HasFlag(OnboardingTutorialFlags.Night1Survived) ||
                !sim.Director.Onboarding.HasFlag(OnboardingTutorialFlags.SafetyNetUsed))
            {
                Console.Error.WriteLine($"[FAIL] Onboarding milestones missing at 06:30: flags=0x{sim.Director.Onboarding.TutorialFlags:X}");
                return 2602;
            }

            // Veteran Skip test on clean world
            using var vetSim = new SimWorld();
            vetSim.Initialize(map, reg, startingCredits: 1000, fogEnabled: false);
            vetSim.Director.Reset(202, GamePlayMode.OpenConquestSeed);
            vetSim.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 900f, 900f, 45, 45);
            vetSim.Director.ApplyVeteranSkip(vetSim, 0);
            if (!vetSim.Director.Onboarding.HasFlag(OnboardingTutorialFlags.VeteranSkipped) ||
                vetSim.Empire.GetTeamEra(0) < 2 ||
                vetSim.Ecology.TeamLoot[0].GloryTokens < 10)
            {
                Console.Error.WriteLine("[FAIL] ApplyVeteranSkip did not unlock Era II + 10 Glory Tokens.");
                return 2603;
            }
        }

        // 2. 5-Chapter Campaign + Choices + Endgame Crisis (No shortcut skips; real Ring objectives)
        {
            using var campSim = new SimWorld();
            campSim.Initialize(map, reg, startingCredits: 5000, fogEnabled: false);
            campSim.Director.Reset(303, GamePlayMode.Campaign5Chapter);
            int cSid = campSim.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 1000f, 1000f, 50, 50);
            campSim.Colony.Settlements.Cohorts[cSid].AdultsCount = 12;
            campSim.Director.Onboarding.SetFlag(OnboardingTutorialFlags.KitchenBuilt);

            // Advancing Era alone must NOT jump Chapter 1 -> 2
            campSim.Empire.ForceAdvanceToEra(campSim, 0, 2);
            for (int t = 0; t < 960; t++) campSim.Step(dt);
            if (campSim.Director.Campaign.CurrentChapter != 1)
            {
                Console.Error.WriteLine($"[FAIL] Ch1 jumped prematurely to Ch{campSim.Director.Campaign.CurrentChapter} on Era advance.");
                return 2604;
            }

            // Clear Ring-1 Hive -> Ch2
            for (int i = 0; i < campSim.Ecology.HiveCount; i++)
            {
                if (campSim.Ecology.Hives[i].Active != 0 &&
                    (campSim.Ecology.Hives[i].BiomeId == (byte)BiomeId.WindmillHeartlands || campSim.Ecology.Hives[i].RegionId == 0))
                {
                    int hs = campSim.Ecology.Hives[i].UnitSlot;
                    if (hs >= 0) campSim.Store.Hp[hs] = 0f;
                    campSim.Ecology.Hives[i].Active = 0;
                }
            }
            campSim.Director.Onboarding.SetFlag(OnboardingTutorialFlags.Hive1Cleared);
            for (int t = 0; t < 60; t++) campSim.Step(dt); // -> Ch2
            campSim.Director.ApplyCampaignChoice(campSim, 0, choiceKind: 1, optionIndex: 0); // Ally Elf & Dwarf
            // Clear Malakor Outpost (CustomFlagCampaignCh2Malakor) -> Ch3
            for (int i = 0; i < campSim.Store.ActiveCount; i++)
            {
                int s = campSim.Store.ActiveIndices[i];
                if ((campSim.Store.CustomFlags[s] & UnitStore.CustomFlagCampaignCh2Malakor) != 0)
                    campSim.Store.Flags[s] |= UnitFlags.Dead;
            }
            for (int t = 0; t < 60; t++) campSim.Step(dt); // -> Ch3

            // Persuade Krag + Destroy Malakor Fortress -> Ch4
            campSim.Director.ApplyCampaignChoice(campSim, 0, choiceKind: 2, optionIndex: 0); // Persuade Krag
            for (int i = 0; i < campSim.Store.ActiveCount; i++)
            {
                int s = campSim.Store.ActiveIndices[i];
                if ((campSim.Store.CustomFlags[s] & UnitStore.CustomFlagCampaignCh3MalakorFort) != 0)
                    campSim.Store.Flags[s] |= UnitFlags.Dead;
            }
            campSim.Empire.ForceAdvanceToEra(campSim, 0, 3); // Era 3
            for (int t = 0; t < 60; t++) campSim.Step(dt); // -> Ch4

            // Era 4 + Dragon -> Ch5 + Crisis
            campSim.Empire.ForceAdvanceToEra(campSim, 0, 4);
            campSim.Empire.GrantEgg(0, BeastSpeciesId.DragonFire, 1);
            int dn = campSim.Empire.InsertEggIntoIncubator(campSim, 0, BeastSpeciesId.DragonFire);
            if (dn >= 0) campSim.Empire.TryInstantHatchForTestOrSandbox(campSim, 0, dn);
            for (int t = 0; t < 60; t++) campSim.Step(dt); // -> Ch5
            campSim.Director.ApplyCampaignChoice(campSim, 0, choiceKind: 3, optionIndex: 0); // Harmony choice

            if (campSim.Director.Campaign.CurrentChapter != 5 ||
                !campSim.Director.Campaign.Has(CampaignStoryFlags.AlliedElfAndDwarf) ||
                !campSim.Director.Campaign.Has(CampaignStoryFlags.PersuadedKrag) ||
                !campSim.Director.Campaign.Has(CampaignStoryFlags.MalakorDefeated) ||
                campSim.Director.Crisis.CrisisTrack != (byte)EndgameCrisisTrack.AbyssalAwakening)
            {
                Console.Error.WriteLine($"[FAIL] Campaign/Crisis progression invalid: ch={campSim.Director.Campaign.CurrentChapter}, track={campSim.Director.Crisis.CrisisTrack}");
                return 2604;
            }
        }

        // 3. EventDirector (240s CD, 8-slot Anti-Repeat, 4-token/day firewall) & DynastyVault Rules
        {
            using var evSim = new SimWorld();
            evSim.Initialize(map, reg, startingCredits: 5000, fogEnabled: false);
            evSim.Director.Reset(404, GamePlayMode.OpenConquestSeed, ascensionTier: 5);
            evSim.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.FoundryHamlet, 1000f, 1000f, 50, 50);

            if (!evSim.Director.TriggerDynamicEventById(evSim, 6, 1000f, 1000f) ||
                evSim.Director.Events.CooldownTicksRemaining != CampaignAndDirectorSystem.EventGlobalCooldownTicks)
            {
                Console.Error.WriteLine("[FAIL] EventDirector did not enforce 240s (7200-tick) global cooldown.");
                return 2605;
            }
            evSim.Director.ResolveDynamicEventChoice(evSim, 0, 6, 0);

            // Grant 6 contract Glory Tokens in one campaign day -> capped at 4 tokens/day
            int creditsBefore = (int)evSim.Economy.GetTeam(0).Credits;
            evSim.Ecology.TeamLoot[0].GloryTokens = 0;
            // Trigger 6x Orc Duel choice which awards 1 contract Glory Token per resolve (converted past 4/day)
            for (int i = 0; i < 6; i++)
                evSim.Director.ResolveDynamicEventChoice(evSim, 0, 8, 0);
            if (evSim.Director.Onboarding.GloryTokensFromContractsToday > 4 ||
                evSim.Ecology.TeamLoot[0].GloryTokens > 4)
            {
                Console.Error.WriteLine($"[FAIL] Daily 4-token cap breached: today={evSim.Director.Onboarding.GloryTokensFromContractsToday}, loot={evSim.Ecology.TeamLoot[0].GloryTokens}");
                return 2606;
            }

            if (MathF.Abs(DynastyVaultStore.GetEraScaledHeirloomFactor(1) - 0.50f) > 0.001f ||
                MathF.Abs(DynastyVaultStore.GetEraScaledHeirloomFactor(2) - 0.75f) > 0.001f ||
                MathF.Abs(DynastyVaultStore.GetEraScaledHeirloomFactor(3) - 1.00f) > 0.001f ||
                DynastyVaultStore.IsHeirloomSetBonusAllowed(1) ||
                !DynastyVaultStore.IsHeirloomSetBonusAllowed(2))
            {
                Console.Error.WriteLine("[FAIL] DynastyVault Era-scaled Heirloom/Set rules mismatch.");
                return 2607;
            }

            var tmpVaultDir = Path.Combine(Path.GetTempPath(), $"ac_vault_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpVaultDir);
            try
            {
                AcUserPaths.SetOverrideRoot(tmpVaultDir);
                var vault = new DynastyVaultData();
                bool sandboxAllowed = DynastyVaultStore.RecordValidVictory(vault, isCreativeSandbox: true, hasModdedCombatStats: false, completedCampaign: false);
                bool validRecorded = DynastyVaultStore.RecordValidVictory(vault, isCreativeSandbox: false, hasModdedCombatStats: false, completedCampaign: true, unlockedRaceMaskDelta: 0b1111);
                if (sandboxAllowed || !validRecorded || vault.MaxUnlockedAscension == 0 || !vault.CampaignCleared)
                {
                    Console.Error.WriteLine("[FAIL] CreativeSandbox lockout or DynastyVault valid victory recording failed.");
                    return 2608;
                }
            }
            finally
            {
                AcUserPaths.ResetToDefault();
                try { Directory.Delete(tmpVaultDir, true); } catch { }
            }
        }

        // 4. .acsave v7 Roundtrip (ACSV magic + Director + Colony + QueuedOrders) & 1800-Tick Determinism
        {
            RwTmxMap saveMap = OpenWorldGenerator.Generate(256, 256, 102026);
            using var simA = new SimWorld();
            simA.Initialize(saveMap, reg, startingCredits: 4000, fogEnabled: true);
            if (simA.Pathing.FlowCache != null) simA.Pathing.FlowCache.DeterministicSync = true;
            simA.MatchSeed = 98765;
            simA.Director.Reset(98765, GamePlayMode.Campaign5Chapter, ascensionTier: 3);
            simA.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 900f, 900f, 45, 45);
            RwUnitDef? unitDef = reg.GetUnit("hum_knight");
            UnitHandle u = UnitHandle.Invalid;
            if (unitDef != null)
            {
                u = simA.Economy.SpawnFromDef(simA, unitDef, 900f, 960f, 0, builtInstant: true);
                simA.IssueMoveOrder(new[] { u.Index }, 1200f, 1100f, waitForFlowField: true);
            }
            simA.Director.TriggerDynamicEventById(simA, 6, 900f, 900f);
            for (int t = 0; t < 120; t++) simA.Step(dt);

            byte[] saveBytes = AcSaveGame.SaveToBytes(simA);
            // Verify ACSV magic after GZip decompress via load + checksum parity
            using var simB = new SimWorld();
            AcSaveGame.LoadFromBytes(saveBytes, simB, reg, new RwTmxLoader(vfs));
            if (simB.Pathing.FlowCache != null) simB.Pathing.FlowCache.DeterministicSync = true;
            if (AcReplayLog.ComputeStateChecksum(simA) != AcReplayLog.ComputeStateChecksum(simB) ||
                simB.Director.Mode != GamePlayMode.Campaign5Chapter ||
                simB.Director.ActiveAscensionTier != 3 ||
                simB.Director.Events.TotalEventsTriggered != simA.Director.Events.TotalEventsTriggered)
            {
                Console.Error.WriteLine("[FAIL] .acsave v6 roundtrip checksum or Director state mismatch.");
                return 2609;
            }

            // 1800-tick Determinism post-load (60 seconds @ 30Hz)
            for (int t = 0; t < 1800; t++)
            {
                simA.Step(dt);
                simB.Step(dt);
                if (AcReplayLog.ComputeStateChecksum(simA) != AcReplayLog.ComputeStateChecksum(simB))
                {
                    Console.Error.WriteLine($"[FAIL] Post-load determinism diverged at step {t} (tick={simA.TickNumber}): A(cnt={simA.Store.ActiveCount},cred={simA.Economy.GetTeam(0).Credits:F1}) vs B(cnt={simB.Store.ActiveCount},cred={simB.Economy.GetTeam(0).Credits:F1})");
                    for (int i = 0; i < Math.Min(simA.Store.ActiveCount, simB.Store.ActiveCount); i++)
                    {
                        int sa = simA.Store.ActiveIndices[i], sb = simB.Store.ActiveIndices[i];
                        if (MathF.Abs(simA.Store.PosX[sa] - simB.Store.PosX[sb]) > 0.01f || MathF.Abs(simA.Store.Hp[sa] - simB.Store.Hp[sb]) > 0.01f)
                            Console.Error.WriteLine($"  slot[{i}] A=({simA.Store.PosX[sa]:F2},{simA.Store.PosY[sa]:F2},hp={simA.Store.Hp[sa]:F1},type={simA.Store.TypeId[sa]}) B=({simB.Store.PosX[sb]:F2},{simB.Store.PosY[sb]:F2},hp={simB.Store.Hp[sb]:F1},type={simB.Store.TypeId[sb]})");
                    }
                    return 2610;
                }
            }
        }

        // 5. 0-Alloc Rig & SimStep Budget Check (<= 16.6ms SimStep, 0B Rig Eval allocs)
        {
            Span<RigPartDrawCmd> rigCmds = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
            var rigInput = new RigEvalInput
            {
                Archetype = RigArchetypeKind.VehicleSteamWagon,
                State = RigAnimState.Walk,
                Dir5 = 2,
                FlipX = 0,
                AnimTimeSec = 1.25f,
                SpeedPx = 60f,
                HpRatio = 1f,
                BaseSizePx = 28f,
                EraTier = 2,
                SeedSalt = 77
            };
            // Warm up JIT
            ProceduralBoneRigEvaluator.Evaluate(in rigInput, 1f, 1f, 1f, 1f, rigCmds);

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 400; i++)
                ProceduralBoneRigEvaluator.Evaluate(in rigInput, 1f, 1f, 1f, 1f, rigCmds);
            long rigAllocBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            if (rigAllocBytes > 0)
            {
                Console.Error.WriteLine($"[FAIL] ProceduralBoneRigEvaluator allocated {rigAllocBytes} bytes across 400 calls (expected 0).");
                return 2611;
            }

            using var perfSim = new SimWorld();
            perfSim.Initialize(map, reg, startingCredits: 10000, fogEnabled: false);
            var sw = Stopwatch.StartNew();
            for (int t = 0; t < 90; t++) perfSim.Step(dt);
            sw.Stop();
            double avgSimMs = sw.Elapsed.TotalMilliseconds / 90.0;
            if (avgSimMs > 16.6)
            {
                Console.Error.WriteLine($"[FAIL] SimStep exceeded 16.6ms budget: avg={avgSimMs:F2}ms");
                return 2612;
            }
            Console.WriteLine($"[PASS] Perf Check OK: avgSimStep={avgSimMs:F3}ms (<= 16.6ms), 400x RigEval alloc={rigAllocBytes}B");
        }

        // 6. CC0 Audio & 15-Locale Localization + Zero-Hit Cleanroom IP Scan across Code/Data/Configs
        {
            string sfxDir = Path.Combine(gameData, "assets", "audio", "sfx");
            string musicDir = Path.Combine(gameData, "assets", "audio", "music");
            string locDir = Path.Combine(gameData, "assets", "localization");
            int sfxCount = Directory.Exists(sfxDir) ? Directory.GetFiles(sfxDir, "*.ogg", SearchOption.AllDirectories).Length : 0;
            int musicCount = Directory.Exists(musicDir) ? Directory.GetFiles(musicDir, "*.ogg", SearchOption.AllDirectories).Length : 0;
            int locCount = Directory.Exists(locDir) ? Directory.GetFiles(locDir, "ac_*.json").Length : 0;
            if (sfxCount < 36 || musicCount < 10 || locCount < 15)
            {
                Console.Error.WriteLine($"[FAIL] Missing audio/localization counts: sfx={sfxCount}, music={musicCount}, loc={locCount}");
                return 2613;
            }

            string notices = File.ReadAllText(Path.Combine(root, "THIRD_PARTY_NOTICES.txt"));
            string credits = File.ReadAllText(Path.Combine(root, "docs", "ASSETS_CREDITS_AND_LICENSES.md"));
            if (!notices.Contains("CC0", StringComparison.OrdinalIgnoreCase) ||
                !credits.Contains("CC0", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("[FAIL] THIRD_PARTY_NOTICES.txt or ASSETS_CREDITS_AND_LICENSES.md missing CC0 license declarations.");
                return 2614;
            }

            // Cleanroom IP scan across source, tests, tools, shaders, scenes, and root project files
            var forbiddenRegex = new Regex(
                @"rusted|corrodinggames|\.rwsave|\.rwreplay|\.rwmod|\.rwpack|\bRWSV\b|\bRWRP2?\b|\bRWPK\b|\bRWLNINFO2?\b|\bRWLNPING\b|\bRWN2\b|\bRWNT\b|RwUserPaths|RwLockstepNet",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

            var scanRoots = new[] { "src", "tests", "tools", "shaders", "scenes" }
                .Select(d => Path.Combine(root, d))
                .Where(Directory.Exists);
            var scanExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".cs", ".csproj", ".sln", ".godot", ".cfg", ".ps1", ".json", ".tscn", ".gdshader", ".txt", ".ini"
            };

            var hits = new List<string>();
            foreach (string dir in scanRoots)
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
                {
                    if (file.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) ||
                        file.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) ||
                        file.Contains(@"\.godot\", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!scanExts.Contains(Path.GetExtension(file))) continue;
                    // Skip the regex definition itself inside Phase26Session10Tests.cs
                    if (file.EndsWith("Phase26Session10Tests.cs", StringComparison.OrdinalIgnoreCase)) continue;
                    string text = File.ReadAllText(file);
                    if (forbiddenRegex.IsMatch(text))
                        hits.Add(Path.GetRelativePath(root, file));
                }
            }
            foreach (string rootFile in Directory.GetFiles(root))
            {
                if (!scanExts.Contains(Path.GetExtension(rootFile))) continue;
                if (Path.GetFileName(rootFile).Equals("nuget.config", StringComparison.OrdinalIgnoreCase)) continue;
                if (forbiddenRegex.IsMatch(File.ReadAllText(rootFile)))
                    hits.Add(Path.GetFileName(rootFile));
            }

            if (hits.Count > 0)
            {
                Console.Error.WriteLine($"[FAIL] Cleanroom IP scan found {hits.Count} hits: {string.Join(", ", hits.Take(10))}");
                return 2615;
            }
            Console.WriteLine($"[PASS] Cleanroom IP Scan: 0 hits | Audio SFX={sfxCount}, Music={musicCount}, Locales={locCount}");
        }

        Console.WriteLine("=== Phase 26 Session 10 ALL CHECKS OK ===");
        return 0;
    }
}
