using System;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public enum SettlementTier : byte
{
    OutpostT0 = 0,
    HamletT1 = 1,
    MarketTownT2 = 2,
    CitadelT3 = 3
}

public enum SettlementProfession : byte
{
    GranaryStead = 0,
    FoundryHamlet = 1,
    ApothecaryVale = 2,
    CaravanBazaar = 3,
    AetherWellspring = 4,
    OutriderRanch = 5,
    ClockworkBorough = 6,
    VanguardCanton = 7
}

public enum CharterStance : byte
{
    Nurture = 0,
    Standard = 1,
    WarRequisition = 2
}

public enum SeasonKind : byte
{
    Spring = 0,
    Summer = 1,
    Autumn = 2,
    Winter = 3
}

public enum ColonyBuildingKind : byte
{
    SettlementHall = 0,
    Farm4Season = 1,
    Kitchen = 2,
    Tent = 3,
    DanceFloor = 4,
    HospitalSanctum = 5,
    Cemetery = 6,
    FlowerBush = 7,
    Hatchery = 8,
    BreedingPen = 9,
    GrandSanctum = 10,
    Wayshrine = 11,
    EnclaveHuman = 12,
    EnclaveElf = 13,
    EnclaveDwarf = 14,
    EnclaveOrc = 15,
    WardBanner = 16
}

public enum CitizenGender : byte
{
    Male = 0,
    Female = 1
}

public enum CitizenAgeGroup : byte
{
    Child = 0,
    Adult = 1,
    Elder = 2
}

public enum CitizenState : byte
{
    Idle = 0,
    Work = 1,
    Move = 2,
    Eat = 3,
    Rest = 4,
    Dance = 5,
    Heal = 6,
    PickFlower = 7,
    CarryFlower = 8,
    GiftFlower = 9,
    TentHeart = 10,
    ChildPlay = 11,
    Strike = 12,
    Flee = 13,
    FarmResource = 14,
    AutoHuntMonster = 15,
    Attack = 16
}

public enum CitizenDisease : byte
{
    None = 0,
    WinterCold = 1,
    SwampPoison = 2,
    CorpsePlague = 3,
    SiegeInjury = 4
}

/// <summary>
/// 6 balanced Career Groups for VisualCitizenSlot Potential[6] &amp; Age-12 Career Selection (PHASE_24 §2.3).
/// </summary>
public enum CitizenJobKind : byte
{
    None = 0,
    FarmerGatherer = 1,
    BlacksmithCrafter = 2,
    BuilderForester = 3,
    HealerMage = 4,
    MerchantCaravan = 5,
    MilitiaSoldier = 6
}

public enum CitizenBubble : byte
{
    None = 0,
    Hungry = 1,
    Sad = 2,
    Sick = 3,
    Flower = 4,
    Strike = 5,
    Elder = 6
}

public enum ColonyResourceKind : byte
{
    Rations = 0,
    Alloy = 1,
    AetherFuel = 2
}

[Flags]
public enum SettlementStatusFlags : byte
{
    None = 0,
    Famine = 1 << 0,
    RevoltRisk = 1 << 1,
    Plague = 1 << 2,
    UnderSiege = 1 << 3,
    FestivalActive = 1 << 4,
    StrikeActive = 1 << 5
}

[Flags]
public enum SupplyRouteFlags : byte
{
    None = 0,
    AutoReplace = 1 << 0,
    Suspended = 1 << 1,
    VirtualLod = 1 << 2
}

public enum SupplyRouteMode : byte
{
    Road = 0,          // Standard Armored Beast-Wagon (120..150 cap, 3.2 t/s)
    Rail = 1,          // Freight Rail-Car on Crystal Rune-Rail (650 cap, 6.8 t/s)
    MultiModalSea = 2, // Road <-> NavalPort (4s transfer) <-> Cargo Barge (600 cap, 2.6 t/s) <-> NavalPort <-> Road
    SkySkiff = 3       // Aether Sky-Skiff (320 cap, 4.4 t/s, +45% Jetstream, drops to besieged citadel or titan_sky)
}

