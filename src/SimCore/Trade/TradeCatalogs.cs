using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Trade;

public readonly record struct CommoditySpec(
    CommodityKind Kind, string Code, string Name, float BasePrice, float MinPrice, float MaxPrice);

public readonly record struct ExoticItemSpec(
    ExoticBiomeItemId Id, string Code, string Name, BiomeId SourceBiome, float BaseValue, string DestBonusDesc);

public readonly record struct RefinedGoodSpec(
    RefinedGoodId Id, string Code, string Name, CommodityKind BaseCommodity, float RawCostUnits,
    float BaseExportValue, float ProfitMult, int PrepSec, string DestBonusDesc);

public readonly record struct TradeContractSpec(
    TradeContractId Id, string Code, TradeGuildId Guild, string Title, CommodityKind Commodity,
    ushort GoalAmount, int DurationSec, int RewardCrowns, int RewardStanding, ushort RewardShards, int PenaltyStanding);

public static class TradeCatalogs
{
    public const int MaxCommodities = 4;
    public const int MaxExotics = 8;
    public const int MaxRefined = 4;
    public const int MaxGuilds = 3;
    public const int MaxContracts = 12;
    public const int WeeklyRelicShardCap = 120;

    public static readonly ushort[] GuildRankThresholds = { 0, 100, 250, 500, 800 };

    public static readonly string[] GuildNames =
    {
        "Runeforge Syndicate",
        "Golden Granary & Apothecary League",
        "Velvet Ledger"
    };

    public static readonly CommoditySpec[] Commodities =
    {
        new(CommodityKind.Rations, "COM_RATIONS", "Rations & Grain", 80f, 40f, 256f),
        new(CommodityKind.HerbOre, "COM_HERB_ORE", "Herbs & Ore", 120f, 66f, 336f),
        new(CommodityKind.Aether, "COM_AETHER", "Aether Crystals", 190f, 114f, 570f),
        new(CommodityKind.Exotic, "COM_EXOTIC", "Exotic & Refined", 240f, 144f, 672f)
    };

    public static readonly ExoticItemSpec[] Exotics =
    {
        new(ExoticBiomeItemId.EXO_01_HoneyBreadAle,       "EXO_01", "Honeybread & Barley Ale", BiomeId.WindmillHeartlands, 210f, "+4 Mood & +10% Stamina Regen (300s)"),
        new(ExoticBiomeItemId.EXO_02_CokeSteelWhetstone,  "EXO_02", "Coke Steel & Rune Whetstone", BiomeId.IronspineCanyons, 260f, "-10% Forge Repair Alloy (300s)"),
        new(ExoticBiomeItemId.EXO_03_SwampAntitoxinOil,   "EXO_03", "Swamp Antitoxin Oil", BiomeId.BrimstoneMarshes, 250f, "-35% Plague Cure Time (300s)"),
        new(ExoticBiomeItemId.EXO_04_BaySaltfishAether,   "EXO_04", "Bay Saltfish & Aether Salt", BiomeId.TempestArchipelago, 240f, "+12% Pack Beast Stamina"),
        new(ExoticBiomeItemId.EXO_05_FrostberryWine,      "EXO_05", "Frostberry Wine & Cool Prism", BiomeId.PrismfrostTundra, 280f, "+6 Mood & -15% Forge Heat"),
        new(ExoticBiomeItemId.EXO_06_EmberSpiceOil,       "EXO_06", "Ember Spice & Clean Fire-Oil", BiomeId.CinderforgeWastes, 270f, "-50% Winter Frost Debuff"),
        new(ExoticBiomeItemId.EXO_07_SporeNectarSilk,     "EXO_07", "Spore Nectar & Glow Silk", BiomeId.MycelialCanopy, 310f, "+15% Faith & +25% Tent Gifts"),
        new(ExoticBiomeItemId.EXO_08_RefinedObsidianShard,"EXO_08", "Refined Obsidian Shards", BiomeId.AbyssalScar, 380f, "-12% T4 Forge Time & +8% Dragon Hatch")
    };

    public static readonly RefinedGoodSpec[] RefinedGoods =
    {
        new(RefinedGoodId.REF_01_RoyalTravelRations,    "REF_01", "Royal Travel Rations",     CommodityKind.Rations, 100f, 310f, 3.8f, 30, "+35% Expedition Supply Time"),
        new(RefinedGoodId.REF_02_PressedMithrilIngots,  "REF_02", "Pressed Mithril Ingots",   CommodityKind.HerbOre, 100f, 390f, 3.2f, 35, "2x Sky-Skiff Value Density"),
        new(RefinedGoodId.REF_03_StabilizedAetherFlasks,"REF_03", "Stabilized Aether Flasks", CommodityKind.Aether,  100f, 560f, 3.0f, 40, "No AoE Explosion if Raided"),
        new(RefinedGoodId.REF_04_GrandBanquetKegs,      "REF_04", "Grand Banquet Kegs",       CommodityKind.Exotic,  90f,  420f, 3.5f, 45, "+12 Mood & +15 Faith on Delivery")
    };

