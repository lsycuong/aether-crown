using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.SimCore.Empire;

public enum EmpireEra : byte
{
    Tribal = 1,
    Kingdom = 2,
    Runes = 3,
    Magitech = 4
}

public enum BeastSpeciesId : byte
{
    Wolf = 0,          // BST_01 Plains War-Wolf
    OxBull = 1,        // BST_02 Armored Ox-Bull
    Ibex = 2,          // BST_03 Ironspine Ibex (OverCliff)
    Gator = 3,         // BST_04 Brimstone Gator (Amphibious)
    ThunderHawk = 4,   // BST_05 Tempest Thunder-Hawk (IsFlying + Detector)
    FrostBear = 5,     // BST_06 Prismfrost Bear
    CinderScorpion = 6,// BST_07 Cinder Scorpion
    ElderStag = 7,     // BST_08 Sylvan Elder-Stag
    DragonFire = 8,    // DRG_02 Ignis-Born Dragon
    DragonFrost = 9,   // DRG_03 Glacirath Whelp
    DragonVerdant = 10,// DRG_04 Verdant Elder-Wyrm
    DragonStorm = 11,  // DRG_06 Storm-Serpent / Crag-Drak
    DragonStone = 12,  // DRG_01 Crimson Drake / Crag-Drak
    DragonVoid = 13,   // MYT_01 Vael-Spawn Sovereign (1/team)
    PhoenixStar = 14   // MYT_02 Sol-Fledgling (1/team)
}

public enum BeastTerrainGroup : byte
{
    Land = 0,
    Air = 1,
    Amphibious = 2
}

public enum BeastTraitId : byte
{
    None = 0,
    TailwindWings = 1, // BTR_01 +18% move/fly speed
    AnvilScales = 2,   // BTR_02 +15% SkyPiercer resist & armor
    PackGlutton = 3,   // BTR_03 -25% upkeep, 2x regen near convoy
    Unbreakable = 4,   // BTR_04 immune morale rout, -35% rebirth egg timer
    BreathFocus = 5,   // BTR_05 -18% special cooldown
    VillageFriend = 6  // BTR_06 +8 Mood nearby, -20% juvenile grow time
}

public enum BeastRoleKind : byte
{
    Juvenile = 0,
    AdultIdle = 1,
    CommanderMount = 2,
    ConvoyPack = 3,
    CombatSquadron = 4,
    RecoveringEgg = 5
}

public enum GuardianDeityId : byte
{
    None = 0,
    Aurelia = 1,      // DEI_01 Harvest & Sun (Human)
    Kaelgor = 2,      // DEI_02 War & Red Flame (Orc)
    Thormir = 3,      // DEI_03 Forge & Stone (Dwarf)
    Sylvara = 4,      // DEI_04 Ancient Woods & Beasts (Elf)
    VeyraLux = 5,     // DEI_05 Knowledge & Crystal (Magitech)
    OuroborosZul = 6  // DEI_06 Void Dragon (unlock T3+ Dragon Lair or LAW_14)
}

public enum ItemSlotKind : byte
{
    Weapon = 1,
    Armor = 2,
    Mount = 3,
    CommandSigil = 4,
    Relic = 5,
    BossTrophy = 6
}

public enum ItemRarity : byte
{
    Common = 1,
    Uncommon = 2,
    Rare = 3,
    Epic = 4,
    Mythic = 5
}

public enum ItemSetId : byte
{
    None = 0,
    Ironbound = 1,      // S1
    SylvanMoon = 2,     // S2
    SunGear = 3,        // S3
    BloodWolf = 4,      // S4
    VaultDelver = 5,    // S5
    PeaceCrown = 6      // S6
}

