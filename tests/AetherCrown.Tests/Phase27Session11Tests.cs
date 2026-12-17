using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Naval;
using AetherCrown.SimCore.Titans;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase27Session11Tests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 27 / Session 11: 3 Titans, Rune-Rail, Deploy Mode, Right-of-Way, Multi-Modal Convoy, Naval/Sub & Corsairs ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameData = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gameData);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        if (reg.ParseErrors.Count > 0 || reg.MissingImages.Count > 0 || reg.VanillaCount != 31 || reg.TitansAndNavalCount != 15)
        {
            Console.Error.WriteLine($"[FAIL] Unit registry mismatch: vanilla={reg.VanillaCount} (31), s11={reg.TitansAndNavalCount} (15), err={reg.ParseErrors.Count}, miss={reg.MissingImages.Count}");
            return 2701;
        }

        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, 112026);
        const float dt = 1f / 30f;

        // 1. Titans: Deploy Mode (8-12s), 24 Modules, Boss Core Soft-Cap, Share Code, Fuel Starvation, Low-Altitude Stall, Salvage
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);
            sim.Colony.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.FoundryHamlet, 500f, 500f, 25, 25);

            var striderDef = reg.GetUnit("titan_strider")!;
            var skyDef = reg.GetUnit("titan_sky")!;
            var knightDef = reg.GetUnit("hum_knight")!;
            UnitHandle hStrider = sim.Economy.SpawnFromDef(sim, striderDef, 500f, 500f, 0, builtInstant: true);
            UnitHandle hSky = sim.Economy.SpawnFromDef(sim, skyDef, 620f, 500f, 0, builtInstant: true);
            UnitHandle hAlly = sim.Economy.SpawnFromDef(sim, knightDef, 540f, 500f, 0, builtInstant: true);
            UnitHandle hEnemy = sim.Economy.SpawnFromDef(sim, knightDef, 700f, 500f, 1, builtInstant: true);

            int sIdx = sim.Titans.FindTitanIndexByUnit(hStrider.Index);
            int kIdx = sim.Titans.FindTitanIndexByUnit(hSky.Index);
            if (sIdx < 0 || kIdx < 0 || sim.Titans.GetTitanCapForTeam(sim, 0) != 1)
            {
                Console.Error.WriteLine("[FAIL] Titan registration or TitanCap failed.");
                return 2702;
            }

            // Boss Core soft-cap (max 1 Group E per Titan) & Base32 Share Code roundtrip
            if (!sim.Titans.TryMountModule(sim, sIdx, 0, TitanModuleId.TM_B01_AegisWardDome) ||
                !sim.Titans.TryMountModule(sim, sIdx, 1, TitanModuleId.TM_E01_IgnisFurnaceCore) ||
                sim.Titans.TryMountModule(sim, sIdx, 2, TitanModuleId.TM_E03_KragThulHammerRig))
            {
                Console.Error.WriteLine("[FAIL] Group E Boss Core cap violated.");
                return 2703;
            }
            string shareCode = sim.Titans.ExportLoadoutShareCode(sim, sIdx);
            if (shareCode.Length < 26 || !sim.Titans.TryApplyPreset(sim, sIdx, 2) || !sim.Titans.TryImportLoadoutShareCode(sim, sIdx, shareCode) ||
                !TitanAndRailSystem.HasModule(ref sim.Titans.Titans[sIdx], TitanModuleId.TM_E01_IgnisFurnaceCore))
            {
                Console.Error.WriteLine($"[FAIL] Titan Base32 share code roundtrip failed: {shareCode}");
                return 2704;
            }

            // Deploy Mode 10s (300 ticks) transition + 50% -> 100% production speed + Aegis Dome protection
            if (MathF.Abs(sim.Titans.GetProductionSpeedMultiplier(hStrider.Index) - 0.50f) > 0.01f)
            {
                Console.Error.WriteLine("[FAIL] Transit production speed should be 50%.");
                return 2705;
            }
            sim.Titans.BeginToggleDeploy(sim, sIdx);
            for (int t = 0; t < 305; t++) sim.Step(dt);
            if (sim.Titans.Titans[sIdx].DeployState != TitanDeployState.Deployed ||
                MathF.Abs(sim.Titans.GetProductionSpeedMultiplier(hStrider.Index) - 1.0f) > 0.01f ||
                !sim.Titans.IsProtectedByAegisDome(sim, hAlly.Index))
            {
                Console.Error.WriteLine("[FAIL] Titan failed to complete Deploy Mode or activate Aegis Dome.");
                return 2706;
            }

            // Fuel Starvation blocks Sky-Citadel Deploy
            sim.Titans.Titans[kIdx].StoredFuel = 0f;
            sim.Titans.Titans[kIdx].FuelStarved = 1;
            if (sim.Titans.BeginToggleDeploy(sim, kIdx))
            {
                Console.Error.WriteLine("[FAIL] Fuel-starved Sky-Citadel should not deploy.");
                return 2707;
            }

            // Low-Altitude Stall on Sky-Citadel (< 60% HP + 2 SkyPiercer hits)
            sim.Store.Hp[hSky.Index] = sim.Store.MaxHp[hSky.Index] * 0.50f;
            sim.Combat.ApplySingleHitWithSynergyForTest(sim, reg, hSky.Index, 100f, 1f, 1f, 1, hEnemy.Index, DamageType.SkyPiercer);
            sim.Combat.ApplySingleHitWithSynergyForTest(sim, reg, hSky.Index, 100f, 1f, 1f, 1, hEnemy.Index, DamageType.SkyPiercer);
            if (sim.Titans.Titans[kIdx].LowAltitudeStallTicksLeft == 0 || sim.Store.GroundedActive[hSky.Index] == 0)
            {
                Console.Error.WriteLine("[FAIL] Sky-Citadel Low-Altitude Stall did not trigger.");
                return 2708;
            }

            // Escape Recall Pod & Titan Salvage Race
            int cIdx = sim.Commanders.SpawnHeroCommander(sim, 0, CommanderArchetype.Vaelen, 500f, 500f, createCorps: false);
            sim.Store.Hp[hStrider.Index] = 1f;
            sim.Combat.ApplySingleHitWithSynergyForTest(sim, reg, hStrider.Index, 50000f, 1f, 1f, 1, hEnemy.Index, DamageType.Siege);
            sim.Step(dt);
            if (sim.Titans.HasLastBlueprint[0] == 0 || sim.Titans.WreckCount == 0 ||
                sim.Commanders.Store.Commanders[cIdx].RoleMode != CommanderRoleMode.Wounded)
            {
                Console.Error.WriteLine("[FAIL] Titan death did not trigger Escape Recall Pod or Wreck Salvage Race.");
                return 2709;
            }
            if (!sim.Titans.TryClaimWreckSalvage(sim, 0, 1) || sim.Titans.ReverseEngProgress[1] < 39f)
            {
                Console.Error.WriteLine("[FAIL] Enemy Titan Salvage Race did not grant +40% Reverse Engineering.");
                return 2710;
            }
        }

        // 2. Rune-Rail Spline, Broken Rail Emergency Brake + Auto-Repair, Right-of-Way & Crushable Props
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);

            if (!sim.Titans.PlaceRuneRailSpline(sim, 0, 40, 40, 75, 40, free: true) ||
                !sim.Titans.PlaceRuneRailSpline(sim, 0, 55, 25, 55, 55, free: true) ||
                sim.Titans.SwitchCount == 0)
            {
                Console.Error.WriteLine("[FAIL] Rune-Rail spline or RailSwitch registration failed.");
                return 2711;
            }

            var railDef = reg.GetUnit("titan_rail")!;
            var striderDef = reg.GetUnit("titan_strider")!;
            var spearDef = reg.GetUnit("t1_spear")!;
            float tw = map.TileWidth, th = map.TileHeight;
            UnitHandle hRail = sim.Economy.SpawnFromDef(sim, railDef, 42.5f * tw, 40.5f * th, 0, builtInstant: true);
            sim.IssueMoveOrder(new[] { hRail.Index }, 72.5f * tw, 40.5f * th);
            for (int t = 0; t < 20; t++) sim.Step(dt);

            int curTx = sim.Pathing.WorldToTileX(sim.Store.PosX[hRail.Index]);
            sim.Titans.DamageRuneRailAt(sim, curTx + 1, 40, 200f, victimTeam: 0);
            sim.Store.PosX[hRail.Index] = (curTx + 1.5f) * tw;
            sim.Store.VelX[hRail.Index] = 130f;
            sim.Step(dt);
            int rIdx = sim.Titans.FindTitanIndexByUnit(hRail.Index);
            if (sim.Titans.Titans[rIdx].EmergencyBrakeTicksLeft == 0)
            {
                Console.Error.WriteLine("[FAIL] Crystal Rail broken-track emergency brake did not trigger.");
                return 2712;
            }
            // Wait 185 ticks (6s) for onboard engineers to auto-repair broken rail
            for (int t = 0; t < 185; t++) sim.Step(dt);
            if (sim.Titans.IsRailBrokenAt(curTx + 1, 40))
            {
                Console.Error.WriteLine("[FAIL] Crystal Rail onboard engineers did not auto-repair broken rail.");
                return 2713;
            }

            // Right-of-Way = 255 & Crushable Props
            UnitHandle hWalker = sim.Economy.SpawnFromDef(sim, striderDef, 100.5f * tw, 100.5f * th, 0, builtInstant: true);
            if (sim.Store.RightOfWayPriority[hWalker.Index] != 255)
            {
                Console.Error.WriteLine("[FAIL] Titan RightOfWayPriority != 255.");
                return 2714;
            }
            for (int k = 0; k < 6; k++)
                sim.Economy.SpawnFromDef(sim, spearDef, 103.5f * tw, (99.5f + (k % 3)) * th, 0, builtInstant: true);
            map.TerrainDynamicGrid[100 * map.Width + 102] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Dry, false, false, crushableProp: true);
            sim.IssueMoveOrder(new[] { hWalker.Index }, 108.5f * tw, 100.5f * th);
            float startX = sim.Store.PosX[hWalker.Index];
            for (int t = 0; t < 60; t++) sim.Step(dt);
            if (sim.Store.PosX[hWalker.Index] <= startX + 20f || sim.Titans.TotalPropsCrushed == 0)
            {
                Console.Error.WriteLine($"[FAIL] Titan Right-of-Way or CrushableProps failed: moved={sim.Store.PosX[hWalker.Index] - startX}, crushed={sim.Titans.TotalPropsCrushed}");
                return 2715;
            }
        }

        // 3. Multi-Modal Convoy, Submarine DiveStamina, Sea-Mines, Jetstreams, Tidal Shoals & Corsairs
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 30000, fogEnabled: false);
            if (!sim.Naval.LastTopologyAudit.Passed || sim.Naval.JetstreamCount < 3)
            {
                Console.Error.WriteLine($"[FAIL] TopologyValidator failed: ratio={sim.Naval.LastTopologyAudit.ConnectedWaterRatio}, jets={sim.Naval.JetstreamCount}");
                return 2716;
            }

            // Multi-Modal Convoy (Road -> PortA -> CargoBarge -> PortB -> Dest) + Sky-Skiff to Sky-Citadel
            int s0 = sim.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.CaravanBazaar, 400f, 400f, 20, 20, initialAlloy: 1200f, initialFuel: 800f);
            int s1 = sim.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.FoundryHamlet, 700f, 400f, 35, 20, initialAlloy: 50f, initialFuel: 20f);
            int routeIdx = sim.Colony.CreateMultiModalSupplyRoute(sim, 0, s0, s1, ColonyResourceKind.Alloy, 480f, 400f, 620f, 400f, SupplyRouteMode.MultiModalSea);
            for (int t = 0; t < 600; t++) sim.Step(dt);
            if (routeIdx < 0 || sim.Colony.Routes[routeIdx].TripsCompleted < 1 || sim.Colony.Settlements.StockAlloy[s1] <= 100f)
            {
                Console.Error.WriteLine($"[FAIL] Multi-Modal Convoy failed to deliver: trips={sim.Colony.Routes[routeIdx].TripsCompleted}, alloy={sim.Colony.Settlements.StockAlloy[s1]}");
                return 2717;
            }

            // Cargo Barge sunk drops 50% Salvage Crate
            sim.Colony.Routes[routeIdx].CargoAmount = 200f;
            sim.Colony.DamageConvoy(routeIdx, 5000f, sim);
            if (sim.Naval.SalvageCrateCount == 0)
            {
                Console.Error.WriteLine("[FAIL] Sunk Cargo Barge did not spawn SalvageCrate.");
                return 2718;
            }

            // Submarine DiveStamina (120s max) & Sonar visibility & Sea-Mine IFF/Hover immunity
            var subDef = reg.GetUnit("dwf_nautilus")!;
            var hoverDef = reg.GetUnit("elf_wind_frigate")!;
            var monitorDef = reg.GetUnit("nav_dread_monitor")!;
            UnitHandle hSub = sim.Economy.SpawnFromDef(sim, subDef, 900f, 900f, 1, builtInstant: true);
            UnitHandle hHover = sim.Economy.SpawnFromDef(sim, hoverDef, 1100f, 900f, 1, builtInstant: true);
            UnitHandle hMon = sim.Economy.SpawnFromDef(sim, monitorDef, 1300f, 900f, 1, builtInstant: true);
            sim.Naval.TryDeploySonarBuoy(sim, 0, 920f, 900f, free: true);
            for (int t = 0; t < 35; t++) sim.Step(dt);
            if ((sim.Store.Flags[hSub.Index] & UnitFlags.Submerged) == 0 ||
                !CombatSystem.IsSubmergedVisibleToAlliance(sim, hSub.Index, 0))
            {
                Console.Error.WriteLine("[FAIL] Submarine submerged/sonar detection failed.");
                return 2719;
            }
            sim.Naval.SubStamina[hSub.Index].StaminaTicks = 2;
            for (int t = 0; t < 4; t++) sim.Step(dt);
            if (sim.Store.TargetDepthHeight[hSub.Index] < 0f || sim.Naval.SubStamina[hSub.Index].IsRecharging == 0)
            {
                Console.Error.WriteLine("[FAIL] Submarine did not auto-surface on 0 DiveStamina.");
                return 2720;
            }

            // Sea-Mine ignores Hover, hits Water ship
            sim.Naval.TryDeploySeaMineCluster(sim, 0, 1100f, 900f, free: true);
            sim.Naval.TryDeploySeaMineCluster(sim, 0, 1300f, 900f, free: true);
            float hoverHpBefore = sim.Store.Hp[hHover.Index];
            float monHpBefore = sim.Store.Hp[hMon.Index];
            sim.Step(dt);
            if (sim.Store.Hp[hHover.Index] < hoverHpBefore || sim.Store.Hp[hMon.Index] >= monHpBefore)
            {
                Console.Error.WriteLine("[FAIL] Sea-Mine failed Hover immunity or Water detonation.");
                return 2721;
            }

            // Freebooter Corsairs: Anti-Self-Plunder, Marque & Tier 4 Blueprint unlock
            if (sim.Naval.HavenCount == 0 ||
                sim.Naval.TrySignLetterOfMarque(sim, 0, 0, 0, MarqueTier.Tier1_Harass, out _) ||
                !sim.Naval.TrySignLetterOfMarque(sim, 0, 1, 0, MarqueTier.Tier1_Harass, out _))
            {
                Console.Error.WriteLine("[FAIL] Corsair Letter of Marque / Anti-Self-Plunder check failed.");
                return 2722;
            }
            int t3Haven = -1;
            for (int h = 0; h < sim.Naval.HavenCount; h++)
                if (sim.Naval.Havens[h].Tier >= 3) { t3Haven = h; break; }
            if (t3Haven >= 0)
            {
                sim.Naval.TryDestroyHaven(sim, t3Haven, 0, out bool bpUnlocked);
                if (!bpUnlocked || (sim.Naval.UnlockedMoonBrig[0] == 0 && sim.Naval.UnlockedCloudPhantom[0] == 0))
                {
                    Console.Error.WriteLine("[FAIL] Destroying T3/T4 Corsair Haven did not unlock unique blueprint.");
                    return 2723;
                }
            }
        }

        // 4. 0-Alloc ProceduralBoneRigEvaluator across Titans & Naval + Perf Check + Save/Load v8 + Audio count
        {
            Span<RigPartDrawCmd> rigCmds = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
            RigArchetypeKind[] checkArches =
            {
                RigArchetypeKind.TitanStrider, RigArchetypeKind.TitanRail, RigArchetypeKind.TitanSky,
                RigArchetypeKind.NavalSubmarine, RigArchetypeKind.NavalDreadMonitor, RigArchetypeKind.CorsairMoonBrig
            };
            foreach (var arch in checkArches)
            {
                var inp = new RigEvalInput
                {
                    Archetype = arch,
                    State = RigAnimState.Walk,
                    PrevState = RigAnimState.IdleBreathe,
                    CrossFade01 = 1f,
                    AnimTimeSec = 1.25f,
                    SpeedPx = 45f,
                    HpRatio = 0.85f,
                    BaseSizePx = 128f,
                    TitanDeployState = 2,
                    HasAetherCrystal = 1
                };
                int cnt = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, 1f, rigCmds);
                if (cnt == 0)
                {
                    Console.Error.WriteLine($"[FAIL] Rig evaluated 0 parts for {arch}.");
                    return 2724;
                }
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 400; i++)
                    ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, 1f, rigCmds);
                long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
                if (alloc > 0)
                {
                    Console.Error.WriteLine($"[FAIL] Rig allocated {alloc}B for {arch} (expected 0B).");
                    return 2725;
                }
            }

            // SaveGame v8 roundtrip
            using var saveSim = new SimWorld();
            saveSim.Initialize(map, reg, startingCredits: 10000, fogEnabled: false);
            saveSim.Naval.ForceSetTidalPhaseForTest(saveSim, TidalPhase.HighTide);
            byte[] saved = AcSaveGame.SaveToBytes(saveSim);
            using var loadSim = new SimWorld();
            var loader = new RwTmxLoader(vfs);
            AcSaveGame.LoadFromBytes(saved, loadSim, reg, loader);
            if (loadSim.Naval.CurrentTide != TidalPhase.HighTide)
            {
                Console.Error.WriteLine("[FAIL] AcSaveGame v8 did not preserve tidal phase.");
                return 2726;
            }

            string sfxDir = Path.Combine(gameData, "assets", "audio", "sfx");
            int sfxCount = Directory.GetFiles(sfxDir, "*.ogg", SearchOption.AllDirectories).Length;
            if (sfxCount < 42)
            {
                Console.Error.WriteLine($"[FAIL] Expected >= 42 CC0 SFX OGGs, got {sfxCount}.");
                return 2727;
            }
        }

        Console.WriteLine("=== Phase 27 Session 11 ALL CHECKS OK ===");
        return 0;
    }
}
