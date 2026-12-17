using System;
using System.Runtime.InteropServices;

namespace AetherCrown.SimCore.Campaign;

public enum GamePlayMode : byte
{
    Campaign5Chapter = 0,
    OpenConquestSeed = 1,
    CreativeSandbox = 2
}

public enum WinConditionMode : byte
{
    CampaignStory = 0,
    ConquerCapitals = 1,
    SlayVaelNyx = 2,
    EconomicCouncil = 3
}

public enum SeasonPressurePreset : byte
{
    Mild = 0,
    Standard = 1,
    Harsh = 2
}

public enum MonsterDensityPreset : byte
{
    Low = 0,
    Standard = 1,
    Swarm = 2
}

public enum OnboardingStage : byte
{
    FireAndKitchen = 0,     // 00:00 -> 05:00
    DanceAndHive = 1,       // 05:00 -> 12:00
    Era2AndConvoy = 2,      // 12:00 -> 20:00
    GachaAndEclipse = 3,    // 20:00 -> 30:00
    OpenWorldUnlocked = 4   // 30:00+
}

[Flags]
public enum OnboardingTutorialFlags : uint
{
    None = 0,
    KitchenBuilt = 1u << 0,
    FirstBirth = 1u << 1,
    FirstDance = 1u << 2,
    SafetyNetUsed = 1u << 3,
    VeteranSkipped = 1u << 4,
    WatchtowerBuilt = 1u << 5,
    Night1Spawned = 1u << 6,
    Night1Survived = 1u << 7,
    Hive1Cleared = 1u << 8,
    VaelenJoined = 1u << 9,
    Village2Saved = 1u << 10,
    LyraJoined = 1u << 11,
    ConvoyActive = 1u << 12,
    Era2Ascended = 1u << 13,
    SpireBuilt = 1u << 14,
    First10xPulled = 1u << 15,
    MiraJoined = 1u << 16,
    MiniEclipseSpawned = 1u << 17,
    MiniEclipseCleared = 1u << 18,
    ManualLockSeen = 1u << 19,
    DanceFloorBuilt = 1u << 20,
    FarmBuilt = 1u << 21,
    PlayerFarmBuilt = 1u << 22,
    PlayerKitchenBuilt = 1u << 23,
    PlayerDanceBuilt = 1u << 24,
    PlayerConvoyLinked = 1u << 25
}

public struct OnboardingDirectorState
{
    public byte StageIndex;
    public uint TutorialFlags;
    public byte UnlockedDrawerMask; // bit0..4 -> RoyalCourt, Society, WarForge, Hatchery, AstralSpire
    public byte ContractsCompletedToday;
    public byte GloryTokensFromContractsToday; // Hard cap = 4 / campaign day
    public int CampaignDayIndex;
    public uint ElapsedTicks;

    public readonly bool HasFlag(OnboardingTutorialFlags f) => (TutorialFlags & (uint)f) != 0;
    public void SetFlag(OnboardingTutorialFlags f) => TutorialFlags |= (uint)f;
}

public struct ActiveContractSlot
{
    public byte Active;
    public byte ContractId; // 1..8 (CTR_01..CTR_08)
    public byte Completed;
    public byte Failed;
    public int TicksRemaining;
    public short TargetSettlementId;
    public int TargetUnitSlot;
    public uint TargetUnitGen;
    public float ProgressValue;
    public float TargetValue;
}

public unsafe struct EventDirectorState
{
    public uint CooldownTicksRemaining;        // >= 7200 ticks (240s @ 30Hz)
    public ulong EventPrngState;               // Xorshift64 deterministic
    public fixed ushort RecentEventIds[8];     // Anti-repeat ring buffer
    public byte RecentWriteCursor;
    public ActiveContractSlot Contract0;
    public ActiveContractSlot Contract1;
    public ushort PendingChoiceEventId;        // 1..20 (EVT_01..EVT_20)
    public uint PendingChoiceTicksLeft;
    public float PendingChoiceWorldX;
    public float PendingChoiceWorldY;
    public int TotalEventsTriggered;
}

public enum EndgameCrisisTrack : byte
{
    None = 0,
    AbyssalAwakening = 1, // Track A
    GrandCoalition = 2    // Track B
}

