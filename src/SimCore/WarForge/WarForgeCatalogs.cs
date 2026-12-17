using System;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore.WarForge;

public readonly record struct WarForgeAnchorOffset(sbyte X, sbyte Y);

public readonly struct WarForgeChassisSpec
{
    public readonly WarForgeChassisId Id;
    public readonly string Code;
    public readonly string Name;
    public readonly byte FactionOwnerId; // 0=Human, 1=Elf, 2=Dwarf, 3=Orc, 255=Universal
    public readonly bool IsExclusiveLock;
    public readonly MovementType MoveType;
    public readonly byte CellSizePx; // 64 or 96
    public readonly float BaseHp;
    public readonly WarForgeArmorClass DefaultArmor;
    public readonly int PowerCap;
    public readonly int WeightCap;
    public readonly int CostAlloy;
    public readonly int CostCrowns;
    public readonly int CostFuel;
    public readonly byte BaseSupply;
    public readonly float BaseSpeedTiles;
    public readonly byte HardpointCount;
    public readonly HardpointSize Hp0;
    public readonly HardpointSize Hp1;
    public readonly HardpointSize Hp2;
    public readonly byte AtlasCellCol;
    public readonly byte AtlasCellRow;
    public readonly float SiegeBonusPct;
    public readonly float ForestDrPct;
    public readonly float BaseArmorDrPct;
    public readonly bool DetectsStealthNearby;
    public readonly bool TrapImmune;
    public readonly bool Submersible;

    public WarForgeChassisSpec(
        WarForgeChassisId id, string code, string name, byte factionOwnerId, bool isExclusiveLock,
        MovementType moveType, byte cellSizePx, float baseHp, WarForgeArmorClass defaultArmor,
        int powerCap, int weightCap, int costAlloy, int costCrowns, int costFuel, byte baseSupply,
        float baseSpeedTiles, byte hardpointCount, HardpointSize hp0, HardpointSize hp1, HardpointSize hp2,
        byte col, byte row, float siegeBonusPct = 0f, float forestDrPct = 0f, float baseArmorDrPct = 0f,
        bool detectsStealthNearby = false, bool trapImmune = false, bool submersible = false)
    {
        Id = id; Code = code; Name = name; FactionOwnerId = factionOwnerId; IsExclusiveLock = isExclusiveLock;
        MoveType = moveType; CellSizePx = cellSizePx; BaseHp = baseHp; DefaultArmor = defaultArmor;
        PowerCap = powerCap; WeightCap = weightCap; CostAlloy = costAlloy; CostCrowns = costCrowns; CostFuel = costFuel;
        BaseSupply = baseSupply; BaseSpeedTiles = baseSpeedTiles; HardpointCount = hardpointCount;
        Hp0 = hp0; Hp1 = hp1; Hp2 = hp2; AtlasCellCol = col; AtlasCellRow = row;
        SiegeBonusPct = siegeBonusPct; ForestDrPct = forestDrPct; BaseArmorDrPct = baseArmorDrPct;
        DetectsStealthNearby = detectsStealthNearby; TrapImmune = trapImmune; Submersible = submersible;
    }

    public HardpointSize GetHardpointSize(int slot) => slot switch { 0 => Hp0, 1 => Hp1, _ => Hp2 };
}

public readonly record struct WarForgeCoreSpec(
    WarForgeCoreId Id, string Code, string Name, int PowerDelta, int Weight,
    int CostAlloy, int CostCrowns, int CostFuel, float HpMult, float ShieldRatio,
    WarForgeArmorClass ArmorClass, float SpeedMult, float FireRateMult, float SelfRegenPct,
    bool IsStealth, bool AutoReclaim, bool AirHoverOnly, ushort TacticalTags, bool UnlockedByDefault);

public readonly record struct WarForgeWeaponSpec(
    WarForgeWeaponId Id, string Code, string Name, HardpointSize Size, DamageSystem5x5 System,
    int PowerDraw, int Weight, int CostAlloy, int CostCrowns, int CostFuel,
    float Dps, float RangeTiles, float SplashRadiusTiles, float FireIntervalSec,
    ushort TacticalTags, bool WaterSubHoverOnly, bool IsSupportBeam, bool IsDetector,
    bool UnlockedByDefault, byte AtlasCol, byte AtlasRow);

