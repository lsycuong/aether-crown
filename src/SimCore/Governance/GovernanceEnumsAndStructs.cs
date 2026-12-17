using System;

namespace AetherCrown.SimCore.Governance;

public enum LawBranch : byte
{
    Martial = 0,
    HarvestTrade = 1,
    FaithArcana = 2,
    JusticeRace = 3
}

public enum LawExclGroup : byte
{
    None = 0,
    G_CONS = 1,
    G_MART = 2,
    G_IND = 3,
    G_TAX = 4,
    G_TRADE = 5,
    G_FAITH = 6,
    G_HEALTH = 7,
    G_ARCANA = 8,
    G_JUST = 9,
    G_RACE = 10
}

public enum RealmArchetype : byte
{
    IronMarshalcy = 0,
    FestiveCommonwealth = 1,
    SanctumTheocracy = 2,
    RogueSovereign = 3
}

public enum TribunalCaseId : byte
{
    None = 0,
    TRB_01_FamineDeputy = 1,
    TRB_02_CapturedCommander = 2,
    TRB_03_FestivalSpy = 3,
    TRB_04_DwarfVsSanctuary = 4,
    TRB_05_ExposedMarque = 5,
    TRB_06_LostConvoyOrTown = 6,
    TRB_07_MartialStrike = 7,
    TRB_08_DeforestationHeat = 8,
    TRB_09_WinterHoarder = 9,
    TRB_10_ForbiddenArcana = 10
}

public enum CouncilResolutionId : byte
{
    None = 0,
    CNC_01_BanCataclysm = 1,
    CNC_02_WyrmBounty = 2,
    CNC_03_HegemonSanctions = 3,
    CNC_04_ForestProtection = 4,
    CNC_05_CorsairSecurity = 5,
    CNC_06_WinterReliefFund = 6,
    CNC_07_HeavyArmsQuota = 7,
    CNC_08_CrisisMobilization = 8
}

public enum CouncilVoteChoice : byte
{
    None = 0,
    Yes = 1,
    No = 2,
    Abstain = 3
}

public enum PendingGovernanceDispatchKind : byte
{
    None = 0,
    TribunalOpened = 1,       // DSP_12 (240s)
    CouncilVoteOpened = 2,    // DSP_13 (240s)
    LawTransitionShock = 3,   // DSP_26 (180s)
    RogueHegemonDeclared = 4  // DSP_27 (30s)
}

public struct PendingGovernanceDispatch
{
    public PendingGovernanceDispatchKind Kind;
    public byte TeamId;
    public short TargetId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

public readonly record struct LawSpec(
    byte Bit,
    string Code,
    string Name,
    LawBranch Branch,
    LawExclGroup ExclGroup,
    byte MinEra,
    byte InfluenceCost,
    byte UpkeepCrownsPerMin,
    byte UpkeepAetherPerMin,
    string Summary);

public readonly record struct TribunalSpec(
    TribunalCaseId Id,
    string Code,
    string Title,
    string OptALabel,
    string OptBLabel,
    string OptCLabel,
    byte DefaultChoice);

public readonly record struct CouncilResolutionSpec(
    CouncilResolutionId Id,
    string Code,
    string Title,
    string Summary);

public struct CachedLawMultipliers
{
    public float FoodTaxMult;
    public float BuildSpeedMult;
    public float TrainSpeedMult;
    public float FaithRateMult;
    public float TradeProfitMult;
    public float MilitaryUpkeepMult;
    public float SpyDefenseBonus;
    public float EcoHeatMult;
    public float RaceHarmonyPerMin;
    public float HatchSpeedMult;
    public float MiracleCostMult;
    public sbyte MoodBias;
    public sbyte LoyaltyBias;
    public byte SuppressRevolt;
    public byte MilitiaOnSiegeCount;
}

public struct ActiveTribunalState
{
    public TribunalCaseId CaseId;
    public uint TribunalUid;
    public byte TargetTeamId;
    public short TargetCommanderId;
    public short TargetSettlementId;
    public ushort GraceTicksLeft;
    public ushort GlobalCdTicks;
    public byte DefaultChoice; // 0=A, 1=B, 2=C
}

public struct TeamLawState
{
    public uint ActiveLawFlags;        // Bit 0..19 for LAW_01..20
    public ushort BranchCd0;           // 9000 ticks (300s)
    public ushort BranchCd1;
    public ushort BranchCd2;
    public ushort BranchCd3;
    public ushort Shock0;              // 5400 ticks (180s)
    public ushort Shock1;
    public ushort Shock2;
    public ushort Shock3;
    public ushort RampUpTicks;         // 0..1800 ticks (60s)
    public byte RoyalInfluence;        // 0..200 (starts 25)
    public RealmArchetype Archetype;
    public ushort RogueTicksLeft;      // 0 = lawful, >0 = Rogue Hegemon (18000 = 600s)
    public float InfluenceAccum;
    public ushort TribunalVerdictsA;
    public ushort TribunalVerdictsB;
    public ushort TribunalVerdictsC;
    public ushort HighHappinessTicks;
    public ActiveTribunalState Tribunal;
    public CachedLawMultipliers Multipliers;

    public readonly ushort GetBranchCd(LawBranch b) => b switch
    {
        LawBranch.Martial => BranchCd0,
        LawBranch.HarvestTrade => BranchCd1,
        LawBranch.FaithArcana => BranchCd2,
        _ => BranchCd3
    };

    public void SetBranchCd(LawBranch b, ushort ticks)
    {
        switch (b)
        {
            case LawBranch.Martial: BranchCd0 = ticks; break;
            case LawBranch.HarvestTrade: BranchCd1 = ticks; break;
            case LawBranch.FaithArcana: BranchCd2 = ticks; break;
            default: BranchCd3 = ticks; break;
        }
    }

    public readonly ushort GetShock(LawBranch b) => b switch
    {
        LawBranch.Martial => Shock0,
        LawBranch.HarvestTrade => Shock1,
        LawBranch.FaithArcana => Shock2,
        _ => Shock3
    };

    public void SetShock(LawBranch b, ushort ticks)
    {
        switch (b)
        {
            case LawBranch.Martial: Shock0 = ticks; break;
            case LawBranch.HarvestTrade: Shock1 = ticks; break;
            case LawBranch.FaithArcana: Shock2 = ticks; break;
            default: Shock3 = ticks; break;
        }
    }
}

public struct CouncilState
{
    public byte IsActive;                // 1 when >= 3 living kingdoms & Era >= 2 (or t >= 15m)
    public byte HostFactionId;
    public ushort ActiveResolutionMask;  // Bit 0..7 for CNC_01..08
    public CouncilResolutionId PendingProposal;
    public byte TargetFactionId;         // Target for CNC_03 sanctions etc.
    public ushort CycleTicksLeft;        // 18000 ticks (600s)
    public ushort VoteTicksLeft;         // 7200 ticks (240s)
    public CouncilResolutionId LastResolvedId;
    public byte LastPassed;
}