public unsafe struct EndgameCrisisState
{
    public byte CrisisTrack;                 // 0=None, 1=AbyssalAwakening, 2=GrandCoalition
    public byte PhaseIndex;                  // 0=Warning(12m), 1..4=Waves, 5=Resolved
    public ushort RemainingCrisisSupply;       // Rút từ CrisisPool hữu hạn
    public uint WarningTicksRemaining;       // 21,600 ticks (12m @ 30Hz)
    public ushort ObjectiveAliveMask;          // Bitmask 3 Trụ Vết Nứt hoặc Căn Cứ Đầu Não
    public byte CoalitionExhaustionPct;      // 0..100 (cho Track 2)
    public byte Flags;                       // Bit0: RewardClaimed, Bit1: JointCrusadeActive, Bit2: Active
    public uint WaveTimerTicks;
    public byte WavesSpawned;
    public fixed int PillarUnitSlots[3];
    public fixed uint PillarUnitGens[3];
}

[Flags]
public enum CampaignStoryFlags : uint
{
    None = 0,
    AlliedElfAndDwarf = 1u << 0,
    ConqueredElfAndDwarf = 1u << 1,
    PersuadedKrag = 1u << 2,
    MalakorDefeated = 1u << 3,
    Seal3Cracked = 1u << 4,
    VaelNyxDefeated = 1u << 5,
    HarmonyEnding = 1u << 6,
    HegemonyEnding = 1u << 7,
    Ch1GoblinSpawned = 1u << 8,
    Ch2MalakorSpawned = 1u << 9,
    Ch3KragSpawned = 1u << 10,
    Ch4TitanBuilt = 1u << 11,
    Ch5AbyssalAwakened = 1u << 12,
    Ch1VillageSaved = 1u << 13,
    Ch2OutpostCleared = 1u << 14,
    Ch3KragResolved = 1u << 15,
    Ch4CoalitionReady = 1u << 16,
    Ch5VaelNyxSpawned = 1u << 17
}

public struct CampaignChapterState
{
    public byte Enabled;
    public byte CurrentChapter; // 1..5
    public uint StoryFlags;
    public byte PendingChoiceKind; // 1=Ch2_ElfDwarf, 2=Ch3_Krag, 3=Ch5_Chronicle
    public int BossUnitSlot;
    public uint BossUnitGen;
    public byte Completed;

    public readonly bool Has(CampaignStoryFlags f) => (StoryFlags & (uint)f) != 0;
    public void Set(CampaignStoryFlags f) => StoryFlags |= (uint)f;
}

/// <summary>
/// Fixed 128-byte cross-mode Mercenary Snapshot shared between Offline AI and Async Online.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe struct MercenaryCompanySnapshot
{
    public ulong CompanyUid;
    public uint SchemaAndRuleFlags;
    public ushort CommanderCatalogId;
    public byte CommanderStars;
    public byte CommanderLevel;
    public uint SkillBuildBits;
    public ushort MountBeastId;
    public fixed ushort GearCatalogIds[5];
    public fixed byte GearTemperAndRarity[5];
    public fixed ushort SquadUnitIds[8];
    public fixed byte SquadCounts[8];
    public fixed byte SquadRuneIds[8];
    public uint TacticalTagMask;
    public ushort BannerEmblemId;
    public ushort HireCostCrowns;
    public uint PowerScoreClamped;
    public uint ContentCrc32;
    public fixed byte ReservedTail[43];

    public uint ComputeCrc32()
    {
        ContentCrc32 = 0;
        byte* ptr = (byte*)System.Runtime.CompilerServices.Unsafe.AsPointer(ref this);
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < 85; i++)
        {
            crc ^= ptr[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
        }
        return ~crc;
    }
}

public enum PendingDirectorDispatchKind : byte
{
    None = 0,
    OnboardingStep = 1,
    SafetyNetRelief = 2,
    CampaignNarrative = 3,
    DynamicEvent = 4,
    ContractAssigned = 5,
    ContractCompleted = 6,
    ContractFailed = 7,
    EndgameCrisisWarning = 8,
    EndgameCrisisWave = 9,
    EndgameCrisisResolved = 10
}

public struct PendingDirectorDispatch
{
    public PendingDirectorDispatchKind Kind;
    public ushort DispatchCardId;
    public ushort SourceEventOrContractId;
    public byte TeamId;
    public byte ExtraArg;
    public float WorldX;
    public float WorldY;
}

public readonly record struct DynamicEventSpec(
    ushort EventId,
    string Code,
    string Title,
    bool IsLifeEvent,
    float GraceSec,
    byte MinEra,
    string Option1Label,
    string Option2Label);

