using System;
using AetherCrown.SimCore.Campaign;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Mercenaries;

public readonly record struct GuildRankSpec(
    GuildRank Rank, string Code, string Name, int MinRep, byte MaxCompanies, byte MaxSupplyPerCompany, float RationDiscountPct);

public readonly record struct MercCompanySpec(
    byte Id, string Code, string Name, byte RaceId, string LeaderName,
    string PrimaryUnitDef, byte PrimaryCount, string SecondaryUnitDef, byte SecondaryCount,
    byte TotalSupply, uint TacticalTagMask, MercMissionType DefaultMission,
    ushort HireCostCrowns, ushort UpkeepPerMin, string TraitSummary);

public readonly record struct MercContractSpec(
    MercContractId Id, string Code, string Name, GuildRank MinRank, int DurationSec,
    int RewardCrowns, int RewardShards, byte RewardTokens, byte RewardCores, int RepGain, int RepPenalty);

public readonly record struct NemesisScarSpec(
    byte Id, string Code, byte RaceId, byte DmgChannel, string Title, string CounterRuneDesc);

public readonly record struct NamedTrophySpec(
    byte Id, string Code, string Name, byte MinTier, string BonusDesc);

public static class MercenaryCatalogs
{
    public const int MaxCompanies = 10;
    public const int MaxContracts = 10;
    public const int MaxScars = 16;
    public const int MaxTrophies = 10;

    public static readonly GuildRankSpec[] Ranks =
    {
        new(GuildRank.E, "E", "Initiate Freeband",  0,    1, 24, 0.10f),
        new(GuildRank.D, "D", "Patrol Charter",     100,  1, 30, 0.12f),
        new(GuildRank.C, "C", "Iron Banner",        300,  1, 36, 0.14f),
        new(GuildRank.B, "B", "Vanguard Elite",     650,  2, 36, 0.16f),
        new(GuildRank.A, "A", "Blood-Oath Order",   1200, 2, 36, 0.18f),
        new(GuildRank.S, "S", "Crown of Freedom",   2000, 2, 36, 0.20f)
    };

    public static readonly MercCompanySpec[] Companies =
    {
        new(1,  "MC_01", "White-Ram Cuirassiers",    0, "Capt. Roland",   "hum_lancer",      4, "hum_arbalest",    4, 28, (uint)(TacticalTagMask.AntiArmor | TacticalTagMask.Raider), MercMissionType.Escort, 650, 45, "+20% Convoy Escort speed & repair"),
        new(2,  "MC_02", "Brass Bombardier Brigade", 0, "Gunner Vesper",  "hum_steamwagon",  3, "hum_arbalest",    6, 32, (uint)(TacticalTagMask.Siege | TacticalTagMask.SwarmClear), MercMissionType.Raid, 820, 60, "+15% Siege vs Walls & flare reveal"),
        new(3,  "MC_03", "Candlelight Wardens",      0, "Sister Claire",  "hum_knight",      6, "hum_cleric",      4, 26, (uint)(TacticalTagMask.Frontline | TacticalTagMask.Support), MercMissionType.DefendZone, 580, 35, "-30% Night/Eclipse dmg & heal aura"),
        new(4,  "MC_04", "Greywood Shadow-Arrows",   1, "Hunter Kaelen",  "elf_longbow",     8, "t1_scout",        2, 28, (uint)(TacticalTagMask.Stealth | TacticalTagMask.AntiAir), MercMissionType.Assassinate, 780, 55, "Forest Stealth & +25% Wing-Break"),
        new(5,  "MC_05", "Silverwind Prisms",        1, "Mage Sylvi",     "hum_frigate",     4, "elf_druid",       2, 30, (uint)(TacticalTagMask.AntiShield | TacticalTagMask.Amphibious), MercMissionType.Raid, 860, 60, "Mine immune & disables Aegis shields"),
        new(6,  "MC_06", "Deepmine Iron-Hammers",    2, "Foreman Durin",  "dwf_ironbreaker", 4, "dwf_runesmith",   4, 34, (uint)(TacticalTagMask.AntiArmor | TacticalTagMask.Siege | TacticalTagMask.Frontline), MercMissionType.DefendZone, 920, 70, "Knockback immune & +1.5% HP/s near stone"),
        new(7,  "MC_07", "Clockwork Sky-Wing",       2, "Eng. Hilda",     "hum_skyclipper",  2, "dwf_runesmith",   4, 34, (uint)(TacticalTagMask.AntiAir | TacticalTagMask.OverCliff), MercMissionType.Escort, 980, 75, "Air escort & field Titan repairs"),
        new(8,  "MC_08", "Ashfang Wolf-Pack",        3, "Warchief Krag",  "orc_wolfrider",   8, "t1_spear",        4, 30, (uint)(TacticalTagMask.SwarmClear | TacticalTagMask.Raider), MercMissionType.Raid, 700, 45, "+30% Rations/Crowns plundered"),
        new(9,  "MC_09", "Ironhide Siege-Behemoths", 3, "Beastmaster Gorg","hum_paladin_mech",2, "orc_warshaman",   6, 36, (uint)(TacticalTagMask.Siege | TacticalTagMask.Frontline), MercMissionType.Raid, 960, 70, "2x Gate ram dmg & 2s tower stun"),
        new(10, "MC_10", "Ashenwing Sky-Corsairs",   4, "Adm. Zarek",     "cor_cloud_phantom",2,"drg_fire",        2, 36, (uint)(TacticalTagMask.OverCliff | TacticalTagMask.AntiAir | TacticalTagMask.SwarmClear), MercMissionType.Assassinate, 1250, 95, "Jetstream +45% speed & depot burn")
    };

