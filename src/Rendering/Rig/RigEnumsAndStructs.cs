using System;

namespace AetherCrown.Rendering.Rig;

public enum RigGroupKind : byte
{
    Character = 0,
    Vehicle = 1,
    Building = 2,
    MonsterBoss = 3,
    MonsterHive = 4,
    BeastDragon = 5,
    TitanCitadel = 6,
    NavalSkyVessel = 7
}

public enum RigArchetypeKind : byte
{
    // Group 1: Citizens, Commanders, Tribal & Solarian Soldiers
    CitizenMale = 0,
    CitizenFemale = 1,
    CitizenChild = 2,
    CitizenElder = 3,
    CommanderVaelen = 4,
    CommanderLyra = 5,
    CommanderMira = 6,
    CommanderOfficer = 7,
    SoldierGatherer = 8,
    SoldierSpear = 9,
    SoldierSlinger = 10,
    SoldierShaman = 11,
    SoldierKnight = 12,
    SoldierArbalest = 13,
    SoldierCleric = 14,
    SoldierPaladinMech = 15,

    // Group 2: Vehicles, Siege Engines & Convoys
    VehicleConvoy = 16,
    VehicleCatapult = 17,
    VehicleSteamWagon = 18,
    VehicleMortar = 19,
    VehicleSkyClipper = 20,
    VehicleFrigate = 21,
    VehicleRaft = 22,

    // Group 3: Colony & Military Buildings / Watchtowers
    BuildingSettlementHall = 23,
    BuildingKitchen = 24,
    BuildingTent = 25,
    BuildingDanceFloor = 26,
    BuildingHospital = 27,
    BuildingCemetery = 28,
    BuildingFoundry = 29,
    BuildingWatchtower = 30,
    BuildingSkySpear = 31,
    BuildingInferno = 32,
    BuildingExtractor = 33,
    BuildingCommandCitadel = 34,
    BuildingBarracks = 35,
    BuildingAetherSanctum = 36,

    // Group 4: Abyssal Wyrmbrood Monsters & 7 Multi-Phase World Bosses
    MonsterImp = 37,
    MonsterStalker = 38,
    MonsterSpitter = 39,
    MonsterDrake = 40,
    MonsterKnight = 41,
    MonsterCrag = 42,
    MonsterWyrm = 43,
    BossIgnisVex = 44,
    BossGlacirath = 45,
    BossMyceliaKor = 46,
    BossThalassor = 47,
    BossKragThul = 48,
    BossVaelNyx = 49,
    BossSolAurex = 50,

    // Group 5: 5 Living Monster Hives & Arena Objectives
    HivePack = 51,
    HiveWarren = 52,
    HiveMycelium = 53,
    HiveLair = 54,
    HiveRift = 55,
    ArenaObjectivePillar = 56,

    // Group 6: Enclave Auxiliaries (Characters), Tamed Beasts, Dragons & Incubator Egg
    SoldierElfLongbow = 57,
    SoldierElfDruid = 58,
    SoldierDwarfIronbreaker = 59,
    SoldierDwarfRunesmith = 60,
    SoldierOrcWolfrider = 61,
    SoldierOrcWarshaman = 62,

    BeastWolf = 63,
    BeastOx = 64,
    BeastIbex = 65,
    BeastGator = 66,
    BeastHawk = 67,
    BeastBear = 68,
    BeastScorpion = 69,
    BeastStag = 70,
    TamedDragonFire = 71,
    TamedDragonFrost = 72,
    TamedDragonVerdant = 73,
    TamedDragonStorm = 74,
    TamedDragonVoid = 75,
    TamedPhoenix = 76,
    HatcheryEggNest = 77,

    // Group 7: 3 Mobile Titan Citadels
    TitanStrider = 78,
    TitanRail = 79,
    TitanSky = 80,

    // Group 8: 12 Naval, Skyship & Corsair Vessels
    NavalLandingBarge = 81,
    NavalSonarCutter = 82,
    NavalMineSkiff = 83,
    NavalSubmarine = 84,
    SkyScoutBalloon = 85,
    SkyGalleon = 86,
    OrcSkyKrak = 87,
    ElfWindFrigate = 88,
    NavalDreadMonitor = 89,
    SkyCarrierArk = 90,
    CorsairMoonBrig = 91,
    CorsairCloudPhantom = 92,

    // Group 9: Arcane War-Forge Custom Assembled Units (PHASE_19 — DragonBones + PartAtlas 0 VRAM)
    WarForgeCustom = 93
}

