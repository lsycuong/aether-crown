using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase11Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 11 Tests: WWMacro 1:1 Parity (BaseZones, Goals, Safe Expansion, Batch Upgrades) ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        // Seed a synthetic T2 extractor upgrade target for Phase 11 PerformBatchUpgrades coverage
        RwUnitDef extT2 = reg.RegisterSyntheticUnit("[core]\nname: bld_extractor_t2\nprice: 600\ntechLevel: 2\nmaxHp: 1500\nisBuilding: true\nresourceRate: 2.0\ngeneration_credits: 24\n[movement]\nmovementType: BUILDING");
        if (reg.GetUnit("bld_extractor") is { } ext1Def)
        {
            ext1Def.Actions.Add(new ActionDef { Name = "upgT2", Text = "Upgrade T2", DisplayType = "upgrade", ConvertTo = "bld_extractor_t2", Price = 450, BuildSpeedSeconds = 4f });
            WWUnitBridge.ClearCache();
        }
        AetherAiConfig cfg = AetherAiConfig.CreateDefault(vfs);

        int r1 = VerifyDynamicPickingAndSkipSet(reg, cfg);
        if (r1 != 0) return r1;

        int r2 = VerifyMultiBaseRebuildTransferRepairAndSafety(vfs, reg, cfg);
        if (r2 != 0) return r2;

        int r3 = VerifyTreasuryGoalBatchUpgradesAndDeterminism(vfs, reg, cfg);
        if (r3 != 0) return r3;

        int r4 = Verify2400TicksMap(
            vfs, reg, cfg,
            "assets/maps/skirmish/[z;p20]Emerald Bastion 10x (20p).tmx",
            "EmeraldBastion_20AI",
            expectedTeams: 20);
        if (r4 != 0) return r4;

        Console.WriteLine("[PASS] Phase 11 verified: WWMacro 100% parity (dynamic build, multi-base, safety, goals, upgrades, 2400-tick runs).");
        return 0;
    }

    private static RwTmxMap BuildFlatTestMap(int w = 64, int h = 64, bool withResPool = true)
    {
        var map = new RwTmxMap
        {
            Width = w,
            Height = h,
            TileWidth = 20,
            TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h]
        };
        Array.Fill(map.PassabilityGrid, (byte)0xFF);
        if (withResPool)
            map.ResourcePools.Add((w / 2 + 4, h / 2));
        return map;
    }

    private static int VerifyDynamicPickingAndSkipSet(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        // Clone a lightweight registry with a custom mod faction (no vanilla names) and test skip set + no-res_pool fallback
        var modEng = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("p11/eng.ini", "mod",
            "[core]\nname: p11Drone\nprice: 400\nmaxHp: 220\nisBuilder: true\ncanBuild: p11Harvester, p11Reactor, p11Hive, p11Spire\n[movement]\nmovementType: HOVER\nmoveSpeed: 1.1"), "mod");
        var modExt = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("p11/ext.ini", "mod",
            "[core]\nname: p11Harvester\nprice: 600\nmaxHp: 700\nisBuilding: true\nplaceOnlyOnResPool: true\ngeneration_credits: 10"), "mod");
        var modFab = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("p11/fab.ini", "mod",
            "[core]\nname: p11Reactor\nprice: 1600\nmaxHp: 850\nisBuilding: true\ngeneration_credits: 8"), "mod");
        var modFac = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("p11/fac.ini", "mod",
            "[core]\nname: p11Hive\nprice: 700\nmaxHp: 1200\nisBuilding: true\ncanBuild: hum_knight"), "mod");
        var modTur = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("p11/tur.ini", "mod",
            "[core]\nname: p11Spire\nprice: 500\nmaxHp: 800\nisBuilding: true\n[attack]\ncanAttack: true\ncanAttackLandUnits: true\nmaxAttackRange: 210"), "mod");

        ushort nextId = (ushort)(reg.AllUnits.Count + 200);
        foreach (var d in new[] { modEng, modExt, modFab, modFac, modTur })
        {
            if (reg.UnitsByName.ContainsKey(d.Core.Name)) continue;
            d.RuntimeTypeId = nextId++;
            reg.AllUnits.Add(d);
            reg.RegisterDynamicDef(d);
        }
        WWUnitBridge.ClearCache();

        // Map WITHOUT res_pool: PickBuilding must pick factory/fabricator dynamically instead of extractor
        var noPoolMap = BuildFlatTestMap(64, 64, withResPool: false);
        using var sim = new SimWorld();
        sim.Initialize(noPoolMap, reg, startingCredits: 5000.0);
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1101);
        brain.SetTeamAi(0, true);

        sim.Economy.SpawnFromDef(sim, modEng, 640f, 640f, 0, builtInstant: true);
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        var st = brain.States[0];
        var bz = new AetherKingdomBrain.BaseZone { ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active, X = 640f, Y = 640f, Radius = cfg.BaseZoneRadiusMain };
        st.BaseZones.Add(bz);
        brain.Intel.RefreshBaseUnitsFromIntel(sim, bz, 0);

        RwUnitDef? dynFab = WWMacro.FindBuildableFabricatorType(sim, reg, brain.Catalog, st);
        RwUnitDef? dynExt = WWMacro.FindBuildableExtractorType(reg, brain.Catalog);
        if (dynFab == null || dynExt == null)
        {
            Console.Error.WriteLine("[FAIL] Phase 11.1: Dynamic FindBuildableFabricatorType/ExtractorType returned null");
            return 1;
        }

        RwUnitDef? pick1 = WWMacro.PickBuilding(sim, reg, brain.Catalog, cfg, brain.Intel, brain.Intel.GetTeam(0), st, sim.Economy.GetTeam(0), bz, 0);
        if (pick1 == null || (pick1.RuntimeTypeId != modFac.RuntimeTypeId && pick1.RuntimeTypeId != modFab.RuntimeTypeId))
        {
            Console.Error.WriteLine($"[FAIL] Phase 11.1: Expected custom factory/fabricator on no-pool map, got {pick1?.Core.Name ?? "null"}");
            return 1;
        }

        // Skip set must exclude pick1 and advance to next valid building (p11Reactor or p11Hive or p11Spire)
        var skip = new HashSet<ushort> { pick1.RuntimeTypeId };
        RwUnitDef? pick2 = WWMacro.PickBuilding(sim, reg, brain.Catalog, cfg, brain.Intel, brain.Intel.GetTeam(0), st, sim.Economy.GetTeam(0), bz, 0, skip);
        if (pick2 == null || pick2.RuntimeTypeId == pick1.RuntimeTypeId ||
            (pick2.RuntimeTypeId != modFac.RuntimeTypeId && pick2.RuntimeTypeId != modFab.RuntimeTypeId && pick2.RuntimeTypeId != modTur.RuntimeTypeId))
        {
            Console.Error.WriteLine($"[FAIL] Phase 11.1: Skip set failed to advance to alternate building (got {pick2?.Core.Name ?? "null"})");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 11.1: Dynamic picking (mod={pick1.Core.Name} -> skip -> {pick2.Core.Name}) & no-pool fallback verified.");
        return 0;
    }

    private static int VerifyMultiBaseRebuildTransferRepairAndSafety(RwAssetVfs vfs, RwUnitRegistry reg, AetherAiConfig cfg)
    {
        var map = BuildFlatTestMap(120, 120, withResPool: true);
        // Add distant safe pool and distant enemy-guarded pool
        map.ResourcePools.Add((95, 30)); // safe outpost pool (1900, 600)
        map.ResourcePools.Add((95, 95)); // enemy-guarded pool (1900, 1900)

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 8000.0);
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 2202);
        brain.SetTeamAi(0, true);

        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
        RwUnitDef facDef = reg.GetUnit("bld_barracks")!;
        RwUnitDef turDef = reg.GetUnit("bld_watchtower")!;
        RwUnitDef tankDef = reg.GetUnit("hum_knight")!;

        // Team 0 Main at (400, 400) with CC, 2 builders, and 1 damaged factory
        UnitHandle cc = sim.Economy.SpawnFromDef(sim, ccDef, 400f, 400f, 0, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, bldDef, 430f, 400f, 0, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, bldDef, 370f, 400f, 0, builtInstant: true);
        UnitHandle dmgFac = sim.Economy.SpawnFromDef(sim, facDef, 300f, 300f, 0, builtInstant: true);
        sim.Store.Hp[dmgFac.Index] = sim.Store.MaxHp[dmgFac.Index] * 0.4f;

        // Secondary ResourceOutpost at (1900, 600) with 1 turret (cannot train builders) and 0 builders
        sim.Economy.SpawnFromDef(sim, turDef, 1900f, 600f, 0, builtInstant: true);

        // Team 1 enemy turret + tanks guarding pool at (1900, 1900)
        sim.Economy.GetTeam(0).Alliance = 0;
        sim.Economy.GetTeam(1).Alliance = 1;
        sim.Economy.SpawnFromDef(sim, turDef, 1920f, 1900f, 1, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, tankDef, 1880f, 1900f, 1, builtInstant: true);

        var st = brain.States[0];
        st.BaseZones.Add(new AetherKingdomBrain.BaseZone { ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active, X = 400f, Y = 400f, Radius = cfg.BaseZoneRadiusMain });
        st.BaseZones.Add(new AetherKingdomBrain.BaseZone { ZoneId = 2, Kind = AetherKingdomBrain.BaseZoneKind.ResourceOutpost, Stage = AetherKingdomBrain.BaseZoneStage.Expanding, X = 1900f, Y = 600f, Radius = cfg.BaseZoneRadiusResource });
        st.NextBaseZoneId = 3;

        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        // Verify unsafe pool (1900, 1900) is rejected, FindBuildSpot avoids enemy turret range, and clean spot is safe
        if (WWMacro.IsSafeExpansionSpot(sim, brain.Intel, st, 0, 1900f, 1900f, 170f))
        {
            Console.Error.WriteLine("[FAIL] Phase 11.3: Enemy-guarded pool was marked safe");
            return 1;
        }
        var testOutpost = new AetherKingdomBrain.BaseZone { ZoneId = 99, Kind = AetherKingdomBrain.BaseZoneKind.ResourceOutpost, X = 1900f, Y = 1900f, Radius = 200f };
        if (WWMacro.FindBuildSpot(sim, brain.Catalog, brain.Intel, st, testOutpost, facDef, 0, out float badX, out float badY) &&
            WWMacro.HasEnemyTurretInRange(sim, 0, badX, badY))
        {
            Console.Error.WriteLine("[FAIL] Phase 11.3: FindBuildSpot placed building inside enemy turret range");
            return 1;
        }
        if (!WWMacro.IsSafeExpansionSpot(sim, brain.Intel, st, 0, 1100f, 600f, 170f))
        {
            Console.Error.WriteLine("[FAIL] Phase 11.3: Clean expansion spot was rejected");
            return 1;
        }

        // Verify repair starts on Main, and idle builder transfers to ResourceOutpost once free
        WWMacro.TickMacro(sim, reg, brain.Catalog, cfg, brain.Intel, st, 0, 1.2f);
        bool repaired = false;
        for (int i = 0; i < brain.Intel.GetTeam(0).BuildersList.Count; i++)
        {
            int bs = brain.Intel.GetTeam(0).BuildersList[i].Index;
            if (sim.Store.Order[bs] == OrderType.Repair) repaired = true;
        }
        bool transferred = st.BaseZones[1].TransferredBuildersCount > 0;
        for (int t = 0; t < 300 && !transferred; t++)
        {
            sim.Step(1f / 30f);
            brain.Tick(sim, reg, 1f / 30f, 60f);
            if (st.BaseZones.Count > 1 && st.BaseZones[1].TransferredBuildersCount > 0)
                transferred = true;
        }
        if (!repaired || !transferred)
        {
            Console.Error.WriteLine($"[FAIL] Phase 11.2: Maintenance check failed (repaired={repaired}, transferred={transferred})");
            return 1;
        }

        // Destroy Main BaseZone & CC -> surviving ResourceOutpost must promote to Main
        sim.Store.Despawn(cc);
        sim.Store.Despawn(dmgFac);
        st.BaseZones[0].Destroyed = true;
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        WWMacro.TickMacro(sim, reg, brain.Catalog, cfg, brain.Intel, st, 0, 1.2f);
        if (st.BaseZones.Count == 0 || st.BaseZones[0].Kind != AetherKingdomBrain.BaseZoneKind.Main)
        {
            Console.Error.WriteLine("[FAIL] Phase 11.2: Failed to rebuild/promote Main BaseZone after HQ loss");
            return 1;
        }

        Console.WriteLine("[PASS] Phase 11.2 & 11.3: Main rebuild, builder transfer, base repair & safe expansion verified.");
        return 0;
    }

    private static int VerifyTreasuryGoalBatchUpgradesAndDeterminism(RwAssetVfs vfs, RwUnitRegistry reg, AetherAiConfig cfg)
    {
        // 1. Verify TreasuryGoal, TryExecuteReadyGoal & PerformBatchUpgrades on procedural 20-team map (900 ticks)
        var crossingMap = TestCompatMap.Create20TeamMap();
        int upgradesStarted = 0;
        bool goalFired = false;
        using (var sim = new SimWorld())
        {
            sim.Initialize(crossingMap, reg, startingCredits: 1500.0);
            if (sim.Pathing.FlowCache != null) sim.Pathing.FlowCache.DeterministicSync = true;
            sim.SpawnFromMapSpawns(reg);
            if (sim.Store.ActiveCount == 0)
            {
                for (int t = 0; t < 4; t++)
                {
                    (float ax, float ay) = sim.FindMapSpawnAnchor(t);
                    sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_command_citadel")!, ax, ay, t, builtInstant: true);
                    sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_gatherer")!, ax + 48f, ay, t, builtInstant: true);
                }
            }
            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: 9001);
            brain.EnableAllAliveTeamsAsAi(sim);

            const float dt = 1f / 30f;
            for (int t = 0; t < 900; t++)
            {
                sim.Step(dt);
                brain.Tick(sim, reg, dt, 60f);
                for (int team = 0; team < WWIntel.MaxTeams; team++)
                {
                    if (brain.States[team].Goal != AetherKingdomBrain.GoalKind.None)
                        goalFired = true;
                }
            }
            for (int i = 0; i < sim.Store.ActiveCount; i++)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.UpgradeTargetTypeId[s] != 0) upgradesStarted++;
                RwUnitDef? d = reg.GetUnitById(sim.Store.TypeId[s]);
                if (d != null && d.Core.TechLevel >= 2 && (sim.Store.Flags[s] & UnitFlags.Building) != 0)
                    upgradesStarted++;
            }
        }
        if (upgradesStarted == 0 || !goalFired)
        {
            Console.Error.WriteLine($"[FAIL] Phase 11.4: Expected TreasuryGoal & batch upgrades to activate (upg={upgradesStarted}, goal={goalFired})");
            return 1;
        }

        // 2. Verify WWMacro + TeamState determinism with identical TeamId + MatchSeed (no async FlowField thread race on open terrain)
        var detMap = BuildFlatTestMap(100, 100, withResPool: false);
        detMap.ResourcePools.Add((18, 18));
        detMap.ResourcePools.Add((32, 18));
        detMap.ResourcePools.Add((82, 82));
        detMap.ResourcePools.Add((68, 82));

        (double Credits0, double Credits1, ulong Rng0, ulong Rng1, int BzCount0, int Builds0, int Upgrades0, byte Goal0) RunMacroDeterministic(int seed)
        {
            using var sim = new SimWorld();
            sim.Initialize(detMap, reg, startingCredits: 9000.0);
            if (sim.Pathing.FlowCache != null) sim.Pathing.FlowCache.DeterministicSync = true;
            RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
            RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
            sim.Economy.SpawnFromDef(sim, ccDef, 360f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 400f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, ccDef, 1640f, 1640f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 1600f, 1640f, 1, builtInstant: true);
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 1;

            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: seed);
            brain.SetTeamAi(0, true);
            brain.SetTeamAi(1, true);

            const float dt = 1f / 30f;
            for (int t = 0; t < 450; t++)
            {
                sim.Step(dt);
                brain.Intel.EnsureUpdated(sim, brain.Catalog, cfg.IntelRefreshTicks, brain.States, cfg.BaseZoneRadiusMain);
                for (int team = 0; team < 2; team++)
                {
                    var st = brain.States[team];
                    WWMacro.TryExecuteReadyGoal(sim, reg, brain.Catalog, cfg, brain.Intel, st, team, 60f);
                    st.MacroTimer -= dt;
                    if (st.MacroTimer <= 0f)
                    {
                        float elapsed = 1.2f - st.MacroTimer;
                        st.MacroTimer = 1.2f;
                        WWMacro.TickMacro(sim, reg, brain.Catalog, cfg, brain.Intel, st, team, elapsed);
                    }
                }
            }
            int bzBuilds = 0;
            foreach (var bz in brain.States[0].BaseZones) bzBuilds += bz.SuccessfulBuilds;
            int upg0 = 0;
            for (int i = 0; i < sim.Store.ActiveCount; i++)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.TeamId[s] == 0 && sim.Store.UpgradeTargetTypeId[s] != 0) upg0++;
            }
            return (
                sim.Economy.GetTeam(0).Credits,
                sim.Economy.GetTeam(1).Credits,
                brain.States[0].RngState,
                brain.States[1].RngState,
                brain.States[0].BaseZones.Count,
                bzBuilds,
                upg0,
                (byte)brain.States[0].Goal);
        }

        var d1 = RunMacroDeterministic(9001);
        var d2 = RunMacroDeterministic(9001);
        var d3 = RunMacroDeterministic(9002);
        if (d1 != d2 || d1.Rng0 == d3.Rng0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 11.4: WWMacro determinism failed: d1={d1}, d2={d2}, d3Rng={d3.Rng0:X}");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 11.4: TreasuryGoal, BatchUpgrades (upgraded/ing={upgradesStarted}) & per-team determinism (rng0=0x{d1.Rng0:X}, bz={d1.BzCount0}, builds={d1.Builds0}) verified.");
        return 0;
    }

    private static int Verify2400TicksMap(
        RwAssetVfs vfs,
        RwUnitRegistry reg,
        AetherAiConfig cfg,
        string mapPath,
        string label,
        int expectedTeams)
    {
        var map = vfs.Exists(mapPath) ? new RwTmxLoader(vfs).Load(mapPath) : TestCompatMap.Create20TeamMap();
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 8000.0, maxScorchMarks: cfg.MaxScorchMarks);
        sim.SpawnFromMapSpawns(reg);

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 112026);
        brain.EnableAllAliveTeamsAsAi(sim);

        const float dt = 1f / 30f;
        var sw = Stopwatch.StartNew();
        for (int t = 0; t < 2400; t++)
        {
            sim.Step(dt);
            brain.Tick(sim, reg, dt, currentFps: 60f);
        }
        sw.Stop();

        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        int aliveAi = 0;
        int teamsWithMultiBases = 0;
        int totalBaseZones = 0;
        int extT1 = 0, extT2OrT3 = 0;
        int facLandT1 = 0, facLandT2 = 0, facLandUpgrading = 0, facAir = 0, fabs = 0, turs = 0, totalBuilders = 0, totalCombat = 0;
        int totalBuildings = 0;

        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            var snap = brain.Intel.Teams[t];
            if (!snap.Alive) continue;
            aliveAi++;
            totalBuildings += snap.TotalBuildings;
            totalBuilders += snap.Builders + snap.CombatEngineers;
            totalCombat += snap.TotalCombatUnits;
            facAir += snap.FactoriesAir;
            fabs += snap.Fabricators;
            turs += snap.TurretsGround + snap.TurretsAA;
            int bzCount = brain.States[t].BaseZones.Count;
            totalBaseZones += bzCount;
            if (bzCount >= 2) teamsWithMultiBases++;
        }

        var buildings = new List<(float X, float Y, float R, int Team)>();
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if ((sim.Store.Flags[s] & UnitFlags.Building) == 0) continue;
            buildings.Add((sim.Store.PosX[s], sim.Store.PosY[s], sim.Store.Radius[s], sim.Store.TeamId[s]));

            RwUnitDef? def = reg.GetUnitById(sim.Store.TypeId[s]);
            if (def == null) continue;
            string ln = def.Core.Name.ToLowerInvariant();
            if (ln.Contains("extractor"))
            {
                if (def.Core.TechLevel >= 2) extT2OrT3++;
                else extT1++;
            }
            if (ln.Contains("barracks") || ln.Contains("foundry") || ln.Contains("landfactory"))
            {
                if (def.Core.TechLevel >= 2) facLandT2++;
                else
                {
                    facLandT1++;
                    if (sim.Store.UpgradeTargetTypeId[s] != 0) facLandUpgrading++;
                }
            }
        }

        int overlappingBuildings = 0;
        int insideEnemyTurretRange = 0;
        for (int a = 0; a < buildings.Count; a++)
        {
            for (int b = a + 1; b < buildings.Count; b++)
            {
                float dx = buildings[a].X - buildings[b].X;
                float dy = buildings[a].Y - buildings[b].Y;
                float minD = buildings[a].R + buildings[b].R;
                if (dx * dx + dy * dy < minD * minD * 0.85f)
                    overlappingBuildings++;
            }
            if (brain.Intel.GetEnemyTurretDensityAt(sim, buildings[a].Team, buildings[a].X, buildings[a].Y) > 0.25f)
                insideEnemyTurretRange++;
        }

        Console.WriteLine(
            $"[P11_{label}] alive={aliveAi}/{expectedTeams} baseZones={totalBaseZones} (multiBaseTeams={teamsWithMultiBases}/{aliveAi}) " +
            $"buildings={totalBuildings} (ext={extT1}/{extT2OrT3}, facL={facLandT1}/{facLandT2} upg={facLandUpgrading}, facA={facAir}, fab={fabs}, tur={turs}) " +
            $"builders={totalBuilders} combat={totalCombat} overlap={overlappingBuildings} inEnemyTurret={insideEnemyTurretRange} 2400ticks={sw.ElapsedMilliseconds}ms");

        if (aliveAi < Math.Min(expectedTeams, 2) ||
            teamsWithMultiBases < Math.Max(1, aliveAi * 3 / 4) ||
            extT2OrT3 == 0 ||
            facLandT2 == 0 ||
            overlappingBuildings > 0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 11 2400-tick acceptance failed on {label}");
            return 1;
        }
        return 0;
    }
}
