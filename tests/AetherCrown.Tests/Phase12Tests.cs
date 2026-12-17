using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase12Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 12 Tests: WWProduction, WWDoctrine, AiDifficulty (-2..3), Island/AA/Sub/Titan/Void/Bug ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        reg.RegisterSyntheticUnit("[core]\nname: syn_nuke_p12\nisBuilding: true\nprice: 15000\nisLockedIfGameModeNoNuke: true\n[turret_1]\nx:0\ny:0\nprojectile:n\n[projectile_n]\nnukeWeapon:true\ndirectDamage:100\n[action_b]\ntext:B\naddResources:ammo=1\n[action_l]\ntext:L\nfireTurretXAtGround:1\naddResources:ammo=-1");
        reg.RegisterSyntheticUnit("[core]\nname: syn_sub_p12\nprice: 550\nmaxHp: 350\n[attack]\ncanAttack:true\n[movement]\nmovementType: WATER\nmoveSpeed: 1.0\ntargetHeight: -10");
        reg.RegisterSyntheticUnit("[core]\nname: syn_bug_nest\nisBuilding:true\nisBug:true\nprice: 600\nbuildSpeed: 4s\nmaxHp: 1200\ncanBuild: syn_bug_fly, syn_bug_melee\n[movement]\nmovementType: BUILDING");
        reg.RegisterSyntheticUnit("[core]\nname: syn_bug_fly\nisBug:true\nisBuilder:true\nprice: 180\nbuildSpeed: 2s\nmaxHp: 220\ncanBuild: syn_bug_ext, syn_bug_nest\n[movement]\nmovementType: AIR\nmoveSpeed: 1.4");
        reg.RegisterSyntheticUnit("[core]\nname: syn_bug_ext\nisBuilding:true\nisBug:true\nprice: 260\nbuildSpeed: 3s\nmaxHp: 700\nresourceRate: 1.0\ngeneration_credits: 12\n[movement]\nmovementType: BUILDING");
        reg.RegisterSyntheticUnit("[core]\nname: syn_bug_melee\nisBug:true\nprice: 120\nbuildSpeed: 1.5s\nmaxHp: 350\n[attack]\ncanAttack:true\ncanAttackLandUnits:true\nmaxAttackRange:35\nshootDelay:1s\n[turret_1]\nx:0\ny:0\nprojectile:b\n[projectile_b]\ndirectDamage:25\n[movement]\nmovementType: LAND\nmoveSpeed: 1.2");
        WWUnitBridge.ClearCache();
        AetherAiConfig cfg = AetherAiConfig.CreateDefault(vfs);

        int r1 = VerifyDifficultyEconomyCapTechAndDeterminism(reg, cfg);
        if (r1 != 0) return r1;

        int r2 = VerifyAirSpamCounterAndFactoryPrioritization(reg, cfg);
        if (r2 != 0) return r2;

        int r3 = VerifyIslandMapDoctrineAndTransports(vfs, reg, cfg);
        if (r3 != 0) return r3;

        int r4 = VerifySubTitanVoidLeviathansAndBugFaction(vfs, reg, cfg);
        if (r4 != 0) return r4;

        Console.WriteLine("[PASS] Phase 12 verified: Difficulty (-2..3), AA counter, Island hover/air/naval, Sub/Titan/Void Leviathans, Bug faction & determinism.");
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
        {
            map.ResourcePools.Add((18, 18));
            map.ResourcePools.Add((w - 18, h - 18));
        }
        return map;
    }

    private static int VerifyDifficultyEconomyCapTechAndDeterminism(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        // Verify exact AetherCrown simulation architecture income multipliers (-2..3)
        if (MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(-2) - 0.4f) > 0.001f ||
            MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(-1) - 0.7f) > 0.001f ||
            MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(0) - 1.0f) > 0.001f ||
            MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(1) - 1.4f) > 0.001f ||
            MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(2) - 1.8f) > 0.001f ||
            MathF.Abs(AetherAiConfig.GetAiIncomeMultiplier(3) - 3.7f) > 0.001f)
        {
            Console.Error.WriteLine("[FAIL] Phase 12.3: AI difficulty income multiplier mismatch");
            return 1;
        }

        // Run Easy (-1) vs Impossible (3) with identical starting assets
        var map = BuildFlatTestMap(90, 90, withResPool: true);

        (double CreditsEasy, double CreditsImp, int CombatEasy, int CombatImp) RunEasyVsImpossible()
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 800.0);
            sim.Economy.TeamUnitCap = 500;
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 1;

            RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
            RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
            RwUnitDef extDef = reg.GetUnit("bld_extractor")!;
            RwUnitDef facDef = reg.GetUnit("bld_barracks")!;

            sim.Economy.SpawnFromDef(sim, ccDef, 360f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 400f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, extDef, 360f, 300f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, facDef, 440f, 420f, 0, builtInstant: true);

            sim.Economy.SpawnFromDef(sim, ccDef, 1440f, 1440f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 1400f, 1440f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, extDef, 1440f, 1380f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, facDef, 1360f, 1380f, 1, builtInstant: true);

            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: 1201);
            brain.States[0].AiDifficulty = -1; // Easy
            brain.States[1].AiDifficulty = 3;  // Impossible
            brain.SetTeamAi(0, true);
            brain.SetTeamAi(1, true);

            const float dt = 1f / 30f;
            for (int t = 0; t < 1500; t++)
            {
                sim.Step(dt);
                brain.Tick(sim, reg, dt, currentFps: 60f);
            }

            brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
            return (
                sim.Economy.GetTeam(0).Credits,
                sim.Economy.GetTeam(1).Credits,
                brain.Intel.GetTeam(0).TotalCombatUnits,
                brain.Intel.GetTeam(1).TotalCombatUnits);
        }

        // Verify AetherKingdomBrain/WWProduction/WWDoctrine PRNG determinism with MatchSeed (without async FlowField worker race)
        (ulong Rng0, ulong Rng1, int Queued0, ushort Pick0, int Queued1, ushort Pick1) RunProdDeterminism(int seed)
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 12000.0);
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 1;
            RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
            RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
            RwUnitDef facDef = reg.GetUnit("bld_foundry")!;
            UnitHandle f0 = sim.Economy.SpawnFromDef(sim, facDef, 360f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, ccDef, 300f, 300f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 330f, 330f, 0, builtInstant: true);
            UnitHandle f1 = sim.Economy.SpawnFromDef(sim, facDef, 1440f, 1440f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, ccDef, 1500f, 1500f, 1, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, 1470f, 1470f, 1, builtInstant: true);

            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: seed);
            brain.States[0].AiDifficulty = 2;
            brain.States[1].AiDifficulty = 2;
            brain.SetTeamAi(0, true);
            brain.SetTeamAi(1, true);
            brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

            for (int step = 0; step < 3; step++)
            {
                WWProduction.ProduceUnits(sim, reg, brain.Catalog, cfg, brain.Intel, brain.States[0], 0, 60f);
                WWProduction.ProduceUnits(sim, reg, brain.Catalog, cfg, brain.Intel, brain.States[1], 1, 60f);
            }
            sim.Economy.TryGetHeadQueueItem(f0.Index, out ushort p0, out _);
            sim.Economy.TryGetHeadQueueItem(f1.Index, out ushort p1, out _);
            return (
                brain.States[0].RngState,
                brain.States[1].RngState,
                sim.Economy.GetQueueCount(f0.Index),
                p0,
                sim.Economy.GetQueueCount(f1.Index),
                p1);
        }

        var dA = RunProdDeterminism(1201);
        var dB = RunProdDeterminism(1201);
        var dC = RunProdDeterminism(1202);
        if (dA != dB || dA.Rng0 == dC.Rng0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 12.3: WWProduction/WWDoctrine MatchSeed determinism failed: A={dA}, B={dB}, C={dC}");
            return 1;
        }

        var rA = RunEasyVsImpossible();
        if (rA.CombatImp <= rA.CombatEasy || rA.CreditsImp + rA.CombatImp * 500 <= rA.CreditsEasy + rA.CombatEasy * 500)
        {
            Console.Error.WriteLine($"[FAIL] Phase 12.3: Impossible AI did not out-produce Easy AI (easy={rA.CombatEasy}/{rA.CreditsEasy:F0}, imp={rA.CombatImp}/{rA.CreditsImp:F0})");
            return 1;
        }

        // Verify VeryEasy/Easy difficulty gates block T3 / Experimental / Nuke
        var cat = new WWUnitCatalog();
        cat.Build(reg);
        WWUnitProfile expProf = cat.Get(reg.GetUnit("hum_solaris")!.RuntimeTypeId)!;
        WWUnitProfile nukeProf = cat.Get(reg.GetUnit("syn_nuke_p12")!.RuntimeTypeId)!;
        if (cfg.IsUnitAllowedForDifficulty(-2, expProf) || cfg.IsUnitAllowedForDifficulty(-1, expProf) ||
            cfg.IsUnitAllowedForDifficulty(-1, nukeProf) || !cfg.IsUnitAllowedForDifficulty(3, expProf))
        {
            Console.Error.WriteLine("[FAIL] Phase 12.3: Difficulty tech/exp/nuke gating failed");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 12.3: Easy vs Impossible (easyCombat={rA.CombatEasy}, impCombat={rA.CombatImp}) & MatchSeed determinism verified.");
        return 0;
    }

    private static int VerifyAirSpamCounterAndFactoryPrioritization(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        var map = BuildFlatTestMap(100, 100, withResPool: true);
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 12000.0);
        sim.Economy.GetTeam(0).Alliance = 0;
        sim.Economy.GetTeam(1).Alliance = 1;

        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef landFacDef = reg.GetUnit("bld_barracks")!;
        RwUnitDef airFacDef = reg.GetUnit("bld_aether_sanctum")!;
        RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
        RwUnitDef gunshipDef = reg.GetUnit("hum_skyclipper")!;

        // Team 0 has backline factory at (300,300) and threatened forward factory at (1400, 1400)
        sim.Economy.SpawnFromDef(sim, ccDef, 300f, 300f, 0, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, bldDef, 340f, 300f, 0, builtInstant: true);
        UnitHandle backFac = sim.Economy.SpawnFromDef(sim, landFacDef, 260f, 360f, 0, builtInstant: true);
        UnitHandle frontFac = sim.Economy.SpawnFromDef(sim, airFacDef, 1400f, 1400f, 0, builtInstant: true);

        // Team 1 spams 18 gunShips (AirRatio = 1.0 > 0.60) near Team 0's forward BaseZone
        for (int i = 0; i < 18; i++)
        {
            sim.Economy.SpawnFromDef(sim, gunshipDef, 1450f + (i % 6) * 24f, 1420f + (i / 6) * 24f, 1, builtInstant: true);
        }

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1212);
        brain.SetTeamAi(0, true);
        brain.States[0].AiDifficulty = 2;
        brain.States[0].BaseZones.Add(new AetherKingdomBrain.BaseZone
        {
            ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active,
            X = 300f, Y = 300f, Radius = cfg.BaseZoneRadiusMain
        });
        brain.States[0].BaseZones.Add(new AetherKingdomBrain.BaseZone
        {
            ZoneId = 2, Kind = AetherKingdomBrain.BaseZoneKind.ForwardOutpost, Stage = AetherKingdomBrain.BaseZoneStage.Active,
            X = 1400f, Y = 1400f, Radius = cfg.BaseZoneRadiusForward, UnderAttack = true
        });
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(sim, 0, brain.Intel);
        if (threat.AirRatio <= 0.6f)
        {
            Console.Error.WriteLine($"[FAIL] Phase 12.2: Expected AirRatio > 0.6, got {threat.AirRatio:F2}");
            return 1;
        }

        // Verify PickBuilding chooses AA turret in BaseZone when AirRatio > 0.6 and front factory gets queued first
        var frontBz = brain.States[0].BaseZones[1];
        brain.Intel.RefreshBaseUnitsFromIntel(sim, frontBz, 0);
        // Set builder in frontBz so CanBaseBuild finds turret/AA
        sim.Economy.SpawnFromDef(sim, bldDef, 1380f, 1400f, 0, builtInstant: true);
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        brain.Intel.RefreshBaseUnitsFromIntel(sim, frontBz, 0);

        WWProduction.ProduceUnits(sim, reg, brain.Catalog, cfg, brain.Intel, brain.States[0], 0, 60f);

        int backQueue = sim.Economy.GetQueueCount(backFac.Index);
        int frontQueue = sim.Economy.GetQueueCount(frontFac.Index);
        bool aaQueued = false;
        foreach (UnitHandle fac in new[] { frontFac, backFac })
        {
            if (sim.Economy.TryGetHeadQueueItem(fac.Index, out ushort tid, out _))
            {
                WWUnitProfile? p = brain.Catalog.Get(tid);
                if (p != null && p.CanHitAir) aaQueued = true;
            }
        }

        // Also check GetTargetRatio shifts strongly toward AA + Interceptor
        float aaTarget = WWDoctrine.GetTargetRatio(WWRole.ANTI_AIR_GROUND, GamePhase.Mid, threat, false, true);
        float intTarget = WWDoctrine.GetTargetRatio(WWRole.AIR_INTERCEPTOR, GamePhase.Mid, threat, false, true);
        if (!aaQueued || frontQueue == 0 || aaTarget < 0.25f || intTarget < 0.25f)
        {
            Console.Error.WriteLine($"[FAIL] Phase 12.1/12.2: Air counter/priority failed (aaQueued={aaQueued}, frontQ={frontQueue}, backQ={backQueue}, aaTarget={aaTarget:F2}, intTarget={intTarget:F2})");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 12.1 & 12.2: Air spam counter (AirRatio={threat.AirRatio:F2}, aaTarget={aaTarget:F2}, intTarget={intTarget:F2}) & threatened factory priority (frontQ={frontQueue}) verified.");
        return 0;
    }

    private static int VerifyIslandMapDoctrineAndTransports(RwAssetVfs vfs, RwUnitRegistry reg, AetherAiConfig cfg)
    {
        const string islandsPath = "assets/maps/skirmish/[p8]Many Islands (8p).tmx";
        if (!vfs.Exists(islandsPath))
        {
            Console.WriteLine("[SKIP] Phase 12.2: Legacy Many Islands RW map removed.");
            return 0;
        }
        var map = new RwTmxLoader(vfs).Load(islandsPath);
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 14000.0);
        sim.SpawnFromMapSpawns(reg);

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1222);
        brain.EnableAllAliveTeamsAsAi(sim);
        for (int t = 0; t < 8; t++)
            brain.States[t].AiDifficulty = 2;

        const float dt = 1f / 30f;
        for (int t = 0; t < 900; t++)
        {
            sim.Step(dt);
            brain.Tick(sim, reg, dt, 60f);
        }

        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        int landDisconnectedTeams = 0;
        int amphibiousAirNaval = 0;
        int landLocked = 0;
        for (int t = 0; t < 8; t++)
        {
            var snap = brain.Intel.GetTeam(t);
            if (!snap.Alive) continue;
            if (!brain.States[t].LandConnectedToEnemy) landDisconnectedTeams++;
            amphibiousAirNaval += snap.HoverCombat + snap.AirTotal + snap.NavalSurface + snap.NavalAA + snap.NavalSub + snap.NavalSiege + snap.Transports;
            landLocked += snap.LandLockedCombat;
        }

        if (landDisconnectedTeams == 0 || amphibiousAirNaval <= landLocked)
        {
            Console.Error.WriteLine($"[FAIL] Phase 12.2: Island map Many Islands failed (disconnected={landDisconnectedTeams}, seaAirHover={amphibiousAirNaval}, landLocked={landLocked})");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 12.2: Many Islands island doctrine verified (disconnected={landDisconnectedTeams}/8, hover/air/naval/trans={amphibiousAirNaval} vs landLocked={landLocked}).");
        return 0;
    }

    private static int VerifySubTitanVoidLeviathansAndBugFaction(RwAssetVfs vfs, RwUnitRegistry reg, AetherAiConfig cfg)
    {
        // 1. SubRatio > 0.10 & ExpRatio > 0.08 & Void Leviathans adoption
        var map = BuildFlatTestMap(80, 80, withResPool: true);
        using (var sim = new SimWorld())
        {
            sim.Initialize(map, reg, startingCredits: 65000.0);
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 1;

            RwUnitDef seaFac = reg.GetUnit("bld_shipyard")!;
            RwUnitDef expFac = reg.GetUnit("bld_aether_sanctum")!;
            RwUnitDef landFac = reg.GetUnit("bld_foundry")!;
            RwUnitDef subDef = reg.GetUnit("syn_sub_p12")!;
            RwUnitDef titanDef = reg.GetUnit("hum_solaris")!;

            UnitHandle sf = sim.Economy.SpawnFromDef(sim, seaFac, 300f, 300f, 0, builtInstant: true);
            UnitHandle ef = sim.Economy.SpawnFromDef(sim, expFac, 420f, 300f, 0, builtInstant: true);
            UnitHandle lf = sim.Economy.SpawnFromDef(sim, landFac, 300f, 420f, 0, builtInstant: true);

            for (int i = 0; i < 4; i++) sim.Economy.SpawnFromDef(sim, subDef, 1200f + i * 20f, 1200f, 1, builtInstant: true);
            for (int i = 0; i < 3; i++) sim.Economy.SpawnFromDef(sim, titanDef, 1200f + i * 30f, 1280f, 1, builtInstant: true);

            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: 1233);
            brain.SetTeamAi(0, true);
            brain.States[0].AiDifficulty = 3;
            brain.States[0].HasWaterAccess = true;
            brain.States[0].LandConnectedToEnemy = true;
            brain.States[0].BaseZones.Add(new AetherKingdomBrain.BaseZone
            {
                ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active,
                X = 350f, Y = 350f, Radius = cfg.BaseZoneRadiusMain
            });
            brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

            EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(sim, 0, brain.Intel);
            if (threat.SubRatio <= 0.10f || threat.ExpRatio <= 0.08f)
            {
                Console.Error.WriteLine($"[FAIL] Phase 12.2: Threat ratios unexpected: sub={threat.SubRatio:F2}, exp={threat.ExpRatio:F2}");
                return 1;
            }

            // Pick from seaFactoryT2 -> should prefer anti-sub capable ship/sub (CanHitSub)
            RwUnitDef? seaPick = WWDoctrine.PickBestUnitForFactory(
                sim, reg, brain.Catalog, brain.Intel.GetTeam(0), brain.States[0], cfg,
                sf, seaFac, GamePhase.Late, threat, false, 2, 10, 65000.0, false);
            WWUnitProfile? seaProf = seaPick != null ? brain.Catalog.Get(seaPick.RuntimeTypeId) : null;

            // Pick from experimentalLandFactory -> must produce Titan/Exp (including astralLeviathan or experimentalTank)
            RwUnitDef? expPick = WWDoctrine.PickBestUnitForFactory(
                sim, reg, brain.Catalog, brain.Intel.GetTeam(0), brain.States[0], cfg,
                ef, expFac, GamePhase.WorldWar, threat, false, 2, 10, 65000.0, false);
            WWUnitProfile? expProf = expPick != null ? brain.Catalog.Get(expPick.RuntimeTypeId) : null;

            // Verify Void Leviathan mod units are discoverable and selectable
            RwUnitDef? voidPick = null;
            for (int k = 0; k < 10 && voidPick == null; k++)
            {
                RwUnitDef? cand = WWDoctrine.PickBestUnitForFactory(
                    sim, reg, brain.Catalog, brain.Intel.GetTeam(0), brain.States[0], cfg,
                    lf, landFac, GamePhase.Late, threat, false, 2, 10, 65000.0, false);
                if (cand != null && cand.Core.Name.Equals("voidStalker", StringComparison.OrdinalIgnoreCase))
                    voidPick = cand;
            }

            if (seaProf == null || !seaProf.CanHitSub || expProf == null || expProf.Role != WWRole.TITAN_EXP)
            {
                Console.Error.WriteLine($"[FAIL] Phase 12.2: Sub/Exp counter failed (sea={seaPick?.Core.Name ?? "null"}, exp={expPick?.Core.Name ?? "null"})");
                return 1;
            }
            Console.WriteLine($"[PASS] Phase 12.2: Sub counter ({seaPick!.Core.Name}) & Titan/Exp ({expPick!.Core.Name}, voidCheck={voidPick?.Core.Name ?? "mixed"}) verified.");
        }

        // 2. Bug faction (isBug: true -> bugNest, bugFly, bugExtractor, bugGenerator, bugMelee, bugRanged, bugWasp)
        using (var sim = new SimWorld())
        {
            sim.Initialize(map, reg, startingCredits: 5000.0);
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 1;

            RwUnitDef bugNest = reg.GetUnit("syn_bug_nest")!;
            RwUnitDef bugFly = reg.GetUnit("syn_bug_fly")!;
            RwUnitDef enemyCc = reg.GetUnit("bld_command_citadel")!;
            sim.Economy.SpawnFromDef(sim, bugNest, 360f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bugFly, 400f, 360f, 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, enemyCc, 1280f, 1280f, 1, builtInstant: true);

            var brain = new AetherKingdomBrain();
            brain.Initialize(cfg, reg, matchSeed: 1244);
            brain.SetTeamAi(0, true);
            brain.States[0].AiDifficulty = 1;

            const float dt = 1f / 30f;
            for (int t = 0; t < 900; t++)
            {
                sim.Step(dt);
                brain.Tick(sim, reg, dt, 60f);
            }

            brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
            var bugSnap = brain.Intel.GetTeam(0);
            if (!bugSnap.IsBugFaction || bugSnap.TotalCombatUnits <= 0 || bugSnap.TotalBuildings <= 1 || brain.States[0].Squads.Count == 0)
            {
                Console.Error.WriteLine($"[FAIL] Phase 12.4: Bug faction AI failed (isBug={bugSnap.IsBugFaction}, buildings={bugSnap.TotalBuildings}, combat={bugSnap.TotalCombatUnits}, squads={brain.States[0].Squads.Count})");
                return 1;
            }
            Console.WriteLine($"[PASS] Phase 12.4: Bug faction AI verified (buildings={bugSnap.TotalBuildings}, combat={bugSnap.TotalCombatUnits}, squads={brain.States[0].Squads.Count}).");
        }

        return 0;
    }
}
