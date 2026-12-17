using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.Trade;

public enum CommodityKind : byte
{
    Rations = 0,
    HerbOre = 1,
    Aether = 2,
    Exotic = 3
}

public enum ExoticBiomeItemId : byte
{
    None = 0,
    EXO_01_HoneyBreadAle = 1,
    EXO_02_CokeSteelWhetstone = 2,
    EXO_03_SwampAntitoxinOil = 3,
    EXO_04_BaySaltfishAether = 4,
    EXO_05_FrostberryWine = 5,
    EXO_06_EmberSpiceOil = 6,
    EXO_07_SporeNectarSilk = 7,
    EXO_08_RefinedObsidianShard = 8
}

public enum RefinedGoodId : byte
{
    None = 0,
    REF_01_RoyalTravelRations = 1,
    REF_02_PressedMithrilIngots = 2,
    REF_03_StabilizedAetherFlasks = 3,
    REF_04_GrandBanquetKegs = 4
}

public enum TradeGuildId : byte
{
    RuneforgeSyndicate = 0,
    GoldenGranary = 1,
    VelvetLedger = 2
}

public enum TradeContractId : byte
{
    None = 0,
    TGC_01_RuneforgeAlloyWalls = 1,
    TGC_02_RuneforgeAetherFront = 2,
    TGC_03_RuneforgeMithrilKhazDar = 3,
    TGC_04_RuneforgeRestoreRail = 4,
    TGC_05_GranaryWinterRations = 5,
    TGC_06_GranaryPlagueHerbs = 6,
    TGC_07_GranaryUnityExotics = 7,
    TGC_08_GranaryStormEscort = 8,
    TGC_09_VelvetSmuggleAether = 9,
    TGC_10_VelvetObsidianHaven = 10,
    TGC_11_VelvetSinkDumping = 11,
    TGC_12_VelvetBanquetAdmiral = 12
}

public enum EconomicWarfareActionKind : byte
{
    MarketCornering = 0,
    MarketDumping = 1,
    TradeBlockade = 2,
    LendLeaseProxy = 3
}

[Flags]
public enum RegionMarketStatusFlags : byte
{
    None = 0,
    WinterSpike = 1 << 0,
    PlagueSpike = 1 << 1,
    Blockaded = 1 << 2,
    PriceCapLAW10 = 1 << 3,
    UnderSiege = 1 << 4,
    Dumped = 1 << 5
}

public enum PendingTradeDispatchKind : byte
{
    None = 0,
    PriceSpike = 1,       // DSP_46 (card 137)
    CaravanBlockaded = 2, // DSP_47 (card 138)
    ContractExpiring = 3  // DSP_48 (card 139)
}

public struct PendingTradeDispatch
{
    public PendingTradeDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// 32 Regions x 4 Commodities = 128 fixed slots (PHASE_22 §6, 0-alloc).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct RegionCommoditySlot
{
    public float CurrentPrice;
    public float SlippageBuffer;
    public float RecentDemand;
    public float RecentSupply;
    public RegionMarketStatusFlags StatusFlags;
    public byte ExoticItemId;
    public ushort ControllingTeam;
    public ushort BlockadeTicksLeft;
    public ushort DumpingTicksLeft;
    public ushort CorneringTicksLeft;
    public float RegionalStock;
    public sbyte PriceDeltaPct; // Cached % diff vs BasePrice for F4 Macro Map arrows
}

public unsafe struct TeamTradeGuildState
{
    public fixed ushort GuildStanding[3];
    public fixed byte GuildRank[3];
    public ushort WeeklyShardEarnedFromTrade; // Hard cap <= 120 / week (Watchlist #1)
    public ushort ReliefConvoyCdTicks;
    public fixed byte ActiveContractIds[2];
    public fixed uint ContractDeadlines[2];
    public fixed ushort ContractProgress[2];
    public fixed short ContractDestSettlements[2];
    public ushort CorneringCdTicks;
    public ushort DumpingCdTicks;
    public ushort LendLeaseCdTicks;
    public ushort RareBeastEggCdDays;
}

public struct CommercialTradeRouteSlot
{
    public byte Active;
    public byte OwnerTeam;
    public short SourceSettlementId;
    public short DestSettlementId;
    public CommodityKind Commodity;
    public ExoticBiomeItemId ExoticId;
    public RefinedGoodId RefinedId;
    public byte Flags; // Bit0: Smuggling, Bit1: LendLease, Bit2: SkySkiff, Bit3: Suspended
    public float Progress01;
    public float CargoUnits;
    public float BuyPrice;
    public float WorldX;
    public float WorldY;
    public ushort TripsCompleted;
    public int TotalNetProfitCrowns;
}
