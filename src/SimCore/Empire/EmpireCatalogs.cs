using System;

namespace AetherCrown.SimCore.Empire;

public readonly record struct EraUpgradeSpec(
    EmpireEra TargetEra,
    string Name,
    int AlloyCost,
    int CrownsCost,
    int FuelCost,
    int PeacefulFallbackTicks,
    byte EdictSlots,
    byte IncubatorNests,
    string Milestone0Label,
    string Milestone1Label,
    string Milestone2Label);

public readonly record struct BeastSpec(
    BeastSpeciesId Species,
    string Code,
    string DisplayName,
    string UnitDefName,
    BeastTerrainGroup TerrainGroup,
    bool IsDragon,
    bool IsMythicUnique,
    byte SupplyCost,
    int HatchSeconds,
    int FeedAlloyCost,
    int FeedRationsCost,
    int FeedFuelCost,
    float MountSpeedBonus,
    float MountHpBonus,
    bool GrantsOverCliff,
    bool GrantsAmphibious,
    bool GrantsFlying,
    bool GrantsDetector,
    float PackCargoBonusPct);

public readonly record struct DeitySpec(
    GuardianDeityId Deity,
    string Code,
    string Name,
    string PassiveSummary,
    string MinorMiracleName,
    string MajorMiracleName,
    float MinorRadiusTiles,
    float MajorRadiusTiles,
    bool MajorHasOffensiveTelegraph);

public readonly record struct ForgeItemSpec(
    ushort CatalogId,
    string Code,
    string Name,
    ItemSlotKind Slot,
    ItemRarity MinRarity,
    ItemRarity MaxRarity,
    ItemSetId SetId,
    float MainStatValue, // Fraction: e.g. 0.18 = +18%
    ForgeWeaponVisual WeaponVisual,
    ForgeArmorVisual ArmorVisual,
    bool IsBossRelic,
    bool IsCosmopolitan);

public readonly record struct EnclaveSpec(
    byte RaceId,
    string BuildingCode,
    string Name,
    int AlloyCost,
    int CrownsCost,
    string AuxUnitA,
    byte AuxSupplyA,
    string AuxUnitB,
    byte AuxSupplyB);

public static class EmpireCatalogs
{
    public const int MaxEras = 4;
    public const int MaxBeasts = 15;
    public const int MaxDeities = 6;
    public const int MaxEnclaveRaces = 4;
    public const int MaxHeroPool = 16;

    public static readonly EraUpgradeSpec[] Eras =
    {
        new(EmpireEra.Tribal, "Era I: Tribal Hearth", 0, 0, 0, 0, 1, 2, "Capital Outpost", "Gatherers", "First Camp"),
        new(EmpireEra.Kingdom, "Era II: Stone Kingdom", 650, 550, 0, 45000, 2, 2, "Market Town T2", ">= 60 Citizens", ">= 2 Hives/POIs"),
        new(EmpireEra.Runes, "Era III: Arcane Runes", 1500, 1150, 320, 117000, 3, 4, "Citadel T3", ">= 2 Codex/Tier2+", ">= 300 Aether-Fuel"),
        new(EmpireEra.Magitech, "Era IV: Magitech Crown", 3400, 2700, 850, 234000, 4, 4, "Citadel T3+/T4", ">= 1 Boss/Hive T3+", ">= 1 Sanctum/Waygate")
    };