    public static readonly MercContractSpec[] Contracts =
    {
        new(MercContractId.CTR_01_ReliefBorderVillage,  "CTR_01", "Relieve Border Village",     GuildRank.E, 480, 350,  60,  0, 0, 40,  15),
        new(MercContractId.CTR_02_BreakCitadelSiege,    "CTR_02", "Break Citadel Siege",        GuildRank.B, 600, 950,  80,  2, 0, 120, 35),
        new(MercContractId.CTR_03_EscortTradeCaravan,   "CTR_03", "Escort Trade Caravan",       GuildRank.D, 540, 480,  40,  1, 0, 65,  20),
        new(MercContractId.CTR_04_WinterSkyRelief,      "CTR_04", "Winter Sky-Skiff Relief",    GuildRank.C, 600, 680,  60,  1, 0, 90,  25),
        new(MercContractId.CTR_05_BurnEnemyDepot,       "CTR_05", "Burn Enemy Supply Depot",    GuildRank.C, 480, 620,  50,  1, 0, 85,  20),
        new(MercContractId.CTR_06_SeizeOffshoreSpire,   "CTR_06", "Seize Offshore Aether Spire",GuildRank.B, 480, 880,  70,  1, 1, 110, 30),
        new(MercContractId.CTR_07_HuntAlphaPack,        "CTR_07", "Hunt Alpha Monster Pack",    GuildRank.D, 600, 520,  100, 1, 0, 75,  20),
        new(MercContractId.CTR_08_HuntBloodDrakeAlpha,  "CTR_08", "Hunt Blood-Drake Alpha",     GuildRank.A, 720, 1350, 100, 2, 1, 160, 45),
        new(MercContractId.CTR_09_AssassinateCommander, "CTR_09", "Assassinate Field Marshal",  GuildRank.A, 600, 1200, 90,  2, 0, 150, 40),
        new(MercContractId.CTR_10_ExecuteTier5Nemesis,  "CTR_10", "Execute Tier 5 Nemesis",     GuildRank.S, 900, 2000, 150, 3, 2, 250, 60)
    };

    public static readonly NemesisScarSpec[] Scars =
    {
        new(1,  "SCR_01", 3, 2, "Cinderface",          "+25% Fire/Blast Ward + Flak Escort"),
        new(2,  "SCR_02", 3, 0, "Ironchest",           "+25% Kinetic/Pierce Ward + Behemoth Guard"),
        new(3,  "SCR_03", 3, 4, "Skyhunter",           "SkyPiercer Nets + Spear Throwers"),
        new(4,  "SCR_04", 1, 0, "Silvereye",           "Root-Snare Rune + 2 Treant Wardens"),
        new(5,  "SCR_05", 1, 2, "Ash-Birch",           "-25% Burn Dmg + Water Mages"),
        new(6,  "SCR_06", 1, 1, "Notched-Ear",         "Detector Orb (22t) + Ranger Escort"),
        new(7,  "SCR_07", 2, 2, "Brass-Arm",           "+25% Arcane/EMP Ward + 3 Runic Golems"),
        new(8,  "SCR_08", 2, 3, "Split-Anvil",         "+25% Siege/ArmorPen Ward + Repair Turrets"),
        new(9,  "SCR_09", 2, 4, "Cloud-Spotter",       "+25% vs Air + Mobile AA Battery"),
        new(10, "SCR_10", 0, 0, "Cross-Slash",         "-25% Flank Dmg + 4 Pikemen"),
        new(11, "SCR_11", 0, 2, "Grounded-Crown",      "+25% Arcane/Lightning Ward + Disruptors"),
        new(12, "SCR_12", 0, 3, "Broken-Anchor",       "+25% Siege/Naval Ward + Sonar Cutters"),
        new(13, "SCR_13", 4, 1, "Torn-Wing",           "+25% Pierce/Arrow Ward + 3 Drakes"),
        new(14, "SCR_14", 4, 2, "Magma-Heart",         "+25% Frost Ward + Chill Immune"),
        new(15, "SCR_15", 4, 4, "Shattered-Horn",      "+25% Arcane Ward + Energy Leech Aura"),
        new(16, "SCR_16", 255, 0, "The Returned",      "Emergency Recall 25% HP 1x/Battle")
    };

