using System;

namespace AetherCrown.SimCore.Progression;

public readonly record struct MutatorSpec(
    GauntletMutatorId Id,
    string Code,
    string Name,
    string Category,
    byte RarityTier, // 1=Common/Uncommon, 2=Epic, 3=Mythic
    float IcdSec);

public readonly record struct GauntletHeatSpec(
    byte Heat,
    float EnemyHpMult,
    float EnemyDmgMult,
    byte EnemyMutatorCount,
    byte BossMutatorCount,
    byte InnHealPct,
    ushort MinPostWinTitanHpPctX100,
    float ScoreMultiplier,
    bool UsesVaelNyxBoss);

public readonly record struct MonumentSpec(
    MonumentTypeId Id,
    string Code,
    string Name,
    string AuraSummary);

public static class GauntletCatalogs
{
    public static readonly MutatorSpec[] Mutators =
    {
        new(GauntletMutatorId.RM_01_EchoQ,              "RM_01", "Twin Echo Sigil",       "Commander", 2, 0.8f),
        new(GauntletMutatorId.RM_02_BloodEnergy,        "RM_02", "Blood Energy Chalice",  "Commander", 1, 1.5f),
        new(GauntletMutatorId.RM_03_AegisBreakW,        "RM_03", "Shatter Ward W",        "AntiShield",1, 0.0f),
        new(GauntletMutatorId.RM_04_UltimateStorm,      "RM_04", "Chain Ultimate Storm",  "Commander", 3, 0.0f),
        new(GauntletMutatorId.RM_05_PhantomKnights,     "RM_05", "Phantom Knight Guard",  "Swarm",     2, 15.0f),
        new(GauntletMutatorId.RM_06_UndyingHalo,        "RM_06", "Undying Sanctuary",     "Titan",     2, 45.0f),
        new(GauntletMutatorId.RM_07_MarchDrum,          "RM_07", "War-Drum Tempo",        "Mobility",  1, 0.0f),
        new(GauntletMutatorId.RM_08_PierceCommand,      "RM_08", "Armor-Pierce Decree",   "Pierce",    3, 0.0f),
        new(GauntletMutatorId.RM_09_FireSpiritDetonate, "RM_09", "Ember Spirit Core",     "Pyro",      2, 1.0f),
        new(GauntletMutatorId.RM_10_StonePlating,       "RM_10", "Granite Plating",       "Frontline", 1, 0.0f),
        new(GauntletMutatorId.RM_11_RicochetBolts,      "RM_11", "Ricochet Volley",       "Ranged",    2, 0.0f),
        new(GauntletMutatorId.RM_12_BloodFrenzy,        "RM_12", "Crimson Frenzy",        "Swarm",     1, 0.0f),
        new(GauntletMutatorId.RM_13_DragonBreathResonance,"RM_13","Dragonbreath Echo",    "Dragon",    3, 0.0f),
        new(GauntletMutatorId.RM_14_VeteranMaster,      "RM_14", "Drillmaster Ranks",     "Economy",   1, 0.0f),
        new(GauntletMutatorId.RM_15_LinkedAegis,        "RM_15", "Linked Aegis Shell",    "Shield",    2, 0.0f),
        new(GauntletMutatorId.RM_16_WingBreakerArrows,  "RM_16", "Sky-Clipper Barbs",     "AntiAir",   1, 0.0f),
        new(GauntletMutatorId.RM_17_MiracleHearth,      "RM_17", "Miracle Hearth Pot",    "Economy",   1, 0.0f),
        new(GauntletMutatorId.RM_18_AutoScrapRecycler,  "RM_18", "Battlefield Recycler",  "Economy",   1, 0.0f),
        new(GauntletMutatorId.RM_19_TitanJetThrusters,  "RM_19", "Titan Jet Thrusters",   "Titan",     2, 0.0f),
        new(GauntletMutatorId.RM_20_OverclockedDeckForge,"RM_20","Overclocked Deck Forge","Titan",     3, 0.0f),
        new(GauntletMutatorId.RM_21_FieldSkyCarrier,    "RM_21", "Field Sky-Skiff Bay",   "Air",       2, 32.0f),
        new(GauntletMutatorId.RM_22_CheerfulAleCask,    "RM_22", "Tavern Ale Reserves",   "Frontline", 1, 0.0f),
        new(GauntletMutatorId.RM_23_VelvetPrivilege,    "RM_23", "Velvet Black-Market",   "Economy",   1, 0.0f),
        new(GauntletMutatorId.RM_24_AetherVeinSurge,    "RM_24", "Aether Vein Overdrive", "Economy",   2, 0.0f),
        new(GauntletMutatorId.RM_25_BloodBattleMeteor,  "RM_25", "Blood-Battle Meteor",   "Pyro",      3, 4.0f),
        new(GauntletMutatorId.RM_26_HealingFireworks,   "RM_26", "Mending Mortar Bloom",  "Support",   2, 3.0f),
        new(GauntletMutatorId.RM_27_WetStormConductive, "RM_27", "Conductive Storm Arc",  "Shock",     2, 0.5f),
        new(GauntletMutatorId.RM_28_FrostShatterResonance,"RM_28","Frost Shatter Core",   "Frost",     3, 0.5f),
        new(GauntletMutatorId.RM_29_GravitySingularity, "RM_29", "Gravity Singularity",   "Control",   3, 20.0f),
        new(GauntletMutatorId.RM_30_EmpMartyrObelisk,   "RM_30", "EMP Martyr Pulse",      "Titan",     2, 25.0f),
        new(GauntletMutatorId.RM_31_PureArcaneFurnace,  "RM_31", "Pure Arcane Furnace",   "Arcane",    3, 0.0f),
        new(GauntletMutatorId.RM_32_CompressedTimePact, "RM_32", "Compressed Time Pact",  "Commander", 3, 0.0f)
    };