    public static readonly BeastSpec[] Beasts =
    {
        new(BeastSpeciesId.Wolf, "BST_01", "Plains War-Wolf", "bst_wolf", BeastTerrainGroup.Land, false, false, 2, 60, 0, 20, 0, 0.18f, 0.06f, false, false, false, false, 0.25f),
        new(BeastSpeciesId.OxBull, "BST_02", "Armored Ox-Bull", "bst_ox", BeastTerrainGroup.Land, false, false, 3, 75, 10, 25, 0, 0.04f, 0.18f, false, false, false, false, 0.55f),
        new(BeastSpeciesId.Ibex, "BST_03", "Ironspine Ibex", "bst_ibex", BeastTerrainGroup.Land, false, false, 3, 80, 15, 20, 0, 0.12f, 0.08f, true, false, false, false, 0.45f),
        new(BeastSpeciesId.Gator, "BST_04", "Brimstone Gator", "bst_gator", BeastTerrainGroup.Amphibious, false, false, 4, 85, 0, 30, 10, 0.08f, 0.12f, false, true, false, false, 0.45f),
        new(BeastSpeciesId.ThunderHawk, "BST_05", "Tempest Thunder-Hawk", "bst_hawk", BeastTerrainGroup.Air, false, false, 4, 95, 0, 25, 20, 0.16f, 0.05f, false, false, true, true, 0.20f),
        new(BeastSpeciesId.FrostBear, "BST_06", "Prismfrost Bear", "bst_bear", BeastTerrainGroup.Land, false, false, 5, 100, 15, 35, 0, 0.04f, 0.20f, false, false, false, false, 0.40f),
        new(BeastSpeciesId.CinderScorpion, "BST_07", "Cinder Scorpion", "bst_scorpion", BeastTerrainGroup.Land, false, false, 5, 100, 25, 15, 15, 0.08f, 0.14f, false, false, false, false, 0.25f),
        new(BeastSpeciesId.ElderStag, "BST_08", "Sylvan Elder-Stag", "bst_stag", BeastTerrainGroup.Land, false, false, 4, 95, 0, 30, 15, 0.14f, 0.10f, false, false, false, false, 0.45f),
        new(BeastSpeciesId.DragonFire, "DRG_02", "Ignis-Born Dragon", "drg_fire", BeastTerrainGroup.Air, true, false, 12, 210, 80, 40, 100, 0.20f, 0.18f, false, false, true, false, 0.30f),
        new(BeastSpeciesId.DragonFrost, "DRG_03", "Glacirath Whelp", "drg_frost", BeastTerrainGroup.Air, true, false, 12, 210, 40, 40, 100, 0.18f, 0.22f, false, false, true, false, 0.30f),
        new(BeastSpeciesId.DragonVerdant, "DRG_04", "Verdant Elder-Wyrm", "drg_verdant", BeastTerrainGroup.Air, true, false, 10, 190, 20, 60, 60, 0.15f, 0.20f, false, false, true, false, 0.35f),
        new(BeastSpeciesId.DragonStorm, "DRG_06", "Storm-Serpent", "drg_storm", BeastTerrainGroup.Amphibious, true, false, 12, 220, 60, 30, 90, 0.20f, 0.16f, false, true, true, true, 0.30f),
        new(BeastSpeciesId.DragonStone, "DRG_01", "Crimson Drake", "drg_fire", BeastTerrainGroup.Air, true, false, 8, 150, 20, 60, 40, 0.18f, 0.14f, true, false, true, false, 0.25f),
        new(BeastSpeciesId.DragonVoid, "MYT_01", "Vael-Spawn Sovereign", "drg_void", BeastTerrainGroup.Air, true, true, 14, 300, 80, 40, 200, 0.24f, 0.24f, false, false, true, true, 0.35f),
        new(BeastSpeciesId.PhoenixStar, "MYT_02", "Sol-Fledgling Phoenix", "myt_phoenix", BeastTerrainGroup.Air, true, true, 14, 300, 40, 60, 200, 0.24f, 0.20f, false, false, true, true, 0.35f)
    };

    public static readonly DeitySpec[] Deities =
    {
        new(GuardianDeityId.Aurelia, "DEI_01", "Aurelia (Harvest & Sun)", "+15% Farms, -35% Winter Hunger", "Sunlit Cleanse", "Golden Harvest Rain", 14f, 20f, false),
        new(GuardianDeityId.Kaelgor, "DEI_02", "Kaelgor (War & Flame)", "+12% Energy Regen, +10 Morale", "War Drums", "Sacred Flame Pillar", 14f, 16f, true),
        new(GuardianDeityId.Thormir, "DEI_03", "Thormir (Forge & Stone)", "+15% Building Armor, -15% Forge Alloy", "Stone Resin Mend", "Aegis Citadel Dome", 14f, 18f, false),
        new(GuardianDeityId.Sylvara, "DEI_04", "Sylvara (Woods & Beasts)", "-30% EcoHeat, +15% Hatchery Speed", "Living Roots", "Ancient Grove Call", 14f, 18f, false),
        new(GuardianDeityId.VeyraLux, "DEI_05", "Veyra-Lux (Crystal & Lore)", "+20% Academy XP, -25% Overheat", "Runic Disrupt", "Astral Storm Bolts", 12f, 16f, true),
        new(GuardianDeityId.OuroborosZul, "DEI_06", "Ouroboros-Zul (Void Wyrm)", "+25% Dragon Hatch, +10% Armor Pen", "Bloodscale Ward", "Wyrm Eclipse Roar", 12f, 20f, false)
    };