/// <summary>
/// Fixed-layout Cohort statistics for distant or materialized settlements (0-alloc).
/// </summary>
public struct SettlementCohortSlot
{
    public ushort SettlementId;
    public ushort PopCap;
    public ushort ChildrenCount;
    public ushort AdultsCount;
    public ushort EldersCount;
    public ushort MaleAdults;
    public ushort FemaleAdults;
    public ushort SickCount;
    public ushort StrikeCount;
    public byte AvgHunger;
    public byte AvgMood;
    public byte AvgFatigue;
    public byte KitchenSlots;
    public byte DanceSlots;
    public byte MedSlots;
    public byte FlowerBushAvail;
    public byte TombstoneCount;
    public byte EcoHeat;
    public ushort RacePop0, RacePop1, RacePop2, RacePop3;
    public byte RaceHarmony0, RaceHarmony1, RaceHarmony2, RaceHarmony3;
    public float BirthAccum;
    public float DeathAccum;

    public readonly int TotalPopulation => ChildrenCount + AdultsCount + EldersCount;
    public readonly int TotalRacePop => RacePop0 + RacePop1 + RacePop2 + RacePop3;

    public readonly ushort GetRacePop(int r) => r switch { 0 => RacePop0, 1 => RacePop1, 2 => RacePop2, 3 => RacePop3, _ => 0 };
    public void SetRacePop(int r, ushort v)
    {
        switch (r) { case 0: RacePop0 = v; break; case 1: RacePop1 = v; break; case 2: RacePop2 = v; break; case 3: RacePop3 = v; break; }
    }
    public readonly byte GetRaceHarmony(int r) => r switch { 0 => RaceHarmony0, 1 => RaceHarmony1, 2 => RaceHarmony2, 3 => RaceHarmony3, _ => 50 };
    public void SetRaceHarmony(int r, byte v)
    {
        byte c = Math.Clamp(v, (byte)0, (byte)100);
        switch (r) { case 0: RaceHarmony0 = c; break; case 1: RaceHarmony1 = c; break; case 2: RaceHarmony2 = c; break; case 3: RaceHarmony3 = c; break; }
    }
}

/// <summary>
/// Fixed-layout Chibi Citizen simulated near the camera (max 512 slots, 0-alloc).
/// Includes Potential[6], JobId/JobLevel/JobXp, JobManualLock, embedded <see cref="ActorProfileData"/>,
/// and PrevPos for 60-144 FPS render interpolation.
/// </summary>
public struct VisualCitizenSlot
{
    public const int CareerCount = 6;

    public byte Alive;
    public byte TeamId;
    public byte RaceId; // 0=Human, 1=Elf, 2=Dwarf, 3=Orc
    public CitizenGender Gender;
    public byte AgeYears;
    public byte DeathAgeThreshold;
    public CitizenAgeGroup AgeGroup;
    public CitizenDisease DiseaseId;
    public CitizenState State;
    public CitizenState PrevTaskState;
    public CitizenBubble BubbleIcon;
    public byte Dir5;      // 0=N, 1=NE, 2=E, 3=SE, 4=S
    public byte FlipX;     // 1 when facing NW/W/SW
    public byte AnimFrame; // 0..3
    public byte ManualLocked;
    public CitizenJobKind JobId;
    public byte JobLevel;       // 1..10
    public byte JobManualLock;  // 1 = locked by player (preserves child's future assignment & adult's job)
    public byte Pot0;           // FarmerGatherer potential 1..5 stars
    public byte Pot1;           // BlacksmithCrafter potential 1..5 stars
    public byte Pot2;           // BuilderForester potential 1..5 stars
    public byte Pot3;           // HealerMage potential 1..5 stars
    public byte Pot4;           // MerchantCaravan potential 1..5 stars
    public byte Pot5;           // MilitiaSoldier potential 1..5 stars
    public ushort HomeSettlementId;
    public short TargetBuildingIdx;
    public short PartnerCitizenIdx;
    public float PosX;
    public float PosY;
    public float PrevPosX;
    public float PrevPosY;
    public float TargetX;
    public float TargetY;
    public float Hunger;    // 0..100 (high = hungry)
    public float Mood;      // 0..100 (low = sad)
    public float Fatigue;   // 0..100 (high = tired)
    public float Hp;
    public float MaxHp;
    public float JobXp;
    public float AgeTickAcc;
    public float StateTimerSec;
    public float CourtshipCdSec;
    public float AnimTimerSec;
    public float MoveSpeed;
    public ActorProfileData Profile;

