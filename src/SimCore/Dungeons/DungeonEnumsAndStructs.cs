using System;

namespace AetherCrown.SimCore.Dungeons;

public enum VaultArchetypeId : byte
{
    Rune = 0,   // Hầm Cổ Ngữ Tiền Nhân (vault_rune)
    Dragon = 1, // Phế Tích Long Tộc (vault_dragon)
    Warren = 2, // Động Mẹ Dị Chủng (vault_warren)
    Spire = 3   // Tháp Pháp Sư Chìm (vault_spire)
}

public enum VaultTrapKind : byte
{
    None = 0,
    WardPylon = 1,        // TR_01: 90% enemy DR until broken
    SoulBell = 2,         // TR_02: 6s alarm -> +12 Alert & spawns reinforcement
    PulseFloor = 3,       // TR_03: 8s cycle (2s warn -> 2s 110 dmg to all)
    MiasmaValve = 4,      // TR_04: break -> 10s toxic cloud (45 dmg/s to organics)
    CrystalBulkhead = 5,  // TR_05: 2500 HP gate (dwf_bore 2x, smash +8 Alert)
    DormantTurret = 6,    // TR_06: repair 8s (80 Alloy) -> fights for player
    SpawningSac = 7,      // TR_07: spawns every 24s, fire 2x dmg
    ArcaneBeamGate = 8,   // TR_08: 160 dmg/s until switch disabled
    HiddenSpikeSnare = 9, // TR_09: hidden unless Detector r=18t, 95 dmg + 3s root
    StaticPylon = 10,     // TR_10: 14s pulse strips Aegis r=8t
    SupplyBrazier = 11,   // TR_11: +35% HP, Supplied, +40 Energy (4s interact)
    RecallCircle = 12     // TR_12: Extract vs Delve Deeper
}

public enum VaultStrikePreset : byte
{
    VanguardBreachers = 0, // Tiên Phong Khoan Phá
    MistwoodRaiders = 1,   // Biệt Kích Rừng Sương
    ArcaneBreakers = 2     // Ma Đạo Thử Nghiệm
}

public enum VaultLootKind : byte
{
    None = 0,
    Alloy = 1,
    RelicShards = 2,
    Herbs = 3,
    RelicCore = 4,
    GloryToken = 5,
    Blueprint = 6,
    Equipment = 7,
    Rune = 8,
    BeastEgg = 9,
    DragonEgg = 10
}

public enum PendingDungeonDispatchKind : byte
{
    None = 0,
    CoopAllyEntered = 1, // DSP_21_VAULT
    VaultUnlocked = 2    // DSP_22_VAULT
}

public struct PendingDungeonDispatch
{
    public PendingDungeonDispatchKind Kind;
    public byte TeamId;
    public ushort VaultPoiId;
    public float WorldX;
    public float WorldY;
}

public struct VaultLootEntry
{
    public VaultLootKind Kind;
    public byte SubId;     // SpeciesId, ItemRarity, BlueprintId, RuneId
    public ushort Amount;
    public ushort CatalogId;
}

public struct VaultPoiNode
{
    public ushort VaultId;
    public short TileX;
    public short TileY;
    public VaultArchetypeId Archetype;
    public byte Tier;             // 1..5
    public byte BiomeId;
    public uint LockoutUntilTick; // 3 days (T1-2) or 5 days (T3-5)
    public uint FirstClearMask;   // Bit per teamId (0..19)
    public uint ClearCount;
}

public struct VaultTrapProp
{
    public byte Active;
    public VaultTrapKind Kind;
    public byte OwnerTeam;        // 19 = Abyssal/Vault, 0..18 = Converted player turret
    public byte RoomIndex;
    public byte Revealed;         // For HiddenSpikeSnare (TR_09)
    public byte TriggeredOrDisabled;
    public float WorldX;
    public float WorldY;
    public float Hp;
    public float MaxHp;
    public float CycleTimerSec;
    public float ActiveEffectSec;
    public float InteractProgressSec;
}

public struct VaultUnitBackup
{
    public int UnitSlot;
    public uint UnitGen;
    public float SavedX;
    public float SavedY;
    public byte WasCommander;
}

public unsafe struct VaultInstanceState
{
    public byte Active;               // 0: empty, 1: active
    public byte OwnerTeamId;
    public ushort VaultPoiId;
    public VaultArchetypeId Archetype;
    public byte Tier;                 // 1..5
    public byte CurrentFloor;         // 1..5
    public byte TotalFloors;          // 3..5
    public byte SubMapTiles;          // 128 or 192
    public byte RoomCount;
    public byte BossCleared;
    public byte WardenSpawnedMask;    // Bit 0: Alert 4 warden, Bit 1: Alert 5 warden
    public byte RecallMode;           // 0: None, 1: Extract (3s), 2: Abort (5s)
    public byte EmergencyCount;
    public byte LootCount;
    public float AlertScore;          // 0..100
    public float FloorElapsedSec;
    public ushort CollapseTicksLeft;  // 2250 (75s @ 30Hz) when Alert >= 95
    public ushort RecallChannelTicks; // 90 (3s) Extract or 150 (5s) Abort
    public uint InstanceSeed;
    public int BossUnitSlot;
    public int CommanderUnitSlot;
    public fixed byte EmergencyIdx[2]; // 255 = empty
}
