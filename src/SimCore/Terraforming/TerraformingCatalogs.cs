namespace AetherCrown.SimCore.Terraforming;

/// <summary>
/// Static zero-alloc catalogs for 6 Dynamic Cataclysms (CAT_01..06) and 12 Tactical Terraforming
/// structures (TER_01..12) per CATALOG_SEASONS_CATACLYSMS_AND_TERRAFORMING.
/// </summary>
public static class TerraformingCatalogs
{
    public const int CataclysmCount = 6;
    public const int TerraformCount = 12;

    public static readonly CataclysmSpec[] Cataclysms =
    {
        new(CataclysmKind.CAT_01_TectonicFissure,     "CAT_01", "Tectonic Fissure",     240,  6,  14),
        new(CataclysmKind.CAT_02_ElderDragonAshfall,  "CAT_02", "Elder Dragon Ashfall", 300, 180, 18),
        new(CataclysmKind.CAT_03_VoidAcidSquall,      "CAT_03", "Void Acid Squall",     240, 150, 16),
        new(CataclysmKind.CAT_04_GlacialMeltSurge,    "CAT_04", "Glacial Melt Surge",   180, 180, 16),
        new(CataclysmKind.CAT_05_GeomagneticSurge,    "CAT_05", "Geomagnetic Surge",    180, 120, 18),
        new(CataclysmKind.CAT_06_CinderMeteorShower,  "CAT_06", "Cinder Meteor Shower", 210,  90, 20)
    };

    public static readonly TerraformSpec[] Structures =
    {
        new(TerraformKind.TER_01_CausewayMat,       "TER_01", "Causeway Mat",         1,   25,   0,  20,  3f,  250f,  2),
        new(TerraformKind.TER_02_ThermalBrazier,    "TER_02", "Thermal Brazier",      1,   45,  10,  35,  5f,  450f, 10),
        new(TerraformKind.TER_03_PontoonBridge,     "TER_03", "Pontoon Bridge",       1,   90,   0,  60,  8f,  650f,  3),
        new(TerraformKind.TER_04_FloodLevee,        "TER_04", "Flood Levee",          1,   60,   0,  40,  6f, 1100f,  4),
        new(TerraformKind.TER_05_StoneArchBridge,   "TER_05", "Stone Arch Bridge",    2,  280,   0, 180, 18f, 3200f,  4),
        new(TerraformKind.TER_06_StormbreakShelter, "TER_06", "Stormbreak Shelter",   2,  140,  30, 100, 10f, 1800f, 12),
        new(TerraformKind.TER_07_IcebreakerPylon,   "TER_07", "Icebreaker Pylon",     2,  160,  40, 120, 10f, 1200f,  8),
        new(TerraformKind.TER_08_HeatedGlasshouse,  "TER_08", "Heated Glasshouse",    2,  180,  50, 150, 12f, 1000f,  4),
        new(TerraformKind.TER_09_HydroAetherDam,    "TER_09", "Hydro-Aether Dam",     3,  650, 180, 450, 30f, 6500f,  6),
        new(TerraformKind.TER_10_DwarfTunnel,       "TER_10", "Dwarf Tunnel",         3,  520, 120, 380, 28f, 4500f,  3),
        new(TerraformKind.TER_11_SmokescreenVent,   "TER_11", "Smokescreen Vent",     3,  200,  80, 150, 10f, 1100f, 12),
        new(TerraformKind.TER_12_GeoEngineSpire,    "TER_12", "Arcane Geo-Engine",    4, 1100, 450, 800, 45f, 5500f, 22)
    };

    public static ref readonly CataclysmSpec GetCataclysm(CataclysmKind kind)
    {
        int idx = (int)kind - 1;
        return ref Cataclysms[(uint)idx < CataclysmCount ? idx : 0];
    }

    public static ref readonly TerraformSpec GetStructure(TerraformKind kind)
    {
        int idx = (int)kind - 1;
        return ref Structures[(uint)idx < TerraformCount ? idx : 0];
    }
}
