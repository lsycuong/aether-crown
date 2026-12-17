using System;

namespace AetherCrown.SimCore.Command;

public enum CommanderArchetype : byte
{
    Vaelen = 0,       // RunicBastion (Human Paladin Steam-Knight)
    Lyra = 1,         // ArcanePalanquin (Sylvan Elf Archmage)
    Mira = 2,         // SteamSiege (Iron Dwarf Siege Engineer)
    FieldOfficer = 3  // Promoted Lv5 Soldier or Master Lv3 Citizen
}

public enum CommanderRace : byte
{
    Human = 0,
    SylvanElf = 1,
    IronDwarf = 2,
    Orc = 3,
    Dragonblood = 4
}

public enum CommanderRoleMode : byte
{
    Field = 0,
    Governor = 1,
    Marshal = 2,
    Wounded = 3,
    OnStrike = 4,
    Expedition = 5,
    ElderCounselor = 6
}

public enum StandingOrderStance : byte
{
    IronBastion = 0,
    SectorSweep = 1,
    ConvoyShield = 2,
    MutualAid = 3
}

[Flags]
public enum StandingOrderFlags : byte
{
    None = 0,
    AutoUpkeep = 1 << 0,
    CivicCare = 1 << 1,
    FormationSync = 1 << 2
}

/// <summary>
/// 3-tier command lock hierarchy: ManualLock > SquadCaptain > GrandMarshal.
/// Manual player orders set ManualLock; Shift+G clears it back to Captain/Marshal.
/// </summary>
[Flags]
public enum ControlLockFlags : uint
{
    None = 0,
    ManualLock = 1u << 0,
    CaptainControlled = 1u << 1,
    MarshalControlled = 1u << 2
}

public enum RoyalCabinetRole : byte
{
    GrandMarshal = 0,
    HighTreasurer = 1,
    HarvestMinister = 2,
    HighPriest = 3
}

public enum CommandTier : byte
{
    Cabinet = 0,
    Governor = 1,
    Marshal = 2,
    Captain = 3,
    Foreman = 4
}

public enum CommanderSkillSlot : byte
{
    SkillQ = 0,
    SkillW = 1,
    SkillE = 2
}

public enum PendingCommandDispatchKind : byte
{
    None = 0,
    OfficerPromoted = 1,
    CommanderWounded = 2,
    GovernorCareTriggered = 3,
    ManualLockReleased = 4
}

public struct PendingCommandDispatch
{
    public PendingCommandDispatchKind Kind;
    public short CommanderId;
    public short TargetId;
    public float WorldX;
    public float WorldY;
}

public struct CorpsSlot
{
    public byte Active;
    public byte TeamId;
    public short CommanderId;
    public ushort SupplyUsed;
    public ushort SupplyCap;
    public float Morale;          // 0..100 (80+=Inspired, 35..79=Steady, 15..34=Shaken, <15=Routed)
    public float RetreatTimerSec; // >0 while Ordered Retreat / Routed
    public StandingOrderStance StandingStance;
    public StandingOrderFlags AutoToggles;
    public float PatrolX;
    public float PatrolY;
    public float PatrolRadius;
}

public struct CommanderSlot
{
    public byte Active;
    public byte TeamId;
    public CommanderArchetype Archetype;
    public CommanderRace Race;
    public CommanderRoleMode RoleMode;
    public CommandTier Tier;
    public byte IsFieldOfficer; // 1 = Lv20 cap, 4 gear slots, no E ultimate
    public byte Level;          // 1..30 (or 1..20 for FieldOfficer)
    public byte StarRank;       // 1..5
    public byte Dir5;           // 0=N, 1=NE, 2=E, 3=SE, 4=S
    public byte FlipX;          // 1 when facing NW/W/SW
    public byte AnimFrame;      // 0..3
    public byte SkillCastAnimTicks;
    public short UnitSlot;
    public uint UnitGen;
    public short AssignedSettlementId; // -1 = none
    public short CorpsId;              // -1 = none
    public StandingOrderStance PrimaryStance;
    public StandingOrderFlags AutoToggles;
    public float PosX;
    public float PosY;
    public float Hp;
    public float MaxHp;
    public float Xp;
    public float Energy;        // 0..100
    public float Loyalty;       // 0..100
    public float WoundedTimerSec;
    public float SkillQCdSec;
    public float SkillWCdSec;
    public float SkillECdSec;
    public float AttackCdSec;
    public float AnimTimerSec;
    public float BudgetCapRatio;
    public float PatrolX;
    public float PatrolY;
    public float PatrolRadius;
    public uint SkillTreeBits;
    public uint TraitMask;
    public byte OriginKind;     // 0=Hero, 1=FieldLv5, 2=CivicArtisan
    public byte WeaponVisualId; // ForgeWeaponVisual (0=Default..6=IronboundShield)
    public byte ArmorVisualId;  // ForgeArmorVisual (0=Default..5=SolHaloCrest)
    public byte MountSpeciesId; // 0=None, 1..15 = BeastSpeciesId + 1
    public byte GenerationNumber; // Dynasty generation (I, II, III...)
    public byte AgeYears;       // Biological age for Dynasty succession
    public byte ElderCounselorCount; // Retired elders (+2% prod/train each, max +10%)
    public OfficerOriginId AcademyOriginId;
    public OfficerEpithetId EpithetId;
    public MentorTraitId LearnedMentorTrait;
    public OfficerSkillWId LearnedSkillW;
    public short MentorCommanderId; // -1 = none
    public byte IsElderRetired;
    public byte SuccessionDeferTicks;
    public ushort SuccessionPendingTicksLeft;
    public ushort DynastyNodeId;
    public uint PortraitSeed;
    public float AgeTickAcc;
    public float RetrainCooldownSec;
}
