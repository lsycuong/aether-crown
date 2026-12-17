using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.Command;

public enum OfficerOriginId : byte
{
    None = 0,
    ORG_M01_InfantryShield = 1,
    ORG_M02_MarksmanArcher = 2,
    ORG_M03_CavalryOutrider = 3,
    ORG_M04_SiegeArtillery = 4,
    ORG_M05_ArcanistShaman = 5,
    ORG_M06_NavalCorsair = 6,
    ORG_C01_AgrarianForester = 7,
    ORG_C02_Forgemaster = 8,
    ORG_C03_QuartermasterChef = 9,
    ORG_C04_HealerApothecary = 10,
    ORG_C05_MinerSapper = 11,
    ORG_C06_BattleScavenger = 12
}

public enum OfficerEpithetId : byte
{
    None = 0,
    OFC_T01_GateWarden = 1,
    OFC_T02_ArmorBreaker = 2,
    OFC_T03_SkyHunter = 3,
    OFC_T04_VanguardSpear = 4,
    OFC_T05_RoadGuardian = 5,
    OFC_T06_FrostSurvivor = 6,
    OFC_T07_IronAnvil = 7,
    OFC_T08_LoyalShield = 8,
    OFC_T09_NightTurncoatBreaker = 9,
    OFC_T10_WallShatterer = 10,
    OFC_T11_DeepNavigator = 11,
    OFC_T12_FeastEnvoy = 12
}

public enum MentorTraitId : byte
{
    None = 0,
    MNT_01_DisciplinedMarch = 1,
    MNT_02_IronLogistics = 2,
    MNT_03_ShadowAmbush = 3,
    MNT_04_ArcaneConduit = 4,
    MNT_05_SiegeCalibrator = 5,
    MNT_06_CivicCaretaker = 6,
    MNT_07_SkyNavigator = 7,
    MNT_08_DragonWard = 8,
    MNT_09_TacticalExtractor = 9,
    MNT_10_SilverTongueEnvoy = 10
}

public enum OfficerSkillWId : byte
{
    None = 0,
    SKW_01_SyncShieldWall = 1,
    SKW_02_ReconFlare = 2,
    SKW_03_ConcussionSnare = 3,
    SKW_04_EmergencyRationsCrate = 4,
    SKW_05_MiniAegisDispel = 5,
    SKW_06_OrderedWithdrawOrder = 6
}

public enum OfficerKeepsakeId : byte
{
    None = 0,
    OKP_01_IronAnvilSeal = 1,
    OKP_02_WardenCrest = 2,
    OKP_03_ExpeditionCompass = 3,
    OKP_04_HeritageSeedPouch = 4
}

public enum ExpeditionId : byte
{
    None = 0,
    EXP_01_ProbeAncientVault = 1,
    EXP_02_TrackRareBeastNest = 2,
    EXP_03_ScoutAiCaravanRoutes = 3,
    EXP_04_ExploreExoticBiome = 4,
    EXP_05_FrontierGoodwillEnvoy = 5,
    EXP_06_LobbyCouncilVote = 6,
    EXP_07_RecruitRaceSpecialists = 7,
    EXP_08_NegotiateTruceDelay = 8,
    EXP_09_BurnHiveOutposts = 9,
    EXP_10_RescueDistantRefugees = 10,
    EXP_11_CutNemesisEscorts = 11,
    EXP_12_SalvageAncientBattlefield = 12,
    EXP_13_EscortWinterGranary = 13,
    EXP_14_GuardRuneforgeVein = 14,
    EXP_15_LocateLostCodexTablet = 15,
    EXP_16_EscortVelvetLedger = 16
}

public enum ExpeditionGroup : byte
{
    Recon = 0,
    Diplomacy = 1,
    Purge = 2,
    Guild = 3
}

public enum ExpeditionState : byte
{
    Empty = 0,
    MarchingOut = 1,
    OffMap = 2,
    AmbushActive = 3
}

public enum PendingAcademyDispatchKind : byte
{
    None = 0,
    FieldCommissionProposal = 1, // DSP_10
    DynastySuccessionPrompt = 2, // DSP_11
    MentorshipComplete = 3,      // DSP_49
    ExpeditionReturned = 4,      // DSP_50
    ExpeditionAmbushed = 5,      // DSP_51
    OfficerRetired = 6           // DSP_52
}

public struct PendingAcademyDispatch
{
    public PendingAcademyDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Per-team Academy, Mentorship &amp; Dynasty state (PHASE_23 §7, fixed 0-alloc).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct TeamAcademyDynastyState
{
    public int AcademyBuildingSlot;         // -1 if not built
    public float AcademyX;
    public float AcademyY;
    public ushort LastCommissionTickHi;
    public byte ActiveFieldOfficerCount;    // Hard cap: 8 Player / 6 AI
    public byte ElderCount;                 // Max 5 (+2% prod/train each -> +10% cap)
    public uint AcademyXpBank;              // 50% XP refunded from retired officers
    public uint LastShardExpCycleDay;       // Watchlist #1: EXP_12 max 1 per 10 days
    public uint LastEggPityExpCycleDay;     // Watchlist #1: EXP_02 EggPity max 1 per 10 days
    public fixed byte Mentors[2];           // CommanderId (0xFF = empty)
    public fixed byte Proteges[2];          // CommanderId (0xFF = empty)
    public fixed ushort MentorTicksLeft[2]; // 18,000 ticks (10m @ 30Hz)
    public fixed byte OfferedExpIds[6];     // 6 rotating EXP_01..16 offers every 5 game days
    public uint LastBoardRefreshTick;
    public ushort DismissLockoutTicks;      // 300s (9000 ticks) lockout after voluntary dismiss
    public byte PendingCommissionSlot;
    public byte PendingCommissionOrigin;
    public uint PendingCommissionTicksLeft;
}

/// <summary>
/// Global fixed-capacity Expedition slot (16 slots, 0-alloc in 30Hz SimWorld.Step, PHASE_23 §7).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct ExpeditionSlot
{
    public ExpeditionState State;
    public byte OwnerTeamId;
    public ExpeditionId MissionId;
    public byte CommanderId;
    public ushort TargetId;
    public ushort EscortSupply;
    public fixed ushort EscortUnitSlots[12];
    public fixed uint EscortUnitGens[12];
    public byte EscortUnitCount;
    public uint MissionSeed;
    public uint RemainingTicks;
    public ushort ExitTimeoutTicks; // 600 ticks (20s) fallback if walled in
    public ushort AmbushGraceTicks; // 7200 ticks (240s) for DSP_51 rescue
    public float SuccessChance;
    public float AnchorX;
    public float AnchorY;
}