public readonly record struct WarForgeAugmentSpec(
    WarForgeAugmentId Id, string Code, string Name, bool IsBossCore,
    int PowerDraw, int Weight, int CostAlloy, int CostCrowns, int CostFuel,
    ushort TacticalTags);

public static class WarForgeCatalogs
{
    public const int MaxChassis = 10;
    public const int MaxCores = 8;
    public const int MaxWeapons = 16;
    public const int MaxAugments = 15;
    public const int TotalPartsCount = MaxChassis + MaxCores + MaxWeapons; // 34 parts (fits in 64-bit mask)

    // TurretAnchor[Dir5 (N, NE, E, SE, S), Slot (0..2)] in unscaled pixels relative to hull center
    public static readonly WarForgeAnchorOffset[,] TurretAnchors =
    {
        { new(0, -10),  new(-8, -6),  new(8, -6)  }, // N
        { new(4, -9),   new(-6, -8),  new(9, -3)  }, // NE
        { new(6, -7),   new(-5, -8),  new(4, -2)  }, // E
        { new(4, -5),   new(-7, -7),  new(8, 0)   }, // SE
        { new(0, -4),   new(-8, -6),  new(8, -6)  }  // S
    };

    public static readonly WarForgeChassisSpec[] Chassis =
    {
        new(WarForgeChassisId.CH_01_SolarianSteamCarriage, "CH_01", "Solarian Steam-Carriage", 0, true, MovementType.Land, 64, 1350f, WarForgeArmorClass.Heavy, 85, 110, 160, 95, 25, 3, 3.6f, 2, HardpointSize.Medium, HardpointSize.Medium, HardpointSize.Light, 0, 0),
        new(WarForgeChassisId.CH_02_AetherClipperSkyhull, "CH_02", "Aether-Clipper Skyhull", 0, true, MovementType.Air, 64, 980f, WarForgeArmorClass.Medium, 80, 90, 175, 115, 45, 3, 4.5f, 2, HardpointSize.Medium, HardpointSize.Light, HardpointSize.Light, 1, 0),
        new(WarForgeChassisId.CH_03_RootwalkerTreant, "CH_03", "Rootwalker Treant Chassis", 1, true, MovementType.OverCliff, 96, 2050f, WarForgeArmorClass.Heavy, 90, 125, 190, 110, 35, 4, 2.5f, 2, HardpointSize.Heavy, HardpointSize.Light, HardpointSize.Light, 2, 0, forestDrPct: 0.20f),
        new(WarForgeChassisId.CH_04_PrismGlideSkimmer, "CH_04", "Prism-Glide Skimmer", 1, true, MovementType.Hover, 64, 920f, WarForgeArmorClass.Medium, 85, 85, 170, 120, 45, 3, 4.3f, 2, HardpointSize.Medium, HardpointSize.Medium, HardpointSize.Light, 3, 0),
        new(WarForgeChassisId.CH_05_RunicJuggernautGolem, "CH_05", "Runic Juggernaut Golem", 2, true, MovementType.OverCliff, 96, 2350f, WarForgeArmorClass.Heavy, 110, 150, 220, 125, 40, 4, 2.3f, 3, HardpointSize.Heavy, HardpointSize.Medium, HardpointSize.Light, 0, 1, baseArmorDrPct: 0.10f),
        new(WarForgeChassisId.CH_06_IroncladBoreCrawler, "CH_06", "Ironclad Bore-Crawler", 2, true, MovementType.Land, 64, 1950f, WarForgeArmorClass.Heavy, 95, 135, 200, 120, 40, 4, 2.7f, 2, HardpointSize.Heavy, HardpointSize.Medium, HardpointSize.Light, 1, 1, siegeBonusPct: 0.25f, detectsStealthNearby: true, trapImmune: true),
        new(WarForgeChassisId.CH_07_BehemothWarHowdah, "CH_07", "Behemoth War-Howdah", 3, true, MovementType.Land, 96, 2250f, WarForgeArmorClass.Heavy, 90, 145, 195, 105, 25, 4, 2.8f, 2, HardpointSize.Heavy, HardpointSize.Light, HardpointSize.Light, 2, 1),
        new(WarForgeChassisId.CH_08_ScrapBoilerRamwagon, "CH_08", "Scrap-Boiler Ramwagon", 3, true, MovementType.Land, 64, 1550f, WarForgeArmorClass.Heavy, 78, 115, 145, 80, 20, 3, 4.0f, 2, HardpointSize.Medium, HardpointSize.Light, HardpointSize.Light, 3, 1, siegeBonusPct: 0.20f),
        new(WarForgeChassisId.CH_09_ArachnidCragWalker, "CH_09", "Arachnid Crag-Walker", 255, false, MovementType.OverCliff, 64, 1480f, WarForgeArmorClass.Heavy, 92, 120, 185, 115, 35, 3, 3.1f, 2, HardpointSize.Medium, HardpointSize.Medium, HardpointSize.Light, 0, 2),
        new(WarForgeChassisId.CH_10_NautilusSteamSub, "CH_10", "Nautilus Steam-Sub", 255, false, MovementType.Water, 64, 1320f, WarForgeArmorClass.Medium, 84, 105, 175, 110, 35, 3, 3.2f, 2, HardpointSize.Medium, HardpointSize.Light, HardpointSize.Light, 1, 2, submersible: true)
    };

