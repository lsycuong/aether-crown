using System;

namespace AetherCrown.SimCore;

[Flags]
public enum UnitFlags : uint
{
    None = 0,
    Active = 1 << 0,
    Dead = 1 << 1,
    Building = 1 << 2,
    Selected = 1 << 3,
    Moving = 1 << 4,
    AttackMove = 1 << 5,
    Patrol = 1 << 6,
    Holding = 1 << 7,
    Air = 1 << 8,
    Builder = 1 << 9,
    Extractor = 1 << 10,
    UnderConstruction = 1 << 11,
    CarriedInTransport = 1 << 12,
    Experimental = 1 << 13,
    MoveSlidingMode = 1 << 14,
    MoveIgnoringBody = 1 << 15,
    PatrolReturning = 1 << 16,
    Reversing = 1 << 17,
    HasCustomSlidingDir = 1 << 18,
    CannotMove = 1 << 19,
    AttachedToParent = 1 << 20,
    HasQueuedWaypoint = 1 << 21,
    Submerged = 1 << 22
}

public enum OrderType : byte
{
    None = 0,
    Move = 1,
    AttackMove = 2,
    Patrol = 3,
    HoldPosition = 4,
    Stop = 5,
    Build = 6,
    Repair = 7,
    Reclaim = 8,
    LoadCargo = 9,
    AttackTarget = 10,
    Guard = 11
}

public enum ArmorClass : byte
{
    Light = 0,
    Medium = 1,
    Heavy = 2,
    Fortified = 3,
    Aegis = 4
}

public enum DamageType : byte
{
    Kinetic = 0,
    Pierce = 1,
    Siege = 2,
    Arcane = 3,
    SkyPiercer = 4
}

[Flags]
public enum UnitStatusFlags : byte
{
    None = 0,
    Burn = 1 << 0,
    Chill = 1 << 1,
    Shock = 1 << 2,
    Corrode = 1 << 3,
    Stagger = 1 << 4,
    Sanctified = 1 << 5
}

[Flags]
public enum TacticalTagMask : ushort
{
    None = 0,
    SwarmClear = 1 << 0,
    AntiArmor = 1 << 1,
    AntiAir = 1 << 2,
    Siege = 1 << 3,
    AntiShield = 1 << 4,
    Frontline = 1 << 5,
    Raider = 1 << 6,
    RangedBack = 1 << 7,
    Stealth = 1 << 8,
    Detector = 1 << 9,
    Transport = 1 << 10,
    Builder = 1 << 11,
    Support = 1 << 12,
    Amphibious = 1 << 13,
    OverCliff = 1 << 14,
    MythicCap = 1 << 15
}

public enum ComboKind : byte
{
    ShatterDetonation = 0,
    ConductiveArc = 1,
    InfernoTarIgnite = 2,
    AetherOverload = 3,
    AcidMeltdown = 4,
    ZeroScatterBarrage = 5,
    HighGroundVolley = 6,
    SanctifiedRally = 7,
    SteamVentFlash = 8,
    PrismRefraction = 9,
    TimberlineAmbush = 10,
    CraterDugIn = 11
}
