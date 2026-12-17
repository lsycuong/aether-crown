using System;
using System.IO;
using System.Runtime.InteropServices;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Campaign;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Mercenaries;
using AetherCrown.SimCore.Trade;
using AetherCrown.SimCore.WarForge;
using AetherCrown.Units;

namespace AetherCrown.Tests;

public static class Phase30Session14Tests
{
    public static int Run()
    {
        Console.WriteLine("[Phase30] Testing War-Forge, Mercenaries, Nemesis & Trade Warfare (Session 14)...");

        VerifyAssets();
        VerifyWarForgeBlueprintShareCodeAndAiCounter();
        VerifyMercenariesNemesisAndSnapshot128B();
        VerifyTradeMarketsSlippageAndWarfare();
        VerifySaveLoadAndLockstepOpcodes();

        Console.WriteLine("[Phase30] PASS: All War-Forge, Mercenary, Nemesis & Trade checks passed!");
        return 0;
    }

    private static void VerifyAssets()
    {
        string root = FindRepoRoot();
        string[] texFiles =
        {
            "game_data/assets/rig_parts/warforge_chassis_atlas.png",
            "game_data/assets/rig_parts/warforge_weapons_atlas.png",
            "game_data/assets/rig_parts/merc_scars_atlas.png",
            "game_data/assets/ui/aether_crown/trade_merc_icons_atlas.png"
        };
        foreach (string rel in texFiles)
            Assert(File.Exists(Path.Combine(root, rel)), $"Missing Session 14 texture: {rel}");

        string[] sfxNames =
        {
            "forge_anvil_clang", "forge_blueprint_stamp", "forge_reverse_scan", "forge_overheat_hiss",
            "merc_contract_horn", "bounty_poster_pin", "nemesis_taunt_roar", "nemesis_execute_clang",
            "trade_coin_tally", "trade_market_bell", "smuggle_crate_latch"
        };
        foreach (string sfx in sfxNames)
            Assert(File.Exists(Path.Combine(root, "game_data/assets/audio/sfx", sfx + ".ogg")), $"Missing Session 14 SFX: {sfx}");
    }

