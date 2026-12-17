using System;
using AetherCrown.SimCore.Command;

namespace AetherCrown.AI;

public enum KingdomRace : byte
{
    Solarian = 0,
    SylvanElf = 1,
    IronDwarf = 2,
    Orc = 3,
    ArcaneConclave = 4,
    SkyLeague = 5
}

public enum FactionKind : byte
{
    Player = 0,
    AIKingdom = 1,
    CorsairGuild = 2,
    MercenaryCompany = 3,
    RebelSplinter = 4,
    MonsterHive = 5,
    NeutralPoi = 6
}

public enum SimLodTier : byte
{
    TierA_ActiveTactical = 0,
    TierB_RegionalSkirmish = 1,
    TierC_StrategicAbstract = 2
}

public enum VassalBonusKind : byte
{
    None = 0,
    ProsperityRegen = 1,      // Solgard +15%
    VehicleAirDiscount = 2,   // Vaelor -10%
    TradeYieldBoost = 3,      // Aurelia +15%
    HerbAndPlagueWard = 4,    // Sylvaris +20%
    SpySlotAndCounter = 5,    // Luneth +25%
    WallHpAndAlloy = 6,       // Khaz-Dar +15%
    SalvageDecode = 7,        // Grimhelm +20%
    VeterancyGain = 8,        // Krag-Mor +15%
    SnowMobility = 9,         // Frostmaw -25% snow penalty
    HatcherySpeed = 10,       // Cinderjaw -20% hatch time
    CommandEnergyRegen = 11,  // Conclave +15%
    SkyConvoySpeed = 12       // Cloudspire +20%
}

public struct PersonalityVector
{
    public byte Aggression;        // 0..100
    public byte Honor;             // 0..100
    public byte Greed;             // 0..100
    public byte EcoSensitivity;    // 0..100
    public byte DiplomacyOpenness; // 0..100
    public byte GrudgeRetention;   // 0..100
}

public readonly record struct KingdomArchetypeDef(
    byte Id,
    string KingdomName,
    string LeaderName,
    KingdomRace Race,
    PersonalityVector Personality,
    VassalBonusKind VassalBonus,
    CommanderArchetype PreferredCommander);

/// <summary>
/// Canonical 12 Aether Crown Fantasy Kingdoms &amp; Tribes (CATALOG_AI_KINGDOMS_AND_DIPLOMACY §1)
/// plus race-specific tactical/diplomatic profiles. Zero heap allocations on query.
/// </summary>
public static class KingdomCatalog
{
    public static readonly KingdomArchetypeDef[] Archetypes =
    {
        new(0,  "Solgard Crownlands",    "Queen Seraphina",     KingdomRace.Solarian,       new PersonalityVector { Aggression = 40, Honor = 80, Greed = 45, EcoSensitivity = 45, DiplomacyOpenness = 85, GrudgeRetention = 50 }, VassalBonusKind.ProsperityRegen,    CommanderArchetype.Vaelen),
        new(1,  "Sylvaris Verdant Pact", "Elder Thalor",        KingdomRace.SylvanElf,      new PersonalityVector { Aggression = 35, Honor = 75, Greed = 25, EcoSensitivity = 95, DiplomacyOpenness = 55, GrudgeRetention = 70 }, VassalBonusKind.HerbAndPlagueWard,  CommanderArchetype.Lyra),
        new(2,  "Khaz-Dar Ironhold",     "Hammer-King Thrain",  KingdomRace.IronDwarf,      new PersonalityVector { Aggression = 50, Honor = 95, Greed = 65, EcoSensitivity = 20, DiplomacyOpenness = 50, GrudgeRetention = 98 }, VassalBonusKind.WallHpAndAlloy,     CommanderArchetype.Mira),
        new(3,  "Krag-Mor Tuskclans",    "Warchief Ghoruk",     KingdomRace.Orc,            new PersonalityVector { Aggression = 85, Honor = 60, Greed = 55, EcoSensitivity = 40, DiplomacyOpenness = 35, GrudgeRetention = 65 }, VassalBonusKind.VeterancyGain,      CommanderArchetype.Vaelen),
        new(4,  "Duchy of Vaelor",       "Archduke Cassian",    KingdomRace.Solarian,       new PersonalityVector { Aggression = 65, Honor = 50, Greed = 70, EcoSensitivity = 15, DiplomacyOpenness = 60, GrudgeRetention = 60 }, VassalBonusKind.VehicleAirDiscount, CommanderArchetype.Vaelen),
        new(5,  "Luneth Mooncourt",      "Duchess Veyra",       KingdomRace.SylvanElf,      new PersonalityVector { Aggression = 45, Honor = 55, Greed = 50, EcoSensitivity = 75, DiplomacyOpenness = 60, GrudgeRetention = 80 }, VassalBonusKind.SpySlotAndCounter,  CommanderArchetype.Lyra),
        new(6,  "Grimhelm Deepforge",    "Forgemaster Borak",   KingdomRace.IronDwarf,      new PersonalityVector { Aggression = 55, Honor = 80, Greed = 80, EcoSensitivity = 15, DiplomacyOpenness = 55, GrudgeRetention = 85 }, VassalBonusKind.SalvageDecode,      CommanderArchetype.Mira),
        new(7,  "Frostmaw Dire-Riders",  "Chieftain Skara",     KingdomRace.Orc,            new PersonalityVector { Aggression = 80, Honor = 45, Greed = 70, EcoSensitivity = 50, DiplomacyOpenness = 30, GrudgeRetention = 60 }, VassalBonusKind.SnowMobility,       CommanderArchetype.Vaelen),
        new(8,  "Aurelian Free Ports",   "Magistrate Lyanna",   KingdomRace.Solarian,       new PersonalityVector { Aggression = 35, Honor = 65, Greed = 90, EcoSensitivity = 35, DiplomacyOpenness = 90, GrudgeRetention = 45 }, VassalBonusKind.TradeYieldBoost,    CommanderArchetype.Vaelen),
        new(9,  "Cinderjaw Warhost",     "Pyrelord Magrak",     KingdomRace.Orc,            new PersonalityVector { Aggression = 90, Honor = 40, Greed = 60, EcoSensitivity = 10, DiplomacyOpenness = 25, GrudgeRetention = 75 }, VassalBonusKind.HatcherySpeed,      CommanderArchetype.Vaelen),
        new(10, "Aetherium Conclave",    "Archmage Orin",       KingdomRace.ArcaneConclave, new PersonalityVector { Aggression = 25, Honor = 70, Greed = 60, EcoSensitivity = 60, DiplomacyOpenness = 75, GrudgeRetention = 55 }, VassalBonusKind.CommandEnergyRegen, CommanderArchetype.Lyra),
        new(11, "Cloudspire Sky-League", "Sky-Captain Kael",    KingdomRace.SkyLeague,      new PersonalityVector { Aggression = 40, Honor = 60, Greed = 85, EcoSensitivity = 30, DiplomacyOpenness = 80, GrudgeRetention = 50 }, VassalBonusKind.SkyConvoySpeed,     CommanderArchetype.Vaelen)
    };

