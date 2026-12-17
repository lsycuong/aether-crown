using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Ecology;

public readonly record struct HiveArchetypeSpec(
    HiveArchetypeKind Kind,
    string UnitDefName,
    string DisplayName,
    byte MinTier,
    byte MaxTier,
    float BiomassGrowthMult,
    float HpT1,
    float HpT2,
    float HpT3,
    float HpT4,
    float HpT5,
    byte DefaultBiomeMask,
    string SpawnT1Unit,
    string SpawnT2Unit,
    string SpawnT3Unit,
    string SpawnT4Unit,
    EggKind PrimaryBeastEgg,
    EggKind RareDragonEgg);

public readonly record struct WorldBossSpec(
    WorldBossKind Kind,
    string UnitDefName,
    string DisplayName,
    BiomeId HomeBiome,
    float MaxHp,
    float MaxShield,
    float BaseDps,
    float AttackRangePx,
    ArmorClass Armor,
    DamageType DmgType,
    bool IsFlying,
    string ObjectiveUnitName,
    byte ObjectiveCount,
    float ObjectiveReductionPct,
    EggKind RewardEgg,
    string RelicName,
    uint TelegraphColorPacked);

public static class EcologyCatalogs
{
    public const int HiveArchetypeCount = 5;
    public const int WorldBossCount = 7;

    // Biomass thresholds: T1=0, T2=200, T3=500, T4=900, T5=1400 (PHASE_06 §2.1)
    public static readonly float[] BiomassTierThresholds = { 0f, 200f, 500f, 900f, 1400f };

    public static readonly HiveArchetypeSpec[] HiveArchetypes =
    {
        new(HiveArchetypeKind.Pack, "hive_pack", "Scavenger Wolf & Goblin Den", 1, 4, 1.05f,
            1600f, 3200f, 5800f, 9500f, 9500f,
            (1 << 0) | (1 << 1),
            "aby_imp", "aby_stalker", "aby_spitter", "aby_crag",
            EggKind.BeastWolf, EggKind.BeastRam),

        new(HiveArchetypeKind.Warren, "hive_warren", "Sub-Hive Mud & Stone Warren", 1, 4, 1.00f,
            2200f, 4400f, 7600f, 12500f, 12500f,
            (1 << 1) | (1 << 2) | (1 << 3),
            "aby_imp", "aby_spitter", "aby_crag", "aby_knight",
            EggKind.BeastCroc, EggKind.BeastHawk),

        new(HiveArchetypeKind.Mycelium, "hive_mycelium", "Spore Brood-Nest", 1, 5, 1.35f,
            2000f, 4000f, 7200f, 12000f, 18500f,
            (1 << 6) | (1 << 2),
            "aby_imp", "aby_spitter", "aby_knight", "aby_wyrm",
            EggKind.BeastStag, EggKind.DragonVerdant),

        new(HiveArchetypeKind.DragonLair, "hive_lair", "Elemental Dragon Lair", 2, 5, 1.10f,
            5200f, 5200f, 9500f, 16000f, 26000f,
            (1 << 4) | (1 << 5) | (1 << 1) | (1 << 3),
            "aby_stalker", "aby_drake", "aby_knight", "aby_wyrm",
            EggKind.BeastScorpion, EggKind.DragonFire),

        new(HiveArchetypeKind.AbyssalRift, "hive_rift", "Abyssal Tear Void Rift", 3, 5, 1.25f,
            10500f, 10500f, 10500f, 18000f, 32000f,
            (1 << 7),
            "aby_stalker", "aby_drake", "aby_knight", "aby_wyrm",
            EggKind.BeastBloodDrake, EggKind.DragonVoid)
    };

    public static readonly WorldBossSpec[] WorldBosses =
    {
        new(WorldBossKind.IgnisVex, "boss_ignis_vex", "Ignis-Vex, Forge Tyrant", BiomeId.CinderforgeWastes,
            28000f, 0f, 195f, 240f, ArmorClass.Heavy, DamageType.Siege, true,
            "obj_lava_chimney", 3, 0.60f, EggKind.DragonFire, "Signet of Ignis Forge", 0xFF5522FFu),

        new(WorldBossKind.Glacirath, "boss_glacirath", "Glacirath, Prismfrost Queen", BiomeId.PrismfrostTundra,
            26000f, 6500f, 180f, 280f, ArmorClass.Aegis, DamageType.Arcane, true,
            "obj_frost_prism", 4, 0.60f, EggKind.DragonFrost, "Glacirath Snow-Mirror", 0x55EEFFFFu),

        new(WorldBossKind.MyceliaKor, "boss_mycelia_kor", "Mycelia-Kor, Spore Matriarch", BiomeId.MycelialCanopy,
            32000f, 0f, 165f, 220f, ArmorClass.Heavy, DamageType.Arcane, false,
            "obj_spore_cocoon", 4, 0.60f, EggKind.DragonVerdant, "Regenerating Spore Heart", 0xBB44FFFFu),

        new(WorldBossKind.Thalassor, "boss_thalassor", "Thalassor, Tempest Wyrm", BiomeId.TempestArchipelago,
            27500f, 5000f, 190f, 260f, ArmorClass.Medium, DamageType.Pierce, true,
            "obj_storm_pylon", 3, 0.60f, EggKind.DragonStorm, "Stormscale of Thalassor", 0x33AAFFFFu),

        new(WorldBossKind.KragThul, "boss_krag_thul", "Krag-Thul, Ironspine Heart", BiomeId.IronspineCanyons,
            36000f, 0f, 200f, 180f, ArmorClass.Fortified, DamageType.Siege, false,
            "obj_stone_crystal", 3, 0.60f, EggKind.DragonStone, "Bastion Plate of Krag-Thul", 0xEEAA33FFu),

        new(WorldBossKind.VaelNyx, "aby_sovereign", "Vael-Nyx, Abyssal Sovereign", BiomeId.AbyssalScar,
            45000f, 9000f, 275f, 300f, ArmorClass.Aegis, DamageType.Arcane, true,
            "obj_void_pylon", 4, 0.70f, EggKind.DragonVoid, "Void Core Crown", 0xCC33FFFFu),

        new(WorldBossKind.SolAurex, "boss_sol_aurex", "Sol-Aurex, Astral Star-Phoenix", BiomeId.WindmillHeartlands,
            32000f, 6500f, 220f, 260f, ArmorClass.Aegis, DamageType.Arcane, true,
            "obj_phoenix_egg", 3, 0.60f, EggKind.PhoenixStar, "Feather of Rebirth", 0xFFDD44FFu)
    };

