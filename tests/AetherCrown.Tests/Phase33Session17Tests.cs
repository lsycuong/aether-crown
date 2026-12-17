using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

public static class Phase33Session17Tests
{
    public static int Run()
    {
        Console.WriteLine("[Phase33] Testing Economy-Combat Balance, AI vs AI, 4-Era Pacing & Game Feel Sync (Session 17)...");

        string root = FindRepoRoot();
        using var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(root, "game_data"));
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        Assert(reg.ParseErrors.Count == 0 && reg.MissingImages.Count == 0, "Registry must load cleanly");

        VerifyEarlyWarmthAndWinterPressure(reg);
        VerifyFourEraEconomyProgression(reg);
        VerifyCampaignFiveChapterPacing(reg);
        VerifyBossAntiCheeseAndEndgameCounter(reg);
        VerifySfxSyncAndZoomTiers(reg);
        VerifyAiVsAiSkirmishBalance(reg);

        Console.WriteLine("[Phase33] PASS: All Session 17 Balance & Game Feel checks passed!");
        return 0;
    }

    private static void VerifyEarlyWarmthAndWinterPressure(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(128, 128, matchSeed: 17001);
        using var world = new SimWorld { MatchSeed = 17001 };
        world.Initialize(map, reg, startingCredits: 1500, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 17001, spawnRivalSettlement: false);

        // Warm early game: 120s (3600 ticks) of Spring -> 0 strikes, positive colony rations, healthy mood
        world.Ecology.SetSeason(world, SeasonKind.Spring, immediateVisual: true);
        float startRations = world.Colony.Settlements.StockRations[0] + world.Colony.Settlements.StockRations[1];
        for (int t = 0; t < 3600; t++)
            world.Step(1f / 30f);

        ref readonly var c0 = ref world.Colony.Settlements.Cohorts[0];
        float totalSpringRations = world.Colony.Settlements.StockRations[0] + world.Colony.Settlements.StockRations[1];
        Assert(c0.StrikeCount == 0, $"Early Spring must not trigger strikes (got {c0.StrikeCount})");
        Assert(c0.AvgMood >= 65, $"Early Spring mood should stay warm >= 65 (got {c0.AvgMood})");
        Assert(totalSpringRations > startRations + 100f, $"Spring farms should grow colony rations cleanly ({startRations:0} -> {totalSpringRations:0})");

        // Mid-game Winter bite: freeze farms, high population drain -> rations drop noticeably
        world.Colony.Settlements.StockRations[0] = 320f;
        world.Colony.Settlements.Cohorts[0].AdultsCount = 48;
        world.Ecology.SetSeason(world, SeasonKind.Winter, immediateVisual: true);
        float beforeWinter = world.Colony.Settlements.StockRations[0];
        for (int t = 0; t < 1800; t++) // 60s Winter
            world.Step(1f / 30f);
        float afterWinter = world.Colony.Settlements.StockRations[0];
        Assert(afterWinter < beforeWinter - 40f, $"Winter should visibly drain rations ({beforeWinter:0} -> {afterWinter:0})");

        // Miracle warmth cuts drain & keeps farms at 65%
        Assert(world.Ecology.TryCastWinterMiracle(world, 0), "Winter Miracle should cast cleanly");
        float afterMiracleStart = world.Colony.Settlements.StockRations[0] + world.Colony.Settlements.StockRations[1];
        for (int t = 0; t < 900; t++)
            world.Step(1f / 30f);
        float afterMiracleEnd = world.Colony.Settlements.StockRations[0] + world.Colony.Settlements.StockRations[1];
        Assert(afterMiracleEnd >= afterMiracleStart - 30f, $"Winter Miracle should stabilize village food ({afterMiracleStart:0} -> {afterMiracleEnd:0})");
    }

    private static void VerifyFourEraEconomyProgression(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(128, 128, matchSeed: 17002);
        using var world = new SimWorld { MatchSeed = 17002 };
        world.Initialize(map, reg, startingCredits: 600, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 17002, spawnRivalSettlement: false);

        // Add FoundryHamlet + AetherWellspring settlements so 3-settlement Empire produces Crowns + Alloy + Fuel
        int sid1 = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.FoundryHamlet,
            1100f, 1200f, 55, 60, initialRations: 200f, initialAlloy: 520f, initialFuel: 40f);
        Assert(sid1 >= 0, "Should create FoundryHamlet settlement");
        int sid2 = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.AetherWellspring,
            1500f, 1500f, 75, 75, initialRations: 260f, initialAlloy: 260f, initialFuel: 80f);
        Assert(sid2 >= 0, "Should create AetherWellspring settlement");
        world.Colony.CreateSupplyRoute(0, sid2, 0, ColonyResourceKind.AetherFuel, autoReplace: true);

        // Step 600s (18000 ticks = 10 min compressed economy check) and verify Alloy + Fuel + Crowns accumulate realistically
        for (int t = 0; t < 18000; t++)
            world.Step(1f / 30f);

        float alloyTotal = 0f, fuelTotal = 0f;
        for (int s = 0; s < world.Colony.Settlements.SettlementCount; s++)
        {
            if (world.Colony.Settlements.Active[s] && world.Colony.Settlements.OwnerTeam[s] == 0)
            {
                alloyTotal += world.Colony.Settlements.StockAlloy[s];
                fuelTotal += world.Colony.Settlements.StockFuel[s];
            }
        }
        double credits = world.Economy.GetTeam(0).Credits;
        Assert(alloyTotal >= EmpireCatalogs.Eras[1].AlloyCost + EmpireCatalogs.Eras[2].AlloyCost,
            $"10-min 3-settlement alloy ({alloyTotal:0}) should fund Era II + III");
        Assert(fuelTotal >= EmpireCatalogs.Eras[2].FuelCost,
            $"10-min 3-settlement fuel ({fuelTotal:0}) should fund Era III ({EmpireCatalogs.Eras[2].FuelCost})");
        Assert(credits >= EmpireCatalogs.Eras[1].CrownsCost + EmpireCatalogs.Eras[2].CrownsCost,
            $"10-min 3-settlement Crowns ({credits:0}) should fund Era II + III");

        // Verify Era I -> II -> III -> IV transition works when milestones & stocks are met
        world.Colony.Settlements.Cohorts[0].AdultsCount = 95;
        world.Colony.Settlements.Tier[0] = SettlementTier.CitadelT3;
        world.Colony.Settlements.StockAlloy[0] = 6000f;
        world.Colony.Settlements.StockFuel[0] = 2000f;
        world.Economy.GetTeam(0).Credits = 10000;
        world.Ecology.TeamLoot[0].CrystalCores = 6;
        world.Ecology.TeamLoot[0].MythicMaterials = 1;
        Assert(world.Empire.TryAdvanceEra(world, 0, false, instantAscend: true) && world.Empire.GetTeamEra(0) == 2, "Era I -> II");
        Assert(world.Empire.TryAdvanceEra(world, 0, false, instantAscend: true) && world.Empire.GetTeamEra(0) == 3, "Era II -> III");
        Assert(world.Empire.TryAdvanceEra(world, 0, false, instantAscend: true) && world.Empire.GetTeamEra(0) == 4, "Era III -> IV");
    }

    private static void VerifyCampaignFiveChapterPacing(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, matchSeed: 17009);
        using var world = new SimWorld { MatchSeed = 17009 };
        world.Initialize(map, reg, startingCredits: 5000, fogEnabled: false);
        world.Director.Reset(17009, SimCore.Campaign.GamePlayMode.Campaign5Chapter);
        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 500f, 500f, 25, 25);
        world.Colony.Settlements.Cohorts[sid].AdultsCount = 10;
        world.Director.Onboarding.SetFlag(SimCore.Campaign.OnboardingTutorialFlags.KitchenBuilt);

        // 1. Advancing Era II + 20 kills without clearing Ring-1 Hive must stay in Ch1
        world.Empire.ForceAdvanceToEra(world, 0, 2);
        for (int t = 0; t < 960; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 1,
            $"Ch1 must NOT auto-skip on Era/Kills alone (got Ch{world.Director.Campaign.CurrentChapter})");

        // 2. Clear Ring-1 Hive -> Ch2, verify Malakor Outpost spawns far (>= 900px) from home
        for (int i = 0; i < world.Ecology.HiveCount; i++)
        {
            if (world.Ecology.Hives[i].Active != 0 &&
                (world.Ecology.Hives[i].BiomeId == (byte)BiomeId.WindmillHeartlands || world.Ecology.Hives[i].RegionId == 0))
            {
                int hs = world.Ecology.Hives[i].UnitSlot;
                if (hs >= 0) world.Store.Flags[hs] |= UnitFlags.Dead;
                world.Ecology.Hives[i].Active = 0;
            }
        }
        world.Director.Onboarding.SetFlag(SimCore.Campaign.OnboardingTutorialFlags.Hive1Cleared);
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 2, "Ch1 -> Ch2 after clearing Ring-1 Hives");

        bool foundMalakorOutpostFar = false;
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if ((world.Store.CustomFlags[s] & UnitStore.CustomFlagCampaignCh2Malakor) != 0)
            {
                float dx = world.Store.PosX[s] - 500f, dy = world.Store.PosY[s] - 500f;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist >= 900f) foundMalakorOutpostFar = true;
            }
        }
        Assert(foundMalakorOutpostFar, "Ch2 Malakor Outpost must spawn in Ring-2 far from home (>= 900px)");

        // Making Elf/Dwarf choice without destroying Malakor Outpost must NOT jump Ch2 -> Ch3
        world.Director.ApplyCampaignChoice(world, 0, 1, 0);
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 2, "Ch2 must require destroying Malakor Outpost, not just kills/choice");

        // Destroy Malakor Outpost -> Ch3
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if ((world.Store.CustomFlags[s] & UnitStore.CustomFlagCampaignCh2Malakor) != 0)
                world.Store.Flags[s] |= UnitFlags.Dead;
        }
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 3, "Ch2 -> Ch3 after clearing Malakor Outpost");

        // Advancing Era III alone must NOT jump Ch3 -> Ch4 without resolving Krag + Malakor Fortress
        world.Empire.ForceAdvanceToEra(world, 0, 3);
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 3, "Ch3 must NOT auto-skip on Era III alone");

        world.Director.ApplyCampaignChoice(world, 0, 2, 0); // Persuade Krag
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if ((world.Store.CustomFlags[s] & UnitStore.CustomFlagCampaignCh3MalakorFort) != 0)
                world.Store.Flags[s] |= UnitFlags.Dead;
        }
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 4, "Ch3 -> Ch4 after Krag + Malakor Fortress");

        // Era 4 + 20 active units without Dragon/Titan must NOT jump Ch4 -> Ch5
        world.Empire.ForceAdvanceToEra(world, 0, 4);
        for (int i = 0; i < 18; i++)
            world.SpawnUnitByDef(reg.GetUnit("t1_spear")!, 600f + i * 10f, 600f, 0, builtInstant: true);
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 4, "Ch4 must NOT jump on unit count without real Titan/Dragon");

        // Register real Titan -> Ch5
        UnitHandle titan = world.SpawnUnitByDef(reg.GetUnit("titan_strider")!, 700f, 700f, 0, builtInstant: true);
        world.Titans.RegisterTitanUnit(world, titan.Index, SimCore.Titans.TitanArchetypeId.Strider);
        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(world.Director.Campaign.CurrentChapter == 5, "Ch4 -> Ch5 after Era IV + Coalition + Titan");
    }

    private static void VerifyBossAntiCheeseAndEndgameCounter(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(128, 128, matchSeed: 17003);
        using var world = new SimWorld { MatchSeed = 17003 };
        world.Initialize(map, reg, startingCredits: 50000, fogEnabled: false);

        // 1. Boss Anti-Cheese Aggro: hitting Krag-Thul (range 180) from 400px away forces it to advance
        int bossIdx = world.Ecology.SpawnWorldBoss(world, WorldBossKind.KragThul, 1200f, 1200f);
        Assert(bossIdx >= 0, "Should spawn Krag-Thul");
        int bSlot = world.Ecology.Bosses[bossIdx].BossSlot;
        Assert(world.Store.MaxHp[bSlot] == 36000f, $"Expected tuned Krag-Thul HP 36000 (got {world.Store.MaxHp[bSlot]})");

        UnitHandle strider = world.SpawnUnitByDef(reg.GetUnit("titan_strider")!, 1600f, 1200f, 0, builtInstant: true);
        Assert(strider.IsValid, "Should spawn titan_strider");
        world.Ecology.OnUnitDamaged(world, bSlot, 200f, DamageType.Arcane, 0, strider.Index, UnitStatusFlags.None);
        Assert(world.Store.Order[bSlot] == OrderType.AttackMove, "Krag-Thul must chase long-range attacker inside leash");

        // 2. Solo Void Dragon vs Combined Arms SkyPiercer Counter (3x elf_longbow + 2x bld_sky_spear)
        UnitHandle voidDrg = world.SpawnUnitByDef(reg.GetUnit("drg_void")!, 700f, 700f, 0, builtInstant: true);
        Assert(voidDrg.IsValid, "Should spawn drg_void");
        for (int i = 0; i < 2; i++)
            world.SpawnUnitByDef(reg.GetUnit("bld_sky_spear")!, 900f + i * 70f, 700f, 1, builtInstant: true);
        for (int i = 0; i < 4; i++)
            world.SpawnUnitByDef(reg.GetUnit("elf_longbow")!, 920f, 640f + i * 35f, 1, builtInstant: true);

        world.IssueAttackMoveOrder(new[] { voidDrg.Index }, 920f, 700f);
        for (int t = 0; t < 600 && world.Store.IsAlive(voidDrg); t++)
            world.Step(1f / 30f);

        Assert(!world.Store.IsAlive(voidDrg), "Unsupported drg_void must lose to SkyPiercer AA + Longbow counter");
    }

    private static void VerifySfxSyncAndZoomTiers(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(96, 96, matchSeed: 17004);
        using var world = new SimWorld { MatchSeed = 17004 };
        world.Initialize(map, reg, startingCredits: 25000, fogEnabled: false);

        // Melee sword clash SFX (never plasma_fire!) + Bow/Crossbow snap SFX
        UnitHandle k0 = world.SpawnUnitByDef(reg.GetUnit("hum_knight")!, 600f, 600f, 0, builtInstant: true);
        UnitHandle a0 = world.SpawnUnitByDef(reg.GetUnit("hum_arbalest")!, 520f, 600f, 0, builtInstant: true);
        UnitHandle e0 = world.SpawnUnitByDef(reg.GetUnit("aby_imp")!, 625f, 600f, 1, builtInstant: true);
        Assert(k0.IsValid && a0.IsValid && e0.IsValid, "Combat SFX test units must spawn");

        bool sawSword = false, sawCrossbow = false, sawDragonRoar = false, sawBossHorn = false;
        for (int t = 0; t < 90; t++)
        {
            world.Step(1f / 30f);
            for (int i = 0; i < world.Combat.RecentSounds.Count; i++)
            {
                string sfx = world.Combat.RecentSounds[i].SfxName;
                if (sfx is "wpn_sword_clash1" or "wpn_sword_clash2") sawSword = true;
                if (sfx == "wpn_crossbow_snap") sawCrossbow = true;
                Assert(sfx != "plasma_fire", $"Melee/Crossbow unit must not emit plasma_fire (got {sfx})");
            }
            world.Combat.RecentSounds.Clear();
        }
        Assert(sawSword, "Melee hum_knight should emit wpn_sword_clash1/2");
        Assert(sawCrossbow, "hum_arbalest should emit wpn_crossbow_snap");

        // Dragon hatch emits beast_dragon_roar
        world.Empire.ForceAdvanceToEra(world, 0, 4);
        world.Empire.GrantEgg(0, BeastSpeciesId.DragonFire, 1);
        int nest = world.Empire.InsertEggIntoIncubator(world, 0, BeastSpeciesId.DragonFire);
        Assert(nest >= 0 && world.Empire.TryInstantHatchForTestOrSandbox(world, 0, nest), "Dragon egg should hatch");
        for (int i = 0; i < world.Combat.RecentSounds.Count; i++)
            if (world.Combat.RecentSounds[i].SfxName == "beast_dragon_roar") sawDragonRoar = true;
        Assert(sawDragonRoar, "Dragon hatch should emit beast_dragon_roar");

        // World Boss telegraph emits boss_telegraph_horn
        world.Combat.RecentSounds.Clear();
        int bIdx = world.Ecology.SpawnWorldBoss(world, WorldBossKind.IgnisVex, 1200f, 1200f);
        world.Ecology.Bosses[bIdx].TelegraphCooldownTicks = 1;
        for (int t = 0; t < 5; t++) world.Step(1f / 30f);
        for (int i = 0; i < world.Combat.RecentSounds.Count; i++)
            if (world.Combat.RecentSounds[i].SfxName == "boss_telegraph_horn") sawBossHorn = true;
        Assert(sawBossHorn, "Boss signature telegraph should emit boss_telegraph_horn");

        // 3-Tier Zoom hysteresis sanity
        Assert(UiViewStateSnapshot.ResolveZoomTier(1.40f, StrategicZoomTier.TacticalRts) == StrategicZoomTier.VillageLife, "Zoom 1.40 -> VillageLife");
        Assert(UiViewStateSnapshot.ResolveZoomTier(1.32f, StrategicZoomTier.VillageLife) == StrategicZoomTier.VillageLife, "Zoom 1.32 hysteresis stays VillageLife");
        Assert(UiViewStateSnapshot.ResolveZoomTier(0.55f, StrategicZoomTier.TacticalRts) == StrategicZoomTier.EmpireAtlas, "Zoom 0.55 -> EmpireAtlas");
        Assert(UiViewStateSnapshot.ResolveZoomTier(0.67f, StrategicZoomTier.EmpireAtlas) == StrategicZoomTier.EmpireAtlas, "Zoom 0.67 hysteresis stays EmpireAtlas");
    }

    private static void VerifyAiVsAiSkirmishBalance(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(192, 192, matchSeed: 17005);
        using var world = new SimWorld { MatchSeed = 17005 };
        world.Initialize(map, reg, startingCredits: 1800, fogEnabled: false);

        var cfg = new AetherAiConfig
        {
            EnableSimLod = true,
            EnableLivingDiplomacy = true,
            EnableKingdomColonyActions = true
        };
        var brain = new AetherKingdomBrain();
        brain.Initialize(cfg, reg, matchSeed: 17005);
        brain.PlayerTeamId = -1;
        brain.CameraFocusX = map.WorldWidth * 0.5f;
        brain.CameraFocusY = map.WorldHeight * 0.5f;

        RwUnitDef ccDef = reg.GetUnit("bld_command_citadel")!;
        RwUnitDef bldDef = reg.GetUnit("t1_gatherer")!;
        RwUnitDef barDef = reg.GetUnit("bld_barracks")!;
        var land = world.Pathing.GetLayer(MovementType.Land);

        (int Tx, int Ty)[] corners = { (34, 34), (156, 34), (34, 156), (156, 156) };
        for (int t = 0; t < 4; t++)
        {
            PathingWorld.TryFindNearestPassableTile(land, corners[t].Tx, corners[t].Ty, 18, out int cx, out int cy);
            float wx = (cx + 0.5f) * map.TileWidth;
            float wy = (cy + 0.5f) * map.TileHeight;
            world.Economy.GetTeam(t).Alliance = t;
            world.Economy.GetTeam(t).Credits = 1800;
            world.Economy.SpawnFromDef(world, ccDef, wx, wy, t, builtInstant: true);
            world.Economy.SpawnFromDef(world, barDef, wx + 80f, wy, t, builtInstant: true);
            world.Economy.SpawnFromDef(world, bldDef, wx - 50f, wy + 40f, t, builtInstant: true);
            world.Economy.SpawnFromDef(world, bldDef, wx + 50f, wy + 40f, t, builtInstant: true);
            brain.ConfigureKingdom(t, (byte)t, isAi: true, difficulty: 1);
        }

        // Declare active wars across 2 alliances
        brain.Diplomacy.DeclareWar(world, 0, 1, brain.States);
        brain.Diplomacy.DeclareWar(world, 2, 3, brain.States);
        brain.Diplomacy.DeclareWar(world, 0, 3, brain.States);
        brain.Diplomacy.SyncWorldMasks(world);

        var sw = Stopwatch.StartNew();
        const float dt = 1f / 30f;
        for (int tick = 0; tick < 3600; tick++) // 2 min AI vs AI skirmish
        {
            world.Step(dt);
            brain.Tick(world, reg, dt, 60f);
        }
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / 3600.0;
        int totalSettlements = 0;
        for (int s = 0; s < world.Colony.Settlements.SettlementCount; s++)
            if (world.Colony.Settlements.Active[s]) totalSettlements++;

        int aliveUnits = world.Store.ActiveCount;
        Assert(avgMs < 16.6, $"AI vs AI SimStep avg ({avgMs:F2}ms) must stay < 16.6ms");
        Assert(totalSettlements >= 4, $"AI kingdoms should establish settlements (got {totalSettlements})");
        Assert(aliveUnits >= 20, $"AI vs AI kingdoms should produce armies (active={aliveUnits})");
        Console.WriteLine($"[Phase33] AI vs AI 4-Kingdom Sim: 3600 ticks avg={avgMs:F2}ms, settlements={totalSettlements}, activeUnits={aliveUnits}, kills={world.Combat.KillCount}");
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AetherCrown.csproj"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        return Environment.CurrentDirectory;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException($"[Phase33 FAIL] {msg}");
    }
}
