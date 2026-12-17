using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase22LivingAiDiplomacyTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 22 Tests: AetherKingdomBrain (3-Tier Sim LOD), Living Kingdoms, 3-Axis Diplomacy, Espionage & TacticalTagMask ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        // 1. Verify AetherAiConfig is purged from game_data
        if (File.Exists(Path.Combine(gameDataRoot, "AetherAiConfig")))
        {
            Console.Error.WriteLine("[FAIL] AetherAiConfig still exists in game_data!");
            return 2201;
        }

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        // 2. Test 3-Tier Sim LOD (Tier A Active, Tier B Regional, Tier C Abstract Lanchester Clash & Deterministic Materialization)
        int rLod = VerifyThreeTierSimLod(reg);
        if (rLod != 0) return rLod;

        // 3. Test 4 Living Kingdoms (Solarian, Sylvan Elf, Iron Dwarf, Orc): Villages, Convoys, Border Walls, Commanders & Diplomacy/Espionage
        int rLiving = VerifyLivingKingdomsDiplomacyAndEspionage(reg);
        if (rLiving != 0) return rLiving;

        // 4. Test TacticalTagMask Counter-Doctrine (Fog-honest exposure -> AI counters OverCliff/Air & MythicCap/Frontline)
        int rCounter = VerifyTacticalTagCounterDoctrine(reg);
        if (rCounter != 0) return rCounter;

        // 5. Test Save/Load roundtrip preserves AetherKingdomBrain LOD, Diplomacy & Espionage state
        int rSave = VerifySaveLoadRoundtrip(reg);
        if (rSave != 0) return rSave;

        Console.WriteLine("[PASS] Phase 22 verified: 3-Tier Sim LOD, Multi-Race Kingdoms (Village/Convoy/Wall/Commander), 3-Axis Diplomacy, Espionage, TacticalTagMask Counter & Save/Load OK.");
        return 0;
    }

    private static int VerifyThreeTierSimLod(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, matchSeed: 2202); // 5120x5120px
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 10000, fogEnabled: false);

        var cfg = new AetherAiConfig
        {
            EnableSimLod = true,
            LodTierARadiusPx = 1200f,
            LodTierBRadiusPx = 2200f,
            LodTierCClashIntervalTicks = 30,
            MaxMaterializeUnitsPerTick = 6,
            DematerializeIdleTicks = 15,
            EnableLivingDiplomacy = true
        };
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 2202);
        brain.PlayerTeamId = 0;
        brain.CameraFocusX = 600f;
        brain.CameraFocusY = 600f;

        // Team 0 (Player) near (600, 600)
        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef knightDef = reg.GetUnit("hum_knight")!;
        sim.Economy.SpawnFromDef(sim, ccDef, 600f, 600f, 0, builtInstant: true);

        // Team 1 (Tier A) near (900, 900)
        brain.ConfigureKingdom(1, 0, isAi: true);
        sim.Economy.SpawnFromDef(sim, ccDef, 900f, 900f, 1, builtInstant: true);

        // Team 2 (Tier B) at (2200, 600) -> dist 1600px (between 1200 and 2200)
        brain.ConfigureKingdom(2, 1, isAi: true);
        sim.Economy.SpawnFromDef(sim, ccDef, 2200f, 600f, 2, builtInstant: true);

        // Team 3 (Tier C) & Team 4 (Tier C) far away at (4600, 4600) & (4700, 4700) at war with each other
        brain.ConfigureKingdom(3, 2, isAi: true);
        brain.ConfigureKingdom(4, 3, isAi: true);
        sim.Economy.SpawnFromDef(sim, ccDef, 4600f, 4600f, 3, builtInstant: true);
        sim.Economy.SpawnFromDef(sim, ccDef, 4700f, 4700f, 4, builtInstant: true);
        for (int k = 0; k < 5; k++)
        {
            sim.Economy.SpawnFromDef(sim, knightDef, 4560f + k * 25f, 4600f, 3, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, knightDef, 4660f + k * 25f, 4700f, 4, builtInstant: true);
        }
        brain.Diplomacy.DeclareWar(sim, 3, 4, brain.States);
        brain.Diplomacy.SyncWorldMasks(sim);

        const float dt = 1f / 30f;
        for (int t = 0; t < 420; t++)
        {
            sim.Step(dt);
            brain.Tick(sim, reg, dt, 60f);
        }

        if (brain.States[1].LodTier != SimLodTier.TierA_ActiveTactical ||
            brain.States[2].LodTier != SimLodTier.TierB_RegionalSkirmish ||
            brain.States[3].LodTier != SimLodTier.TierC_StrategicAbstract ||
            brain.States[4].LodTier != SimLodTier.TierC_StrategicAbstract)
        {
            Console.Error.WriteLine($"[FAIL] LOD tier assignment mismatch: T1={brain.States[1].LodTier}, T2={brain.States[2].LodTier}, T3={brain.States[3].LodTier}, T4={brain.States[4].LodTier}");
            return 2202;
        }

        if (brain.States[3].Strategic.PowerPool <= 0f || brain.States[3].Strategic.DematerializedTicks == 0)
        {
            Console.Error.WriteLine("[FAIL] Tier C kingdom did not accumulate Strategic PowerPool / abstract ticks.");
            return 2203;
        }

        // Verify Tier C -> Tier A deterministic materialization <= MaxMaterializeUnitsPerTick
        brain.CameraFocusX = 4600f;
        brain.CameraFocusY = 4600f;
        int beforeCount = brain.Intel.Teams[3].TotalCombatUnits;
        sim.Step(dt);
        brain.Tick(sim, reg, dt, 60f);
        if (brain.States[3].LodTier != SimLodTier.TierA_ActiveTactical)
        {
            Console.Error.WriteLine($"[FAIL] Team 3 failed to transition Tier C -> Tier A when camera focused it: {brain.States[3].LodTier}");
            return 2204;
        }
        for (int t = 0; t < 20; t++) { sim.Step(dt); brain.Tick(sim, reg, dt, 60f); }
        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        if (brain.Intel.Teams[3].TotalCombatUnits <= beforeCount)
        {
            Console.Error.WriteLine($"[FAIL] Tier C -> Tier A materialization spawned 0 units (before={beforeCount}, after={brain.Intel.Teams[3].TotalCombatUnits}).");
            return 2205;
        }

        Console.WriteLine($"[PASS] 3-Tier Sim LOD verified: T1=TierA, T2=TierB, T3/T4=TierC abstract clashes + materialization ({beforeCount}->{brain.Intel.Teams[3].TotalCombatUnits}).");
        return 0;
    }

    private static int VerifyLivingKingdomsDiplomacyAndEspionage(RwUnitRegistry reg)
    {
        RwTmxMap map = BuildFlatMap(140, 140);
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 15000, fogEnabled: false);

        var cfg = new AetherAiConfig
        {
            EnableSimLod = false, // All 4 kingdoms active full tactical on test map
            EnableLivingDiplomacy = true,
            EnableKingdomColonyActions = true,
            EnableEspionage = true
        };
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 2206);
        brain.PlayerTeamId = 0;

        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
        RwUnitDef barDef = reg.GetUnit("bld_barracks")!;

        // Player (Team 0) + 4 AI Kingdoms: Solarian (1), Sylvan Elf (2), Iron Dwarf (3), Orc (4)
        sim.Economy.SpawnFromDef(sim, ccDef, 400f, 400f, 0, builtInstant: true);
        sim.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 400f, 400f, 20, 20);

        (float x, float y)[] locs = { (1600f, 400f), (400f, 1600f), (1600f, 1600f), (2300f, 2300f) };
        for (int t = 1; t <= 4; t++)
        {
            brain.ConfigureKingdom(t, (byte)(t - 1), isAi: true, difficulty: 1);
            sim.Economy.GetTeam(t).Credits = 16000;
            sim.Economy.SpawnFromDef(sim, ccDef, locs[t - 1].x, locs[t - 1].y, t, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, bldDef, locs[t - 1].x + 40f, locs[t - 1].y + 20f, t, builtInstant: true);
            sim.Economy.SpawnFromDef(sim, barDef, locs[t - 1].x + 70f, locs[t - 1].y - 50f, t, builtInstant: true);
        }

        // Diplomacy 3-axis test: TradePact -> ReliefAid -> Alliance with Team 1; War -> Peace + Truce with Team 4
        brain.Diplomacy.ModifyRelation(0, 1, +25, 0, 0, DiplomaticReasonKind.ReliefAidSent, brain.States);
        bool tradeOk = brain.Diplomacy.SignTreaty(sim, 0, 1, DiplomaticTreatyMask.TradePact, brain.States);
        bool reliefOk = brain.Diplomacy.SendReliefAid(sim, 0, 1, brain.States);
        bool allyOk = brain.Diplomacy.SignTreaty(sim, 0, 1, DiplomaticTreatyMask.MilitaryAlliance, brain.States);
        if (!tradeOk || !reliefOk || !allyOk || !sim.AreTeamsAllied(0, 1) || sim.AreTeamsHostile(0, 1))
        {
            Console.Error.WriteLine($"[FAIL] 3-Axis Diplomacy failed: trade={tradeOk} relief={reliefOk} ally={allyOk}");
            return 2206;
        }

        // Neutral Team 2 must NOT be hostile in SimWorld
        if (sim.AreTeamsHostile(0, 2))
        {
            Console.Error.WriteLine("[FAIL] Neutral Sylvan Elf marked hostile!");
            return 2207;
        }

        // War & Peace + Truce with Orc (Team 4)
        brain.Diplomacy.DeclareWar(sim, 4, 0, brain.States);
        if (!sim.AreTeamsHostile(0, 4))
        {
            Console.Error.WriteLine("[FAIL] DeclareWar did not set SimWorld HostileTeamMask!");
            return 2208;
        }

        Span<PendingDiplomaticDispatch> dipBuf = stackalloc PendingDiplomaticDispatch[8];
        int drained = brain.Diplomacy.DrainPendingDispatches(dipBuf);
        if (drained == 0)
        {
            Console.Error.WriteLine("[FAIL] DeclareWar did not emit non-blocking Dispatch Feed envoy!");
            return 2209;
        }

        // Run simulation so AI Kingdoms open villages, create convoys, build border walls, and spawn Commanders
        const float dt = 1f / 30f;
        for (int t = 0; t < 900; t++)
        {
            sim.Step(dt);
            brain.Tick(sim, reg, dt, 60f);
        }

        int aiSettlements = 0, aiRoutes = 0, aiWalls = 0, aiCommanders = 0;
        for (int sid = 0; sid < sim.Colony.Settlements.SettlementCount; sid++)
            if (sim.Colony.Settlements.Active[sid] && sim.Colony.Settlements.OwnerTeam[sid] >= 1) aiSettlements++;
        for (int r = 0; r < sim.Colony.RouteCount; r++)
            if (sim.Colony.Routes[r].Active != 0 && sim.Colony.Routes[r].OwnerTeam >= 1) aiRoutes++;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.TeamId[s] >= 1 && (sim.Store.Flags[s] & UnitFlags.Building) != 0)
            {
                RwUnitDef? d = reg.GetUnitById(sim.Store.TypeId[s]);
                if (d != null && AetherKingdomBrain.IsFortificationWall(d)) aiWalls++;
            }
        }
        for (int c = 0; c < sim.Commanders.Store.CommanderCount; c++)
            if (sim.Commanders.Store.Commanders[c].Active != 0 && sim.Commanders.Store.Commanders[c].TeamId >= 1) aiCommanders++;

        if (aiSettlements < 5 || aiRoutes < 2 || aiWalls < 4 || aiCommanders < 4)
        {
            Console.Error.WriteLine($"[FAIL] Living AI Kingdom actions incomplete: settlements={aiSettlements}, routes={aiRoutes}, walls={aiWalls}, commanders={aiCommanders}");
            return 2210;
        }

        // Espionage test: assign spy on Team 4, grow SpyNet, execute ScoutLedger & GranaryArson
        brain.Espionage.ToggleSpymaster(0, 4);
        brain.Espionage.SpyNetwork[0 * EspionageSystem.MaxTeams + 4] = 80f;
        bool scoutOk = brain.Espionage.TryExecuteOperation(sim, brain.Diplomacy, brain.States, 0, 4, EspionageOpKind.ScoutLedger, out _);
        float rationsBefore = GetTeamTotalRations(sim.Colony.Settlements, 4);
        brain.Espionage.OpCooldownSec[0 * EspionageSystem.MaxTeams + 4] = 0f;
        bool arsonOk = brain.Espionage.TryExecuteOperation(sim, brain.Diplomacy, brain.States, 0, 4, EspionageOpKind.GranaryArson, out _);
        float rationsAfter = GetTeamTotalRations(sim.Colony.Settlements, 4);
        if (!scoutOk || !brain.Espionage.IsScoutRevealed(0, 4) || !arsonOk || rationsAfter >= rationsBefore)
        {
            Console.Error.WriteLine($"[FAIL] Espionage ops failed: scout={scoutOk}, revealed={brain.Espionage.IsScoutRevealed(0, 4)}, arson={arsonOk}, rations={rationsBefore}->{rationsAfter}");
            return 2211;
        }

        // Peace treaty clears hostility & starts Truce
        brain.Diplomacy.SignPeaceTreaty(sim, 0, 4, vassalize: false, truceTicks: 1800);
        if (sim.AreTeamsHostile(0, 4) || brain.Diplomacy.GetPair(0, 4).TruceTicksLeft == 0)
        {
            Console.Error.WriteLine("[FAIL] Peace treaty failed to clear war or set Truce!");
            return 2212;
        }

        Console.WriteLine($"[PASS] Living Kingdoms verified: settlements={aiSettlements}, convoys={aiRoutes}, borderWalls={aiWalls}, commanders={aiCommanders}, Diplomacy & Espionage OK.");
        return 0;
    }

    private static int VerifyTacticalTagCounterDoctrine(RwUnitRegistry reg)
    {
        RwTmxMap map = BuildFlatMap(90, 90);
        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 25000, fogEnabled: false);

        var cfg = new AetherAiConfig { EnableSimLod = false };
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 2213);
        brain.ConfigureKingdom(1, 1, isAi: true); // Sylvan Elf

        // Player (Team 0) fields heavy flying Skyclippers (OverCliff / Air) + Solaris Dreadnoughts (MythicCap)
        RwUnitDef clipperDef = reg.GetUnit("hum_skyclipper")!;
        RwUnitDef solarisDef = reg.GetUnit("hum_solaris")!;
        for (int i = 0; i < 10; i++)
            sim.Economy.SpawnFromDef(sim, clipperDef, 360f + i * 25f, 360f, 0, builtInstant: true);
        for (int i = 0; i < 4; i++)
            sim.Economy.SpawnFromDef(sim, solarisDef, 400f + i * 30f, 420f, 0, builtInstant: true);

        brain.Intel.Rebuild(sim, brain.Catalog, brain.States, cfg.BaseZoneRadiusMain);
        WWDoctrine.UpdateEnemyTagExposure(sim, reg, brain.Espionage, brain.States[1], 1, alpha: 0.90f);

        RwUnitDef arbalestDef = reg.GetUnit("hum_arbalest")!; // AntiAir + AntiArmor
        RwUnitDef spearDef = reg.GetUnit("t1_spear")!;       // Basic melee without AntiAir
        WWUnitProfile arbProf = brain.Catalog.Get(arbalestDef.RuntimeTypeId)!;
        WWUnitProfile spearProf = brain.Catalog.Get(spearDef.RuntimeTypeId)!;

        float arbMult = WWDoctrine.ComputeTacticalTagCounterMultiplier(brain.States[1], arbProf);
        float spearMult = WWDoctrine.ComputeTacticalTagCounterMultiplier(brain.States[1], spearProf);
        if (arbMult <= spearMult || arbMult <= 1.25f)
        {
            Console.Error.WriteLine($"[FAIL] TacticalTagMask counter multiplier did not favor AntiAir/AntiArmor: arb={arbMult:F2}, spear={spearMult:F2}");
            return 2213;
        }

        Console.WriteLine($"[PASS] TacticalTagMask Counter-Doctrine verified: airExp={brain.States[1].EnemyTagExposure[14]:F2}, arbalestMult={arbMult:F2} > spearMult={spearMult:F2}.");
        return 0;
    }

    private static int VerifySaveLoadRoundtrip(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(64, 64, 2214);
        using var simA = new SimWorld();
        simA.Initialize(map, reg, startingCredits: 8000, fogEnabled: false);
        var brainA = new AetherKingdomBrain();
        brainA.Initialize(new AetherAiConfig { EnableLivingDiplomacy = true }, reg, matchSeed: 2214);
        brainA.ConfigureKingdom(1, 2, isAi: true, difficulty: 2); // Iron Dwarf
        brainA.Diplomacy.ModifyRelation(0, 1, 35, 0, 0, DiplomaticReasonKind.TradePartners, brainA.States);
        brainA.Espionage.ToggleSpymaster(0, 1);
        brainA.Espionage.SpyNetwork[0 * EspionageSystem.MaxTeams + 1] = 42.5f;

        simA.Economy.SpawnFromDef(simA, reg.GetUnit("bld_command_citadel")!, 500f, 500f, 1, builtInstant: true);
        byte[] bytes = AcSaveGame.SaveToBytes(simA, brainA);

        using var simB = new SimWorld();
        var brainB = new AetherKingdomBrain();
        brainB.Initialize(new AetherAiConfig(), reg, matchSeed: 1);
        AcSaveGame.LoadFromBytes(bytes, simB, reg, new RwTmxLoader(RwAssetVfs.OpenFromDirectory(Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "game_data"))), brainB);

        if (brainB.States[1].Race != KingdomRace.IronDwarf ||
            brainB.Diplomacy.GetPair(0, 1).Trust != 35 ||
            MathF.Abs(brainB.Espionage.GetSpyNetwork(0, 1) - 42.5f) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] SaveLoad roundtrip mismatch: race={brainB.States[1].Race}, trust={brainB.Diplomacy.GetPair(0, 1).Trust}, spy={brainB.Espionage.GetSpyNetwork(0, 1)}");
            return 2214;
        }
        return 0;
    }

    private static float GetTeamTotalRations(SettlementStore ss, int teamId)
    {
        float sum = 0f;
        for (int i = 0; i < ss.SettlementCount; i++)
            if (ss.Active[i] && ss.OwnerTeam[i] == teamId) sum += ss.StockRations[i];
        return sum;
    }

    private static RwTmxMap BuildFlatMap(int w, int h)
    {
        var map = new RwTmxMap
        {
            Width = w,
            Height = h,
            TileWidth = 20,
            TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h],
            TerrainDynamicGrid = new byte[w * h],
            TileVariantGrid = new byte[w * h]
        };
        Array.Fill(map.PassabilityGrid, (byte)0xFF);
        map.ResourcePools.Add((24, 24));
        map.ResourcePools.Add((w - 24, h - 24));
        return map;
    }
}