    public static ref readonly HiveArchetypeSpec GetHiveSpec(HiveArchetypeKind kind)
        => ref HiveArchetypes[(int)kind < HiveArchetypeCount ? (int)kind : 0];

    public static ref readonly WorldBossSpec GetBossSpec(WorldBossKind kind)
        => ref WorldBosses[(int)kind < WorldBossCount ? (int)kind : 0];

    public static float GetHiveHpForTier(in HiveArchetypeSpec spec, byte tier) => tier switch
    {
        1 => spec.HpT1,
        2 => spec.HpT2,
        3 => spec.HpT3,
        4 => spec.HpT4,
        _ => spec.HpT5
    };

    public static EggKind GetRegionalBeastEggForBiome(byte biomeId) => biomeId switch
    {
        0 => EggKind.BeastWolf,
        1 => EggKind.BeastRam,
        2 => EggKind.BeastCroc,
        3 => EggKind.BeastHawk,
        4 => EggKind.BeastSnowWolf,
        5 => EggKind.BeastScorpion,
        6 => EggKind.BeastStag,
        _ => EggKind.BeastBloodDrake
    };

    public static EggKind GetDragonEggForBiome(byte biomeId) => biomeId switch
    {
        4 => EggKind.DragonFrost,
        5 => EggKind.DragonFire,
        6 => EggKind.DragonVerdant,
        3 => EggKind.DragonStorm,
        1 => EggKind.DragonStone,
        7 => EggKind.DragonVoid,
        _ => EggKind.DragonFire
    };

    public static string GetEggDisplayName(EggKind egg) => egg switch
    {
        EggKind.BeastWolf => "War-Wolf Cub",
        EggKind.BeastRam => "Ironhorn Ram Calf",
        EggKind.BeastCroc => "Brimstone Maw Hatchling",
        EggKind.BeastHawk => "Tempest Hawk Chick",
        EggKind.BeastSnowWolf => "Prismfrost Wolf Pup",
        EggKind.BeastScorpion => "Cinder-Shell Larva",
        EggKind.BeastStag => "Elderwood Stag Fawn",
        EggKind.BeastBloodDrake => "Crimson Drake Egg",
        EggKind.DragonFire => "Ignis Fire Dragon Egg",
        EggKind.DragonFrost => "Glacirath Frost Dragon Egg",
        EggKind.DragonVerdant => "Verdant Spore Dragon Egg",
        EggKind.DragonStorm => "Thalassor Storm Dragon Egg",
        EggKind.DragonStone => "Krag-Thul Stone Dragon Egg",
        EggKind.DragonVoid => "Abyssal Void Dragon Egg",
        EggKind.PhoenixStar => "Astral Star-Phoenix Egg",
        _ => "Mystery Egg"
    };

    public static bool TryResolveBossKindFromDefName(string unitName, out WorldBossKind kind)
    {
        if (string.Equals(unitName, "aby_sovereign", StringComparison.OrdinalIgnoreCase))
        {
            kind = WorldBossKind.VaelNyx;
            return true;
        }
        for (int i = 0; i < WorldBosses.Length; i++)
        {
            if (string.Equals(WorldBosses[i].UnitDefName, unitName, StringComparison.OrdinalIgnoreCase))
            {
                kind = WorldBosses[i].Kind;
                return true;
            }
        }
        kind = WorldBossKind.IgnisVex;
        return false;
    }

    public static bool TryResolveHiveKindFromDefName(string unitName, out HiveArchetypeKind kind)
    {
        for (int i = 0; i < HiveArchetypes.Length; i++)
        {
            if (string.Equals(HiveArchetypes[i].UnitDefName, unitName, StringComparison.OrdinalIgnoreCase))
            {
                kind = HiveArchetypes[i].Kind;
                return true;
            }
        }
        kind = HiveArchetypeKind.Pack;
        return false;
    }
}