    public static readonly WarForgeCoreSpec[] Cores =
    {
        new(WarForgeCoreId.CR_01_StandardBrassBoiler, "CR_01", "Standard Brass Boiler", 10, 15, 40, 20, 0, 1.00f, 0f, WarForgeArmorClass.Heavy, 1.00f, 1.00f, 0f, false, false, false, 0, true),
        new(WarForgeCoreId.CR_02_ReactiveMithrilPlate, "CR_02", "Reactive Mithril Plate", -8, 38, 110, 60, 15, 1.35f, 0f, WarForgeArmorClass.Heavy, 1.00f, 1.00f, 0f, false, false, false, (ushort)TacticalTagMask.Frontline, false),
        new(WarForgeCoreId.CR_03_AegisWardCapacitor, "CR_03", "Aegis Ward Capacitor", -16, 22, 95, 85, 35, 1.00f, 0.35f, WarForgeArmorClass.Aegis, 1.00f, 1.00f, 0f, false, false, false, (ushort)(TacticalTagMask.Frontline | TacticalTagMask.AntiShield), false),
        new(WarForgeCoreId.CR_04_MirageVeilShroud, "CR_04", "Mirage Veil Shroud", -14, 10, 85, 95, 30, 0.85f, 0f, WarForgeArmorClass.Medium, 1.05f, 1.00f, 0f, true, false, false, (ushort)(TacticalTagMask.Stealth | TacticalTagMask.Raider), false),
        new(WarForgeCoreId.CR_05_OverpressureTurboCore, "CR_05", "Overpressure Turbo-Core", 24, 26, 105, 75, 30, 1.00f, 0f, WarForgeArmorClass.Medium, 1.15f, 1.14f, 0f, false, false, false, (ushort)TacticalTagMask.Raider, false),
        new(WarForgeCoreId.CR_06_LivingSapHeart, "CR_06", "Living Sap-Heart", -6, 18, 75, 80, 25, 1.12f, 0f, WarForgeArmorClass.Medium, 1.00f, 1.00f, 0.018f, false, false, false, (ushort)TacticalTagMask.Support, false),
        new(WarForgeCoreId.CR_07_JetSkiffThruster, "CR_07", "Jet-Skiff Thruster (BP09)", 12, 14, 115, 90, 40, 1.00f, 0f, WarForgeArmorClass.Medium, 1.15f, 1.00f, 0f, false, false, true, (ushort)TacticalTagMask.Raider, false),
        new(WarForgeCoreId.CR_08_FieldSalvageFurnace, "CR_08", "Field Salvage Furnace", -10, 28, 90, 65, 20, 1.00f, 0f, WarForgeArmorClass.Heavy, 1.00f, 1.00f, 0.012f, false, true, false, (ushort)(TacticalTagMask.Support | TacticalTagMask.Builder), true)
    };