    public static readonly ForgeItemSpec[] Items =
    {
        new(0, "NONE", "Empty", ItemSlotKind.Weapon, ItemRarity.Common, ItemRarity.Common, ItemSetId.None, 0f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(1, "I01", "Steam-Pressure Greatsword", ItemSlotKind.Weapon, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.SunGear, 0.16f, ForgeWeaponVisual.SteamPressureBlade, ForgeArmorVisual.Default, false, false),
        new(2, "I02", "Thunderstar Longbow", ItemSlotKind.Weapon, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.SylvanMoon, 0.15f, ForgeWeaponVisual.TempestLongbow, ForgeArmorVisual.Default, false, false),
        new(3, "I03", "Mithril Drill-Hammer", ItemSlotKind.Weapon, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.Ironbound, 0.20f, ForgeWeaponVisual.MithrilDrillHammer, ForgeArmorVisual.Default, false, false),
        new(4, "I04", "Wolfking Twin-Axes", ItemSlotKind.Weapon, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.BloodWolf, 0.17f, ForgeWeaponVisual.RunicGreatsword, ForgeArmorVisual.Default, false, false),
        new(5, "I05", "Refracting Prism Staff", ItemSlotKind.Weapon, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.SylvanMoon, 0.19f, ForgeWeaponVisual.AstralPrismStaff, ForgeArmorVisual.Default, false, false),
        new(6, "I06", "Reactive Brass Plate", ItemSlotKind.Armor, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.Ironbound, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.MagitechAetherPlate, false, false),
        new(7, "I07", "Sylvan Shadow-Leaf Cloak", ItemSlotKind.Armor, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.SylvanMoon, 0.16f, ForgeWeaponVisual.Default, ForgeArmorVisual.SylvanLeafCloak, false, false),
        new(8, "I08", "Steam-Aegis Cuirass", ItemSlotKind.Armor, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.SunGear, 0.22f, ForgeWeaponVisual.Default, ForgeArmorVisual.MagitechAetherPlate, false, false),
        new(9, "I09", "Frostfur War-Coat", ItemSlotKind.Armor, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.BloodWolf, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.OrcWolfPelt, false, false),
        new(10, "I10", "War-Drum Command Sigil", ItemSlotKind.CommandSigil, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.BloodWolf, 0.15f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(11, "I11", "Council Brass Sigil", ItemSlotKind.CommandSigil, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.Ironbound, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.RoyalLaurelCrown, false, false),
        new(12, "I12", "Merchant Gold Ledger", ItemSlotKind.CommandSigil, ItemRarity.Rare, ItemRarity.Epic, ItemSetId.PeaceCrown, 0.15f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(13, "I13", "Explorer Astral Orb", ItemSlotKind.CommandSigil, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.VaultDelver, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(14, "I14", "Chrono Hourglass Relic", ItemSlotKind.Relic, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.VaultDelver, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(15, "I15", "Dawn Lantern Relic", ItemSlotKind.Relic, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.SunGear, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(16, "I16", "Worldtree Seed Relic", ItemSlotKind.Relic, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.SylvanMoon, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(17, "I17", "Count's Golden Scale", ItemSlotKind.Relic, ItemRarity.Epic, ItemRarity.Mythic, ItemSetId.PeaceCrown, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, false),
        new(18, "I18", "Phoenix Rebirth Plume", ItemSlotKind.Relic, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.None, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.SolHaloCrest, true, false),
        // 7 Boss-Forged Mythic Weapons/Relics (B1..B7)
        new(19, "B1", "Ignis-Edge Tyrant Blade", ItemSlotKind.Weapon, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.SunGear, 0.22f, ForgeWeaponVisual.RunicGreatsword, ForgeArmorVisual.Default, true, false),
        new(20, "B2", "Glaci-Aegis Crystal Crown", ItemSlotKind.Armor, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.Ironbound, 0.25f, ForgeWeaponVisual.Default, ForgeArmorVisual.MagitechAetherPlate, true, false),
        new(21, "B3", "Mycelia-Bloom Scepter", ItemSlotKind.Relic, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.SylvanMoon, 0.10f, ForgeWeaponVisual.AstralPrismStaff, ForgeArmorVisual.Default, true, false),
        new(22, "B4", "Thalassor Storm-Vane", ItemSlotKind.CommandSigil, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.VaultDelver, 0.20f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, true, false),
        new(23, "B5", "Krag-Bulwark Basalt Shield", ItemSlotKind.Armor, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.Ironbound, 0.25f, ForgeWeaponVisual.IronboundShield, ForgeArmorVisual.MagitechAetherPlate, true, false),
        new(24, "B6", "Vael-Crown Void Regalia", ItemSlotKind.Relic, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.VaultDelver, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.RoyalLaurelCrown, true, false),
        new(25, "B7", "Sol-Halo Astral Crest", ItemSlotKind.CommandSigil, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.PeaceCrown, 0.20f, ForgeWeaponVisual.Default, ForgeArmorVisual.SolHaloCrest, true, false),
        // 6 Cosmopolitan Relics (CREL_01..06 from Grand Unity Festival, PHASE_26 §4.2)
        new(26, "CREL_01", "Four-Flame Harmony Seal", ItemSlotKind.CommandSigil, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.PeaceCrown, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.RoyalLaurelCrown, false, true),
        new(27, "CREL_02", "Birch-Stone Hearth Furnace", ItemSlotKind.Relic, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.Ironbound, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, true),
        new(28, "CREL_03", "Refracting Bronze War-Drum", ItemSlotKind.CommandSigil, ItemRarity.Epic, ItemRarity.Epic, ItemSetId.BloodWolf, 0.15f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, true),
        new(29, "CREL_04", "Cellar Crystal Chalice", ItemSlotKind.Relic, ItemRarity.Epic, ItemRarity.Epic, ItemSetId.PeaceCrown, 0.09f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, true),
        new(30, "CREL_05", "Sundered Pact Chronicle", ItemSlotKind.CommandSigil, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.VaultDelver, 0.18f, ForgeWeaponVisual.Default, ForgeArmorVisual.Default, false, true),
        new(31, "CREL_06", "Aether Concord Crown", ItemSlotKind.Relic, ItemRarity.Mythic, ItemRarity.Mythic, ItemSetId.None, 0.10f, ForgeWeaponVisual.Default, ForgeArmorVisual.SolHaloCrest, false, true)
    };

    public static readonly EnclaveSpec[] Enclaves =
    {
        new(0, "bld_enclave_human", "Sun-Hearth Trade Quarter", 140, 110, "hum_arbalest", 2, "hum_cleric", 3),
        new(1, "bld_enclave_elf", "Sylvan Herbal & Moon Square", 150, 130, "elf_longbow", 2, "elf_druid", 3),
        new(2, "bld_enclave_dwarf", "Ironhold Mead & Rune Anvil", 170, 120, "dwf_ironbreaker", 2, "dwf_runesmith", 3),
        new(3, "bld_enclave_orc", "Ashfang Roast & Wolf Kennel", 130, 95, "orc_wolfrider", 3, "orc_warshaman", 3)
    };

    // 4x4 AffinityBase[rulerRace, minorRace] (CATALOG_MULTIRACIAL_ENCLAVES §2.1)
    public static readonly byte[,] AffinityBase =
    {
        { 100, 50, 60, 40 }, // Human ruler
        { 50, 100, 35, 25 }, // Elf ruler
        { 60, 35, 100, 30 }, // Dwarf ruler
        { 40, 25, 30, 100 }  // Orc ruler
    };

    public static readonly string[] HeroRosterNames =
    {
        "Vaelen Korr (Knight)", "Lyra Windwhisper (Mage)", "Mira Ironbraid (Engineer)",
        "Soren Veyr (Sky-Marshal)", "Sylphra Moonbow (Ranger)", "Thorek Anvilborn (Bastion)",
        "Kragar Bloodfang (Warchief)", "Aurelia Dawnheart (Prelate)", "Vexis Emberscale (Dragonblood)",
        "Orin Gearwright (Artificer)", "Elara Verdant (Druid)", "Bram Stoutshield (Thane)",
        "Zulgar Stormhorn (Shaman)", "Cassian Starlance (Lancer)", "Nyxia Shadowveil (Scout)",
        "Daxen Voss (Beastmaster)"
    };

    public static ref readonly EraUpgradeSpec GetEraSpec(EmpireEra era)
        => ref Eras[Math.Clamp((int)era - 1, 0, Eras.Length - 1)];

    public static ref readonly BeastSpec GetBeastSpec(BeastSpeciesId id)
        => ref Beasts[Math.Clamp((int)id, 0, Beasts.Length - 1)];

    public static ref readonly DeitySpec GetDeitySpec(GuardianDeityId id)
        => ref Deities[Math.Clamp((int)id - 1, 0, Deities.Length - 1)];

    public static ref readonly ForgeItemSpec GetItemSpec(ushort catalogId)
        => ref Items[Math.Clamp((int)catalogId, 0, Items.Length - 1)];

    public static ref readonly EnclaveSpec GetEnclaveSpec(int raceId)
        => ref Enclaves[Math.Clamp(raceId, 0, Enclaves.Length - 1)];
}
