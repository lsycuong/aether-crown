using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.Progression;

public enum GauntletNodeKind : byte
{
    Skirmish = 0,
    ConvoyAmbush = 1,
    QuickVault = 2,
    EliteDuel = 3,
    FieldInn = 4,
    VelvetCaravan = 5,
    ActBoss = 6
}

public enum GauntletMutatorId : byte
{
    None = 0,
    RM_01_EchoQ = 1,
    RM_02_BloodEnergy = 2,
    RM_03_AegisBreakW = 3,
    RM_04_UltimateStorm = 4,
    RM_05_PhantomKnights = 5,
    RM_06_UndyingHalo = 6,
    RM_07_MarchDrum = 7,
    RM_08_PierceCommand = 8,
    RM_09_FireSpiritDetonate = 9,
    RM_10_StonePlating = 10,
    RM_11_RicochetBolts = 11,
    RM_12_BloodFrenzy = 12,
    RM_13_DragonBreathResonance = 13,
    RM_14_VeteranMaster = 14,
    RM_15_LinkedAegis = 15,
    RM_16_WingBreakerArrows = 16,
    RM_17_MiracleHearth = 17,
    RM_18_AutoScrapRecycler = 18,
    RM_19_TitanJetThrusters = 19,
    RM_20_OverclockedDeckForge = 20,
    RM_21_FieldSkyCarrier = 21,
    RM_22_CheerfulAleCask = 22,
    RM_23_VelvetPrivilege = 23,
    RM_24_AetherVeinSurge = 24,
    RM_25_BloodBattleMeteor = 25,
    RM_26_HealingFireworks = 26,
    RM_27_WetStormConductive = 27,
    RM_28_FrostShatterResonance = 28,
    RM_29_GravitySingularity = 29,
    RM_30_EmpMartyrObelisk = 30,
    RM_31_PureArcaneFurnace = 31,
    RM_32_CompressedTimePact = 32
}

public enum ChronicleEventCode : ushort
{
    None = 0,
    CHR_01_VillageFounded = 1,
    CHR_02_FirstChibiBirth = 2,
    CHR_03_EraAscended = 3,
    CHR_04_HarshWinterFamine = 4,
    CHR_05_GrandSquareFestival = 5,
    CHR_06_ElderHeritageTomb = 6,
    CHR_07_EnclaveOpened = 7,
    CHR_08_RoyalEdictSigned = 8,
    CHR_09_HistoricTribunalVerdict = 9,
    CHR_10_KingdomRegimeFormed = 10,
    CHR_11_MultiracialHarmonyPeak = 11,
    CHR_12_MassStrikeOrRevolt = 12,
    CHR_13_RagsToRichesOfficer = 13,
    CHR_14_DynastySuccession = 14,
    CHR_15_MasterSmithForgedRelic = 15,
    CHR_16_MentorshipBonded = 16,
    CHR_17_AncientDragonHatched = 17,
    CHR_18_OfficerTurnedNemesis = 18,
    CHR_19_EnemyCitadelFallen = 19,
    CHR_20_MonumentConsecrated = 20,
    CHR_21_WorldBossSlain = 21,
    CHR_22_FirstTitanLaunched = 22,
    CHR_23_EndgameCrisisEvent = 23,
    CHR_24_CampaignConcluded = 24
}

public enum DynastyNodeKind : byte
{
    Commander = 0,
    RagsOfficer = 1,
    CivicLegend = 2
}

public enum MonumentTypeId : byte
{
    None = 0,
    MON_01_DragonFossil = 1,
    MON_02_TitanCore = 2,
    MON_03_WarObelisk = 3,
    MON_04_ImperialStatue = 4,
    MON_05_WardenShrine = 5,
    MON_06_VoidPillar = 6
}

public enum PendingProgressionDispatchKind : byte
{
    None = 0,
    MonumentConsecrated = 1,   // DSP_40
    MonumentPilgrimEvent = 2,  // DSP_41
    GauntletMetaUnlocked = 3   // DSP_42
}

public struct PendingProgressionDispatch
{
    public PendingProgressionDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Isolated Roguelite Aether Gauntlet run state (PHASE_20 §6, Watchlist #1 firewall).
/// Zero connection to Campaign Inventory/Crowns/Tokens/Cores.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RogueliteRunState
{
    public ulong RunSeed;
    public byte IsActive;
    public byte IsWeeklySeed;
    public byte Completed;
    public byte Defeated;
    public byte HeatLevel;               // 1..10
    public byte ActIndex;                // 0..4 (Act I..V)
    public byte NodeIndex;               // 0..3 within Act
    public byte FactionId;               // 0..3
    public byte TitanId;                 // 0=Strider, 1=Rail, 2=Sky
    public byte GenerateGauntletRailLoop;// Watchlist #5: auto rail loop for titan_rail
    public byte NextNodeHungryDebuff;    // 1 when Rations exhausted after node
    public byte FreeReinforceSupply;     // 8..12 anti-softlock allowance
    public ushort TitanHpPctX100;        // 2500..10000 (25% min floor after win)
    public ushort Gold;
    public ushort Scrap;
    public ushort Rations;
    public byte SupplyCap;               // 32 -> 64 (+8/Act)
    public byte MutatorCount;            // <= 8
    public fixed byte MutatorIds[8];     // High bit 0x80 = Upgraded+
    public fixed byte DeckModuleIds[12];
    public fixed ushort CarryUnitTypeIds[16];
    public fixed byte CarryUnitCounts[16];
    public fixed byte CarryUnitVetLevels[16];
    public byte MutatorKillCounter;
    public byte ActiveSummonsCount;      // Capped <= 4
    public ushort ElapsedMinutes;
    public uint FinalScore;
}

/// <summary>
/// Zero-alloc 16-byte Chronicle event record (512 ring buffer = 8 KB).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct ChronicleEntry
{
    public uint TickStamp;
    public ushort EventCode; // ChronicleEventCode
    public ushort ActorId0;
    public ushort ActorId1;
    public short TileX;
    public short TileY;
    public int NumericArg;
}

/// <summary>
/// Zero-alloc 32-byte Dynasty genealogy node (256 pool = 8 KB, Watchlist #12/#13).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct DynastyNode
{
    public ushort NodeId;
    public ushort ParentNodeId;
    public ushort CommanderOrJobId;
    public byte Generation;
    public byte RaceId;
    public byte Stars;
    public DynastyNodeKind NodeKind;
    public ushort BirthDay;
    public ushort RetireOrDeathDay;
    public ushort BattlesWon;
    public ushort HeirloomsPassed;
    public uint PortraitSeed;
    public uint NameHashOrToken;
    public uint RenownScore;
}

/// <summary>
/// Zero-alloc 32-byte Battlefield Monument record (max 24 per continent, Watchlist #3).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct MonumentRecord
{
    public ushort MonumentId;
    public MonumentTypeId TypeId;
    public byte OwnerFactionId;
    public byte NonBlockingDecal; // 1 if placed as walkable engraved slab
    public byte PilgrimEventKind; // 0=None, 1=Pilgrims, 2=Graverobbers
    public short TileX;
    public short TileY;
    public uint CreatedTick;
    public uint NextPilgrimEventTick;
    public ushort BattleScore;
    public ushort CasualtySupply;
    public uint ChronicleEntryIdx;
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct DailyStatSample
{
    public ushort DayIndex;
    public ushort SectorCount;
    public uint TotalPop;
    public int CrownsPerMin;
    public ushort SupplyCount;
    public byte HappinessAvg;
    public byte Reserved;
}