    public static readonly WarForgeWeaponSpec[] Weapons =
    {
        new(WarForgeWeaponId.WP_01_RapidSteamRepeater, "WP_01", "Rapid Steam-Repeater", HardpointSize.Light, DamageSystem5x5.Kinetic, 14, 12, 45, 25, 0, 26f, 10.5f, 0f, 0.32f, (ushort)(TacticalTagMask.SwarmClear | TacticalTagMask.RangedBack), false, false, false, true, 0, 0),
        new(WarForgeWeaponId.WP_02_FlakSkyShredder, "WP_02", "Flak Sky-Shredder", HardpointSize.Light, DamageSystem5x5.SkyPiercer, 18, 15, 55, 35, 10, 24f, 13.5f, 2.0f, 0.55f, (ushort)TacticalTagMask.AntiAir, false, false, false, true, 1, 0),
        new(WarForgeWeaponId.WP_03_TarFlameProjector, "WP_03", "Tar-Flame Projector", HardpointSize.Medium, DamageSystem5x5.Arcane, 22, 20, 70, 45, 15, 32f, 6.5f, 1.8f, 0.45f, (ushort)TacticalTagMask.SwarmClear, false, false, false, false, 2, 0),
        new(WarForgeWeaponId.WP_04_PneumaticSiegeDrill, "WP_04", "Pneumatic Siege-Drill", HardpointSize.Medium, DamageSystem5x5.Siege, 18, 24, 65, 40, 10, 44f, 2.2f, 0.8f, 0.65f, (ushort)(TacticalTagMask.Siege | TacticalTagMask.Frontline), false, false, false, false, 3, 0),
        new(WarForgeWeaponId.WP_05_FrostShardCannon, "WP_05", "Frost-Shard Cannon", HardpointSize.Medium, DamageSystem5x5.Arcane, 24, 20, 80, 60, 20, 28f, 12.0f, 1.4f, 1.15f, (ushort)(TacticalTagMask.Support | TacticalTagMask.RangedBack), false, false, false, false, 0, 1),
        new(WarForgeWeaponId.WP_06_TungstenBoltThrower, "WP_06", "Tungsten Bolt-Thrower", HardpointSize.Medium, DamageSystem5x5.Pierce, 24, 22, 85, 50, 10, 36f, 13.5f, 0f, 1.05f, (ushort)(TacticalTagMask.AntiArmor | TacticalTagMask.RangedBack), false, false, false, true, 1, 1),
        new(WarForgeWeaponId.WP_07_ArcDisruptorCoil, "WP_07", "Arc Disruptor Coil", HardpointSize.Medium, DamageSystem5x5.Arcane, 28, 20, 90, 70, 25, 30f, 11.5f, 1.5f, 1.10f, (ushort)TacticalTagMask.AntiShield, false, false, false, false, 2, 1),
        new(WarForgeWeaponId.WP_08_SteamTorpedoTube, "WP_08", "Steam Torpedo Tube", HardpointSize.Medium, DamageSystem5x5.Siege, 24, 24, 85, 55, 15, 42f, 13.0f, 1.2f, 1.40f, (ushort)TacticalTagMask.AntiArmor, true, false, false, false, 3, 1),
        new(WarForgeWeaponId.WP_09_TwinTierSteamCannon, "WP_09", "Twin-Tier Steam Cannon (BP03)", HardpointSize.Medium, DamageSystem5x5.Pierce, 30, 26, 110, 75, 20, 46f, 13.5f, 1.1f, 1.15f, (ushort)(TacticalTagMask.AntiArmor | TacticalTagMask.SwarmClear), false, false, false, false, 0, 2),
        new(WarForgeWeaponId.WP_10_MendingPrismArray, "WP_10", "Mending Prism Array", HardpointSize.Light, DamageSystem5x5.Arcane, 22, 14, 75, 65, 20, 0f, 9.0f, 0f, 0.50f, (ushort)(TacticalTagMask.Support | TacticalTagMask.Builder), false, true, false, true, 1, 2),
        new(WarForgeWeaponId.WP_11_ScryingSearchlight, "WP_11", "Scrying Searchlight Turret", HardpointSize.Light, DamageSystem5x5.Arcane, 14, 10, 50, 45, 15, 12f, 16.0f, 0f, 0.80f, (ushort)(TacticalTagMask.Detector | TacticalTagMask.Support), false, false, true, true, 2, 2),
        new(WarForgeWeaponId.WP_12_CrownSiegeMortar, "WP_12", "Crown Siege Mortar", HardpointSize.Heavy, DamageSystem5x5.Siege, 42, 46, 165, 115, 35, 68f, 20.0f, 3.0f, 2.20f, (ushort)TacticalTagMask.Siege, false, false, false, false, 3, 2),
        new(WarForgeWeaponId.WP_13_CrystalRailLance, "WP_13", "Crystal Rail-Lance", HardpointSize.Heavy, DamageSystem5x5.Pierce, 48, 44, 185, 130, 45, 74f, 19.5f, 0.8f, 1.80f, (ushort)(TacticalTagMask.AntiArmor | TacticalTagMask.AntiAir), false, false, false, false, 0, 3),
        new(WarForgeWeaponId.WP_14_FocusedAstralPrism, "WP_14", "Focused Astral Prism", HardpointSize.Heavy, DamageSystem5x5.Arcane, 46, 38, 175, 140, 50, 70f, 15.5f, 0.6f, 0.90f, (ushort)(TacticalTagMask.AntiShield | TacticalTagMask.AntiArmor), false, false, false, false, 1, 3),
        new(WarForgeWeaponId.WP_15_DragonBaneVolleyRack, "WP_15", "Dragon-Bane Volley Rack", HardpointSize.Heavy, DamageSystem5x5.SkyPiercer, 40, 38, 155, 110, 35, 64f, 16.5f, 1.8f, 1.50f, (ushort)TacticalTagMask.AntiAir, false, false, false, false, 2, 3),
        new(WarForgeWeaponId.WP_16_SkiffDropPodBay, "WP_16", "Skiff Drop-Pod Bay", HardpointSize.Heavy, DamageSystem5x5.Kinetic, 36, 34, 140, 105, 30, 18f, 8.0f, 0f, 18.0f, (ushort)(TacticalTagMask.SwarmClear | TacticalTagMask.Transport), false, false, false, false, 3, 3)
    };

