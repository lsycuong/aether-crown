using System;

namespace AetherCrown.SimCore.Naval;

public enum TidalPhase : byte
{
    LowTide = 0, // Sandbars passable by Land + Hover
    HighTide = 1 // Flooded: Water + Hover (-45% speed & 3% HP/s on Land)
}

public enum MarqueTier : byte
{
    None = 0,
    Tier1_Harass = 1,     // 450 C, 360s, 18% expose (-20 Trust, +25 Grudge)
    Tier2_ConvoyRaid = 2, // 950 C, 480s, 26% expose (-32 Trust, +35 Grudge)
    Tier3_Blockade = 3    // 1800 C, 600s, 35% expose (-45 Trust, +50 Grudge)
}

public enum PendingNavalDispatchKind : byte
{
    None = 0,
    CorsairTributeDemand = 1, // DSP_23 (PHASE_15) -> card 115
    TidalFloodWarning = 2,    // DSP_24 (PHASE_15) -> card 116
    OffshoreSpireOpened = 3   // DSP_25 (PHASE_15) -> card 117
}

public struct PendingNavalDispatch
{
    public PendingNavalDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public float WorldX;
    public float WorldY;
}

public unsafe struct JetstreamBand
{
    public byte Active;
    public byte BandId;
    public byte WaypointCount;
    public float HalfWidthTiles;
    public fixed ushort WaypointX[12];
    public fixed ushort WaypointY[12];
}

public struct CorsairHavenState
{
    public byte Active;
    public byte Alive;
    public byte Tier;               // 1..4
    public byte SkyHaven;           // 1 = cloud island (Air/OverCliff)
    public byte FirstClearClaimed;  // Anti-farm 1-time blueprint grant
    public byte TeamId;             // Dynamic Corsair faction slot (typically 16..19)
    public ushort NemesisCommanderId;
    public float WorldX;
    public float WorldY;
    public float Hp;
    public float MaxHp;
    public uint PlunderPoolCrowns;
    public uint PlunderCapCrowns;
    public uint RespawnTicksLeft;
    public ushort MarqueTargetTeam; // 0xFFFF = none
    public ushort MarqueSponsorTeam;
    public MarqueTier MarqueTier;
    public ushort MarqueTicksLeft;
    public ushort RaidCooldownTicks;
}

public struct SeaMineSlot
{
    public byte Active;
    public byte TeamId;
    public ushort Alliance;
    public float WorldX;
    public float WorldY;
    public float TriggerRadiusPx;
    public float Damage;
}

public struct SonarBuoySlot
{
    public byte Active;
    public byte TeamId;
    public ushort Alliance;
    public float WorldX;
    public float WorldY;
    public float RevealRadiusPx;
    public float Hp;
    public float MaxHp;
}

public struct SalvageCrateSlot
{
    public byte Active;
    public byte ResourceKind;
    public float WorldX;
    public float WorldY;
    public float Amount;
    public ushort RemainingTicks;
}

public struct OffshoreSpireSlot
{
    public byte Active;
    public sbyte OwnerTeam;
    public float WorldX;
    public float WorldY;
    public float Hp;
    public float MaxHp;
    public float Shield;
    public float MaxShield;
    public float IncomeAccumSec;
}

public struct SubmarineStaminaState
{
    public byte Active;
    public byte IsRecharging;
    public ushort StaminaTicks; // Max 3600 (120s @ 30Hz); recharge 750 ticks (25s)
}

public struct PortSlotAnchor
{
    public ushort TileX;
    public ushort TileY;
    public byte IsSkyDock;
    public byte RegionId;
}

public struct BeachRampAnchor
{
    public ushort TileX;
    public ushort TileY;
    public byte RegionId;
}

public struct TopologyAuditResult
{
    public int TotalWaterTiles;
    public int LargestWaterComponent;
    public float ConnectedWaterRatio;
    public int IsolatedPondCountOver300;
    public int PortSlotCount;
    public int BeachRampCount;
    public int JetstreamCount;
    public int OffshoreSpireCount;
    public int TidalShoalTileCount;
    public bool Passed;
}

public readonly record struct MarqueSpec(
    MarqueTier Tier,
    ushort CostCrowns,
    ushort DurationTicks,
    byte ExposePercent,
    sbyte TrustPenalty,
    byte GrudgeGain);

public static class NavalCatalogs
{
    public static readonly MarqueSpec[] MarqueSpecs =
    {
        new(MarqueTier.None, 0, 0, 0, 0, 0),
        new(MarqueTier.Tier1_Harass,     450,  10800, 18, -20, 25),
        new(MarqueTier.Tier2_ConvoyRaid, 950,  14400, 26, -32, 35),
        new(MarqueTier.Tier3_Blockade,   1800, 18000, 35, -45, 50)
    };

    public static uint GetPlunderCapForTier(byte tier) => tier switch
    {
        1 => 800u,
        2 => 1600u,
        3 => 2800u,
        _ => 4200u
    };
}
