using System;
using System.IO;
using System.Threading;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase8And9Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 8 & 9 Tests: 15 Locales, Full Settings, MatchLaunchConfig Parity, Save/Load, Replay & LAN ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);

        // 1. All 15 localized languages
        var strings = new StringsLoader();
        if (StringsLoader.SupportedLocales.Length != 15)
        {
            Console.Error.WriteLine($"[FAIL] Expected 15 SupportedLocales, got {StringsLoader.SupportedLocales.Length}");
            return 1;
        }
        foreach (var (code, label) in StringsLoader.SupportedLocales)
        {
            strings.Load(vfs, code);
            if (strings.KeyCount < 200)
            {
                Console.Error.WriteLine($"[FAIL] Locale {code} ({label}) loaded only {strings.KeyCount} keys");
                return 1;
            }
        }

        // 2. Full RwGameSettings persistence round-trip via AcUserPaths
        string tmpPrefsDir = Path.Combine(Path.GetTempPath(), $"rw_phase8_prefs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpPrefsDir);
        try
        {
            AcUserPaths.SetOverrideRoot(tmpPrefsDir);
            var writeCfg = new RwGameSettings
            {
                Language = "ja",
                MasterVolume = 0.77f,
                GameVolume = 0.66f,
                InterfaceVolume = 0.55f,
                MusicVolume = 0.44f,
                MouseOrders = 2,
                MousePlacement = 2,
                TeamUnitCapSinglePlayer = 5000,
                TeamUnitCapHostedGame = 500,
                RenderClouds = true,
                ShowHp = false,
                ShowHpChanges = true,
                ShowUnitIcons = false,
                ShowUnitWaypoints = false,
                SmartSelectionV2 = false,
                QuickRally = false,
                DoubleClickToAttackMove = false,
                LiveReloading = true,
                SaveMultiplayerReplays = false,
                NetworkPort = 5199,
                AiDifficulty = 2,
                WindowModeIndex = 1,
                PlayerName = "ArgonTest"
            };
            writeCfg.SaveToUserPaths();
            var readCfg = RwGameSettings.Load(vfs);
            if (readCfg.Language != "ja" ||
                MathF.Abs(readCfg.MasterVolume - 0.77f) > 0.01f ||
                MathF.Abs(readCfg.MusicVolume - 0.44f) > 0.01f ||
                readCfg.MouseOrders != 2 || readCfg.MousePlacement != 2 ||
                readCfg.TeamUnitCapSinglePlayer != 5000 || readCfg.TeamUnitCapHostedGame != 500 ||
                !readCfg.RenderClouds || readCfg.ShowHp || !readCfg.ShowHpChanges ||
                readCfg.ShowUnitIcons || readCfg.ShowUnitWaypoints || readCfg.SmartSelectionV2 ||
                readCfg.QuickRally || readCfg.DoubleClickToAttackMove || !readCfg.LiveReloading ||
                readCfg.SaveMultiplayerReplays || readCfg.NetworkPort != 5199 ||
                readCfg.AiDifficulty != 2 || readCfg.WindowModeIndex != 1 || readCfg.PlayerName != "ArgonTest")
            {
                Console.Error.WriteLine("[FAIL] Phase 8 full RwGameSettings roundtrip mismatch");
                return 1;
            }
        }
        finally
        {
            AcUserPaths.ResetToDefault();
            try { Directory.Delete(tmpPrefsDir, recursive: true); } catch { }
        }

        // 3. MatchLaunchConfig -> StartingUnits presets, PlayerColors, UnitCap, FogMode, SharedControl
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll();
        var loader = new RwTmxLoader(vfs);
        RwTmxMap map = OpenWorldGenerator.Generate(512, 512, 4242);

        using (var simCfg = new SimWorld())
        {
            simCfg.Initialize(map, reg, startingCredits: 5000, fogEnabled: true);
            simCfg.Fog.Mode = FogMode.BasicFog;
            simCfg.SharedControl = true;
            simCfg.Economy.TeamUnitCap = 3;
            simCfg.SpawnFromMapSpawns(reg);

            // Preset 5 replaces starting units with 1 hum_paladin_mech
            (float ax0, float ay0) = simCfg.FindMapSpawnAnchor(0);
            simCfg.ApplyStartingUnitsPreset(0, StartingUnitsPresets.ExperimentalSpider, reg, ax0, ay0);
            if (simCfg.Economy.GetTeam(0).UnitCount != 1)
            {
                Console.Error.WriteLine($"[FAIL] StartingUnits=5 expected 1 hum_paladin_mech, got {simCfg.Economy.GetTeam(0).UnitCount}");
                return 1;
            }

            // Preset 4 = 3 Engineers (No Command Center)
            (float ax1, float ay1) = simCfg.FindMapSpawnAnchor(1);
            simCfg.ApplyStartingUnitsPreset(1, StartingUnitsPresets.ThreeEngineersNoCc, reg, ax1, ay1);
            if (simCfg.Economy.GetTeam(1).UnitCount != 3)
            {
                Console.Error.WriteLine($"[FAIL] StartingUnits=4 expected 3 t1_gatherers, got {simCfg.Economy.GetTeam(1).UnitCount}");
                return 1;
            }

            // UnitCap enforcement blocks building when UnitCount >= TeamUnitCap (team 1 has 3 == cap 3)
            RwUnitDef? bDef = reg.GetUnit("t1_gatherer");
            RwUnitDef? lfDef = reg.GetUnit("bld_barracks");
            if (bDef != null && lfDef != null)
            {
                UnitHandle bh = simCfg.Economy.SpawnFromDef(simCfg, bDef, ax1, ay1, 1, builtInstant: true);
                if (bh.IsValid)
                {
                    UnitHandle blocked = simCfg.Economy.TryStartBuild(simCfg, bh, lfDef, ax1 + 60f, ay1);
                    if (blocked.IsValid)
                    {
                        Console.Error.WriteLine("[FAIL] TeamUnitCap did not block TryStartBuild at cap");
                        return 1;
                    }
                }
            }

            // Team color override check (#d02013 index 1 applied to team 0)
            RwTeamColors.ClearOverrides();
            RwTeamColors.SetTeamColorOverride(0, 1);
            RwColorRgb ovCol = RwTeamColors.GetColor(0);
            if (ovCol.R != 208 || ovCol.G != 32 || ovCol.B != 19)
            {
                Console.Error.WriteLine($"[FAIL] PlayerColor override mismatch: {ovCol}");
                return 1;
            }
            RwTeamColors.ClearOverrides();
        }

        // 4. Phase 9 Save/Load v3 (Tick + Fog + Projectiles + FactoryQueue + Cargo + Upgrade + AI BaseZone + CustomResources)
        const float dt = 1f / 30f;
        byte[] saveV3Blob;
        ulong preSaveChecksum;
        ulong postStepChecksum;
        int preSaveProjCount;
        int preSaveFogVis;

        var brainA = new AetherKingdomBrain();
        brainA.Initialize(new AetherAiConfig(), reg);
        using (var simA = new SimWorld())
        {
            simA.Initialize(map, reg, startingCredits: 12000, fogEnabled: true);
            simA.Fog.Mode = FogMode.LosFog;
            (float ax0, float ay0) = simA.FindMapSpawnAnchor(0);
            (float ax1, float ay1) = simA.FindMapSpawnAnchor(1);

            RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
            RwUnitDef lfDef = reg.GetUnit("bld_barracks")!;
            RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
            RwUnitDef dropDef = reg.GetUnit("hum_solaris")!;
            RwUnitDef extDef = reg.GetUnit("bld_extractor")!;
            RwUnitDef? spiderDef = reg.GetUnit("hum_paladin_mech");

            simA.Economy.SpawnFromDef(simA, ccDef, ax0, ay0, 0, builtInstant: true);
            UnitHandle facH = simA.Economy.SpawnFromDef(simA, lfDef, ax0 + 90f, ay0, 0, builtInstant: true);
            simA.Economy.SetFactoryRally(facH, ax0 + 180f, ay0 + 40f);
            simA.Economy.TryEnqueueProduction(simA, facH, tankDef);

            UnitHandle extH = simA.Economy.SpawnFromDef(simA, extDef, ax0 - 70f, ay0, 0, builtInstant: true);
            RwUnitDef extT2 = reg.RegisterSyntheticUnit("[core]\nname: syn_ext_save_t2\nprice: 600\nmaxHp: 1400\nisBuilding: true\nresourceRate: 2.0");
            simA.Economy.TryStartUpgrade(simA, extH, extT2, 1200f);

            UnitHandle dropH = simA.Economy.SpawnFromDef(simA, dropDef, ax0, ay0 + 70f, 0, builtInstant: true);
            UnitHandle cargoTank = simA.Economy.SpawnFromDef(simA, tankDef, ax0, ay0 + 70f, 0, builtInstant: true);
            simA.Economy.TryLoadIntoTransport(simA, reg, cargoTank, dropH);

            if (spiderDef != null)
            {
                UnitHandle spH = simA.Economy.SpawnFromDef(simA, spiderDef, ax0 + 40f, ay0 + 40f, 0, builtInstant: true);
                simA.Economy.SetCustomResource(spH.Index, "energyCore", 42f);
            }
            simA.Economy.GetTeam(0).SetGlobalResource("globalMana", 77f);

            // Enemy base + AI BaseZone + Squad + Nuke/Projectile in flight
            simA.Economy.SpawnFromDef(simA, ccDef, ax1, ay1, 1, builtInstant: true);
            simA.Economy.SpawnFromDef(simA, lfDef, ax1 + 80f, ay1, 1, builtInstant: true);
            brainA.SetTeamAi(1, true);
            brainA.States[1].BaseZones.Add(new AetherKingdomBrain.BaseZone { Kind = AetherKingdomBrain.BaseZoneKind.Main, X = ax1, Y = ay1, CreatedTick = 1 });
            brainA.States[1].SetGoal(AetherKingdomBrain.GoalKind.TrainCapitalUnit, tankDef.RuntimeTypeId, 500f, 1, 300);

            simA.Combat.Projectiles.Spawn(
                facH.Index, 0, ProjectileKind.HomingMissile,
                ax0, ay0, ax1, ay1, -1, 0u,
                speedPxPerSec: 120f, maxLifeSec: 30f, directDamage: 50f, areaDamage: 0f, areaRadius: 0f);

            for (int t = 1; t <= 45; t++)
            {
                simA.Step(dt);
                brainA.Tick(simA, reg, dt);
            }

            preSaveChecksum = AcReplayLog.ComputeStateChecksum(simA);
            preSaveProjCount = simA.Combat.Projectiles.ActiveCount;
            preSaveFogVis = simA.Fog.GetTileState(0, simA.Pathing.WorldToTileX(ax0), simA.Pathing.WorldToTileY(ay0));
            saveV3Blob = AcSaveGame.SaveToBytes(simA, brainA);

            for (int t = 1; t <= 15; t++)
            {
                simA.Step(dt);
                brainA.Tick(simA, reg, dt);
            }
            postStepChecksum = AcReplayLog.ComputeStateChecksum(simA);
        }

        var brainLoaded = new AetherKingdomBrain();
        brainLoaded.Initialize(new AetherAiConfig(), reg);
        using (var simLoaded = new SimWorld())
        {
            AcSaveGame.LoadFromBytes(saveV3Blob, simLoaded, reg, loader, brainLoaded);
            if (simLoaded.TickNumber != 45)
            {
                Console.Error.WriteLine($"[FAIL] SaveGame v3 TickNumber mismatch: {simLoaded.TickNumber} != 45");
                return 1;
            }
            ulong loadedChecksum = AcReplayLog.ComputeStateChecksum(simLoaded);
            if (loadedChecksum != preSaveChecksum)
            {
                Console.Error.WriteLine($"[FAIL] SaveGame v3 checksum mismatch: 0x{loadedChecksum:X} != 0x{preSaveChecksum:X}");
                return 1;
            }
            if (simLoaded.Combat.Projectiles.ActiveCount != preSaveProjCount || preSaveProjCount <= 0)
            {
                Console.Error.WriteLine($"[FAIL] SaveGame v3 projectile count mismatch: {simLoaded.Combat.Projectiles.ActiveCount} != {preSaveProjCount}");
                return 1;
            }
            if (simLoaded.Fog.GetTileState(0, simLoaded.Pathing.WorldToTileX(simLoaded.FindMapSpawnAnchor(0).X), simLoaded.Pathing.WorldToTileY(simLoaded.FindMapSpawnAnchor(0).Y)) != preSaveFogVis)
            {
                Console.Error.WriteLine("[FAIL] SaveGame v3 Fog state mismatch");
                return 1;
            }
            if (simLoaded.Economy.GetAllQueues().Count == 0 || simLoaded.Economy.GetAllTransportCargo().Count == 0)
            {
                Console.Error.WriteLine("[FAIL] SaveGame v3 FactoryQueue or TransportCargo missing");
                return 1;
            }
            if (MathF.Abs(simLoaded.Economy.GetTeam(0).GetGlobalResource("globalMana") - 77f) > 0.01f)
            {
                Console.Error.WriteLine("[FAIL] SaveGame v3 GlobalResource mismatch");
                return 1;
            }
            if (!brainLoaded.States[1].IsAiControlled || brainLoaded.States[1].BaseZones.Count == 0 || brainLoaded.States[1].Goal != AetherKingdomBrain.GoalKind.TrainCapitalUnit)
            {
                Console.Error.WriteLine("[FAIL] SaveGame v3 AetherKingdomBrain state mismatch");
                return 1;
            }

            for (int t = 1; t <= 15; t++)
            {
                simLoaded.Step(dt);
                brainLoaded.Tick(simLoaded, reg, dt);
            }
            ulong loadedPostChecksum = AcReplayLog.ComputeStateChecksum(simLoaded);
            if (loadedPostChecksum != postStepChecksum)
            {
                Console.Error.WriteLine($"[FAIL] SaveGame v3 post-load simulation diverged: 0x{loadedPostChecksum:X} != 0x{postStepChecksum:X}");
                return 1;
            }

            // Fast-path same-map QuickLoad reload verification (reuses RwTmxMap + static Pathing baseline, deterministic parity)
            RwTmxMap firstLoadedMap = simLoaded.CurrentMap!;
            var swFast = System.Diagnostics.Stopwatch.StartNew();
            AcSaveGame.LoadFromBytes(saveV3Blob, simLoaded, reg, loader, brainLoaded);
            swFast.Stop();
            if (!ReferenceEquals(simLoaded.CurrentMap, firstLoadedMap))
            {
                Console.Error.WriteLine("[FAIL] SaveGame v3 same-map fast-path did not reuse CurrentMap");
                return 1;
            }
            for (int t = 1; t <= 15; t++)
            {
                simLoaded.Step(dt);
                brainLoaded.Tick(simLoaded, reg, dt);
            }
            ulong fastReloadPostChecksum = AcReplayLog.ComputeStateChecksum(simLoaded);
            if (fastReloadPostChecksum != postStepChecksum)
            {
                Console.Error.WriteLine($"[FAIL] SaveGame v3 same-map fast-reload diverged: 0x{fastReloadPostChecksum:X} != 0x{postStepChecksum:X}");
                return 1;
            }
            Console.WriteLine($"[PASS] SaveGame v3 same-map fast-reload reused map & static pathing in {swFast.ElapsedMilliseconds}ms (exact checksum parity)");
        }

        // 4b. Full ReplayCommandKind Deterministic Parity (Move, Build, Produce, Upgrade, CancelQueue, Action, Unload, Guard, Surrender)
        byte[] replayBlob;
        ulong expectedChecksum;
        using (var simA = new SimWorld())
        {
            simA.Initialize(map, reg, startingCredits: 15000);
            if (simA.Pathing.FlowCache != null) simA.Pathing.FlowCache.DeterministicSync = true;
            (float ax0, float ay0) = simA.FindMapSpawnAnchor(0);
            RwUnitDef bDef = reg.GetUnit("t1_gatherer")!;
            RwUnitDef lfDef = reg.GetUnit("bld_barracks")!;
            RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
            RwUnitDef dropDef = reg.GetUnit("hum_solaris")!;
            RwUnitDef extDef = reg.GetUnit("bld_extractor")!;
            RwUnitDef? extT2 = reg.GetUnit("syn_ext_save_t2");

            int bSlot = simA.Economy.SpawnFromDef(simA, bDef, ax0, ay0, 0, builtInstant: true).Index;
            int fSlot = simA.Economy.SpawnFromDef(simA, lfDef, ax0 + 95f, ay0, 0, builtInstant: true).Index;
            int eSlot = simA.Economy.SpawnFromDef(simA, extDef, ax0 - 75f, ay0, 0, builtInstant: true).Index;
            int dSlot = simA.Economy.SpawnFromDef(simA, dropDef, ax0, ay0 + 70f, 0, builtInstant: true).Index;
            int tSlot = simA.Economy.SpawnFromDef(simA, tankDef, ax0, ay0 + 70f, 0, builtInstant: true).Index;
            simA.Economy.TryLoadIntoTransport(simA, reg, new UnitHandle(tSlot, simA.Store.Gen[tSlot]), new UnitHandle(dSlot, simA.Store.Gen[dSlot]));

            var cfg = new MatchLaunchConfig { MapVfsPath = map.FilePath, StartingCredits = 15000 };
            var replay = new AcReplayLog { Header = ReplayHeader.FromLaunchConfig(cfg, 4242, "HASH") };
            replay.Record(new ReplayCommand(1, ReplayCommandKind.Move, 0, ax0 + 180f, ay0, new[] { bSlot }));
            replay.Record(new ReplayCommand(2, ReplayCommandKind.Produce, 0, 0f, 0f, new[] { fSlot }, TypeId: tankDef.RuntimeTypeId));
            replay.Record(new ReplayCommand(3, ReplayCommandKind.SetRally, 0, ax0 + 210f, ay0 + 60f, new[] { fSlot }));
            if (extT2 != null)
                replay.Record(new ReplayCommand(4, ReplayCommandKind.Upgrade, 0, 1200f, 0f, new[] { eSlot }, TypeId: extT2.RuntimeTypeId));
            replay.Record(new ReplayCommand(5, ReplayCommandKind.Build, 0, ax0 + 160f, ay0 + 120f, new[] { bSlot }, TypeId: lfDef.RuntimeTypeId));
            replay.Record(new ReplayCommand(6, ReplayCommandKind.UnloadTransport, 0, ax0 + 30f, ay0 + 90f, new[] { dSlot }, BoolArg: true));
            replay.Record(new ReplayCommand(8, ReplayCommandKind.Guard, 0, ax0 + 50f, ay0 + 50f, new[] { bSlot }));
            replay.Record(new ReplayCommand(10, ReplayCommandKind.Chat, 0, 0f, 0f, Array.Empty<int>(), StringArg: "glhf"));

            int cursor = 0;
            for (int t = 1; t <= 90; t++)
            {
                replay.ApplyTickCommands(simA, reg, t, ref cursor);
                simA.Step(dt);
            }
            expectedChecksum = AcReplayLog.ComputeStateChecksum(simA);
            replay.Header.TotalTicks = simA.TickNumber;
            replay.Header.FinalChecksum = expectedChecksum;
            replayBlob = replay.Serialize();
        }

        using (var simReplay = new SimWorld())
        {
            AcReplayLog loadedReplay = AcReplayLog.Deserialize(replayBlob);
            simReplay.Initialize(map, reg, startingCredits: loadedReplay.Header.StartingCredits);
            if (simReplay.Pathing.FlowCache != null) simReplay.Pathing.FlowCache.DeterministicSync = true;
            (float ax0, float ay0) = simReplay.FindMapSpawnAnchor(0);
            RwUnitDef bDef = reg.GetUnit("t1_gatherer")!;
            RwUnitDef lfDef = reg.GetUnit("bld_barracks")!;
            RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
            RwUnitDef dropDef = reg.GetUnit("hum_solaris")!;
            RwUnitDef extDef = reg.GetUnit("bld_extractor")!;

            simReplay.Economy.SpawnFromDef(simReplay, bDef, ax0, ay0, 0, builtInstant: true);
            simReplay.Economy.SpawnFromDef(simReplay, lfDef, ax0 + 95f, ay0, 0, builtInstant: true);
            simReplay.Economy.SpawnFromDef(simReplay, extDef, ax0 - 75f, ay0, 0, builtInstant: true);
            int dSlot = simReplay.Economy.SpawnFromDef(simReplay, dropDef, ax0, ay0 + 70f, 0, builtInstant: true).Index;
            int tSlot = simReplay.Economy.SpawnFromDef(simReplay, tankDef, ax0, ay0 + 70f, 0, builtInstant: true).Index;
            simReplay.Economy.TryLoadIntoTransport(simReplay, reg, new UnitHandle(tSlot, simReplay.Store.Gen[tSlot]), new UnitHandle(dSlot, simReplay.Store.Gen[dSlot]));

            int cursor = 0;
            for (int t = 1; t <= 90; t++)
            {
                loadedReplay.ApplyTickCommands(simReplay, reg, t, ref cursor);
                simReplay.Step(dt);
            }

            ulong replayChecksum = AcReplayLog.ComputeStateChecksum(simReplay);
            if (replayChecksum != expectedChecksum)
            {
                Console.Error.WriteLine($"[FAIL] Full Replay checksum mismatch: 0x{replayChecksum:X} != 0x{expectedChecksum:X}");
                return 1;
            }
        }

        // 5. Verify UDP Lockstep Protocol: LAN Discovery, Join/Ready, 60s Kick/Ban, Turn-Barrier & Desync Detection
        using (var host = new AcLockstepNet(0, isHost: true) { HostName = "TestHost", MapName = "Crucible", PlayerCount = 1, MaxPlayers = 20, ModHash = "vl1" })
        using (var client = new AcLockstepNet(0, isHost: false) { HostName = "Joiner", ModHash = "vl1" })
        {
            bool stopProbe = false;
            var pumpTask = System.Threading.Tasks.Task.Run(() =>
            {
                while (!stopProbe)
                {
                    host.PollIncoming();
                    Thread.Sleep(5);
                }
            });
            var lanList = AcLockstepNet.DiscoverLanServers(host.LocalPort, 220);
            stopProbe = true;
            pumpTask.Wait(500);
            if (lanList.Count == 0 || lanList[0].HostName != "TestHost")
            {
                Console.Error.WriteLine($"[FAIL] LAN Discovery did not find TestHost (count={lanList.Count})");
                return 1;
            }
            client.SendJoinRequest("127.0.0.1", host.LocalPort, "Joiner");
            for (int p = 0; p < 6; p++)
            {
                Thread.Sleep(15);
                host.PollIncoming();
                client.PollIncoming();
            }

            if (!client.IsConnectedToHost || client.LocalSlotIndex != 1)
            {
                Console.Error.WriteLine($"[FAIL] Lockstep JoinAccept failed: connected={client.IsConnectedToHost}, slot={client.LocalSlotIndex}");
                return 1;
            }

            client.SendReadyToggle(true);
            for (int p = 0; p < 4; p++) { Thread.Sleep(15); host.PollIncoming(); client.PollIncoming(); }
            if (!host.SlotReady[1])
            {
                Console.Error.WriteLine("[FAIL] Client Ready toggle did not sync to host");
                return 1;
            }

            // Lockstep Turn-Barrier test (InputDelayTicks=4 -> turn 5 blocks until peer turn arrives)
            host.InGame = true;
            client.InGame = true;
            host.SubmitLocalTurn(1, 0, expectedChecksum, "", Array.Empty<ReplayCommand>());
            if (host.CanAdvanceTick(5))
            {
                Console.Error.WriteLine("[FAIL] Host Turn-Barrier did not wait for peer turn 5");
                return 1;
            }

            client.SubmitLocalTurn(1, 1, expectedChecksum, "ready", Array.Empty<ReplayCommand>());
            for (int p = 0; p < 4; p++) { Thread.Sleep(15); host.PollIncoming(); client.PollIncoming(); }
            if (!host.CanAdvanceTick(5))
            {
                Console.Error.WriteLine("[FAIL] Host Turn-Barrier did not release after receiving peer turn 5");
                return 1;
            }
            if (!host.VerifyChecksum(1, expectedChecksum))
            {
                Console.Error.WriteLine("[FAIL] Host flagged false desync on matching checksum");
                return 1;
            }

            // Intentional checksum mismatch triggers DESYNC DETECTED
            client.SubmitLocalTurn(60, 1, expectedChecksum ^ 0xDEADUL, "", Array.Empty<ReplayCommand>());
            for (int p = 0; p < 4; p++) { Thread.Sleep(15); host.PollIncoming(); }
            host.VerifyChecksum(60, expectedChecksum);
            if (!host.DesyncDetected)
            {
                Console.Error.WriteLine("[FAIL] Host failed to detect intentional desync");
                return 1;
            }

            // Kick bans peer IP for 60s
            host.KickAndBanPeer(client.LocalPeerId, "TestKick");
            if (!host.IsIpBanned("127.0.0.1"))
            {
                Console.Error.WriteLine("[FAIL] KickAndBanPeer did not register 60s IP ban");
                return 1;
            }
            _ = lanList;
        }

        Console.WriteLine($"[PASS] Phase 8 & 9 verified: 15 locales OK, settings & StartingUnits/UnitCap/Color OK, saveV3={saveV3Blob.Length}B, replay=0x{expectedChecksum:X}, Lockstep+Barrier+Desync+KickBan OK.");
        return 0;
    }
}