    public static readonly WarForgeAugmentSpec[] Augments =
    {
        new(WarForgeAugmentId.R01_ArmorPiercing, "R01", "Rune of Armor-Piercing", false, 6, 4, 25, 25, 10, (ushort)TacticalTagMask.AntiArmor),
        new(WarForgeAugmentId.R02_SkyHunter, "R02", "Rune of Sky-Hunting", false, 6, 4, 25, 25, 10, (ushort)TacticalTagMask.AntiAir),
        new(WarForgeAugmentId.R03_BlastRadius, "R03", "Rune of Blast Expansion", false, 8, 6, 30, 25, 10, (ushort)TacticalTagMask.SwarmClear),
        new(WarForgeAugmentId.R04_AegisDisrupt, "R04", "Rune of Aegis Disruption", false, 8, 5, 30, 30, 15, (ushort)TacticalTagMask.AntiShield),
        new(WarForgeAugmentId.R05_SiegeBreaker, "R05", "Rune of Siege-Breaking", false, 8, 8, 35, 25, 10, (ushort)TacticalTagMask.Siege),
        new(WarForgeAugmentId.R06_Frostbite, "R06", "Rune of Frostbite", false, 6, 4, 25, 30, 10, (ushort)TacticalTagMask.Support),
        new(WarForgeAugmentId.R07_EmberIgnite, "R07", "Rune of Ember Ignition", false, 6, 4, 25, 30, 10, (ushort)TacticalTagMask.SwarmClear),
        new(WarForgeAugmentId.R08_ShadowVeil, "R08", "Rune of Shadow Veil", false, 8, 3, 25, 35, 15, (ushort)TacticalTagMask.Stealth),
        new(WarForgeAugmentId.R09_VolatileCore, "R09", "Rune of Volatile Core", false, 4, 6, 30, 20, 15, (ushort)TacticalTagMask.Raider),
        new(WarForgeAugmentId.R10_BloodLeech, "R10", "Rune of Blood-Leech", false, 6, 4, 25, 30, 10, (ushort)TacticalTagMask.Frontline),
        new(WarForgeAugmentId.R11_AetherSiphon, "R11", "Rune of Aether Siphon", false, -6, 4, 20, 30, 10, (ushort)TacticalTagMask.Support),
        new(WarForgeAugmentId.BC_01_IgnisAshCore, "BC_01", "Ignis Ash Boss-Core", true, 14, 12, 120, 60, 40, (ushort)TacticalTagMask.SwarmClear),
        new(WarForgeAugmentId.BC_02_GlacirathCrystalCore, "BC_02", "Glacirath Crystal Boss-Core", true, 16, 10, 110, 65, 45, (ushort)TacticalTagMask.Frontline),
        new(WarForgeAugmentId.BC_03_KragIroncladCore, "BC_03", "Krag Ironclad Boss-Core", true, 12, 18, 140, 55, 30, (ushort)(TacticalTagMask.Frontline | TacticalTagMask.Siege)),
        new(WarForgeAugmentId.BC_04_MyceliaSporeCore, "BC_04", "Mycelia Spore Boss-Core", true, 14, 10, 100, 60, 45, (ushort)TacticalTagMask.AntiArmor)
    };

