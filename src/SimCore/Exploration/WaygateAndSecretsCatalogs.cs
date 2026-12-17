using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Exploration;

public readonly record struct WaygateTierSpec(
    WaygateTier Tier,
    string Code,
    string Name,
    byte SupplyCap,
    int CooldownTicks,
    float FuelUpkeepPerMin,
    int AlloyCost,
    int FuelCost,
    int ShardsCost,
    float MaxHp);

public readonly record struct CodexSetSpec(
    CodexSetId SetId,
    string Code,
    string Name,
    string PassiveBonusSummary);

public readonly record struct WorldSecretSpec(
    WorldSecretId SecretId,
    string Code,
    string Name,
    BiomeId PreferredBiome,
    byte RingTier,
    string RewardSummary);

public static class WaygateAndSecretsCatalogs
{
    public const int MaxWaygates = 16;
    public const int MaxNaturalWaygates = 12;
    public const int MaxSealPillars = 8;
    public const int MaxCodexNodes = 24;
    public const int MaxSanctums = 3;

    public const int ChannelDurationTicks = 4 * 30;      // 4.0s
    public const int EarlyWarningTicks = 15;             // 0.5s -> DSP_18
    public const int SealRadiusTiles = 28;               // WG_SEAL r=28t
    public const int SealPulseCdTicks = 45 * 30;         // 45s
    public const int SealAbortLockTicks = 30 * 30;       // 30s
    public const int BeaconLifetimeTicks = 12 * 60 * 30; // 12 min
    public const int CodexScanTicks = 5 * 30;            // 5.0s

    public static readonly WaygateTierSpec[] Tiers =
    {
        new(WaygateTier.AncientT1, "WG_T1",        "Field Rune Waygate",     30, 150 * 30, 12f,  400, 150,   0, 2400f),
        new(WaygateTier.CitadelT2, "WG_T2",        "Citadel Waygate",        38, 120 * 30, 18f,  650, 300, 200, 3600f),
        new(WaygateTier.AstralT3,  "WG_T3",        "Grand Astral Waygate",   48,  90 * 30, 26f, 1000, 500, 400, 5200f),
        new(WaygateTier.BeaconT4,  "WG_BEACON_T4", "Tactical Relay Beacon",  32, 135 * 30, 22f,  900, 450, 300, 1600f)
    };

    public static ref readonly WaygateTierSpec GetTierSpec(WaygateTier tier)
        => ref Tiers[Math.Clamp((int)tier - 1, 0, Tiers.Length - 1)];

    public static readonly CodexSetSpec[] CodexSets =
    {
        new(CodexSetId.Cod01SeedsAndHearths,  "COD_01", "Journey of Seeds & Hearths", "+5% Forest/Mine Regrow, -10% Kitchen/Tent Cost"),
        new(CodexSetId.Cod02IronAndSteam,     "COD_02", "Pact of Iron & Steam",       "+6% Reclaim Yield, +8% Rail Maintenance"),
        new(CodexSetId.Cod03DeepwoodSpores,   "COD_03", "Oath of Spores & Canopy",    "+8% Poison Resist, -12% Plague Outbreak"),
        new(CodexSetId.Cod04StormVoyages,     "COD_04", "Storm-Cloud Voyages",        "+6% Jetstream Speed, +20s Tidal Warning"),
        new(CodexSetId.Cod05PrismTime,        "COD_05", "Frozen Time Prism",          "+5% Decree Speed, -12% Brittle Ice Decay"),
        new(CodexSetId.Cod06DragonApocalypse, "COD_06", "Chronicle of Ancient Wyrms", "+8% Beast XP, -15% Waygate CD & -10% Fuel")
    };

    public static readonly WorldSecretSpec[] WorldSecrets =
    {
        new(WorldSecretId.Sec01SunkenLakeSanctum,  "SEC_01", "Sunken Lake Sanctum",      BiomeId.WindmillHeartlands,   1, "ART_01 Tide Seal"),
        new(WorldSecretId.Sec02HeartForge,         "SEC_02", "Shattered Mountain Forge", BiomeId.IronspineCanyons,     2, "ART_02 Primordial Hammer"),
        new(WorldSecretId.Sec03MireAirship,        "SEC_03", "Mire Skyship Grave",       BiomeId.BrimstoneMarshes,     2, "ART_03 Swamp Filter Flask"),
        new(WorldSecretId.Sec04TidalBellIsland,    "SEC_04", "Low-Tide Bell Isle",       BiomeId.TempestArchipelago,   2, "Sea Wyrm Egg + 350 Cobalt"),
        new(WorldSecretId.Sec05FrozenCavalry,      "SEC_05", "Frozen Knights Squad",     BiomeId.PrismfrostTundra,     3, "4 Lv4 Ice Knights + ART_04"),
        new(WorldSecretId.Sec06EclipseOasis,       "SEC_06", "Sundial Eclipse Oasis",    BiomeId.CinderforgeWastes,    3, "ART_05 Eclipse Disc"),
        new(WorldSecretId.Sec07SingingMushroom,    "SEC_07", "Singing Mother Mushroom",  BiomeId.MycelialCanopy,       3, "Glowing Stag Egg + ART_06"),
        new(WorldSecretId.Sec08BloodEclipseGate,   "SEC_08", "Blood Eclipse Gate",       BiomeId.AbyssalScar,          4, "ART_07 Mooncrest + Black Dragon Egg"),
        new(WorldSecretId.Sec09HauntedRailStation, "SEC_09", "Haunted Rune-Rail Vault",  BiomeId.IronspineCanyons,     2, "1200 Alloy + R_SEC01 Infinite Wheel"),
        new(WorldSecretId.Sec10HallOfPantheon,     "SEC_10", "Pantheon Hall of Elders",  BiomeId.WindmillHeartlands,   2, "ART_08 Heirloom Ring + Crest")
    };

    public static readonly string[] DioramaTitles =
    {
        "DIO_01: Petrified Millwheel",
        "DIO_02: Derailed Train in Wyrm Ribs",
        "DIO_03: Sunken Swamp Airship Cargo",
        "DIO_04: Low-Tide Bronze Sea Anchor",
        "DIO_05: Frozen Knights & Golem",
        "DIO_06: Buried Titan Forge Anvil",
        "DIO_07: Mossy Sylvan Stone Harp",
        "DIO_08: Floating Shattered Wyrm Throne"
    };
}
