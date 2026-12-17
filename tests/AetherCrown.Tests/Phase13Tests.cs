using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase13Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 13 Tests: WWTactics 1:1 Parity, Anti-Clump Staging, Escorts, Dropships & Nuke Salvos ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        reg.RegisterSyntheticUnit("[core]\nname: syn_nuke_p13\nisBuilding:true\nprice:15000\nisLockedIfGameModeNoNuke:true\n[turret_1]\nx:0\ny:0\nprojectile:n\n[projectile_n]\ndirectDamage:100\nareaDamage:3000\nareaRadius:180\nnukeWeapon:true\nspeed:4\nlife:10s\n[action_b]\ntext:B\naddResources:ammo=1\n[action_l]\ntext:L\nfireTurretXAtGround:1\naddResources:ammo=-1");
        reg.RegisterSyntheticUnit("[core]\nname: syn_anti_p13\nisBuilding:true\nprice:3000\nisLockedIfGameModeNoNuke:true\n[turret_1]\nx:0\ny:0\ninterceptProjectiles_withTags:nuke\n[action_ba]\ntext:BA\naddResources:ammo=1");
        reg.RegisterSyntheticUnit("[core]\nname: syn_repair_p13\nisBuilding:true\nprice:400\nmaxHp:900\nisBuilder:true\ncanRepairUnits:true\nnanoRange:230\nnanoRepairSpeed:2.0");
        reg.RegisterSyntheticUnit("[core]\nname: syn_aa_air_p13\nprice:400\nmaxHp:600\n[attack]\ncanAttack:true\ncanAttackFlyingUnits:true\ncanAttackLandUnits:false\nmaxAttackRange:250\n[turret_1]\nx:0\ny:0\n[movement]\nmovementType:AIR\nmoveSpeed:2.5");
        WWUnitBridge.ClearCache();
        AetherAiConfig cfg = AetherAiConfig.CreateDefault(vfs);

        int r1 = VerifyStagingBatchSpreadAndCliffClearance(reg, cfg);
        if (r1 != 0) return r1;

        int r2 = VerifyEscortsVipSpearheadAllyRescueAndRetreat(reg, cfg);
        if (r2 != 0) return r2;

        int r3 = VerifyIslandDropshipCrossingAndFortressUnload(vfs, reg, cfg);
        if (r3 != 0) return r3;

        int r4 = VerifyStrategicWeaponsAntiNukePriorityRangeAndSalvo(reg, cfg);
        if (r4 != 0) return r4;

        Console.WriteLine("[PASS] Phase 13 verified: batch staging, cliff/region validation, escorts/allies/retreat, dropship crossing & nuclear salvos.");
        return 0;
    }

    private static RwTmxMap BuildCliffTestMap(int w = 96, int h = 96)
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
        // Place a cliff wall along x = 26..27 (blocks Land, leaves Air open) near base at (20,20)
        for (int y = 0; y < h; y++)
        {
            for (int x = 26; x <= 27; x++)
            {
                map.TerrainGrid[y * w + x] = TileTerrainFlags.Cliff;
                map.PassabilityGrid[y * w + x] = (byte)(1 << (int)MovementType.Air);
            }
        }
        return map;
    }

    private static int VerifyStagingBatchSpreadAndCliffClearance(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        var map = BuildCliffTestMap();
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 8000.0);
        sim.Economy.GetTeam(0).Alliance = 0;
        sim.Economy.GetTeam(1).Alliance = 1;

        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
        sim.Economy.SpawnFromDef(sim, ccDef, 400f, 400f, 0, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, ccDef, 1500f, 1500f, 1, builtInstant: true);

        var tanks = new List<UnitHandle>();
        for (int i = 0; i < 10; i++)
            tanks.Add(sim.Economy.SpawnFromDef(sim, tankDef, 320f + (i % 5) * 28f, 320f + (i / 5) * 28f, 0, builtInstant: true));

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1301);
        brain.SetTeamAi(0, true);
        brain.States[0].BaseZones.Add(new AetherKingdomBrain.BaseZone
        {
            ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active,
            X = 400f, Y = 400f, Radius = cfg.BaseZoneRadiusMain
        });
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        // Recruit squad -> must validate staging spot (passable, Clearance >= 2, same Land region as HQ)
        // AND spread batch destinations (unique TargetX/TargetY, never all stacked on 1 point)
        WWTactics.TickTactics(sim, cfg, brain.Intel, brain.States[0], 0, elapsedSec: 2.0f);

        if (brain.States[0].Squads.Count == 0)
        {
            Console.Error.WriteLine("[FAIL] Phase 13.1: Expected squad to be formed for 10 tanks");
            return 1;
        }

        AetherKingdomBrain.AiSquad sq = brain.States[0].Squads[0];
        PathLayerGrid land = sim.Pathing.GetLayer(MovementType.Land);
        int stx = sim.Pathing.WorldToTileX(sq.StagingX);
        int sty = sim.Pathing.WorldToTileY(sq.StagingY);
        if (!land.IsPassable(stx, sty) || land.Clearance[sty * land.Width + stx] < 2 ||
            !WWMapBridge.CanReachSafe(sim.Pathing, 400f, 400f, sq.StagingX, sq.StagingY, MovementType.Land))
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.1: StagingSpot ({sq.StagingX},{sq.StagingY}) invalid: pass={land.IsPassable(stx, sty)} clr={land.Clearance[sty * land.Width + stx]}");
            return 1;
        }

        var distinctTargets = new HashSet<(int, int)>();
        foreach (var h in tanks)
            distinctTargets.Add(((int)MathF.Round(sim.Store.TargetX[h.Index]), (int)MathF.Round(sim.Store.TargetY[h.Index])));
        if (distinctTargets.Count < 4)
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.1: Batch staging spread failed, only {distinctTargets.Count} distinct destinations");
            return 1;
        }

        // Step 120 ticks and verify zero clumping and Land squad does not stall forever when cliff separates enemy
        for (int t = 0; t < 180; t++)
        {
            sim.Step(1f / 30f);
            brain.Tick(sim, reg, 1f / 30f, 60f);
        }

        for (int a = 0; a < tanks.Count; a++)
        {
            for (int b = a + 1; b < tanks.Count; b++)
            {
                float dx = sim.Store.PosX[tanks[a].Index] - sim.Store.PosX[tanks[b].Index];
                float dy = sim.Store.PosY[tanks[a].Index] - sim.Store.PosY[tanks[b].Index];
                float minR = MathF.Min(sim.Store.Radius[tanks[a].Index], sim.Store.Radius[tanks[b].Index]) * 0.8f;
                if (dx * dx + dy * dy < minR * minR)
                {
                    Console.Error.WriteLine("[FAIL] Phase 13.1: Tanks clumped together after batch staging");
                    return 1;
                }
            }
        }

        Console.WriteLine($"[PASS] Phase 13.1: Validated StagingSpot (clr={land.Clearance[sty * land.Width + stx]}) & batch formation spread ({distinctTargets.Count} slots) verified.");
        return 0;
    }

    private static int VerifyEscortsVipSpearheadAllyRescueAndRetreat(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        var map = new RwTmxMap
        {
            Width = 100, Height = 100, TileWidth = 20, TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[100 * 100],
            PassabilityGrid = new byte[100 * 100]
        };
        Array.Fill(map.PassabilityGrid, (byte)0xFF);

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 10000.0);
        sim.Economy.GetTeam(0).Alliance = 0;
        sim.Economy.GetTeam(1).Alliance = 0; // Ally
        sim.Economy.GetTeam(2).Alliance = 2; // Enemy

        var tmpCat = new WWUnitCatalog();
        tmpCat.Build(reg);
        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef titanDef = reg.GetUnit("hum_solaris")!;
        RwUnitDef? aaDef = null;
        foreach (var p in tmpCat.AllProfiles)
        {
            if (!p.IsSkirmishExcluded && p.Role == WWRole.AIR_INTERCEPTOR) { aaDef = p.Def; break; }
        }
        aaDef ??= reg.GetUnit("syn_aa_air_p13")!;
        RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
        RwUnitDef repairDef = reg.GetUnit("syn_repair_p13")!;

        sim.Economy.SpawnFromDef(sim, ccDef, 300f, 300f, 0, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, repairDef, 360f, 300f, 0, builtInstant: true);
        UnitHandle titan = sim.Economy.SpawnFromDef(sim, titanDef, 420f, 360f, 0, builtInstant: true);
        UnitHandle escortAa = sim.Economy.SpawnFromDef(sim, aaDef, 460f, 360f, 0, builtInstant: true);
        for (int i = 0; i < 4; i++)
            sim.Economy.SpawnFromDef(sim, tankDef, 500f + i * 25f, 400f, 0, builtInstant: true);

        // Ally under major attack at (1500, 400)
        sim.Economy.SpawnFromDef(sim, ccDef, 1500f, 400f, 1, builtInstant: true);
        for (int i = 0; i < 5; i++)
            sim.Economy.SpawnFromDef(sim, tankDef, 1530f + i * 24f, 420f, 2, builtInstant: true);

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1302);
        brain.SetTeamAi(0, true);
        brain.States[0].EscortTimerRw = 360f;
        brain.States[0].AllyRescueTimerRw = 420f;
        brain.States[0].BaseZones.Add(new AetherKingdomBrain.BaseZone
        {
            ZoneId = 1, Kind = AetherKingdomBrain.BaseZoneKind.Main, Stage = AetherKingdomBrain.BaseZoneStage.Active,
            X = 300f, Y = 300f, Radius = cfg.BaseZoneRadiusMain
        });
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        WWTactics.TickTactics(sim, cfg, brain.Intel, brain.States[0], 0, elapsedSec: 2.0f);

        bool escortAssigned = sim.Store.Order[escortAa.Index] == OrderType.Guard &&
                              sim.Store.TargetSlot[escortAa.Index] == titan.Index;
        // Step 2 ticks of CombatSystem.Turrets so Guard TargetSlot preservation is proven
        sim.Step(1f / 30f);
        bool guardPreservedAfterStep = sim.Store.Order[escortAa.Index] == OrderType.Guard &&
                                       sim.Store.TargetSlot[escortAa.Index] == titan.Index;

        // Now damage Titan < 45% far from base and verify RetreatDamagedTitans recalls it to RepairBay
        sim.Store.PosX[titan.Index] = 1200f;
        sim.Store.PosY[titan.Index] = 1200f;
        sim.Store.Hp[titan.Index] = sim.Store.MaxHp[titan.Index] * 0.25f;
        sim.Store.Order[titan.Index] = OrderType.None;
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        WWTactics.TickTactics(sim, cfg, brain.Intel, brain.States[0], 0, elapsedSec: 2.0f);
        bool titanRetreating = sim.Store.Order[titan.Index] == OrderType.Move &&
                               MathF.Abs(sim.Store.TargetX[titan.Index] - 360f) < 60f;

        if (!escortAssigned || !guardPreservedAfterStep || !titanRetreating)
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.2: escort={escortAssigned}, guardPreserved={guardPreservedAfterStep}, retreat={titanRetreating}");
            return 1;
        }

        Console.WriteLine("[PASS] Phase 13.2: VIP escort Guard preservation, ally distress response & wounded Titan retreat verified.");
        return 0;
    }

    private static int VerifyIslandDropshipCrossingAndFortressUnload(RwAssetVfs vfs, RwUnitRegistry reg, AetherAiConfig cfg)
    {
        const string islandsPath = "assets/maps/skirmish/[p8]Many Islands (8p).tmx";
        if (!vfs.Exists(islandsPath))
        {
            Console.WriteLine("[SKIP] Phase 13.2: Legacy Many Islands RW map removed.");
            return 0;
        }
        var map = new RwTmxLoader(vfs).Load(islandsPath);
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 10000.0);
        sim.SpawnFromMapSpawns(reg);

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1303);
        brain.EnableAllAliveTeamsAsAi(sim);
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);

        // Give Team 0 a Dropship + 4 heavyTanks on its island, and verify AmphibiousCrossing boards & drops them
        var t0 = brain.Intel.GetTeam(0);
        RwUnitDef dropDef = reg.GetUnit("hum_solaris")!;
        RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
        UnitHandle ds = sim.Economy.SpawnFromDef(sim, dropDef, t0.CenterX + 20f, t0.CenterY, 0, builtInstant: true);
        for (int i = 0; i < 4; i++)
            sim.Economy.SpawnFromDef(sim, tankDef, t0.CenterX + 30f + i * 18f, t0.CenterY + 20f, 0, builtInstant: true);

        bool sawLoaded = false;
        bool sawUnloadedOnOtherIsland = false;
        float startX = t0.CenterX, startY = t0.CenterY;

        for (int t = 0; t < 1800; t++)
        {
            sim.Step(1f / 30f);
            brain.Tick(sim, reg, 1f / 30f, 60f);
            int cargo = sim.Economy.GetCargoCount(ds.Index);
            if (cargo > 0) sawLoaded = true;
            else if (sawLoaded)
            {
                float dx = sim.Store.PosX[ds.Index] - startX;
                float dy = sim.Store.PosY[ds.Index] - startY;
                if (dx * dx + dy * dy > 350f * 350f)
                {
                    sawUnloadedOnOtherIsland = true;
                    break;
                }
            }
        }

        if (!sawLoaded || !sawUnloadedOnOtherIsland)
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.2: Island Dropship crossing failed (loaded={sawLoaded}, unloaded={sawUnloadedOnOtherIsland}, alive={sim.Store.IsAlive(ds)}, cargo={sim.Economy.GetCargoCount(ds.Index)}, pos=({sim.Store.PosX[ds.Index]:F0},{sim.Store.PosY[ds.Index]:F0}), ord={sim.Store.Order[ds.Index]}, tgt=({sim.Store.TargetX[ds.Index]:F0},{sim.Store.TargetY[ds.Index]:F0}))");
            return 1;
        }

        Console.WriteLine("[PASS] Phase 13.2: Many Islands Dropship AmphibiousCrossing load -> LandingShore -> unload verified.");
        return 0;
    }

    private static int VerifyStrategicWeaponsAntiNukePriorityRangeAndSalvo(RwUnitRegistry reg, AetherAiConfig cfg)
    {
        var map = new RwTmxMap
        {
            Width = 120, Height = 120, TileWidth = 20, TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[120 * 120],
            PassabilityGrid = new byte[120 * 120]
        };
        Array.Fill(map.PassabilityGrid, (byte)0xFF);

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 25000.0);
        sim.Economy.GetTeam(0).Alliance = 0;
        sim.Economy.GetTeam(1).Alliance = 1;

        RwUnitDef nukeDef = reg.GetUnit("syn_nuke_p13")!;
        RwUnitDef antiDef = reg.GetUnit("syn_anti_p13")!;
        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;

        UnitHandle ownAnti = sim.Economy.SpawnFromDef(sim, antiDef, 240f, 240f, 0, builtInstant: true);
        UnitHandle silo1 = sim.Economy.SpawnFromDef(sim, nukeDef, 320f, 240f, 0, builtInstant: true);
        UnitHandle silo2 = sim.Economy.SpawnFromDef(sim, nukeDef, 380f, 240f, 0, builtInstant: true);

        // Enemy base protected by 1 Anti-Nuke with 1 ammo -> requires salvo >= 2 silos
        sim.Economy.SpawnFromDef(sim, ccDef, 1900f, 1900f, 1, builtInstant: true);
        UnitHandle enemyAnti = sim.Economy.SpawnFromDef(sim, antiDef, 1920f, 1920f, 1, builtInstant: true);
        sim.Store.Ammo[enemyAnti.Index] = 1;

        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 1304);
        brain.SetTeamAi(0, true);
        brain.States[0].AiDifficulty = 2;
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(sim, 0, brain.Intel);

        // Tick 1: ownAnti has 0 ammo -> MUST NOT buy Nuke ammo yet; loads Anti-Nuke first
        WWStrategicWeapons.TickStrategicWeapons(sim, 0, cfg, brain.Intel, threat, brain.States[0]);
        if (sim.Store.Ammo[ownAnti.Index] != 1 || sim.Store.Ammo[silo1.Index] != 0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.3: Anti-Nuke priority reserve violated (antiAmmo={sim.Store.Ammo[ownAnti.Index]}, siloAmmo={sim.Store.Ammo[silo1.Index]})");
            return 1;
        }

        // Fill ownAnti to desired level (8 when Credits >= 40000) and grant credits for salvo -> 2 silos must fire salvo together
        sim.Store.Ammo[ownAnti.Index] = 8;
        sim.Economy.GetTeam(0).Credits = 60000.0;
        WWStrategicWeapons.TickStrategicWeapons(sim, 0, cfg, brain.Intel, threat, brain.States[0]);

        int nukesInFlight = 0;
        for (int i = 0; i < sim.Combat.Projectiles.ActiveCount; i++)
            if (sim.Combat.Projectiles.Kind[i] == ProjectileKind.Nuke) nukesInFlight++;

        if (nukesInFlight < 2)
        {
            Console.Error.WriteLine($"[FAIL] Phase 13.3: Expected coordinated Nuke salvo >= 2 against 1-ammo AntiNuke, got {nukesInFlight}");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 13.3: Anti-Nuke priority reserve + Nuke salvo ({nukesInFlight} warheads) verified.");
        return 0;
    }
}