public enum RuneId : byte
{
    None = 0,
    TungstenPierce = 1, // R01 AntiArmor
    StormWingBreak = 2, // R02 AntiAir / SkyPiercer
    PyreSplash = 3,     // R03 SwarmClear
    AegisDisrupt = 4,   // R04 AntiShield
    ShatterSiege = 5,   // R05 Siege
    AetherShell = 6,    // R06 Shielded
    AutoGearRepair = 7, // R07 Sustained
    NightShroud = 8,    // R08 Stealth
    OverloadCore = 9,   // R09 Kamikaze
    SporeLeech = 10,    // R10 Bruiser
    SupplyTrim = 11,    // R11 LongRangeOps
    DragonHarmony = 12  // R12 ApexDragon (dragon-only)
}

public enum BlueprintId : byte
{
    AetherBeacon = 0,   // BP01
    FrostGranary = 1,   // BP02
    TwinSteamCannon = 2,// BP03
    SpiderCliffLegs = 3,// BP04
    SkySkiffDock = 4,   // BP05
    CrystalIncubator = 5,// BP06 (+2 hatchery nests, -30% hatch time)
    FestivalPavilion = 6,// BP07
    EmpLightningNet = 7,// BP08
    JetSkyThruster = 8, // BP09
    RescueWaypad = 9    // BP10
}

public enum ForgeWeaponVisual : byte
{
    Default = 0,
    RunicGreatsword = 1,
    MithrilDrillHammer = 2,
    AstralPrismStaff = 3,
    TempestLongbow = 4,
    SteamPressureBlade = 5,
    IronboundShield = 6
}

public enum ForgeArmorVisual : byte
{
    Default = 0,
    MagitechAetherPlate = 1,
    SylvanLeafCloak = 2,
    OrcWolfPelt = 3,
    RoyalLaurelCrown = 4,
    SolHaloCrest = 5
}

public enum RacePolicyMode : byte
{
    FollowImperialLaw = 0,
    Integration = 1,  // LAW_18
    Autonomy = 2,     // LAW_19
    Assimilation = 3  // LAW_20
}

public enum ImperialRaceLaw : byte
{
    AutonomyLaw19 = 0,
    IntegrationLaw18 = 1,
    AssimilationLaw20 = 2
}

public enum HybridDoctrineId : byte
{
    None = 0,
    BastionVolley = 1,   // DOC_HYB_01 Steel & Longbow
    RunicSteamcraft = 2, // DOC_HYB_02 Steam + Dwarf Runesmith
    FeralCanopy = 3,     // DOC_HYB_03 Elf Druid + Orc Wolfrider
    GrandCovenant = 4    // DOC_HYB_04 >= 3 races Harmony >= 75
}

[Flags]
public enum ItemFlags : byte
{
    None = 0,
    Locked = 1 << 0,
    Heirloom = 1 << 1,
    ReforgedOnce = 1 << 2,
    Cosmopolitan = 1 << 3
}

[Flags]
public enum BeastFlags : byte
{
    None = 0,
    IsF1Hybrid = 1 << 0,
    RecoveringEgg = 1 << 1,
    TraitUnlocked = 1 << 2
}

public enum SummonBannerKind : byte
{
    HallOfCrowns = 0,   // Banner 1: Glory Tokens -> 16 Heroes (Mythic Pity 50, Epic 10, Wishlist 50/50->100%)
    ArcaneReliquary = 1,// Banner 2: Relic Cores -> Blueprints (No-Dupe), Runes, Relics (Pity 35, Mid 8)
    GuildDispatch = 2   // Banner 3: 500 Crowns -> Merc/Beasts/Gear (Weekly Cap 15, Pity 15)
}

public struct TeamEraAndFaithState
{
    public byte CurrentEra;         // 1..4
    public byte MilestoneFlags;     // Bit 0..2: next era milestone bits; Bit 3: OuroborosZul unlocked
    public byte PatronDeityId;      // 0..6
    public byte AutoFeedEnabled;    // 0/1
    public ushort Faith;            // 0..500
    public ushort EraAscendTicksLeft;
    public ushort MiracleCdTicks0;  // Minor miracle CD (90s = 2700 ticks)
    public ushort MiracleCdTicks1;  // Major miracle CD (240s = 7200 ticks)
    public ushort GlobalMiracleCdTicks; // 240s shared cap
    public uint LastDeitySwapTick;
    public uint EraEnteredTick;

