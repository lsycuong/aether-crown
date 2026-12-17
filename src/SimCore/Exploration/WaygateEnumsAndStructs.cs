using System;

namespace AetherCrown.SimCore.Exploration;

public enum WaygateTier : byte
{
    AncientT1 = 1,
    CitadelT2 = 2,
    AstralT3 = 3,
    BeaconT4 = 4
}

[Flags]
public enum WaygateFlags : byte
{
    None = 0,
    Active = 1 << 0,
    DormantNoFuel = 1 << 1,
    Channeling = 1 << 2,
    Sealed = 1 << 3,
    CataclysmLock = 1 << 4
}

public enum CodexSetId : byte
{
    Cod01SeedsAndHearths = 0,
    Cod02IronAndSteam = 1,
    Cod03DeepwoodSpores = 2,
    Cod04StormVoyages = 3,
    Cod05PrismTime = 4,
    Cod06DragonApocalypse = 5
}

public enum WorldSecretId : byte
{
    Sec01SunkenLakeSanctum = 1,
    Sec02HeartForge = 2,
    Sec03MireAirship = 3,
    Sec04TidalBellIsland = 4,
    Sec05FrozenCavalry = 5,
    Sec06EclipseOasis = 6,
    Sec07SingingMushroom = 7,
    Sec08BloodEclipseGate = 8,
    Sec09HauntedRailStation = 9,
    Sec10HallOfPantheon = 10
}

public enum PendingWaygateDispatchKind : byte
{
    None = 0,
    WaygateSurge = 1,    // DSP_18
    CodexSetComplete = 2,// DSP_43
    WaygateDormant = 3,  // DSP_44
    SecretSolved = 4     // DSP_45
}

public struct PendingWaygateDispatch
{
    public PendingWaygateDispatchKind Kind;
    public byte TeamId;
    public ushort TargetId;
    public float WorldX;
    public float WorldY;
}

public unsafe struct WaygateNode
{
    public byte ActiveSlot;
    public ushort GateId;
    public short TileX;
    public short TileY;
    public byte OwnerFactionId;      // 255 = neutral / uncaptured
    public WaygateTier Tier;
    public WaygateFlags StateFlags;
    public byte TargetGateIdx;       // 0..15
    public byte AlertEmitted;
    public float Hp;
    public float MaxHp;
    public float FuelBuffer;
    public uint CooldownExpireTick;
    public uint ChannelStartTick;
    public uint ChannelCompleteTick;
    public uint BeaconExpireTick;    // WG_BEACON_T4 12m lifetime
    public ushort PendingUnitCount;
    public fixed int PendingUnitIds[24];
}

public struct SealPillarNode
{
    public byte Active;
    public ushort PillarId;
    public short TileX;
    public short TileY;
    public byte OwnerFactionId;
    public float Hp;
    public float MaxHp;
    public uint CooldownExpireTick; // 45s (1350 ticks) active pulse CD
    public uint NemesisLockUntilTick;
}

public struct CodexMonolithOrDiorama
{
    public byte Active;
    public ushort NodeId;
    public short TileX;
    public short TileY;
    public byte BiomeId;
    public byte SetIndex;      // 0..5 (COD_01..06)
    public byte FragmentBit;   // 0..23
    public byte IsDiorama;     // 1 = DIO_01..08, 0 = Codex Monolith
    public byte DioramaId;     // 1..8
}

public struct SanctumSecretNode
{
    public byte Active;
    public ushort SanctumId;
    public WorldSecretId SecretId;
    public short TileX;
    public short TileY;
    public byte BiomeId;
    public byte RingTier;
    public byte Solved;
    public byte SolvedByTeam;
}

public struct CodexAndSecretState
{
    public uint CodexFragmentMask;   // Bits 0..23 (6 sets x 4 fragments)
    public byte CompletedSetsMask;   // Bits 0..5 (COD_01..06)
    public byte SanctumRevealedMask; // Bits 0..2 (3 active secrets on map)
    public byte SecretSolvedMask;    // Bits 0..2
    public byte ArtifactsMask;       // Bits 0..7 (ART_01..08)
    public byte HasInfiniteWheelRune;// R_SEC01
    public ushort ScanProgressTicks; // 150 ticks (5.0s)
    public short ScanningNodeIdx;    // -1 if none
}
