namespace AetherCrown.SimCore.Governance;

/// <summary>
/// Static zero-alloc catalogs for 20 Royal Edicts (4 branches), 10 Realm Tribunals,
/// 8 Council of Races Resolutions, and 4 Realm Archetypes (CATALOG_IMPERIAL_LAWS_AND_COUNCIL).
/// </summary>
public static class GovernanceCatalogs
{
    public const int LawCount = 20;
    public const int TribunalCount = 10;
    public const int ResolutionCount = 8;

    public static readonly LawSpec[] Laws =
    {
        // Branch I: Martial & Conscription (0..4)
        new(0,  "LAW_01", "Tribal Militia Levy",      LawBranch.Martial,      LawExclGroup.G_CONS,   1, 15,  0,  0, "Calls 4-8 free militia on siege; -4 Mood"),
        new(1,  "LAW_02", "Wartime Total Mobilize",   LawBranch.Martial,      LawExclGroup.G_CONS,   2, 30,  0,  0, "-20% train time, +15% manpower; -12 Mood, -15% farm"),
        new(2,  "LAW_03", "Iron Discipline Curfew",   LawBranch.Martial,      LawExclGroup.G_MART,   2, 25, 15,  0, "+12 Morale, -35% enemy SpyNet, blocks Revolt; -15 Mood"),
        new(3,  "LAW_04", "Forge & Steam Priority",   LawBranch.Martial,      LawExclGroup.G_IND,    3, 35, 20,  0, "+25% siege/golem build, -10% alloy; +35% EcoHeat, -6 Mood"),
        new(4,  "LAW_05", "Aether Core Overdrive",    LawBranch.Martial,      LawExclGroup.G_IND,    4, 50,  0,  8, "+18% Cmd Energy regen, +15% spire RoF; -10 Loyalty w/o shrine"),

        // Branch II: Harvest, Rations & Trade (5..9)
        new(5,  "LAW_06", "Wartime Rationing",        LawBranch.HarvestTrade, LawExclGroup.G_TAX,    1, 20,  0,  0, "+30% tax/rations, +25% convoy speed; -35% births, -10 Mood"),
        new(6,  "LAW_07", "Winter Granary Reserve",   LawBranch.HarvestTrade, LawExclGroup.G_TAX,    1, 15, 10,  0, "Locks 30% rations, -40% winter spoilage; +5 Winter Mood"),
        new(7,  "LAW_08", "Open Square & Harvest",    LawBranch.HarvestTrade, LawExclGroup.G_TAX,    2, 25, 25,  0, "+18 Mood, +40% flower births, +30% Faith; +2.5/m enemy SpyNet"),
        new(8,  "LAW_09", "Free-Port Trade Charter",  LawBranch.HarvestTrade, LawExclGroup.G_TRADE,  2, 30,  0,  0, "+35% caravan profit, -20% market fee, +10 Trade Trust"),
        new(9,  "LAW_10", "Famine Price Cap",         LawBranch.HarvestTrade, LawExclGroup.G_TRADE,  3, 35, 30,  0, "-50% ration prices in famine, +10 Mood; -10 Greedy Loyalty"),

        // Branch III: Sanctuaries, Faith & Forbidden Arcana (10..14)
        new(10, "LAW_11", "Sanctum Devotion",         LawBranch.FaithArcana,  LawExclGroup.G_FAITH,  2, 20, 20,  0, "+35% Faith gain, -20% Miracle CD, +6 Mood & +6 Pious Loyalty"),
        new(11, "LAW_12", "Herbal Medicine Guild",    LawBranch.FaithArcana,  LawExclGroup.G_HEALTH, 2, 25, 25,  0, "+50% Shrine heal, -30% Hero Wounded, -60% plague spread"),
        new(12, "LAW_13", "Monotheist Zealotry",      LawBranch.FaithArcana,  LawExclGroup.G_FAITH,  3, 40,  0,  0, "2x Patron blessing, 1 free deity swap; -15 RaceHarmony"),
        new(13, "LAW_14", "Elder Wyrm Core Extract",  LawBranch.FaithArcana,  LawExclGroup.G_ARCANA, 3, 45,  0,  0, "+25% Egg hatch speed, War-Forge dragon cores; -35 Elf Trust"),
        new(14, "LAW_15", "Unseal Cataclysm Arcana",  LawBranch.FaithArcana,  LawExclGroup.G_ARCANA, 4, 60,  0, 15, "-25% Cataclysm charge, +15% siege spell dmg; Rogue if CNC_01"),

        // Branch IV: Justice & Racial Charters (15..19)
        new(15, "LAW_16", "Penal Conscript Legions",  LawBranch.JusticeRace,  LawExclGroup.G_JUST,   2, 20,  0,  0, "-40% penal troop cost, -10s train; -8 Mood, -12 Just Loyalty"),
        new(16, "LAW_17", "Royal Inquisition",        LawBranch.JusticeRace,  LawExclGroup.G_JUST,   2, 30, 20,  0, "+50% counter-spy, -25% Unrest ops, triggers TRB_03; -8 Mood"),
        new(17, "LAW_18", "Multiracial Integration",  LawBranch.JusticeRace,  LawExclGroup.G_RACE,   2, 30, 15,  0, "+1.5 Harmony/min, -25% Enclave cost, Aux at 70; +8 Mood"),
        new(18, "LAW_19", "Chartered Race Autonomy",  LawBranch.JusticeRace,  LawExclGroup.G_RACE,   2, 15,  0,  0, "+20 Harmony floor, -50% cultural upkeep; 75% tax, locks Aux"),
        new(19, "LAW_20", "Dynastic Assimilation",    LawBranch.JusticeRace,  LawExclGroup.G_RACE,   3, 45, 25,  0, "Converts minority pops over time; -20 Loyalty shock, -35 Trust")
    };

