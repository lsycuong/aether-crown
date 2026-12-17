using System;
using AetherCrown.Map;

namespace AetherCrown.SimCore.Titans;

public enum TitanArchetypeId : byte
{
    Strider = 0, // titan_strider: 6-legged Golem-Ark (OverCliff)
    Rail = 1,    // titan_rail: 4-car Crystal Leviathan Train (RailTileMask)
    Sky = 2      // titan_sky: Arcane Sky-Citadel (Air)
}

public enum TitanDeployState : byte
{
    Transit = 0,
    Deploying = 1,
    Deployed = 2,
    Packing = 3
}

public enum TitanModuleGroup : byte
{
    A_Logistics = 0,
    B_Defense = 1,
    C_Firepower = 2,
    D_Mobility = 3,
    E_BossCore = 4
}

[Flags]
public enum TitanChassisMask : byte
{
    None = 0,
    Strider = 1 << 0,
    Rail = 1 << 1,
    Sky = 1 << 2,
    Land = Strider | Rail,
    RailOrSky = Rail | Sky,
    SkyOrStrider = Strider | Sky,
    All = Strider | Rail | Sky
}

public enum TitanModuleId : byte
{
    None = 0,
    TM_A01_ForwardBarracks = 1,
    TM_A02_FieldGolemFoundry = 2,
    TM_A03_FieldKitchen = 3,
    TM_A04_ReclaimForge = 4,
    TM_A05_AetherCapacitor = 5,
    TM_A06_RepairMuleDock = 6,

    TM_B01_AegisWardDome = 7,
    TM_B02_ScryingSpire = 8,
    TM_B03_MarshalCommandDeck = 9,
    TM_B04_ReactiveRunePlating = 10,
    TM_B05_CryoVentCooler = 11,

    TM_C01_CrystalLance = 12,
    TM_C02_SiegeMortar = 13,
    TM_C03_SkySpearFlak = 14,
    TM_C04_InfernoTar = 15,
    TM_C05_ArcaneDisruptor = 16,
    TM_C06_BroadsideVolley = 17,

    TM_D01_SkySkiffHangar = 18,
    TM_D02_OverdriveBoiler = 19,
    TM_D03_RecallBeaconBay = 20,

    TM_E01_IgnisFurnaceCore = 21,
    TM_E02_GlacirathMirrorArray = 22,
    TM_E03_KragThulHammerRig = 23,
    TM_E04_VaelNyxSingularity = 24
}

public readonly record struct TitanArchetypeSpec(
    TitanArchetypeId Id,
    string UnitName,
    string DisplayName,
    MovementType MoveType,
    float BaseHp,
    float BaseShield,
    float BaseSpeedTilesPerSec,
    ushort DeployTicks,
    ushort PackTicks,
    byte DeckSlotCount,
    ushort PowerCap,
    ushort WeightCap,
    byte CarryCap,
    float AlloyCap,
    float FuelCap,
    float RationsCap,
    ushort CostAlloy,
    ushort CostCrowns,
    ushort CostFuel,
    ushort CostRations,
    byte SupplyCost,
    float UpkeepCrownsPerMin,
    float UpkeepFuelPerMin);

public readonly record struct TitanModuleSpec(
    TitanModuleId Id,
    string Code,
    string Name,
    TitanModuleGroup Group,
    TitanChassisMask AllowedMask,
    byte PowerDraw,
    byte Weight,
    ushort AlloyCost,
    ushort FuelCost,
    float UpkeepCrownsPerMin,
    float UpkeepFuelPerMin,
    bool NeedsDeploy,
    TacticalTagMask TacticalTags,
    ushort IcdTicks);

/// <summary>
/// Fixed-layout runtime slot for up to 8 active Titans continent-wide (0-alloc, &lt; 4 KB).
/// </summary>
public unsafe struct TitanRuntimeState
{
    public byte Active;
    public byte TeamId;
    public TitanArchetypeId Archetype;
    public TitanDeployState DeployState;
    public int UnitSlot;
    public uint UnitGen;
    public ushort TransitionTicksLeft;
    public ushort EmergencyBrakeTicksLeft;
    public ushort LowAltitudeStallTicksLeft;
    public ushort LowAltitudeStallIcdTicks;
    public ushort RailRepairTicks;
    public ushort OverdriveActiveTicks;
    public ushort OverdriveCdTicks;
    public byte ModuleCount;
    public byte FuelStarved;
    public byte SkyPiercerHitsOnLowHp;
    public byte CarHistoryHead;
    public byte CarHistoryCount;
    public uint CompositeTacticalTag;
    public float StoredAlloy;
    public float StoredFuel;
    public float StoredRations;
    public float BaseSpeedPx;
    public float UpkeepAccumSec;
    public fixed byte ModuleIds[12];
    public fixed ushort ModuleIcd[12];
    public fixed float RailHistoryX[32];
    public fixed float RailHistoryY[32];
    public fixed float RailHistoryHeading[32];
}

public struct TitanWreckState
{
    public byte Active;
    public byte OwnerTeamId;
    public TitanArchetypeId Archetype;
    public byte BossCoreModuleId;
    public byte Claimed;
    public ushort RemainingTicks;     // 420s = 12,600 ticks
    public ushort RaceTicksLeft;      // 300s = 9,000 ticks
    public float WorldX;
    public float WorldY;
    public float SalvageAlloy;
    public float SalvageFuel;
    public float ModuleRefundValue;
}

public struct BrokenRailTile
{
    public byte Active;
    public byte WasBridge;
    public ushort TileX;
    public ushort TileY;
}

public unsafe struct TitanLoadoutCode
{
    public byte ArchetypeId;
    public byte FactionStyle;
    public fixed byte ModuleIds[12];
    public ushort Checksum;
}

public enum PendingTitanDispatchKind : byte
{
    None = 0,
    WreckSalvageRace = 1, // DSP_19 (PHASE_13) -> card 113
    RailInterrupted = 2   // DSP_20 (PHASE_13) -> card 114
}

public struct PendingTitanDispatch
{
    public PendingTitanDispatchKind Kind;
    public byte TeamId;
    public float WorldX;
    public float WorldY;
}