    public static readonly NamedTrophySpec[] Trophies =
    {
        new(1,  "TR_01", "Scarred Pauldron",       1, "+6% vs Matching Race, +5 Loyalty"),
        new(2,  "TR_02", "Ashwolf Fang",           2, "+8% vs Convoys/Monsters, +3 Energy on kill"),
        new(3,  "TR_03", "Ancient Brass Core",     3, "+10% vs Heavy/Golem, -10% Siege taken"),
        new(4,  "TR_04", "Silvereye Broken Bow",   3, "+10% vs Air/Dragon, +1 Night Sight"),
        new(5,  "TR_05", "Scorched Siege Hammer",  4, "+12% vs Buildings, Q burns 2s"),
        new(6,  "TR_06", "Spellbreaker Seal",      4, "+10% Arcane DR, breaks shield 1.5s"),
        new(7,  "TR_07", "Blackscale Egg-Shard",   4, "+15% EggPity, +12% vs Dragons"),
        new(8,  "TR_08", "Crown of Scars",         5, "+12% Starting Morale, +10% vs Nemesis/Boss"),
        new(9,  "TR_09", "Admiral Black Flag",     5, "+12% vs Naval/Air, -10% Merc Upkeep"),
        new(10, "TR_10", "Immortal Testament",     5, "+12% Veterancy XP, -15% Wounded duration")
    };

    public static GuildRank GetRankForRep(int rep)
    {
        GuildRank best = GuildRank.E;
        for (int i = 0; i < Ranks.Length; i++)
            if (rep >= Ranks[i].MinRep) best = Ranks[i].Rank;
        return best;
    }

    public static ref readonly GuildRankSpec GetRankSpec(GuildRank rank)
        => ref Ranks[Math.Clamp((int)rank, 0, Ranks.Length - 1)];

    public static ref readonly MercCompanySpec GetCompany(byte id)
        => ref Companies[Math.Clamp((int)id - 1, 0, MaxCompanies - 1)];

    public static ref readonly MercContractSpec GetContract(MercContractId id)
        => ref Contracts[Math.Clamp((int)id - 1, 0, MaxContracts - 1)];

    public static ref readonly NemesisScarSpec GetScar(byte id)
        => ref Scars[Math.Clamp((int)id - 1, 0, MaxScars - 1)];

    /// <summary>
    /// Builds a valid 128-byte MercenaryCompanySnapshot (PHASE_18 §4.2 / Watchlist #8) with CRC32 integrity.
    /// </summary>
    public static unsafe MercenaryCompanySnapshot BuildSnapshot128B(byte companyId, ushort commanderCatalogId = 1, byte stars = 3, byte level = 5)
    {
        ref readonly var spec = ref GetCompany(companyId);
        var snap = new MercenaryCompanySnapshot
        {
            CompanyUid = 0xAC18000000000000UL | companyId,
            SchemaAndRuleFlags = 1u, // Clean rules, !ModdedStats && !CreativeSandbox
            CommanderCatalogId = commanderCatalogId,
            CommanderStars = Math.Clamp(stars, (byte)1, (byte)5),
            CommanderLevel = Math.Clamp(level, (byte)1, (byte)30),
            TacticalTagMask = spec.TacticalTagMask,
            BannerEmblemId = companyId,
            HireCostCrowns = spec.HireCostCrowns,
            PowerScoreClamped = (uint)(spec.TotalSupply * 100)
        };
        snap.SquadUnitIds[0] = companyId;
        snap.SquadCounts[0] = spec.PrimaryCount;
        snap.SquadUnitIds[1] = (ushort)(companyId + 100);
        snap.SquadCounts[1] = spec.SecondaryCount;
        snap.ContentCrc32 = snap.ComputeCrc32();
        return snap;
    }
}