/// <summary>
/// 7+ mandatory continuous animation states (SYS_10 §3).
/// </summary>
public enum RigAnimState : byte
{
    IdleBreathe = 0,
    Walk = 1,
    Run = 2,
    AttackWorkFire = 3,
    Hurt = 4,
    Wounded = 5,
    DeathCollapse = 6,
    Dance = 7,
    CarryGift = 8,
    UnderConstruction = 9,
    SkillTelegraph = 10,
    Staggered = 11,
    PhaseTransition = 12
}

public enum PartAtlasSheet : byte
{
    CharParts = 0,    // 10 cols x 5 rows (Dir5)
    WeaponsTools = 1, // 4 cols x 4 rows
    VehicleParts = 2, // 4 cols x 5 rows (Dir5)
    DynamicFx = 3,    // 4 cols x 4 rows
    BaseUnitHull = 4, // Uses base building/unit sprite slot in caller
    MonsterParts = 5,    // 4 cols x 4 rows @ 64px
    HiveParts = 6,       // 4 cols x 4 rows @ 64px
    RaceForgeParts = 7,  // 4 cols x 4 rows @ 32px (Elf/Dwarf/Orc heads + Forge weapons/armor)
    BeastDragonParts = 8,// 4 cols x 4 rows @ 48px (Eggs, Regional Beasts, Dragon wings/head/tail)
    EmpireBuildings = 9, // 4 cols x 4 rows @ 96px (Hatchery, Sanctum, Enclaves)
    TitanParts = 10,     // 4 cols x 4 rows @ 96px (Strider, Crystal Rail, Sky-Citadel, Anchors)
    NavalSkyParts = 11,  // 4 cols x 4 rows @ 64px (Naval Ships, Subs, Skyships, Corsairs, Mines)
    WarForgeChassis = 12,// 4 cols x 4 rows @ 64px (CH_01..10 + Core overlays + VFX)
    WarForgeWeapons = 13,// 4 cols x 4 rows @ 32px (WP_01..16)
    MercScars = 14,      // 4 cols x 4 rows @ 24px (SCR_01..16)
    TradeMercIcons = 15  // 4 cols x 4 rows @ 32px (Commodities, Guilds, Rank Badges, Arrows)
}

public enum RigPartRole : byte
{
    Shadow = 0,
    CloakHair = 1,
    LegBack = 2,
    LegFront = 3,
    Torso = 4,
    Head = 5,
    HeadAccessory = 6,
    ArmBack = 7,
    OffhandShield = 8,
    ArmFront = 9,
    WeaponTool = 10,
    Chassis = 11,
    Canopy = 12,
    WheelBack = 13,
    WheelFront = 14,
    TurretOrArm = 15,
    ExhaustOrProp = 16,
    BuildingBase = 17,
    Scaffolding = 18,
    WindmillOrCrystal = 19,
    BannerFlag = 20,
    ChimneySmoke = 21,
    DamageFire = 22,
    DamageSmoke = 23,
    CollapseDebris = 24,
    TailSeg0 = 25,
    TailSeg1 = 26,
    TailSeg2 = 27,
    WingLeft = 28,
    WingRight = 29,
    NeckHead = 30,
    LowerJaw = 31,
    BossCrown = 32,
    HiveMaw = 33,
    HiveSpikes = 34,
    HivePulseOrb = 35
}

public enum EaseKind : byte
{
    Linear = 0,
    SmoothStep = 1,
    EaseInQuad = 2,
    EaseOutCubic = 3,
    EaseOutBack = 4,
    SinWave = 5
}

public readonly struct KeyframePoint
{
    public readonly float Time01;
    public readonly float Value;
    public readonly EaseKind Ease;

    public KeyframePoint(float time01, float value, EaseKind ease = EaseKind.SmoothStep)
    {
        Time01 = time01;
        Value = value;
        Ease = ease;
    }
}

/// <summary>
/// Continuous bone transform for one skeletal part at render time (60-144 FPS).
/// </summary>
public struct BonePose2D
{
    public float OffsetX;
    public float OffsetY;
    public float RotRad;
    public float ScaleX;
    public float ScaleY;

    public static BonePose2D Identity => new() { ScaleX = 1f, ScaleY = 1f };

