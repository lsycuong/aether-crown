using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.WarForge;

public enum WarForgeChassisId : byte
{
    None = 0,
    CH_01_SolarianSteamCarriage = 1,
    CH_02_AetherClipperSkyhull = 2,
    CH_03_RootwalkerTreant = 3,
    CH_04_PrismGlideSkimmer = 4,
    CH_05_RunicJuggernautGolem = 5,
    CH_06_IroncladBoreCrawler = 6,
    CH_07_BehemothWarHowdah = 7,
    CH_08_ScrapBoilerRamwagon = 8,
    CH_09_ArachnidCragWalker = 9,
    CH_10_NautilusSteamSub = 10
}

public enum WarForgeCoreId : byte
{
    None = 0,
    CR_01_StandardBrassBoiler = 1,
    CR_02_ReactiveMithrilPlate = 2,
    CR_03_AegisWardCapacitor = 3,
    CR_04_MirageVeilShroud = 4,
    CR_05_OverpressureTurboCore = 5,
    CR_06_LivingSapHeart = 6,
    CR_07_JetSkiffThruster = 7,
    CR_08_FieldSalvageFurnace = 8
}

public enum WarForgeWeaponId : byte
{
    None = 0,
    WP_01_RapidSteamRepeater = 1,
    WP_02_FlakSkyShredder = 2,
    WP_03_TarFlameProjector = 3,
    WP_04_PneumaticSiegeDrill = 4,
    WP_05_FrostShardCannon = 5,
    WP_06_TungstenBoltThrower = 6,
    WP_07_ArcDisruptorCoil = 7,
    WP_08_SteamTorpedoTube = 8,
    WP_09_TwinTierSteamCannon = 9,
    WP_10_MendingPrismArray = 10,
    WP_11_ScryingSearchlight = 11,
    WP_12_CrownSiegeMortar = 12,
    WP_13_CrystalRailLance = 13,
    WP_14_FocusedAstralPrism = 14,
    WP_15_DragonBaneVolleyRack = 15,
    WP_16_SkiffDropPodBay = 16
}

public enum WarForgeAugmentId : byte
{
    None = 0,
    R01_ArmorPiercing = 1,
    R02_SkyHunter = 2,
    R03_BlastRadius = 3,
    R04_AegisDisrupt = 4,
    R05_SiegeBreaker = 5,
    R06_Frostbite = 6,
    R07_EmberIgnite = 7,
    R08_ShadowVeil = 8,
    R09_VolatileCore = 9,
    R10_BloodLeech = 10,
    R11_AetherSiphon = 11,
    BC_01_IgnisAshCore = 12,
    BC_02_GlacirathCrystalCore = 13,
    BC_03_KragIroncladCore = 14,
    BC_04_MyceliaSporeCore = 15
}

public enum HardpointSize : byte
{
    Light = 0,
    Medium = 1,
    Heavy = 2
}

public enum WarForgeArmorClass : byte
{
    Light = 0,
    Medium = 1,
    Heavy = 2,
    Aegis = 3
}

public enum DamageSystem5x5 : byte
{
    Kinetic = 0,
    Pierce = 1,
    Arcane = 2,
    Siege = 3,
    SkyPiercer = 4
}

[Flags]
public enum WarForgeBlueprintFlags : byte
{
    None = 0,
    IsActiveInFactory = 1 << 0,
    IsOverloaded = 1 << 1,
    HasBossCore = 1 << 2
}

/// <summary>
/// Fixed 24-byte Custom War-Forge Pattern Blueprint (PHASE_19 §6).
/// Synced across Lockstep Co-op and exported to Share Code.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct CustomPatternBlueprint
{
    public ushort PatternUid;
    public byte FactionOwnerId;   // 0=Human, 1=Elf, 2=Dwarf, 3=Orc
    public byte ChassisId;        // 1..10 (CH_01..10)
    public byte CoreId;           // 1..8  (CR_01..08)
    public byte WeaponId0;        // 1..16 (WP_01..16)
    public byte WeaponId1;        // 0..16
    public byte WeaponId2;        // 0..16
    public byte AugmentId;        // 0..15 (1..11=R01..11, 12..15=BC_01..04)
    public byte Flags;            // WarForgeBlueprintFlags
    public ushort TacticalTagMask;// Auto-computed 16-bit for WWBrain (Watchlist #4)
    public ushort NameTokenId;
    public ulong AuthorAndCrc;
}

public struct WarForgeComputedStats
{
    public bool CanSave;
    public bool IsOverloaded;
    public byte ErrorCode; // 0=OK, 1=PowerExceeded, 2=WeightExceeded, 3=HardpointTooSmall, 4=FactionLocked, 5=CompatMismatch, 6=MissingWeapon0
    public int PowerUsed;
    public int PowerMax;
    public int WeightUsed;
    public int WeightCap;
    public float WeightRatio;
    public float MaxHp;
    public float MaxShield;
    public float TotalEhp;
    public float TotalDps;
    public float MaxRangeTiles;
    public float SpeedTilesPerSec;
    public float ScatterAddDeg;
    public float BuildTimeSec;
    public int CostAlloy;
    public int CostCrowns;
    public int CostFuel;
    public int TotalValue;
    public byte SupplyCost;
    public WarForgeArmorClass ArmorClass;
    public ushort TacticalTagMask;
}

public enum PendingWarForgeDispatchKind : byte
{
    None = 0,
    DecodeComplete = 1, // DSP_37 (card 129)
    RareWreckFound = 2, // DSP_38 (card 130)
    SlotsFull = 3       // DSP_39 (card 131)
}

public struct PendingWarForgeDispatch
{
    public PendingWarForgeDispatchKind Kind;
    public byte TeamId;
    public byte PartIndex;
    public float WorldX;
    public float WorldY;
}