    public ushort Egg0, Egg1, Egg2, Egg3, Egg4, Egg5, Egg6, Egg7;
    public ushort Egg8, Egg9, Egg10, Egg11, Egg12, Egg13, Egg14;

    public readonly ushort GetEggCount(int idx) => idx switch
    {
        0 => Egg0, 1 => Egg1, 2 => Egg2, 3 => Egg3, 4 => Egg4,
        5 => Egg5, 6 => Egg6, 7 => Egg7, 8 => Egg8, 9 => Egg9,
        10 => Egg10, 11 => Egg11, 12 => Egg12, 13 => Egg13, 14 => Egg14,
        _ => 0
    };

    public void AddEggCount(int idx, int delta)
    {
        int cur = GetEggCount(idx);
        ushort next = (ushort)Math.Clamp(cur + delta, 0, 65000);
        switch (idx)
        {
            case 0: Egg0 = next; break; case 1: Egg1 = next; break; case 2: Egg2 = next; break;
            case 3: Egg3 = next; break; case 4: Egg4 = next; break; case 5: Egg5 = next; break;
            case 6: Egg6 = next; break; case 7: Egg7 = next; break; case 8: Egg8 = next; break;
            case 9: Egg9 = next; break; case 10: Egg10 = next; break; case 11: Egg11 = next; break;
            case 12: Egg12 = next; break; case 13: Egg13 = next; break; case 14: Egg14 = next; break;
        }
    }
}

public struct EggIncubatorSlot
{
    public byte Active;
    public byte SpeciesId;
    public byte FedCount;
    public byte ParentBSpecies; // != 255 when F1 hybrid egg
    public byte Flags;          // Bit0: IsF1Hybrid
    public ushort ProgressTicks;
    public ushort TargetTicks;
    public ushort FeedTimerTicks;
    public uint Seed;
}

public struct TamedBeastSlot
{
    public byte Active;
    public byte SpeciesId;
    public byte HybridSubId;    // 0 = pure, >0 = ParentB trait source (F1 only!)
    public BeastRoleKind Role;
    public byte Bond;           // 0..100
    public BeastTraitId TraitId;
    public RuneId RuneId;
    public BeastFlags Flags;
    public byte TeamId;
    public short AssignedId;    // CommanderId, RouteIdx, or UnitStore slot
    public ushort JuvenileTicksLeft;
    public ushort RecoverTicks;
    public uint LastBreedTick;
    public uint Seed;
}

public struct ItemInstance
{
    public uint ItemUid;
    public ushort CatalogId;
    public byte SlotType;         // 1..6
    public byte RarityAndLevel;   // High 4-bit: Rarity(1..5), Low 4-bit: TemperLevel(0..5)
    public byte SetId;
    public ItemFlags Flags;
    public byte AffixId0, AffixId1, AffixId2;
    public byte AffixRoll0, AffixRoll1, AffixRoll2;
    public short EquippedByCommander; // -1 if in inventory

    public readonly ItemRarity Rarity => (ItemRarity)((RarityAndLevel >> 4) & 0x0F);
    public readonly byte TemperLevel => (byte)(RarityAndLevel & 0x0F);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetRarityAndLevel(ItemRarity r, byte lvl)
        => RarityAndLevel = (byte)((((int)r & 0x0F) << 4) | (Math.Clamp((int)lvl, 0, 5) & 0x0F));
}

public struct BannerRuntimeState
{
    public ulong RngState;
    public ushort TotalPulls;
    public byte HighPityCounter;
    public byte MidPityCounter;
    public byte GuaranteedWishlist;
    public ushort WishlistTargetId;
    public byte WeeklyPullsUsed;
    public ushort LastPullCatalogId;
    public byte LastPullRarity;
    public byte LastPullWasNew;
}

