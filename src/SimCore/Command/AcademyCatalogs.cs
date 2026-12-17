using System;

namespace AetherCrown.SimCore.Command;

public readonly record struct OfficerOriginSpec(
    OfficerOriginId Id,
    string Code,
    string Title,
    CommanderArchetype FrameArchetype,
    MentorTraitId PreferredMentorTrait,
    OfficerSkillWId DefaultSkillW,
    string PreferredRole);

public readonly record struct MentorTraitSpec(
    MentorTraitId Id,
    string Code,
    string Name,
    string BonusSummary);

public readonly record struct OfficerSkillWSpec(
    OfficerSkillWId Id,
    string Code,
    string Name,
    float EnergyCost,
    float CooldownSec,
    float RadiusPx);

public readonly record struct ExpeditionSpec(
    ExpeditionId Id,
    string Code,
    ExpeditionGroup Group,
    string Title,
    byte Tier,
    byte DurationMinutes,
    byte MinSupply,
    ushort CrownCost,
    float TierPenalty,
    MentorTraitId PreferredTrait);

public static class AcademyCatalogs
{
    public static readonly OfficerOriginSpec[] Origins =
    {
        new(OfficerOriginId.ORG_M01_InfantryShield,  "ORG_M01", "Shield Vanguard",     CommanderArchetype.FieldOfficer, MentorTraitId.MNT_01_DisciplinedMarch,  OfficerSkillWId.SKW_01_SyncShieldWall,        "SquadCaptain"),
        new(OfficerOriginId.ORG_M02_MarksmanArcher,  "ORG_M02", "Hawk Marksman",       CommanderArchetype.FieldOfficer, MentorTraitId.MNT_03_ShadowAmbush,      OfficerSkillWId.SKW_02_ReconFlare,            "SquadCaptain"),
        new(OfficerOriginId.ORG_M03_CavalryOutrider, "ORG_M03", "Frontier Outrider",   CommanderArchetype.FieldOfficer, MentorTraitId.MNT_07_SkyNavigator,      OfficerSkillWId.SKW_03_ConcussionSnare,       "FrontierMarshal"),
        new(OfficerOriginId.ORG_M04_SiegeArtillery,  "ORG_M04", "Siege Bombardier",    CommanderArchetype.FieldOfficer, MentorTraitId.MNT_05_SiegeCalibrator,   OfficerSkillWId.SKW_02_ReconFlare,            "SquadCaptain"),
        new(OfficerOriginId.ORG_M05_ArcanistShaman,  "ORG_M05", "Field Arcanist",      CommanderArchetype.FieldOfficer, MentorTraitId.MNT_04_ArcaneConduit,     OfficerSkillWId.SKW_05_MiniAegisDispel,       "Governor"),
        new(OfficerOriginId.ORG_M06_NavalCorsair,    "ORG_M06", "Sky & Sea Corsair",   CommanderArchetype.FieldOfficer, MentorTraitId.MNT_07_SkyNavigator,      OfficerSkillWId.SKW_06_OrderedWithdrawOrder,  "Marshal"),
        new(OfficerOriginId.ORG_C01_AgrarianForester,"ORG_C01", "Master Agrarian",     CommanderArchetype.FieldOfficer, MentorTraitId.MNT_06_CivicCaretaker,    OfficerSkillWId.SKW_04_EmergencyRationsCrate, "CivicForeman"),
        new(OfficerOriginId.ORG_C02_Forgemaster,     "ORG_C02", "Iron Anvil Smith",    CommanderArchetype.FieldOfficer, MentorTraitId.MNT_05_SiegeCalibrator,   OfficerSkillWId.SKW_01_SyncShieldWall,        "Governor"),
        new(OfficerOriginId.ORG_C03_QuartermasterChef,"ORG_C03","Hearth Quartermaster",CommanderArchetype.FieldOfficer, MentorTraitId.MNT_02_IronLogistics,     OfficerSkillWId.SKW_04_EmergencyRationsCrate, "Logistics"),
        new(OfficerOriginId.ORG_C04_HealerApothecary,"ORG_C04", "Sanctum Apothecary",  CommanderArchetype.FieldOfficer, MentorTraitId.MNT_06_CivicCaretaker,    OfficerSkillWId.SKW_05_MiniAegisDispel,       "Governor"),
        new(OfficerOriginId.ORG_C05_MinerSapper,     "ORG_C05", "Deep Sapper",         CommanderArchetype.FieldOfficer, MentorTraitId.MNT_09_TacticalExtractor, OfficerSkillWId.SKW_03_ConcussionSnare,       "CivicForeman"),
        new(OfficerOriginId.ORG_C06_BattleScavenger, "ORG_C06", "Battle Scavenger",    CommanderArchetype.FieldOfficer, MentorTraitId.MNT_02_IronLogistics,     OfficerSkillWId.SKW_06_OrderedWithdrawOrder,  "Marshal")
    };

