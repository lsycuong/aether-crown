using System;

namespace AetherCrown.AI;

public enum DiplomaticState : byte
{
    TotalWar = 0,
    Hostile = 1,
    Neutral = 2,
    TradePartner = 3,
    MilitaryAlliance = 4,
    Vassal = 5
}

[Flags]
public enum DiplomaticTreatyMask : ushort
{
    None = 0,
    NonAggression = 1 << 0,
    TradePact = 1 << 1,
    OpenBorders = 1 << 2,
    DefensivePact = 1 << 3,
    MilitaryAlliance = 1 << 4,
    ArcanePact = 1 << 5,
    Tribute = 1 << 6,
    VassalOf = 1 << 7,
    Truce = 1 << 8,
    CrusadeCompact = 1 << 9
}

public enum DiplomaticReasonKind : byte
{
    None = 0,
    ReliefAidSent = 1,
    TradePartners = 2,
    CommonFoe = 3,
    HighEcoHeat = 4,
    TreatyBroken = 5,
    ConvoyRaided = 6,
    SpyCaught = 7,
    BorderTension = 8,
    StrengthRespected = 9,
    WarDeclared = 10,
    PeaceSigned = 11,
    CoalitionThreat = 12
}

public struct DiplomaticReasonEntry
{
    public DiplomaticReasonKind Kind;
    public sbyte Delta;
}

public struct RelationPairState
{
    public bool Discovered;
    public sbyte Trust;          // -100..+100 (Trade / Trust axis)
    public byte ThreatAtoB;      // 0..100
    public byte ThreatBtoA;      // 0..100
    public byte GrudgeAtoB;      // 0..100
    public byte GrudgeBtoA;      // 0..100
    public DiplomaticState Status;
    public DiplomaticTreatyMask Treaties;
    public short WarScoreAtoB;   // -100..+100
    public byte WarExhaustionA;  // 0..100
    public byte WarExhaustionB;  // 0..100
    public ushort TruceTicksLeft;
    public sbyte VassalTeam;     // -1 = none
    public byte ReasonCount;
    public DiplomaticReasonEntry R0, R1, R2, R3, R4, R5;
}

public enum PendingDiploDispatchKind : byte
{
    None = 0,
    TradeOffer = 1,
    AllianceOffer = 2,
    ReliefRequest = 3,
    EcoUltimatum = 4,
    WinterRaidDemand = 5,
    PeaceOffer = 6,
    WarDeclared = 7,
    VassalOffer = 8,
    SpyCaught = 9
}

public struct PendingDiplomaticDispatch
{
    public PendingDiploDispatchKind Kind;
    public byte SourceTeamId;
    public byte TargetTeamId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}