    public static readonly CustomPatternBlueprint[,] FactionPresets = BuildPresets();

    private static CustomPatternBlueprint[,] BuildPresets()
    {
        var p = new CustomPatternBlueprint[4, 3];
        // Human (0)
        p[0, 0] = MakePreset(0, 0, WarForgeChassisId.CH_01_SolarianSteamCarriage, WarForgeCoreId.CR_02_ReactiveMithrilPlate, WarForgeWeaponId.WP_06_TungstenBoltThrower, WarForgeWeaponId.WP_01_RapidSteamRepeater, 0, WarForgeAugmentId.R01_ArmorPiercing);
        p[0, 1] = MakePreset(0, 1, WarForgeChassisId.CH_02_AetherClipperSkyhull, WarForgeCoreId.CR_07_JetSkiffThruster, WarForgeWeaponId.WP_02_FlakSkyShredder, WarForgeWeaponId.WP_11_ScryingSearchlight, 0, WarForgeAugmentId.R02_SkyHunter);
        p[0, 2] = MakePreset(0, 2, WarForgeChassisId.CH_01_SolarianSteamCarriage, WarForgeCoreId.CR_08_FieldSalvageFurnace, WarForgeWeaponId.WP_10_MendingPrismArray, WarForgeWeaponId.WP_07_ArcDisruptorCoil, 0, WarForgeAugmentId.R11_AetherSiphon);
        // Sylvan Elf (1)
        p[1, 0] = MakePreset(1, 0, WarForgeChassisId.CH_03_RootwalkerTreant, WarForgeCoreId.CR_06_LivingSapHeart, WarForgeWeaponId.WP_14_FocusedAstralPrism, WarForgeWeaponId.WP_10_MendingPrismArray, 0, WarForgeAugmentId.R05_SiegeBreaker);
        p[1, 1] = MakePreset(1, 1, WarForgeChassisId.CH_04_PrismGlideSkimmer, WarForgeCoreId.CR_03_AegisWardCapacitor, WarForgeWeaponId.WP_05_FrostShardCannon, WarForgeWeaponId.WP_02_FlakSkyShredder, 0, WarForgeAugmentId.R02_SkyHunter);
        p[1, 2] = MakePreset(1, 2, WarForgeChassisId.CH_04_PrismGlideSkimmer, WarForgeCoreId.CR_04_MirageVeilShroud, WarForgeWeaponId.WP_06_TungstenBoltThrower, WarForgeWeaponId.WP_11_ScryingSearchlight, 0, WarForgeAugmentId.R08_ShadowVeil);
        // Iron Dwarf (2)
        p[2, 0] = MakePreset(2, 0, WarForgeChassisId.CH_05_RunicJuggernautGolem, WarForgeCoreId.CR_02_ReactiveMithrilPlate, WarForgeWeaponId.WP_13_CrystalRailLance, WarForgeWeaponId.WP_06_TungstenBoltThrower, WarForgeWeaponId.WP_10_MendingPrismArray, WarForgeAugmentId.R01_ArmorPiercing);
        p[2, 1] = MakePreset(2, 1, WarForgeChassisId.CH_05_RunicJuggernautGolem, WarForgeCoreId.CR_05_OverpressureTurboCore, WarForgeWeaponId.WP_15_DragonBaneVolleyRack, WarForgeWeaponId.WP_02_FlakSkyShredder, WarForgeWeaponId.WP_01_RapidSteamRepeater, WarForgeAugmentId.R02_SkyHunter);
        p[2, 2] = MakePreset(2, 2, WarForgeChassisId.CH_06_IroncladBoreCrawler, WarForgeCoreId.CR_02_ReactiveMithrilPlate, WarForgeWeaponId.WP_04_PneumaticSiegeDrill, WarForgeWeaponId.WP_03_TarFlameProjector, 0, WarForgeAugmentId.R05_SiegeBreaker);
        // Orc (3)
        p[3, 0] = MakePreset(3, 0, WarForgeChassisId.CH_07_BehemothWarHowdah, WarForgeCoreId.CR_02_ReactiveMithrilPlate, WarForgeWeaponId.WP_12_CrownSiegeMortar, WarForgeWeaponId.WP_01_RapidSteamRepeater, 0, WarForgeAugmentId.R10_BloodLeech);
        p[3, 1] = MakePreset(3, 1, WarForgeChassisId.CH_07_BehemothWarHowdah, WarForgeCoreId.CR_05_OverpressureTurboCore, WarForgeWeaponId.WP_15_DragonBaneVolleyRack, WarForgeWeaponId.WP_02_FlakSkyShredder, 0, WarForgeAugmentId.R02_SkyHunter);
        p[3, 2] = MakePreset(3, 2, WarForgeChassisId.CH_08_ScrapBoilerRamwagon, WarForgeCoreId.CR_05_OverpressureTurboCore, WarForgeWeaponId.WP_04_PneumaticSiegeDrill, WarForgeWeaponId.WP_03_TarFlameProjector, 0, WarForgeAugmentId.R09_VolatileCore);
        return p;
    }