    public static readonly TribunalSpec[] Tribunals =
    {
        new(TribunalCaseId.TRB_01_FamineDeputy,     "TRB_01", "Famine Mismanagement by Governor",    "Execute",     "Confiscate",  "Reprimand [Default]", 2),
        new(TribunalCaseId.TRB_02_CapturedCommander,"TRB_02", "High-Rank AI Commander Captured",    "Recruit",     "Ransom 700C", "Release (+20 Inf) [Default]", 2),
        new(TribunalCaseId.TRB_03_FestivalSpy,      "TRB_03", "Enemy Spy Arrested at Festival",     "Interrogate", "Ransom 350C", "Expel (+12 Loy) [Default]", 2),
        new(TribunalCaseId.TRB_04_DwarfVsSanctuary, "TRB_04", "Dwarf Smiths vs Sanctum Mages",      "Favor Smiths","Mediate 250C","Favor Sanctum [Default]", 2),
        new(TribunalCaseId.TRB_05_ExposedMarque,    "TRB_05", "Letters of Marque Exposed!",         "Blame Pirates","Pay 600C Fine","Deny All [Default]", 2),
        new(TribunalCaseId.TRB_06_LostConvoyOrTown, "TRB_06", "Convoy Collapse / Village Lost",     "Penal Front", "Dock Stipend","Investigate [Default]", 2),
        new(TribunalCaseId.TRB_07_MartialStrike,    "TRB_07", "Citizen Strike Under Martial Law",   "Crush Strike","Emergency Aid","Suspend Curfew [Default]", 2),
        new(TribunalCaseId.TRB_08_DeforestationHeat,"TRB_08", "EcoHeat > 70 Forest Depletion",      "Halt Logging","Replant 250C","Ignore for War [Default]", 2),
        new(TribunalCaseId.TRB_09_WinterHoarder,    "TRB_09", "Winter Black-Market Ration Hoarder", "Seize Grain", "50% Tax",     "Market Sale [Default]", 2),
        new(TribunalCaseId.TRB_10_ForbiddenArcana,  "TRB_10", "Officer Using Forbidden Wyrm Core",  "Purge Core",  "Sanction 30I","Seal in Vault [Default]", 2)
    };

    public static readonly CouncilResolutionSpec[] Resolutions =
    {
        new(CouncilResolutionId.CNC_01_BanCataclysm,     "CNC_01", "Cataclysm Non-Proliferation", "Bans LAW_15 & Cataclysm Spires; violators become Rogue Hegemon"),
        new(CouncilResolutionId.CNC_02_WyrmBounty,       "CNC_02", "Wyrm & World Boss Crusade",   "+100% Boss/Hive bounties & 300s cross-border Truce vs Bosses"),
        new(CouncilResolutionId.CNC_03_HegemonSanctions, "CNC_03", "Anti-Hegemon Trade Embargo",  "Cuts Trade Routes & +40% Market Tariff on highest-Threat Hegemon"),
        new(CouncilResolutionId.CNC_04_ForestProtection, "CNC_04", "Ancient Forest & Beast Pact", "-30% un-forested logging, +20% Eco & Egg regen"),
        new(CouncilResolutionId.CNC_05_CorsairSecurity,  "CNC_05", "Sky-Lane & Anti-Corsair Act", "Bans Letters of Marque; +50% Corsair Haven bounties"),
        new(CouncilResolutionId.CNC_06_WinterReliefFund, "CNC_06", "Inter-Race Winter Relief",    "10% Rations pool aids starving towns; +25 Inf & +15 Trust"),
        new(CouncilResolutionId.CNC_07_HeavyArmsQuota,   "CNC_07", "Heavy War-Engine & Titan Cap","+25% Upkeep on Capstone T4 & Titans (Watchlist #9)"),
        new(CouncilResolutionId.CNC_08_CrisisMobilization,"CNC_08","All-Race Crisis Mobilization","600s Forced Truce among members & -20% military upkeep vs Crisis")
    };

    public static readonly string[] ArchetypeNames =
    {
        "Iron Marshalcy",
        "Festive Commonwealth",
        "Sanctum Theocracy",
        "Rogue Sovereign"
    };

    public static readonly string[] ArchetypeSealNames =
    {
        "seal_iron_marshal",
        "seal_festive_guild",
        "seal_theocracy",
        "seal_rogue_crown"
    };

    public static ref readonly LawSpec GetLaw(int bit)
        => ref Laws[(uint)bit < LawCount ? bit : 0];

    public static ref readonly TribunalSpec GetTribunal(TribunalCaseId id)
    {
        int idx = (int)id - 1;
        return ref Tribunals[(uint)idx < TribunalCount ? idx : 0];
    }

    public static ref readonly CouncilResolutionSpec GetResolution(CouncilResolutionId id)
    {
        int idx = (int)id - 1;
        return ref Resolutions[(uint)idx < ResolutionCount ? idx : 0];
    }
}
