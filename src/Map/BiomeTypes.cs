using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.Map;

public enum BiomeId : byte
{
    WindmillHeartlands = 0, // Đồng Bằng Đập Gió (Vành 1)
    IronspineCanyons = 1,   // Hẻm Núi Thiết Vực (Vành 2)
    BrimstoneMarshes = 2,   // Đầm Lầy Lưu Huỳnh (Vành 2)
    TempestArchipelago = 3, // Quần Đảo Mây Bão (Vành 2)
    PrismfrostTundra = 4,   // Băng Nguyên Lăng Kính (Vành 3)
    CinderforgeWastes = 5,  // Sa Mạc Lò Rèn (Vành 3)
    MycelialCanopy = 6,     // Rừng Nấm Cộng Hưởng (Vành 3)
    AbyssalScar = 7         // Vết Nứt Hư Không (Vành 4)
}

public enum TileSurfaceState : byte
{
    Dry = 0,
    Flooded = 1,
    Frozen = 2,
    CrackedIce = 3,
    Crater = 4,
    TidalWater = 5,
    Scorched = 6,
    FissureHazard = 7
}

public static class TileDynamicFlagsHelper
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte Pack(
        int heightTier,
        TileSurfaceState surface = TileSurfaceState.Dry,
        bool coverIntact = false,
        bool hasRail = false,
        bool crushableProp = false)
    {
        int b = (Math.Clamp(heightTier, 0, 2) & 0x3)
              | (((int)surface & 0x7) << 2)
              | (coverIntact ? (1 << 5) : 0)
              | (hasRail ? (1 << 6) : 0)
              | (crushableProp ? (1 << 7) : 0);
        return (byte)b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GetHeightTier(byte flags) => flags & 0x3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static TileSurfaceState GetSurfaceState(byte flags) => (TileSurfaceState)((flags >> 2) & 0x7);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasCover(byte flags) => (flags & (1 << 5)) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool HasRail(byte flags) => (flags & (1 << 6)) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCrushableProp(byte flags) => (flags & (1 << 7)) != 0;
}

public readonly record struct BiomeSpec(
    BiomeId Id,
    string Key,
    string DisplayName,
    byte RingTier,
    byte MinimapR,
    byte MinimapG,
    byte MinimapB,
    float LandSpeedMul,
    float HoverSpeedMul,
    float WaterSpeedMul,
    float DaySightMul,
    float WaterThreshold,
    float CliffThreshold,
    float TreeDensity,
    float RockDensity,
    float AetherDensity,
    bool UsesMushrooms,
    bool IsVolcanicLava,
    bool IsFrozenIce);

public static class BiomeCatalog
{
    public const int BiomeCount = 8;

    public static readonly BiomeSpec[] Specs =
    {
        new(BiomeId.WindmillHeartlands, "WindmillHeartlands", "Đồng Bằng Đập Gió", 1,
            88, 134, 68, 1.00f, 1.00f, 1.00f, 1.10f, -0.44f, 0.72f, 0.020f, 0.008f, 0.0020f, false, false, false),
        new(BiomeId.IronspineCanyons, "IronspineCanyons", "Hẻm Núi Thiết Vực", 2,
            122, 108, 96, 0.95f, 1.00f, 0.90f, 1.00f, -0.80f, 0.28f, 0.006f, 0.026f, 0.0024f, false, false, false),
        new(BiomeId.BrimstoneMarshes, "BrimstoneMarshes", "Đầm Lầy Lưu Huỳnh", 2,
            76, 102, 66, 0.78f, 1.10f, 0.88f, 0.90f, 0.05f, 0.76f, 0.018f, 0.010f, 0.0022f, false, false, false),
        new(BiomeId.TempestArchipelago, "TempestArchipelago", "Quần Đảo Mây Bão", 2,
            64, 128, 152, 0.96f, 1.05f, 1.05f, 1.00f, 0.14f, 0.74f, 0.010f, 0.008f, 0.0028f, false, false, false),
        new(BiomeId.PrismfrostTundra, "PrismfrostTundra", "Băng Nguyên Lăng Kính", 3,
            184, 212, 226, 0.85f, 1.10f, 0.75f, 0.95f, -0.18f, 0.56f, 0.012f, 0.012f, 0.0026f, false, false, true),
        new(BiomeId.CinderforgeWastes, "CinderforgeWastes", "Sa Mạc Lò Rèn", 3,
            158, 108, 72, 0.90f, 1.05f, 0.85f, 1.15f, -0.82f, 0.44f, 0.003f, 0.020f, 0.0026f, false, false, false),
        new(BiomeId.MycelialCanopy, "MycelialCanopy", "Rừng Nấm Cộng Hưởng", 3,
            96, 72, 134, 0.92f, 0.90f, 0.95f, 0.85f, -0.22f, 0.62f, 0.036f, 0.007f, 0.0028f, true, false, false),
        new(BiomeId.AbyssalScar, "AbyssalScar", "Vết Nứt Hư Không", 4,
            66, 44, 58, 0.90f, 0.95f, 0.90f, 0.90f, -0.02f, 0.46f, 0.002f, 0.018f, 0.0034f, false, true, false)
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly BiomeSpec Get(BiomeId id)
        => ref Specs[(int)id < BiomeCount ? (int)id : 0];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly BiomeSpec Get(byte rawId)
        => ref Specs[rawId < BiomeCount ? rawId : 0];
}

public enum PropKind : byte
{
    Tree = 0,
    MushroomTree = 1,
    Rock = 2,
    AetherDeposit = 3,
    Landmark = 4
}

public enum ResourceNodeState : byte
{
    Full = 0,
    Half = 1,
    Depleted = 2,
    Regrowing = 3
}

public readonly record struct ProceduralRegionInfo(
    int RegionId,
    BiomeId Biome,
    int CenterTileX,
    int CenterTileY,
    byte RingTier,
    string Name);

public readonly record struct ProceduralPropSpawn(
    PropKind Kind,
    BiomeId Biome,
    int TileX,
    int TileY,
    float MaxAmount,
    ushort WorldTemplateId = 0,
    int DrawX = 0,
    int DrawY = 0,
    int SortY = 0,
    byte IsHarvestable = 1);