public struct TeamMultiracialState
{
    public ImperialRaceLaw ImperialLaw;
    public byte Policy0, Policy1, Policy2, Policy3;
    public ushort PolicyCd0, PolicyCd1, PolicyCd2, PolicyCd3;
    public ushort ActiveAuxSupply;
    public ushort MaxAuxSupply;
    public byte UnlockedEnclaveMask;    // Bit 0..3 (Human..Orc)
    public byte CosmoRelicMask;         // Bit 0..5 (CREL_01..06)
    public HybridDoctrineId ActiveHybridDoctrine;
    public byte NativeEnvoyMask;        // Bit 0..3
    public ushort DoctrineCdTicks;
    public ushort UnityFestivalCdTicks;
    public uint LastGovHarmonyTick0, LastGovHarmonyTick1, LastGovHarmonyTick2, LastGovHarmonyTick3;
    public byte FirstRaceAlertMask;     // Bit 0..3: DSP_61 sent when non-human race joined

    public readonly RacePolicyMode GetRacePolicy(int race) => race switch
    {
        0 => (RacePolicyMode)Policy0,
        1 => (RacePolicyMode)Policy1,
        2 => (RacePolicyMode)Policy2,
        3 => (RacePolicyMode)Policy3,
        _ => RacePolicyMode.FollowImperialLaw
    };

    public void SetRacePolicy(int race, RacePolicyMode mode)
    {
        switch (race)
        {
            case 0: Policy0 = (byte)mode; break;
            case 1: Policy1 = (byte)mode; break;
            case 2: Policy2 = (byte)mode; break;
            case 3: Policy3 = (byte)mode; break;
        }
    }

    public readonly ushort GetPolicyCd(int race) => race switch
    {
        0 => PolicyCd0, 1 => PolicyCd1, 2 => PolicyCd2, 3 => PolicyCd3, _ => 0
    };

    public void SetPolicyCd(int race, ushort ticks)
    {
        switch (race)
        {
            case 0: PolicyCd0 = ticks; break;
            case 1: PolicyCd1 = ticks; break;
            case 2: PolicyCd2 = ticks; break;
            case 3: PolicyCd3 = ticks; break;
        }
    }

    public readonly uint GetLastGovHarmonyTick(int race) => race switch
    {
        0 => LastGovHarmonyTick0, 1 => LastGovHarmonyTick1, 2 => LastGovHarmonyTick2, 3 => LastGovHarmonyTick3, _ => 0
    };

    public void SetLastGovHarmonyTick(int race, uint tick)
    {
        switch (race)
        {
            case 0: LastGovHarmonyTick0 = tick; break;
            case 1: LastGovHarmonyTick1 = tick; break;
            case 2: LastGovHarmonyTick2 = tick; break;
            case 3: LastGovHarmonyTick3 = tick; break;
        }
    }
}

public struct TeamForgeAndSummonState
{
    public byte AutoSalvageMask;     // Bit0: Common, Bit1: Uncommon, Bit2: Rare
    public byte FirstStarterPullDone;
    public ushort BlueprintUnlockedMask; // 10 bits BP01..BP10
    public ushort AetherCrests;      // Post-5* overflow currency
    public ushort WeeklyResetTicks;  // 7 game days = 151,200 ticks
    public byte SelectedWarForgeChassis; // 0=SteamGolem, 1=SpiderWalker, 2=SkySkiff
    public byte SelectedWarForgeRune;    // 0..12
    public byte LastReforgeChoice0, LastReforgeChoice1, LastReforgeChoice2;
    public byte LastReforgeTargetSlot;
    public int LastReforgeItemUid;
}

public struct CommanderSoftCappedStats
{
    public float WeaponDpsMult;   // Capped <= +22% (0.22f)
    public float ArmorEhpMult;    // Capped <= +25% (0.25f)
    public float AuraRadiusBonus; // Capped <= +4.0 tiles
    public float CooldownReduction;// Capped <= 20%
    public float EnergyRegenMult; // Capped <= +25%
    public float DirectDmgReduction; // Capped <= 60% DR
    public float MoveSpeedBonus;  // Capped <= +30%
    public bool GrantsOverCliff;
    public bool GrantsAmphibious;
    public bool GrantsFlying;
    public bool GrantsDetector;
    public bool GrantsSkyPiercer;
    public float ConvoyCargoBonus;
}