    public readonly byte GetPotentialAt(int index) => index switch
    {
        0 => Pot0,
        1 => Pot1,
        2 => Pot2,
        3 => Pot3,
        4 => Pot4,
        5 => Pot5,
        _ => 1
    };

    public void SetPotentialAt(int index, byte stars)
    {
        byte clamped = Math.Clamp(stars, (byte)1, (byte)5);
        switch (index)
        {
            case 0: Pot0 = clamped; break;
            case 1: Pot1 = clamped; break;
            case 2: Pot2 = clamped; break;
            case 3: Pot3 = clamped; break;
            case 4: Pot4 = clamped; break;
            case 5: Pot5 = clamped; break;
        }
    }

    public readonly byte GetPotential(CitizenJobKind job)
    {
        int idx = (int)job - 1;
        return (uint)idx < CareerCount ? GetPotentialAt(idx) : (byte)1;
    }

    public readonly void CopyPotentialsTo(Span<byte> dest)
    {
        int n = Math.Min(CareerCount, dest.Length);
        for (int i = 0; i < n; i++)
            dest[i] = GetPotentialAt(i);
    }

    public readonly CitizenJobKind GetHighestPotentialJob()
    {
        int bestIdx = 0;
        byte bestVal = Pot0;
        for (int i = 1; i < CareerCount; i++)
        {
            byte v = GetPotentialAt(i);
            if (v > bestVal)
            {
                bestVal = v;
                bestIdx = i;
            }
        }
        return (CitizenJobKind)(bestIdx + 1);
    }
}

/// <summary>
/// Fixed-layout automated Supply Convoy route between two settlements (0-alloc).
/// </summary>
public struct SupplyRouteSlot
{
    public byte Active;
    public byte OwnerTeam;
    public ushort SourceSettlementId;
    public ushort DestSettlementId;
    public ColonyResourceKind ResourceKind;
    public SupplyRouteFlags Flags;
    public byte ConvoyAlive;
    public byte Returning;
    public byte ConvoyDir5;
    public byte ConvoyFlipX;
    public float ConvoyX;
    public float ConvoyY;
    public float ConvoyHp;
    public float ConvoyMaxHp;
    public float CargoAmount;
    public float CargoCapacity;
    public float VirtualProgress01;
    public float RespawnTimerSec;
    public float LossWindowTimerSec;
    public byte LossCountWindow;
    public ushort TripsCompleted;
    public SupplyRouteMode Mode;
    public byte CurrentLeg;        // 0=Source->PortA, 1=PortA->PortB, 2=PortB->Dest
    public sbyte TargetTitanIdx;   // -1 = DestSettlementId, >= 0 = direct resupply to TitanStore[idx]
    public float TransferTimerSec; // 4.0s at NavalPort/Sky-Dock (3.0s Solarian)
    public float PortAX;
    public float PortAY;
    public float PortBX;
    public float PortBY;
}

public struct ColonyBuildingSlot
{
    public byte Active;
    public byte TeamId;
    public ushort SettlementId;
    public ColonyBuildingKind Kind;
    public float PosX;
    public float PosY;
    public int TileX;
    public int TileY;
    public float Hp;
    public float MaxHp;
    public byte MaxServiceSlots;
    public byte OccupiedSlots;
    public byte IsDepleted;       // For FlowerBush (Picked) or empty Farm
    public byte FootprintRegistered;
    public byte Level;            // 1..10 (Main Hall & WardBanner)
    public byte IsUpgrading;      // 1 while RoK-style timed upgrade is running
    public float UpgradeDurationSec;
    public float UpgradeRemainingSec;
    public float RegrowTimerSec;  // 45s flower regrow
    public float HeartTimerSec;   // >0 renders Tent_Heart sprite
}
