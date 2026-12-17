using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase7Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 7 Tests: AetherAiConfig, WWUnitBridge, WWMapBridge, WWIntel & 20-Faction Crucible ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);

        int rBridge = VerifyUnitBridgeDynamicDiscovery(reg);
        if (rBridge != 0) return rBridge;

        int rMap = VerifyMultiIslandAndCliffIntel(vfs, reg);
        if (rMap != 0) return rMap;

        return Verify20FactionCrucible(vfs, reg);
    }

    private static int VerifyUnitBridgeDynamicDiscovery(RwUnitRegistry reg)
    {
        var catalog = new WWUnitCatalog();
        catalog.Build(reg);

        // 1. Solarian builder dynamic capability discovery (zero hardcoded names)
        RwUnitDef? builderDef = reg.GetUnit("t1_gatherer");
        if (builderDef == null) { Console.Error.WriteLine("[FAIL] Missing t1_gatherer"); return 1; }
        WWBuildableBuildingsSet bSet = WWUnitBridge.GetBuildableBuildings(builderDef, reg, catalog);
        if (bSet.Extractors.Count == 0 || bSet.LandFactories.Count == 0 ||
            bSet.AirFactories.Count == 0 || bSet.SeaFactories.Count == 0 ||
            bSet.GroundTurrets.Count == 0 || bSet.AaTurrets.Count == 0)
        {
            Console.Error.WriteLine($"[FAIL] Solarian builder capability discovery incomplete: ext={bSet.Extractors.Count}, land={bSet.LandFactories.Count}, air={bSet.AirFactories.Count}, sea={bSet.SeaFactories.Count}, tur={bSet.GroundTurrets.Count}, aa={bSet.AaTurrets.Count}");
            return 1;
        }

        // 2-4. Synthetic multi-tier faction upgrade branch & Special ActionMeta discovery
        var synReg = new RwUnitRegistry(RwAssetVfs.OpenFromDirectory(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "game_data")));
        var synOverclock = synReg.RegisterSyntheticUnit("[core]\nname: syn_ext_overclocked\nprice: 1200\nmaxHp: 900\nisBuilding: true\ngeneration_credits: 24\nresourceRate: 2.0");
        var synReinforced = synReg.RegisterSyntheticUnit("[core]\nname: syn_ext_reinforced\nprice: 1200\nmaxHp: 1600\nmaxShield: 600\nisBuilding: true\ngeneration_credits: 16\nresourceRate: 1.5");
        var synExtT3 = synReg.RegisterSyntheticUnit("[core]\nname: syn_ext_t3\nprice: 700\nmaxHp: 1100\nisBuilding: true\ngeneration_credits: 12\nresourceRate: 1.0\n[action_ovc]\ntext: Overclock\ndisplayType: upgrade\nconvertTo: syn_ext_overclocked\nprice: 500\nbuildSpeed: 5s\n[action_reinf]\ntext: Reinforce\ndisplayType: upgrade\nconvertTo: syn_ext_reinforced\nprice: 500\nbuildSpeed: 5s");
        var extT3Upgrades = WWUnitBridge.GetUpgradeCandidates(synExtT3, synReg);
        if (extT3Upgrades.Count < 2)
        {
            Console.Error.WriteLine($"[FAIL] Upgrade branch mismatch: extT3={extT3Upgrades.Count}");
            return 1;
        }
        var frontlinePick = WWUnitBridge.PickBestUpgradeAction(synExtT3, WWRole.ECON_EXTRACTOR, isFrontline: true, 20000, 0f, 0f, synReg);
        var backlinePick = WWUnitBridge.PickBestUpgradeAction(synExtT3, WWRole.ECON_EXTRACTOR, isFrontline: false, 20000, 0f, 0f, synReg);
        if (frontlinePick?.TargetDef == null || backlinePick?.TargetDef == null ||
            !frontlinePick.TargetDef.Core.Name.Contains("reinforced", StringComparison.OrdinalIgnoreCase) ||
            !backlinePick.TargetDef.Core.Name.Contains("overclocked", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"[FAIL] Extractor upgrade scoring mismatch: front={frontlinePick?.TargetDef?.Core.Name}, back={backlinePick?.TargetDef?.Core.Name}");
            return 1;
        }

        // Special ActionMeta detection (Nuke ammo/launch, AntiNuke ammo, ModeTransform)
        var synNuke = synReg.RegisterSyntheticUnit("[core]\nname: syn_nuke\nisBuilding: true\n[turret_1]\nx:0\ny:0\nprojectile:n\n[projectile_n]\nnukeWeapon:true\ndirectDamage:100\n[action_b]\ntext:B\naddResources:ammo=1\n[action_l]\ntext:L\nfireTurretXAtGround:1\naddResources:ammo=-1");
        var synAnti = synReg.RegisterSyntheticUnit("[core]\nname: syn_anti\nisBuilding: true\nisLockedIfGameModeNoNuke:true\n[turret_1]\nx:0\ny:0\ninterceptProjectiles_withTags:nuke\n[action_ba]\ntext:BA\naddResources:ammo=1");
        var synAmpSub = synReg.RegisterSyntheticUnit("[core]\nname: syn_amp_sub\nmaxHp: 300\n[movement]\nmovementType: WATER\nmoveSpeed: 1.0\ntargetHeight: -10");
        var synAmp = synReg.RegisterSyntheticUnit("[core]\nname: syn_amp\nmaxHp: 300\n[action_dive]\ntext:Dive\nconvertTo: syn_amp_sub\nbuildSpeed:1s\n[movement]\nmovementType: AIR\nmoveSpeed: 1.5\ntargetHeight: 25");
        var nukeSpecials = WWUnitBridge.GetSpecialActions(synNuke, synReg);
        var antiSpecials = WWUnitBridge.GetSpecialActions(synAnti, synReg);
        var jetSpecials = WWUnitBridge.GetSpecialActions(synAmp, synReg);
        if (!nukeSpecials.Any(s => s.SpecialKind == SpecialActionKind.BuildNukeAmmo) ||
            !nukeSpecials.Any(s => s.SpecialKind == SpecialActionKind.LaunchNuke) ||
            !antiSpecials.Any(s => s.SpecialKind == SpecialActionKind.BuildAntiNukeAmmo) ||
            !jetSpecials.Any(s => s.SpecialKind == SpecialActionKind.ModeTransform))
        {
            Console.Error.WriteLine("[FAIL] ActionMeta failed to detect Nuke/AntiNuke/ModeTransform special actions");
            return 1;
        }

        // 5. Synthetic mod faction with completely custom names (zero vanilla names!)
        var modEng = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/drone.ini", "mod", "[core]\nname: xenoDrone\nprice: 450\nmaxHp: 220\nisBuilder: true\ncanBuild: solarHarvester, fluxReactor, hivePod, spireTurret\n[movement]\nmovementType: HOVER\nmoveSpeed: 1.1"), "mod");
        var modExt = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/ext.ini", "mod", "[core]\nname: solarHarvester\nprice: 650\nmaxHp: 750\nisBuilding: true\nplaceOnlyOnResPool: true\ngeneration_credits: 11"), "mod");
        var modFab = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/fab.ini", "mod", "[core]\nname: fluxReactor\nprice: 1800\nmaxHp: 900\nisBuilding: true\ngeneration_credits: 6\n[action_up]\nconvertTo: fluxReactorMk2\nprice: 3600\ndisplayType: upgrade\nbuildSpeed: 10s"), "mod");
        var modFab2 = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/fab2.ini", "mod", "[core]\nname: fluxReactorMk2\nprice: 5400\nmaxHp: 1700\ntechLevel: 2\nisBuilding: true\ngeneration_credits: 18"), "mod");
        var modTank = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/crawler.ini", "mod", "[core]\nname: plasmaCrawler\nprice: 420\nmaxHp: 260\n[attack]\ncanAttack: true\ncanAttackLandUnits: true\nmaxAttackRange: 145\n[movement]\nmovementType: LAND\nmoveSpeed: 1.0"), "mod");
        var modFac = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/pod.ini", "mod", "[core]\nname: hivePod\nprice: 750\nmaxHp: 1300\nisBuilding: true\ncanBuild: plasmaCrawler"), "mod");
        var modTur = RwUnitDef.FromIniDocument(RwIniDocument.ParseRaw("mod/tur.ini", "mod", "[core]\nname: spireTurret\nprice: 550\nmaxHp: 850\nisBuilding: true\n[attack]\ncanAttack: true\ncanAttackLandUnits: true\nmaxAttackRange: 215"), "mod");

        ushort nextId = (ushort)(reg.AllUnits.Count + 100);
        foreach (var d in new[] { modEng, modExt, modFab, modFab2, modTank, modFac, modTur })
        {
            d.RuntimeTypeId = nextId++;
            reg.AllUnits.Add(d);
            reg.UnitsByName[d.Core.Name] = d;
            reg.UnitsById[d.RuntimeTypeId] = d;
        }
        WWUnitBridge.ClearCache();
        catalog.Build(reg);

        WWBuildableBuildingsSet modSet = WWUnitBridge.GetBuildableBuildings(modEng, reg, catalog);
        var fabUpgrades = WWUnitBridge.GetUpgradeCandidates(modFab, reg);
        var trainable = WWUnitBridge.GetTrainableUnits(modFac, reg, catalog);
        if (modSet.Extractors.Count != 1 || modSet.Fabricators.Count != 1 ||
            modSet.LandFactories.Count != 1 || modSet.GroundTurrets.Count != 1 ||
            fabUpgrades.Count != 1 || trainable.Count != 1)
        {
            Console.Error.WriteLine($"[FAIL] Custom mod capability discovery failed: ext={modSet.Extractors.Count}, fab={modSet.Fabricators.Count}, fac={modSet.LandFactories.Count}, tur={modSet.GroundTurrets.Count}, upg={fabUpgrades.Count}, train={trainable.Count}");
            return 1;
        }

        Console.WriteLine("[PASS] WWUnitBridge dynamic discovery verified (vanilla, bug*, void_leviathans, custom mod).");
        return 0;
    }

    private static int VerifyMultiIslandAndCliffIntel(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        var loader = new RwTmxLoader(vfs);
        var catalog = new WWUnitCatalog();
        catalog.Build(reg);

        // 1. Islands map (if present in VFS)
        const string islandsPath = "assets/maps/skirmish/[p8]Many Islands (8p).tmx";
        if (vfs.Exists(islandsPath))
        {
            RwTmxMap islandsMap = loader.Load(islandsPath);
            using (var sim = new SimWorld())
            {
                sim.Initialize(islandsMap, reg, startingCredits: 5000.0);
                sim.SpawnFromMapSpawns(reg);
                var intel = new WWIntel();
                intel.Rebuild(sim, catalog);

                var t0 = intel.GetTeam(0);
                var t1 = intel.GetTeam(1);
                WWConnectivityReport conn = intel.AnalyzeConnectivity(sim, t0.CenterX, t0.CenterY, t1.CenterX, t1.CenterY);
                if (conn.CanReachLand || !conn.CanReachHover || !conn.CanReachAir)
                {
                    Console.Error.WriteLine($"[FAIL] Many Islands connectivity unexpected: Land={conn.CanReachLand}, Hover={conn.CanReachHover}, Water={conn.CanReachWater}, Air={conn.CanReachAir}");
                    return 1;
                }
                if (!intel.TryFindLandingShore(sim, t0.CenterX, t0.CenterY, t1.CenterX, t1.CenterY, requireWaterFromOrigin: false, out float sx, out float sy))
                {
                    Console.Error.WriteLine("[FAIL] Many Islands TryFindLandingShore failed to locate beachhead");
                    return 1;
                }
                if (!WWMapBridge.CanReachSafe(sim.Pathing, sx, sy, t1.CenterX, t1.CenterY, MovementType.Land))
                {
                    Console.Error.WriteLine("[FAIL] Many Islands LandingShore is not Land-connected to target base");
                    return 1;
                }
            }
        }

        // 2. Procedural 20-team map: verify real-radius AntiNuke/Turret coverage + AllyUnderAttack + Near/Distant split
        RwTmxMap crossingMap = TestCompatMap.Create20TeamMap();
        using (var sim = new SimWorld())
        {
            sim.Initialize(crossingMap, reg, startingCredits: 5000.0);
            sim.SpawnFromMapSpawns(reg);
            for (int t = 0; t < 3; t++)
            {
                if (sim.Economy.GetTeam(t).UnitCount == 0)
                {
                    (float ax, float ay) = sim.FindMapSpawnAnchor(t);
                    sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_command_citadel")!, ax, ay, t, builtInstant: true);
                }
            }
            sim.Economy.GetTeam(0).Alliance = 0;
            sim.Economy.GetTeam(1).Alliance = 0; // Ally of team 0
            sim.Economy.GetTeam(2).Alliance = 2; // Enemy

            var intel = new WWIntel();
            intel.Rebuild(sim, catalog);
            var t0 = intel.GetTeam(0);
            var t1 = intel.GetTeam(1);

            // Spawn synthetic AntiNuke with 3 ammo near team 1, and turrets + attacker near team 1 HQ
            RwUnitDef antiDef = reg.RegisterSyntheticUnit("[core]\nname: syn_antinuke_intel\nisBuilding:true\nisLockedIfGameModeNoNuke:true\n[turret_1]\nx:0\ny:0\ninterceptProjectiles_withTags:nuke\n[action_ba]\ntext:BA\naddResources:ammo=1");
            catalog.Build(reg);
            RwUnitDef turDef = reg.GetUnit("bld_watchtower")!;
            RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
            UnitHandle antiH = sim.Economy.SpawnFromDef(sim, antiDef, t1.CenterX + 80f, t1.CenterY, teamId: 1, builtInstant: true);
            sim.Store.Ammo[antiH.Index] = 3;
            sim.Economy.SpawnFromDef(sim, turDef, t1.CenterX + 60f, t1.CenterY + 60f, teamId: 1, builtInstant: true);
            for (int k = 0; k < 4; k++)
                sim.Economy.SpawnFromDef(sim, tankDef, t1.CenterX + 35f + k * 10f, t1.CenterY + 35f, teamId: 2, builtInstant: true);
            // Spawn one near-base friendly and one distant friendly for team 0
            sim.Economy.SpawnFromDef(sim, tankDef, t0.CenterX + 60f, t0.CenterY, teamId: 0, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, tankDef, crossingMap.WorldWidth * 0.5f, crossingMap.WorldHeight * 0.5f, teamId: 0, builtInstant: true);

            intel.Rebuild(sim, catalog);
            t0 = intel.GetTeam(0);
            t1 = intel.GetTeam(1);

            int antiCoverFarFromCenter = intel.GetCoveringEnemyAntiNukeAmmo(sim, 1, t1.CenterX + 650f, t1.CenterY);
            float turretDensity = intel.GetEnemyTurretDensityAt(sim, 2, t1.CenterX + 180f, t1.CenterY + 60f);
            if (antiCoverFarFromCenter < 3 || turretDensity <= 0f)
            {
                Console.Error.WriteLine($"[FAIL] Real-radius coverage failed: antiCover={antiCoverFarFromCenter}, turretDensity={turretDensity}");
                return 1;
            }
            if (!t1.UnderMajorAttack || !t0.AllyUnderAttack || t0.AllyDistressTeamId != 1)
            {
                Console.Error.WriteLine($"[FAIL] Ally distress failed: t1Under={t1.UnderMajorAttack}, t0AllyUnder={t0.AllyUnderAttack}, allyId={t0.AllyDistressTeamId}");
                return 1;
            }
            if (t0.NearBaseCombatUnits < 1 || t0.DistantCombatUnits < 1)
            {
                Console.Error.WriteLine($"[FAIL] BaseZone vs Distant force tracking failed: near={t0.NearBaseCombatUnits}, distant={t0.DistantCombatUnits}");
                return 1;
            }
        }

        Console.WriteLine("[PASS] WWMapBridge & WWIntel multi-island, LandingShore, real-radius AntiNuke/Turret & AllyUnderAttack verified.");
        return 0;
    }

    private static int Verify20FactionCrucible(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        var map = TestCompatMap.Create20TeamMap();
        AetherAiConfig cfg = AetherAiConfig.CreateDefault(vfs);
        if (cfg.MaxScorchMarks <= 0 || cfg.MaxUnitsPerAiBase < 400)
        {
            Console.Error.WriteLine("[FAIL] AetherAiConfig config values did not load");
            return 1;
        }

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 14000.0, maxScorchMarks: cfg.MaxScorchMarks);
        sim.SpawnFromMapSpawns(reg);
        if (sim.Store.ActiveCount == 0)
        {
            for (int t = 0; t < 20; t++)
            {
                (float ax, float ay) = sim.FindMapSpawnAnchor(t);
                sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_command_citadel")!, ax, ay, t, builtInstant: true);
                sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_gatherer")!, ax + 48f, ay, t, builtInstant: true);
            }
        }

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg);
        brain.EnableAllAliveTeamsAsAi(sim);

        int initialActive = sim.Store.ActiveCount;
        const float dt = 1f / 30f;
        int combatAt600 = 0;
        int combatAt1800 = 0;

        var sw = Stopwatch.StartNew();
        for (int t = 0; t < 4200; t++)
        {
            sim.Step(dt);
            brain.Tick(sim, reg, dt, currentFps: 60f);
            if (t == 599)
            {
                brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
                for (int k = 0; k < WWIntel.MaxTeams; k++)
                    combatAt600 += brain.Intel.Teams[k].TotalCombatUnits;
            }
            else if (t == 1799)
            {
                brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
                for (int k = 0; k < WWIntel.MaxTeams; k++)
                    combatAt1800 += brain.Intel.Teams[k].TotalCombatUnits;
            }
        }
        sw.Stop();

        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        int totalBuildings = 0;
        int totalCombat = 0;
        int aliveAi = 0;
        int totalExt = 0, totalFacLand = 0, totalFacAir = 0, totalBuilders = 0;
        int attackingSquads = 0;
        int totalAtkCreated = 0;
        int totalAtkLaunched = 0;
        int totalDefSquads = 0;
        int maxTeamCombat = 0;
        int landConnTeams = 0;
        int maxTeamId = 0;
        for (int t = 0; t < WWIntel.MaxTeams; t++)
        {
            var snap = brain.Intel.Teams[t];
            if (!snap.Alive) continue;
            aliveAi++;
            totalBuildings += snap.TotalBuildings;
            totalCombat += snap.TotalCombatUnits;
            if (snap.TotalCombatUnits > maxTeamCombat) { maxTeamCombat = snap.TotalCombatUnits; maxTeamId = t; }
            if (brain.States[t].LandConnectedToEnemy) landConnTeams++;
            totalAtkCreated += brain.States[t].AttackSquadCounter;
            totalAtkLaunched += brain.States[t].AttackSquadsLaunched;
            totalExt += snap.Extractors;
            totalFacLand += snap.FactoriesLand;
            totalFacAir += snap.FactoriesAir;
            totalBuilders += snap.Builders + snap.CombatEngineers;
            foreach (var sq in brain.States[t].Squads)
            {
                if (sq.IsDefense) totalDefSquads++;
                else if (sq.Launched || sq.State == AetherKingdomBrain.SquadState.Attacking)
                    attackingSquads++;
            }
        }

        int rogueBuilders = 0;
        var buildings = new List<(float X, float Y, float R)>();
        var mobiles = new List<(float X, float Y, float R, bool Air)>();
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            UnitFlags f = sim.Store.Flags[s];
            if ((f & UnitFlags.Builder) != 0 &&
                (sim.Store.Order[s] == OrderType.AttackMove || sim.Store.Order[s] == OrderType.AttackTarget))
            {
                rogueBuilders++;
            }
            if ((f & UnitFlags.Building) != 0)
            {
                buildings.Add((sim.Store.PosX[s], sim.Store.PosY[s], sim.Store.Radius[s]));
            }
            else if ((f & (UnitFlags.CarriedInTransport | UnitFlags.AttachedToParent)) == 0 && sim.Store.TimeAlive[s] >= 0.5f)
            {
                mobiles.Add((sim.Store.PosX[s], sim.Store.PosY[s], sim.Store.Radius[s], (f & UnitFlags.Air) != 0));
            }
        }

        int overlappingBuildings = 0;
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
        }

        int clumpedUnits = 0;
        for (int a = 0; a < mobiles.Count; a++)
        {
            for (int b = a + 1; b < mobiles.Count; b++)
            {
                if (mobiles[a].Air != mobiles[b].Air) continue;
                float dx = mobiles[a].X - mobiles[b].X;
                float dy = mobiles[a].Y - mobiles[b].Y;
                float minR = MathF.Min(mobiles[a].R, mobiles[b].R) * 0.8f;
                if (dx * dx + dy * dy < minR * minR)
                    clumpedUnits++;
            }
        }

        Console.WriteLine(
            $"[WW_AI_20P] aliveAI={aliveAi}/20 units={initialActive}->{sim.Store.ActiveCount} " +
            $"buildings={totalBuildings} (ext={totalExt},facL={totalFacLand},facA={totalFacAir}) builders={totalBuilders} " +
            $"combat@600={combatAt600} combat@1800={combatAt1800} combat@3000={totalCombat} " +
            $"defSq={totalDefSquads} atkCreated={totalAtkCreated} atkLaunched={totalAtkLaunched} atkActive={attackingSquads} kills={sim.Combat.KillCount} " +
            $"clumped={clumpedUnits} overlap={overlappingBuildings} rogueBuilders={rogueBuilders} 3000ticks={sw.ElapsedMilliseconds}ms");

        if (aliveAi < 15 || totalBuildings <= 20 || combatAt1800 <= combatAt600 * 3 || totalCombat < 80 ||
            (totalAtkLaunched <= 0 && attackingSquads <= 0) || clumpedUnits > 0 || overlappingBuildings > 0 || sim.Store.ActiveCount <= initialActive || rogueBuilders > 0)
        {
            Console.Error.WriteLine("[FAIL] 20-AI Crucible progression, combat production, squad attack, anti-clump, spacing, or builder-exclusion check failed");
            return 1;
        }

        Console.WriteLine("[PASS] Phase 7 verified: WWUnitBridge, WWMapBridge, WWIntel & 20-AI Crucible.");
        return 0;
    }
}