    public static BonePose2D Lerp(in BonePose2D a, in BonePose2D b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float s = t * t * (3f - 2f * t);
        return new BonePose2D
        {
            OffsetX = a.OffsetX + (b.OffsetX - a.OffsetX) * s,
            OffsetY = a.OffsetY + (b.OffsetY - a.OffsetY) * s,
            RotRad = a.RotRad + (b.RotRad - a.RotRad) * s,
            ScaleX = a.ScaleX + (b.ScaleX - a.ScaleX) * s,
            ScaleY = a.ScaleY + (b.ScaleY - a.ScaleY) * s
        };
    }
}

/// <summary>
/// Per-part draw command emitted into caller's stack/pre-allocated Span (strictly 0-alloc).
/// </summary>
public struct RigPartDrawCmd
{
    public RigPartRole Role;
    public PartAtlasSheet Sheet;
    public byte CellCol;
    public byte CellRow;
    public byte SheetCols;
    public byte SheetRows;
    public float OffsetX;
    public float OffsetY;
    public float Width;
    public float Height;
    public float RotRad;
    public float TintR;
    public float TintG;
    public float TintB;
    public float Alpha;
    public float Flash;
    public float ZBias;
    public byte FlipX;
    public byte IsShadow;
}

/// <summary>
/// Input state snapshot passed to <see cref="ProceduralBoneRigEvaluator"/> (value type, 0-alloc).
/// </summary>
public struct RigEvalInput
{
    public RigArchetypeKind Archetype;
    public RigAnimState State;
    public RigAnimState PrevState;
    public float CrossFade01;     // 0 = PrevState, 1 = State
    public float AnimTimeSec;     // Continuous render-rate clock
    public float ActionPhase01;   // 0..1 normalized Attack/Work/Fire progress
    public float HurtFlash01;     // 0..1 decaying hurt flash
    public float DeathTimeSec;    // >= 0 during Death/Collapse
    public float WheelAngleRad;   // Accumulated wheel rotation from velocity
    public float TurretAngleRad;  // Target aim direction in world radians
    public float SpeedPx;
    public float HpRatio;         // 0..1
    public float BaseSizePx;
    public float BuildProgress01; // For UnderConstruction buildings
    public byte Dir5;             // 0=N..4=S
    public byte FlipX;            // 1 for NW/W/SW
    public byte CitizenJobId;     // 0..6 (swaps tool/hat on same skeleton!)
    public byte CarryingFlower;   // 1 = flower bouquet override
    public byte IsWorkingActive;  // 1 = active chimney/forge/mill
    public byte HasBanner;        // 1 = building banner flag
    public byte HasAetherCrystal; // 1 = floating glowing crystal
    public byte IsWindmill;       // 1 = rotating blades/rotor
    public float SecondaryLagX;   // Cloak/hair velocity inertia X
    public float SecondaryLagY;   // Cloak/hair velocity inertia Y
    public float TelegraphPhase01;// 0..1 Boss skill telegraph wind-up
    public float SpawnCharge01;   // 0..1 Hive spawn tremble charge
    public byte IsGrounded;       // 1 = Dragon grounded (wings folded)
    public byte IsStaggered;      // 1 = Staggered dizzy state
    public byte HiveTier;         // 1..5
    public byte EclipseActive;    // 1 = Blood Eclipse intensifies hive pulse
    public byte MutationMask;     // 6-bit monster mutation mask
    public byte EraTier;          // 1..4 (Tribal -> Kingdom -> Runes -> Magitech visual shift)
    public byte RaceId;           // 0=Human, 1=Elf, 2=Dwarf, 3=Orc
    public byte EquippedWeaponVisual; // ForgeWeaponVisual (0..6)
    public byte EquippedArmorVisual;  // ForgeArmorVisual (0..5)
    public byte MountSpeciesId;       // 0=None, 1..15 BeastSpeciesId+1
    public float EggProgress01;       // 0..1 Wobble intensity for near-hatch eggs
    public byte TitanDeployState;     // 0=Transit, 1=Deploying, 2=Deployed, 3=Packing
    public byte IsSubmerged;          // 1=Submerged submarine tint/depth
    public byte WarForgeChassisId;    // 1..10 (CH_01..10)
    public byte WarForgeCoreId;       // 1..8  (CR_01..08)
    public byte WarForgeWeapon0;      // 1..16 (WP_01..16)
    public byte WarForgeWeapon1;      // 0..16
    public byte WarForgeWeapon2;      // 0..16
    public byte WarForgeAugmentId;    // 0..15
    public uint NemesisScarMask;      // Bit 0..15 for SCR_01..16
    public uint SeedSalt;
}