public readonly record struct ContractSpec(
    byte ContractId,
    string Code,
    string Title,
    byte MinEra,
    int DurationTicks,
    byte GloryReward,
    int CrownsReward,
    int ShardsReward);

public static class EventAndContractCatalog
{
    public static readonly DynamicEventSpec[] Events =
    {
        new(1,  "EVT_01", "Wandering Bards at Dance Square", true,  180f, 1, "Host Gala (-80C)", "Free Show"),
        new(2,  "EVT_02", "Spring Blossom & Mass Weddings", true,  180f, 1, "Royal Bouquets (-60R)", "Natural"),
        new(3,  "EVT_03", "Veteran Elder Funeral Rite",     true,  240f, 1, "Heritage Tomb (-50C)", "Stone Marker"),
        new(4,  "EVT_04", "Sudden Pre-Winter Frost",        true,  180f, 1, "Hot Broth (-100R)", "Extra Fires"),
        new(5,  "EVT_05", "Granary Damp & Pests",           true,  180f, 1, "Seal Granary (-60A)", "Village Feast"),
        new(6,  "EVT_06", "Sylvan Elf Caravan Ambush",      false, 210f, 1, "Send Escort", "Pay Ransom (-120R)"),
        new(7,  "EVT_07", "Iron Dwarf Forge Delegation",    false, 240f, 2, "Sign Pact (-200C)", "Trade Alloy"),
        new(8,  "EVT_08", "Orc Warchief Honor Duel",        false, 180f, 2, "Champion Duel", "Feast & Ale (-100R)"),
        new(9,  "EVT_09", "Refugees Fleeing Monster Hive",  false, 150f, 1, "Open Gates (+6 Pop)", "Artisans Only"),
        new(10, "EVT_10", "Spy Caught at Village Festival", false, 240f, 2, "Tribunal Arrest", "Feed Disinfo (-100C)"),
        new(11, "EVT_11", "Mysterious Egg by the Riverbank",false, 240f, 1, "Take to Nest", "Sell to Trader (+220C)"),
        new(12, "EVT_12", "Sacred Omen at the Sanctum",     false, 180f, 2, "Thanksgiving (-120R)", "Quiet Prayer"),
        new(13, "EVT_13", "Grave Robbers at Memorial",      false, 180f, 2, "Arrest Raiders", "Recruit Scavengers"),
        new(14, "EVT_14", "Aether Crystal Vein Eruption",   false, 210f, 2, "Tap Vein (+Fuel)", "Seal Vein (+Shards)"),
        new(15, "EVT_15", "Unstable Waygate Surge",         false, 180f, 3, "Stabilize Rune", "Emergency Seal"),
        new(16, "EVT_16", "Velvet Caravan Requests Escort", false, 150f, 2, "Rescue Caravan", "Hold Line"),
        new(17, "EVT_17", "Stormbound Skyship Wreckage",    false, 240f, 2, "Salvage Crew (+200A)", "Shore Scavenge"),
        new(18, "EVT_18", "Village Culinary & Dance Fair",  true,  210f, 1, "Royal Prize (-150C)", "Local Fair"),
        new(19, "EVT_19", "Lv5 Veteran Seeks Academy",      false, 240f, 2, "Promote / Drill", "Retire Bonus (+80C)"),
        new(20, "EVT_20", "Meteor Shower Before Eclipse",   false,  12f, 1, "Harvest Shards", "Brace Defenses")
    };

    public static readonly ContractSpec[] Contracts =
    {
        new(1, "CTR_01", "Keep First-Night Hearth",     1, 14400, 2, 120, 40),
        new(2, "CTR_02", "Purge Border Monster Hive",   1, 18000, 2, 160, 100),
        new(3, "CTR_03", "Secure Supply Convoy Route",  1, 10800, 1, 220, 50),
        new(4, "CTR_04", "Winter Famine & Plague Aid",  2, 12600, 1, 200, 80),
        new(5, "CTR_05", "Escort Allied Trade Caravan", 2, 14400, 0, 350, 120),
        new(6, "CTR_06", "Clear Abyssal Raiders",       2, 18000, 2, 450, 100),
        new(7, "CTR_07", "Deliver Quartermaster Stock", 2, 10800, 0, 380, 140),
        new(8, "CTR_08", "Hunt Marked Nemesis / Alpha", 3, 21600, 2, 500, 200)
    };
}