    public static readonly string[] EpithetNames =
    {
        "None",
        "Gate Warden",
        "Armor Breaker",
        "Sky Hunter",
        "Vanguard Spear",
        "Road Guardian",
        "Frost Survivor",
        "Iron Anvil",
        "Loyal Shield",
        "Night Breaker",
        "Wall Shatterer",
        "Deep Navigator",
        "Feast Envoy"
    };

    public static readonly MentorTraitSpec[] MentorTraits =
    {
        new(MentorTraitId.MNT_01_DisciplinedMarch,  "MNT_01", "Disciplined March",  "+10% Formation speed & -15% Morale shock"),
        new(MentorTraitId.MNT_02_IronLogistics,     "MNT_02", "Iron Logistics",     "-20% Upkeep & +15% Supply aura"),
        new(MentorTraitId.MNT_03_ShadowAmbush,      "MNT_03", "Shadow Ambush",      "+2 Night sight & +12% Flank dmg"),
        new(MentorTraitId.MNT_04_ArcaneConduit,     "MNT_04", "Arcane Conduit",     "+12% Command Energy regen & +10% Shield break"),
        new(MentorTraitId.MNT_05_SiegeCalibrator,   "MNT_05", "Siege Calibrator",   "+12% Heavy/Fortified pierce & -15% Overheat"),
        new(MentorTraitId.MNT_06_CivicCaretaker,    "MNT_06", "Civic Caretaker",    "+1.0 Prosperity/m, +8 Mood & -20% Plague"),
        new(MentorTraitId.MNT_07_SkyNavigator,      "MNT_07", "Sky Navigator",      "+10% Sky/Mount speed & -15% Fuel"),
        new(MentorTraitId.MNT_08_DragonWard,        "MNT_08", "Dragon-Ward",        "+12% Fire/Blast resist & +8% Hatch rate"),
        new(MentorTraitId.MNT_09_TacticalExtractor, "MNT_09", "Tactical Extractor", "-20% Dungeon Alert buildup"),
        new(MentorTraitId.MNT_10_SilverTongueEnvoy, "MNT_10", "Silver-Tongue Envoy","+15% Diplomacy & Guild Expedition odds")
    };

    public static readonly OfficerSkillWSpec[] SkillsW =
    {
        new(OfficerSkillWId.SKW_01_SyncShieldWall,        "SKW_01", "Sync Shield Wall",       35f, 28f, 160f),
        new(OfficerSkillWId.SKW_02_ReconFlare,            "SKW_02", "Recon Flare",            30f, 24f, 240f),
        new(OfficerSkillWId.SKW_03_ConcussionSnare,       "SKW_03", "Concussion Snare",       35f, 26f, 140f),
        new(OfficerSkillWId.SKW_04_EmergencyRationsCrate, "SKW_04", "Emergency Ration Crate", 35f, 30f, 180f),
        new(OfficerSkillWId.SKW_05_MiniAegisDispel,       "SKW_05", "Mini Aegis Dispel",      40f, 28f, 120f),
        new(OfficerSkillWId.SKW_06_OrderedWithdrawOrder,  "SKW_06", "Swift Withdrawal",       30f, 25f, 180f)
    };