    public static readonly TradeContractSpec[] Contracts =
    {
        new(TradeContractId.TGC_01_RuneforgeAlloyWalls,    "TGC_01", TradeGuildId.RuneforgeSyndicate, "Deliver 600 Ore/Alloy to Frontier", CommodityKind.HerbOre, 600, 420, 380, 35, 0, 20),
        new(TradeContractId.TGC_02_RuneforgeAetherFront,   "TGC_02", TradeGuildId.RuneforgeSyndicate, "Deliver 400 Aether to T3/Titan",    CommodityKind.Aether,  400, 480, 520, 45, 10, 25),
        new(TradeContractId.TGC_03_RuneforgeMithrilKhazDar,"TGC_03", TradeGuildId.RuneforgeSyndicate, "Deliver 15 REF_02 to Khaz-Dar",     CommodityKind.HerbOre, 15,  540, 750, 60, 25, 30),
        new(TradeContractId.TGC_04_RuneforgeRestoreRail,   "TGC_04", TradeGuildId.RuneforgeSyndicate, "Restore 2 Suspended Rail Mines",    CommodityKind.HerbOre, 2,   480, 480, 50, 0, 20),
        new(TradeContractId.TGC_05_GranaryWinterRations,   "TGC_05", TradeGuildId.GoldenGranary,      "Deliver 800 Rations to Famine",     CommodityKind.Rations, 800, 360, 420, 45, 0, 30),
        new(TradeContractId.TGC_06_GranaryPlagueHerbs,     "TGC_06", TradeGuildId.GoldenGranary,      "Deliver 350 Herbs to Plague Town",  CommodityKind.HerbOre, 350, 420, 490, 50, 0, 25),
        new(TradeContractId.TGC_07_GranaryUnityExotics,    "TGC_07", TradeGuildId.GoldenGranary,      "Deliver 20 Exotics for Unity Gala", CommodityKind.Exotic,  20,  480, 620, 55, 0, 25),
        new(TradeContractId.TGC_08_GranaryStormEscort,     "TGC_08", TradeGuildId.GoldenGranary,      "Escort 2 Harvest Convoys in Storm", CommodityKind.Rations, 2,   540, 700, 65, 0, 35),
        new(TradeContractId.TGC_09_VelvetSmuggleAether,    "TGC_09", TradeGuildId.VelvetLedger,       "Smuggle 300 Aether past Blockade",  CommodityKind.Aether,  300, 420, 680, 45, 0, 30),
        new(TradeContractId.TGC_10_VelvetObsidianHaven,    "TGC_10", TradeGuildId.VelvetLedger,       "Deliver 12 EXO_08 to Corsair Port", CommodityKind.Exotic,  12,  480, 850, 60, 35, 35),
        new(TradeContractId.TGC_11_VelvetSinkDumping,      "TGC_11", TradeGuildId.VelvetLedger,       "Sink 2 Rival Dumping Caravans",     CommodityKind.Exotic,  2,   540, 650, 50, 0, 25),
        new(TradeContractId.TGC_12_VelvetBanquetAdmiral,   "TGC_12", TradeGuildId.VelvetLedger,       "Deliver 15 REF_04 to Admiral",      CommodityKind.Exotic,  15,  600, 900, 70, 0, 40)
    };

    public static ref readonly CommoditySpec GetCommodity(CommodityKind k) => ref Commodities[Math.Clamp((int)k, 0, MaxCommodities - 1)];
    public static ref readonly ExoticItemSpec GetExotic(ExoticBiomeItemId id) => ref Exotics[Math.Clamp((int)id - 1, 0, MaxExotics - 1)];
    public static ref readonly RefinedGoodSpec GetRefined(RefinedGoodId id) => ref RefinedGoods[Math.Clamp((int)id - 1, 0, MaxRefined - 1)];
    public static ref readonly TradeContractSpec GetContract(TradeContractId id) => ref Contracts[Math.Clamp((int)id - 1, 0, MaxContracts - 1)];

    public static ExoticBiomeItemId GetExoticForBiome(BiomeId biome) => biome switch
    {
        BiomeId.WindmillHeartlands => ExoticBiomeItemId.EXO_01_HoneyBreadAle,
        BiomeId.IronspineCanyons => ExoticBiomeItemId.EXO_02_CokeSteelWhetstone,
        BiomeId.BrimstoneMarshes => ExoticBiomeItemId.EXO_03_SwampAntitoxinOil,
        BiomeId.TempestArchipelago => ExoticBiomeItemId.EXO_04_BaySaltfishAether,
        BiomeId.PrismfrostTundra => ExoticBiomeItemId.EXO_05_FrostberryWine,
        BiomeId.CinderforgeWastes => ExoticBiomeItemId.EXO_06_EmberSpiceOil,
        BiomeId.MycelialCanopy => ExoticBiomeItemId.EXO_07_SporeNectarSilk,
        BiomeId.AbyssalScar => ExoticBiomeItemId.EXO_08_RefinedObsidianShard,
        _ => ExoticBiomeItemId.EXO_01_HoneyBreadAle
    };

    public static byte GetRankForStanding(ushort standing)
    {
        byte rank = 1;
        for (int i = 0; i < GuildRankThresholds.Length; i++)
            if (standing >= GuildRankThresholds[i]) rank = (byte)(i + 1);
        return rank;
    }
}