    public static GauntletHeatSpec GetHeatSpec(byte heat)
    {
        byte h = Math.Clamp(heat, (byte)1, (byte)10);
        return h switch
        {
            1 => new(1, 1.00f, 1.00f, 0, 0, 50, 2500, 1.0f, false),
            2 => new(2, 1.06f, 1.04f, 0, 0, 50, 2500, 1.2f, false),
            3 => new(3, 1.12f, 1.08f, 0, 1, 50, 2500, 1.4f, false),
            4 => new(4, 1.16f, 1.11f, 0, 1, 50, 2500, 1.6f, false),
            5 => new(5, 1.22f, 1.15f, 0, 1, 45, 2500, 1.8f, true),
            6 => new(6, 1.26f, 1.18f, 1, 1, 45, 2500, 2.1f, true),
            7 => new(7, 1.32f, 1.22f, 1, 1, 35, 2500, 2.4f, true),
            8 => new(8, 1.38f, 1.26f, 1, 2, 35, 2500, 2.8f, true),
            9 => new(9, 1.42f, 1.28f, 1, 2, 30, 2000, 3.2f, true),
            _ => new(10, 1.45f, 1.30f, 1, 2, 30, 2000, 4.0f, true)
        };
    }

    public static readonly MonumentSpec[] Monuments =
    {
        new(MonumentTypeId.MON_01_DragonFossil,   "MON_01", "Petrified Wyrm Fossil",    "+8% Monster/Dragon dmg & +5% XP"),
        new(MonumentTypeId.MON_02_TitanCore,      "MON_02", "Shattered Titan Core",     "+8% Repair & Reclaim speed"),
        new(MonumentTypeId.MON_03_WarObelisk,     "MON_03", "Bloodied War Obelisk",     "+5% VeterancyXp & +3 Morale/s"),
        new(MonumentTypeId.MON_04_ImperialStatue, "MON_04", "Imperial Triumph Statue",  "+6% Sector training speed"),
        new(MonumentTypeId.MON_05_WardenShrine,   "MON_05", "Village Warden Shrine",    "+5% Happiness & Pilgrim gifts"),
        new(MonumentTypeId.MON_06_VoidPillar,     "MON_06", "Sealed Ash Pillar",        "+1 Faith/min to nearby keep")
    };

    public static readonly string[] ChronicleTitles =
    {
        "None",
        "Village Hearth Lit",
        "First Chibi Child Born",
        "Imperial Era Ascended",
        "Harsh Winter Famine",
        "Grand Square Festival",
        "Elder Heritage Tombstone",
        "Allied Race Enclave",
        "Royal Edict Enacted",
        "Historic Tribunal Verdict",
        "Kingdom Regime Formed",
        "Multiracial Harmony Peak",
        "Great Strike / Unrest",
        "Rags-to-Riches Officer",
        "Dynasty Heir Succession",
        "Master Smith Forged Relic",
        "Academy Mentorship Bond",
        "Ancient Dragon Hatched",
        "Officer Turned Nemesis",
        "Rival Citadel Fallen",
        "Battlefield Monument Raised",
        "World Boss Vanquished",
        "Titan Flagship Launched",
        "Endgame Crisis Clash",
        "Campaign Chronicle Sealed"
    };

    public static ref readonly MutatorSpec GetMutator(GauntletMutatorId id)
        => ref Mutators[Math.Clamp((int)id - 1, 0, Mutators.Length - 1)];

    public static ref readonly MonumentSpec GetMonument(MonumentTypeId id)
        => ref Monuments[Math.Clamp((int)id - 1, 0, Monuments.Length - 1)];

    public static string GetChronicleTitle(ChronicleEventCode code)
    {
        int idx = (int)code;
        return (uint)idx < (uint)ChronicleTitles.Length ? ChronicleTitles[idx] : "Chronicle Event";
    }
}