    public static ref readonly KingdomArchetypeDef GetArchetypeForTeam(int teamId)
    {
        if (teamId <= 0) return ref Archetypes[0];
        int idx = (teamId - 1) % Archetypes.Length;
        return ref Archetypes[idx];
    }

    public static string GetRaceDisplayName(KingdomRace race) => race switch
    {
        KingdomRace.Solarian => "Solarian",
        KingdomRace.SylvanElf => "Sylvan Elf",
        KingdomRace.IronDwarf => "Iron Dwarf",
        KingdomRace.Orc => "Orc",
        KingdomRace.ArcaneConclave => "Arcane Conclave",
        KingdomRace.SkyLeague => "Sky-League",
        _ => "Solarian"
    };

    public static float GetGrudgeDecayMultiplier(KingdomRace race) => race switch
    {
        KingdomRace.IronDwarf => 0.25f, // Iron Dwarf remembers broken oaths!
        KingdomRace.SylvanElf => 0.65f,
        _ => 1.0f
    };

    public static float GetRaceRoleMultiplier(KingdomRace race, WWRole role)
    {
        return race switch
        {
            KingdomRace.Solarian => role switch
            {
                WWRole.FRONTLINE_ARMOR => 1.25f,
                WWRole.SIEGE_ARTILLERY => 1.10f,
                WWRole.AIR_GUNSHIP => 1.10f,
                _ => 1.0f
            },
            KingdomRace.SylvanElf => role switch
            {
                WWRole.ANTI_AIR_GROUND => 1.35f,
                WWRole.AIR_INTERCEPTOR => 1.30f,
                WWRole.AIR_GUNSHIP => 1.20f,
                WWRole.SIEGE_ARTILLERY => 0.85f,
                _ => 1.0f
            },
            KingdomRace.IronDwarf => role switch
            {
                WWRole.SIEGE_ARTILLERY => 1.35f,
                WWRole.TURRET_GROUND => 1.40f,
                WWRole.TURRET_AA => 1.35f,
                WWRole.TITAN_EXP => 1.25f,
                WWRole.FRONTLINE_ARMOR => 1.20f,
                _ => 1.0f
            },
            KingdomRace.Orc => role switch
            {
                WWRole.FRONTLINE_ARMOR => 1.40f,
                WWRole.AIR_BOMBER => 1.15f,
                WWRole.TITAN_EXP => 1.20f,
                WWRole.TURRET_GROUND => 0.70f,
                _ => 1.0f
            },
            KingdomRace.ArcaneConclave => role switch
            {
                WWRole.DEFENSE_LASER => 1.35f,
                WWRole.AIR_GUNSHIP => 1.25f,
                WWRole.TITAN_EXP => 1.25f,
                _ => 1.0f
            },
            KingdomRace.SkyLeague => role switch
            {
                WWRole.AIR_INTERCEPTOR => 1.40f,
                WWRole.AIR_GUNSHIP => 1.45f,
                WWRole.AIR_BOMBER => 1.35f,
                WWRole.TRANSPORT => 1.30f,
                _ => 0.90f
            },
            _ => 1.0f
        };
    }
}

public struct StrategicKingdomState
{
    public float PowerPool;
    public float FoodStock;
    public float AlloyStock;
    public float AetherStock;
    public ushort VirtualCorpsCount;
    public ushort SettlementCount;
    public int DematerializedTicks;
    public int IdleFarTicks;
}