    public static readonly ExpeditionSpec[] Expeditions =
    {
        new(ExpeditionId.EXP_01_ProbeAncientVault,        "EXP_01", ExpeditionGroup.Recon,     "Probe Ancient Vault",       1,  5,  6,  60, 0.00f, MentorTraitId.MNT_09_TacticalExtractor),
        new(ExpeditionId.EXP_02_TrackRareBeastNest,       "EXP_02", ExpeditionGroup.Recon,     "Track Rare Beast Nest",     2,  6,  8,  90, 0.05f, MentorTraitId.MNT_08_DragonWard),
        new(ExpeditionId.EXP_03_ScoutAiCaravanRoutes,     "EXP_03", ExpeditionGroup.Recon,     "Scout AI Caravan Routes",   2,  5,  6, 100, 0.05f, MentorTraitId.MNT_03_ShadowAmbush),
        new(ExpeditionId.EXP_04_ExploreExoticBiome,       "EXP_04", ExpeditionGroup.Recon,     "Explore Exotic Biome",      3,  8,  8, 120, 0.12f, MentorTraitId.MNT_07_SkyNavigator),
        new(ExpeditionId.EXP_05_FrontierGoodwillEnvoy,    "EXP_05", ExpeditionGroup.Diplomacy, "Frontier Goodwill Envoy",   1,  6,  6, 120, 0.02f, MentorTraitId.MNT_10_SilverTongueEnvoy),
        new(ExpeditionId.EXP_06_LobbyCouncilVote,         "EXP_06", ExpeditionGroup.Diplomacy, "Lobby Council Vote",        3,  8,  8, 180, 0.12f, MentorTraitId.MNT_10_SilverTongueEnvoy),
        new(ExpeditionId.EXP_07_RecruitRaceSpecialists,   "EXP_07", ExpeditionGroup.Diplomacy, "Recruit Race Specialists",  2,  7,  8, 140, 0.06f, MentorTraitId.MNT_06_CivicCaretaker),
        new(ExpeditionId.EXP_08_NegotiateTruceDelay,      "EXP_08", ExpeditionGroup.Diplomacy, "Negotiate Truce Delay",     3,  9, 10, 220, 0.14f, MentorTraitId.MNT_10_SilverTongueEnvoy),
        new(ExpeditionId.EXP_09_BurnHiveOutposts,         "EXP_09", ExpeditionGroup.Purge,     "Burn Hive Outposts",        1,  4,  8,  50, 0.02f, MentorTraitId.MNT_01_DisciplinedMarch),
        new(ExpeditionId.EXP_10_RescueDistantRefugees,    "EXP_10", ExpeditionGroup.Purge,     "Rescue Distant Refugees",   2,  6,  8,  70, 0.06f, MentorTraitId.MNT_06_CivicCaretaker),
        new(ExpeditionId.EXP_11_CutNemesisEscorts,        "EXP_11", ExpeditionGroup.Purge,     "Cut Nemesis Escorts",       3, 10, 12, 160, 0.15f, MentorTraitId.MNT_03_ShadowAmbush),
        new(ExpeditionId.EXP_12_SalvageAncientBattlefield,"EXP_12", ExpeditionGroup.Purge,     "Salvage Ancient Field",     3,  9, 10, 110, 0.14f, MentorTraitId.MNT_02_IronLogistics),
        new(ExpeditionId.EXP_13_EscortWinterGranary,      "EXP_13", ExpeditionGroup.Guild,     "Escort Winter Granary",     1,  5,  8,  60, 0.02f, MentorTraitId.MNT_02_IronLogistics),
        new(ExpeditionId.EXP_14_GuardRuneforgeVein,       "EXP_14", ExpeditionGroup.Guild,     "Guard Runeforge Vein",      2,  7, 10, 100, 0.08f, MentorTraitId.MNT_05_SiegeCalibrator),
        new(ExpeditionId.EXP_15_LocateLostCodexTablet,    "EXP_15", ExpeditionGroup.Guild,     "Locate Lost Codex Tablet",  3, 10,  8, 150, 0.14f, MentorTraitId.MNT_04_ArcaneConduit),
        new(ExpeditionId.EXP_16_EscortVelvetLedger,       "EXP_16", ExpeditionGroup.Guild,     "Escort Velvet Caravan",     4, 12, 12, 200, 0.18f, MentorTraitId.MNT_07_SkyNavigator)
    };

    public static ref readonly OfficerOriginSpec GetOrigin(OfficerOriginId id)
        => ref Origins[Math.Clamp((int)id - 1, 0, Origins.Length - 1)];

    public static ref readonly MentorTraitSpec GetMentorTrait(MentorTraitId id)
        => ref MentorTraits[Math.Clamp((int)id - 1, 0, MentorTraits.Length - 1)];

    public static ref readonly OfficerSkillWSpec GetSkillW(OfficerSkillWId id)
        => ref SkillsW[Math.Clamp((int)id - 1, 0, SkillsW.Length - 1)];

    public static ref readonly ExpeditionSpec GetExpedition(ExpeditionId id)
        => ref Expeditions[Math.Clamp((int)id - 1, 0, Expeditions.Length - 1)];
}