    private static void VerifyWarForgeBlueprintShareCodeAndAiCounter()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(48, 48), reg, startingCredits: 50000, fogEnabled: false);

        // 1. Faction-exclusive lock (Team 1 Elf cannot equip CH_01 Solarian Steam-Carriage)
        var illegalBp = new CustomPatternBlueprint
        {
            FactionOwnerId = 1,
            ChassisId = (byte)WarForgeChassisId.CH_01_SolarianSteamCarriage,
            CoreId = (byte)WarForgeCoreId.CR_01_StandardBrassBoiler,
            WeaponId0 = (byte)WarForgeWeaponId.WP_01_RapidSteamRepeater
        };
        Assert(!world.WarForge.TrySavePattern(world, 1, 0, illegalBp, out string lockErr), $"Elf using Human CH_01 must fail: {lockErr}");

        // 2. Power / Hardpoint cap validation
        var overPower = new CustomPatternBlueprint
        {
            FactionOwnerId = 0,
            ChassisId = (byte)WarForgeChassisId.CH_01_SolarianSteamCarriage,
            CoreId = (byte)WarForgeCoreId.CR_01_StandardBrassBoiler,
            WeaponId0 = (byte)WarForgeWeaponId.WP_13_CrystalRailLance,
            WeaponId1 = (byte)WarForgeWeaponId.WP_13_CrystalRailLance
        };
        Assert(!WarForgeSystem.EvaluateBlueprint(in overPower).CanSave, "Power/Hardpoint exceeded must fail validation");

        // 3. Valid Human CH_01 Steam-Carriage with CR_04 Mirage Veil (Stealth) + WP_06 Bolt-Thrower (AntiArmor)
        var customBp = new CustomPatternBlueprint
        {
            FactionOwnerId = 0,
            ChassisId = (byte)WarForgeChassisId.CH_01_SolarianSteamCarriage,
            CoreId = (byte)WarForgeCoreId.CR_04_MirageVeilShroud,
            WeaponId0 = (byte)WarForgeWeaponId.WP_06_TungstenBoltThrower,
            WeaponId1 = (byte)WarForgeWeaponId.WP_10_MendingPrismArray,
            AugmentId = (byte)WarForgeAugmentId.R08_ShadowVeil
        };
        Assert(world.WarForge.TrySavePattern(world, 0, 0, customBp, out string saveErr, bypassUnlockCheck: true), $"Valid War-Forge pattern should save: {saveErr}");
        ref readonly var saved = ref world.WarForge.Patterns[0, 0];
        Assert((saved.TacticalTagMask & (ushort)TacticalTagMask.Stealth) != 0, "Auto TacticalTagMask must include Stealth");
        Assert((saved.TacticalTagMask & (ushort)TacticalTagMask.AntiArmor) != 0, "Auto TacticalTagMask must include AntiArmor");

        // 4. Share Code encode / decode + tamper CRC16
        string code = WarForgeSystem.EncodeShareCode(in saved);
        Assert(code.StartsWith("ACWF-", StringComparison.Ordinal), $"Share Code prefix wrong: {code}");
        Assert(WarForgeSystem.TryDecodeShareCode(code, out var decoded, out string decErr), $"Share Code decode failed: {decErr}");
        Assert(decoded.ChassisId == saved.ChassisId && decoded.CoreId == saved.CoreId && decoded.WeaponId0 == saved.WeaponId0, "Decoded blueprint mismatch");

        char flipped = code[^1] == 'A' ? 'B' : 'A';
        string badCode = code[..^1] + flipped;
        Assert(!WarForgeSystem.TryDecodeShareCode(badCode, out _, out _), "Tampered Share Code must fail CRC16");

        string ini = WarForgeSystem.ExportToIni(0, 0, in saved);
        Assert(ini.Contains("[core]") && ini.Contains("[movement]") && ini.Contains("[attack]"), "INI export must emit valid sections");

        // 5. Reverse-Engineering rules: Summoned = 0%, Cross-faction exclusive = 0% chassis & +20% redirect, +50%/min cap
        ushort compiledTid = (ushort)(WarForgeSystem.RuntimeTypeIdBase + 0);
        RwUnitDef? wfDef = reg.GetUnitById(compiledTid);
        Assert(wfDef != null, "Compiled War-Forge unit must register in RwUnitRegistry");
        Assert(!world.WarForge.OnWreckReclaimed(world, 1, wfDef, 0, isSummoned: true), "Summoned units must yield 0% reclaim");
        Assert(world.WarForge.OnWreckReclaimed(world, 1, wfDef, 0), "Cross-faction reclaim should redirect +20% to weapon/core");
        Assert(!world.WarForge.IsPartUnlocked(1, WarForgeSystem.PartBitForChassis((byte)WarForgeChassisId.CH_01_SolarianSteamCarriage)), "Cross-faction exclusive CH_01 must NEVER unlock");
        Assert(world.WarForge.ReclaimMinuteProgress[1] == 20, "Cross-faction exclusive wreck redirects max +20%");

        // 6. AI TacticalTag counter verification & DragonBones evaluator output
        world.SpawnUnitByDef(wfDef!, 200f, 200f, teamId: 0, builtInstant: true);
        var brain = new AetherKingdomBrain();
        brain.Initialize(new AetherAiConfig(), reg, 3001);
        WWDoctrine.UpdateEnemyTagExposure(world, reg, brain.Espionage, brain.States[1], 1, 1.0f);
        Assert(brain.States[1].EnemyTagExposure[8] > 0f, "AI must observe enemy War-Forge Stealth tag (bit 8)");
        var detDef = new RwUnitDef();
        detDef.Core.IsDetector = true;
        var detCand = new WWUnitProfile { Def = detDef, TypeId = 1, Name = "detector_test", LowerName = "detector_test", Role = WWRole.FRONTLINE_ARMOR };
        float boost = WWDoctrine.ComputeTacticalTagCounterMultiplier(brain.States[1], detCand);
        Assert(boost > 1.0f, $"AI detector counter score must increase (> 1.0, got {boost})");

        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        var rigInp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.WarForgeCustom,
            State = RigAnimState.Walk,
            AnimTimeSec = 0.4f,
            SpeedPx = 45f,
            HpRatio = 1f,
            BaseSizePx = 56f,
            WarForgeChassisId = customBp.ChassisId,
            WarForgeCoreId = customBp.CoreId,
            WarForgeWeapon0 = customBp.WeaponId0,
            WarForgeWeapon1 = customBp.WeaponId1,
            WarForgeAugmentId = customBp.AugmentId
        };
        int pCount = ProceduralBoneRigEvaluator.Evaluate(in rigInp, 1f, 1f, 1f, 1f, parts);
        Assert(pCount >= 4, "War-Forge keyframe rig evaluator must emit shadow, chassis, wheels & weapons");
    }

    private static void VerifyMercenariesNemesisAndSnapshot128B()
    {
        Assert(Marshal.SizeOf<MercenaryCompanySnapshot>() == 128, $"MercenaryCompanySnapshot must be 128B, got {Marshal.SizeOf<MercenaryCompanySnapshot>()}");

        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(48, 48), reg, startingCredits: 50000, fogEnabled: false);
        world.Economy.GetTeam(0).Credits = 10000;
        world.Economy.GetTeam(1).Credits = 10000;
        world.Economy.GetTeam(2).Credits = 10000;

        // 1. Company Cap (E..C = 1, B..S = 2)
        int s1 = world.Mercenaries.TryHireCompany(world, 0, 1, MercMissionType.Escort, 0, 300f, 300f);
        Assert(s1 >= 0, "Rank E team should hire 1st merc company");
        int s2 = world.Mercenaries.TryHireCompany(world, 0, 2, MercMissionType.Raid, 0, 320f, 300f);
        Assert(s2 < 0, "Rank E team must be capped at 1 mercenary company");

        world.Mercenaries.TeamGuildRep[0] = 700; // Rank B -> max 2
        int s2B = world.Mercenaries.TryHireCompany(world, 0, 2, MercMissionType.Raid, 0, 320f, 300f);
        Assert(s2B >= 0, "Rank B team should hire 2nd merc company");
        int s3B = world.Mercenaries.TryHireCompany(world, 0, 3, MercMissionType.DefendZone, 0, 340f, 300f);
        Assert(s3B < 0, "Rank B team must never exceed 2 active companies");

        // 2. Counter-Bid trigger & resolution (blocked on fresh contract; allowed inside final 90s)
        Assert(!world.Mercenaries.TryTriggerCounterBid(world, s1, 1), "Fresh contract must resist early counter-bid");
        world.Mercenaries.HiredSlots[s1].ContractTicksLeft = 1800;
        Assert(world.Mercenaries.TryTriggerCounterBid(world, s1, 1), "Rival should trigger counter-bid in final 90s");
        Assert(world.Mercenaries.HiredSlots[s1].CounterBidTicksLeft == MercenaryAndNemesisSystem.CounterBidGraceTicks, "Counter-bid sets 90s grace timer");
        Assert(world.Mercenaries.ResolveCounterBid(world, 0, s1, 0), "Matching bid keeps company locked");
        Assert((world.Mercenaries.HiredSlots[s1].Flags & 4) != 0, "Matched company gets BidLocked bit");

        // 3. 128B Snapshot hire + CRC32 tamper rejection
        var snap = MercenaryCatalogs.BuildSnapshot128B(4, commanderCatalogId: 2, stars: 3, level: 4);
        int asyncSlot = world.Mercenaries.TryHireSnapshot128B(world, 2, ref snap, MercMissionType.Raid, 0);
        Assert(asyncSlot >= 0, "Valid 128B snapshot should hire cleanly");
        snap.HireCostCrowns += 100; // tamper CRC
        Assert(world.Mercenaries.TryHireSnapshot128B(world, 2, ref snap, MercMissionType.Raid, 0) < 0, "Tampered 128B snapshot must fail CRC32");

        // 4. Nemesis Promotion, Scars, KneelingDuel, Collapse Defect/Corsair (Watchlist #8) & Gacha Immunity
        int gachaCmd = world.Commanders.Store.AddCommander(new CommanderSlot { TeamId = 1, Archetype = CommanderArchetype.Vaelen, StarRank = 5 });
        Assert(world.Mercenaries.TryPromoteToNemesis(world, gachaCmd, 1, 0, 0) < 0, "Gacha Vaelen (Watchlist #13) must never defect/become Nemesis");

        int regCmd = world.Commanders.Store.AddCommander(new CommanderSlot { TeamId = 1, Archetype = CommanderArchetype.FieldOfficer, StarRank = 2 });
        var knightDef = reg.GetUnit("hum_knight")!;
        var nemUnit = world.SpawnUnitByDef(knightDef, 220f, 220f, 1, builtInstant: true);
        int nemIdx = world.Mercenaries.TryPromoteToNemesis(world, regCmd, 1, 0, 0);
        Assert(nemIdx >= 0, "Regular Captain must promote to Nemesis");
        world.Mercenaries.Nemeses[nemIdx].UnitSlot = nemUnit.Index;
        world.Mercenaries.Nemeses[nemIdx].UnitGen = nemUnit.Generation;

        world.Mercenaries.RecordNemesisDamageByUnit(nemUnit.Index, 0, 500f);
        Assert(world.Mercenaries.HandleNemesisZeroHp(world, nemUnit.Index, killerTeam: 0, forceRoll01: 0.10f), "Nemesis at 0 HP handles Tier Scar return or Duel");
        Assert(world.Mercenaries.Nemeses[nemIdx].ScarMask != 0, "Nemesis surviving / scarred must receive SCR_01..16 bit");

        // Kingdom Collapse Watchlist #8 routing
        int loyalCmd = world.Commanders.Store.AddCommander(new CommanderSlot { TeamId = 3, Archetype = CommanderArchetype.FieldOfficer, StarRank = 2 });
        int nemCollapse = world.Mercenaries.TryPromoteToNemesis(world, loyalCmd, 3, 2, 0);
        Assert(nemCollapse >= 0, "Second Nemesis created on team 3");
        int moved = world.Mercenaries.OnKingdomCollapsed(world, 3);
        Assert(moved == 1, "OnKingdomCollapsed must reroute surviving Nemesis (60% defect or 40% Rebel-Corsair)");
        var colState = world.Mercenaries.Nemeses[nemCollapse];
        Assert(colState.OwnerFactionId != 3 || colState.State == NemesisLifecycleState.RebelOrCorsair, "Collapsed kingdom Nemesis must not remain orphaned");
    }

    private static unsafe void VerifyTradeMarketsSlippageAndWarfare()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(48, 48), reg, startingCredits: 50000, fogEnabled: false);
        world.Economy.GetTeam(0).Credits = 10000;
        world.Economy.GetTeam(1).Credits = 10000;

        int s0 = world.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 120f, 120f, 35, 30);
        int s1 = world.Colony.Settlements.CreateSettlement(1, SettlementTier.MarketTownT2, SettlementProfession.FoundryHamlet, 700f, 700f, 35, 25);

        // 1. Domestic same-team trade route blocked (Watchlist #1); Titan trade blocked (Watchlist #5)
        Assert(world.Trade.TryCreateTradeRoute(world, 0, s0, s0, CommodityKind.Rations) < 0, "Self-settlement route blocked");
        Assert(world.Trade.TryCreateTradeRoute(world, 0, s0, s1, CommodityKind.Exotic, targetIsTitan: true) < 0, "Titan commercial trade must be blocked");

        // 2. Price Slippage immediate drop + Cohort real consumption decay
        world.Trade.SellGoodsToRegion(0, CommodityKind.Rations, 300f, out float pBefore, out float pAfter);
        Assert(pAfter < pBefore, $"Selling 300 units must trigger immediate Price Slippage drop ({pBefore} -> {pAfter})");
        float slipBefore = world.Trade.GetSlot(0, CommodityKind.Rations).SlippageBuffer;
        for (int t = 0; t < 155; t++) world.Trade.Step(world, 1f / 30f);
        float slipAfter = world.Trade.GetSlot(0, CommodityKind.Rations).SlippageBuffer;
        Assert(slipAfter < slipBefore, $"Real town Cohort consumption must decay SlippageBuffer ({slipBefore} -> {slipAfter})");

        // 3. Cross-team Exotic / Refined route + Weekly Shard cap <= 120
        int rIdx = world.Trade.TryCreateTradeRoute(world, 0, s0, s1, CommodityKind.Exotic, exotic: ExoticBiomeItemId.EXO_05_FrostberryWine);
        Assert(rIdx >= 0, "Cross-faction Exotic trade route should be created");
        Assert(world.Trade.TryAcceptContract(world, 0, TradeContractId.TGC_03_RuneforgeMithrilKhazDar, s1), "Accepting TGC_03 succeeds");
        for (int i = 0; i < 6; i++)
        {
            world.Trade.TeamGuilds[0].WeeklyShardEarnedFromTrade = 110;
            world.Trade.AdvanceContractsOnDelivery(world, 0, s1, CommodityKind.HerbOre, 20);
        }
        Assert(world.Trade.TeamGuilds[0].WeeklyShardEarnedFromTrade <= TradeCatalogs.WeeklyRelicShardCap, "Weekly Shards from Trade capped <= 120");

        // 4. Economic Warfare (Cornering + Dumping + Settlement Fall contract cancel without penalty)
        Assert(world.Trade.TryExecuteEconomicWarfare(world, 0, EconomicWarfareActionKind.MarketCornering, 1, CommodityKind.HerbOre), "Market Cornering executes cleanly");
        Assert(world.Trade.GetSlot(1, CommodityKind.HerbOre).CorneringTicksLeft > 0, "Region 1 HerbOre shows active Cornering timer");
        world.Trade.OnSettlementFallen(s1);
        Assert(world.Trade.TeamGuilds[0].ActiveContractIds[0] == 0, "Destroyed destination settlement cancels TGC cleanly without penalty");
    }

    private static void VerifySaveLoadAndLockstepOpcodes()
    {
        var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(FindRepoRoot(), "game_data"));
        var world = new SimWorld();
        var reg = BuildTestRegistry(vfs);
        world.Initialize(BuildTestMap(48, 48), reg, startingCredits: 50000, fogEnabled: false);
        world.Economy.GetTeam(0).Credits = 8000;

        var bp = WarForgeCatalogs.FactionPresets[0, 0];
        world.WarForge.TrySavePattern(world, 0, 1, bp, out _, bypassUnlockCheck: true);
        world.Mercenaries.TeamGuildRep[0] = 350;
        world.Trade.AddStanding(0, TradeGuildId.VelvetLedger, 220);

        byte[] bytes = AcSaveGame.SaveToBytes(world);
        var loaded = new SimWorld();
        AcSaveGame.LoadFromBytes(bytes, loaded, reg, new RwTmxLoader(vfs));

        Assert(loaded.WarForge.Patterns[0, 1].ChassisId == bp.ChassisId, "AcSaveGame v11 must restore WarForge pattern");
        Assert(loaded.Mercenaries.TeamGuildRep[0] == 350, "AcSaveGame v11 must restore Mercenary Rep");
        Assert(loaded.Trade.GetGuildStanding(0, TradeGuildId.VelvetLedger) == 220, "AcSaveGame v11 must restore Trade Guild standing");

        // Verify Lockstep Replay execution of Session 14 opcodes (49..54, 60..62)
        string code = WarForgeSystem.EncodeShareCode(in bp);
        var wfCmd = new ReplayCommand(1, ReplayCommandKind.SaveWarForgePattern, 0, 0f, 0f, Array.Empty<int>(),
            TargetSlot: 2, StringArg: code);
        AcReplayLog.ApplyCommand(loaded, reg, in wfCmd);
        Assert(loaded.WarForge.Patterns[0, 2].ChassisId == bp.ChassisId, "Replay opcode SaveWarForgePattern must mutate SimWorld deterministically");
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "game_data"))) return dir;
            string? p = Path.GetDirectoryName(dir);
            if (string.IsNullOrEmpty(p)) break;
            dir = p;
        }
        return Directory.GetCurrentDirectory();
    }

    private static RwTmxMap BuildTestMap(int w, int h)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(Math.Max(64, w), Math.Max(64, h), 14001);
        if (map.Regions.Count < 2)
        {
            map.Regions.Add(new ProceduralRegionInfo(0, BiomeId.WindmillHeartlands, 12, 12, 1, "Heartlands"));
            map.Regions.Add(new ProceduralRegionInfo(1, BiomeId.PrismfrostTundra, 34, 34, 2, "Frostlands"));
        }
        return map;
    }

    private static RwUnitRegistry BuildTestRegistry(RwAssetVfs vfs)
    {
        var reg = new RwUnitRegistry(vfs);
        string[] names = { "hum_knight", "hum_lancer", "hum_arbalest", "hum_steamwagon", "bld_foundry", "bld_barracks", "bld_aether_sanctum" };
        for (int i = 0; i < names.Length; i++)
        {
            var d = new RwUnitDef { SourcePath = names[i], RuntimeTypeId = (ushort)(i + 1) };
            d.Core.Name = names[i];
            d.Core.DisplayText = names[i];
            d.Core.MaxHp = 220f;
            d.Core.Radius = 12f;
            d.Movement.MoveSpeed = 1.2f;
            reg.RegisterDynamicDef(d);
        }
        return reg;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException($"[Phase30 ASSERT FAILED] {msg}");
    }
}
