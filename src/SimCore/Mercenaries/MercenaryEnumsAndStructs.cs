using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.Mercenaries;

public enum GuildRank : byte
{
    E = 0,
    D = 1,
    C = 2,
    B = 3,
    A = 4,
    S = 5
}

public enum MercMissionType : byte
{
    Escort = 0,
    Raid = 1,
    DefendZone = 2,
    Assassinate = 3
}

public enum MercContractId : byte
{
    None = 0,
    CTR_01_ReliefBorderVillage = 1,
    CTR_02_BreakCitadelSiege = 2,
    CTR_03_EscortTradeCaravan = 3,
    CTR_04_WinterSkyRelief = 4,
    CTR_05_BurnEnemyDepot = 5,
    CTR_06_SeizeOffshoreSpire = 6,
    CTR_07_HuntAlphaPack = 7,
    CTR_08_HuntBloodDrakeAlpha = 8,
    CTR_09_AssassinateCommander = 9,
    CTR_10_ExecuteTier5Nemesis = 10
}

public enum NemesisLifecycleState : byte
{
    Empty = 0,
    Active = 1,
    Recovering = 2,
    KneelingDuel = 3,
    Dead = 4,
    RebelOrCorsair = 5
}

public enum PendingMercDispatchKind : byte
{
    None = 0,
    CounterBidAlert = 1, // DSP_32 (card 132)
    ContractStatus = 2,  // DSP_33 (card 133)
    NemesisReturn = 3,   // DSP_34 (card 134)
    NewBounty = 4,       // DSP_35 (card 135)
    ExecuteWindow = 5    // DSP_36 (card 136)
}

public struct PendingMercDispatch
{
    public PendingMercDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Fixed-pool Nemesis profile (48 slots x 64 bytes, 0-alloc in 30Hz SimWorld.Step, PHASE_18 §5).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NemesisProfileState
{
    public ushort NemesisUid;
    public ushort CommanderId;         // CommanderStore id, or MonsterAlphaId if IsAlpha != 0
    public ushort OwnerFactionId;      // Faction id; updated on OnKingdomCollapsed (Watchlist #8)
    public byte RaceAndTier;           // High 4b: RaceId (0..4), Low 4b: Tier (1..5)
    public NemesisLifecycleState State;
    public byte VendettaTargetTeam;
    public byte BountyRewardedMask;    // Bit 0..4 prevents farming same Tier (Watchlist #1)
    public byte IsAlpha;
    public byte CounterRuneCount;
    public uint ScarMask;              // Bit 0..15 for SCR_01..16
    public ushort CounterRunePacked;   // 2 x 8-bit CounterRuneDmgChannel+1
    public ushort RecoveryTicksLeft;   // 7200..10800 ticks (240..360s) or 360 ticks (12s) KneelingDuel
    public fixed ushort DmgTakenByType[8];
    public uint BountyCrowns;
    public int UnitSlot;
    public uint UnitGen;
    public float LastX;
    public float LastY;

    public readonly byte RaceId => (byte)(RaceAndTier >> 4);
    public readonly byte Tier => (byte)Math.Clamp(RaceAndTier & 0x0F, 1, 5);
    public void SetRaceAndTier(byte race, byte tier) => RaceAndTier = (byte)(((race & 0x0F) << 4) | (Math.Clamp((int)tier, 1, 5) & 0x0F));
}

/// <summary>
/// Active hired mercenary company slot (PHASE_18 §5, 0-alloc).
/// </summary>
public struct HiredMercenarySlot
{
    public byte Active;
    public byte CompanyCatalogId;      // 1..10 for MC_01..10, or 255 for Async Snapshot
    public ulong CompanyUid;
    public ushort HiredByTeamId;
    public ushort RivalBidderTeamId;   // 0xFFFF = none
    public MercMissionType MissionType;
    public byte Flags;                 // Bit0: IsAsyncPinned, Bit1: ExtendedOnce, Bit2: BidLocked
    public ushort TargetSectorId;
    public ushort ContractTicksLeft;   // 14,400 ticks (480s @ 30Hz)
    public ushort CounterBidTicksLeft; // 2,700 ticks (90s Grace Timer)
    public ushort HireCostCrowns;
    public ushort UpkeepCrownsPerMin;
    public ushort UpkeepUnpaidTicks;
    public uint TacticalTagMask;
    public byte SupplyUsed;
    public float AnchorX;
    public float AnchorY;
    public int LeadUnitSlot;
    public uint LeadUnitGen;
}

public struct GuildContractSlot
{
    public byte Active;
    public MercContractId ContractId;
    public byte RegionId;
    public ushort TargetId;
    public ushort TicksLeft;
    public ushort Progress;
    public ushort Goal;
}

public struct BountyBoardEntry
{
    public byte Active;
    public byte EntryKind;   // 0=Nemesis, 1=Alpha, 2=Corsair, 3=Outlaw, 4=ReverseBounty
    public ushort TargetUid; // NemesisUid or TeamId
    public byte Tier;
    public uint RewardCrowns;
    public float WorldX;
    public float WorldY;
}