    private static CustomPatternBlueprint MakePreset(
        byte faction, ushort slot, WarForgeChassisId ch, WarForgeCoreId cr,
        WarForgeWeaponId w0, WarForgeWeaponId w1, WarForgeWeaponId w2, WarForgeAugmentId aug)
    {
        var bp = new CustomPatternBlueprint
        {
            PatternUid = (ushort)(faction * 16 + slot),
            FactionOwnerId = faction,
            ChassisId = (byte)ch,
            CoreId = (byte)cr,
            WeaponId0 = (byte)w0,
            WeaponId1 = (byte)w1,
            WeaponId2 = (byte)w2,
            AugmentId = (byte)aug,
            Flags = (byte)WarForgeBlueprintFlags.IsActiveInFactory,
            NameTokenId = (ushort)(faction * 3 + slot + 1)
        };
        bp.TacticalTagMask = WarForgeSystem.ComputeWarForgeTags(in bp);
        return bp;
    }

    public static ref readonly WarForgeChassisSpec GetChassis(byte id) => ref Chassis[Math.Clamp((int)id - 1, 0, MaxChassis - 1)];
    public static ref readonly WarForgeCoreSpec GetCore(byte id) => ref Cores[Math.Clamp((int)id - 1, 0, MaxCores - 1)];
    public static ref readonly WarForgeWeaponSpec GetWeapon(byte id) => ref Weapons[Math.Clamp((int)id - 1, 0, MaxWeapons - 1)];
    public static ref readonly WarForgeAugmentSpec GetAugment(byte id) => ref Augments[Math.Clamp((int)id - 1, 0, MaxAugments - 1)];
}
