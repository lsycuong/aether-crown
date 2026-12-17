using System;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

public enum HiveArchetypeKind : byte
{
    Pack = 0,        // hive_pack: Scavenger Den (T1..T4)
    Warren = 1,      // hive_warren: Sub-Hive Warren (T1..T4)
    Mycelium = 2,    // hive_mycelium: Spore Brood-Nest (T1..T5)
    DragonLair = 3,  // hive_lair: Elemental Dragon Lair (T2..T5)
    AbyssalRift = 4  // hive_rift: Abyssal Tear (T3..T5)
}

[Flags]
public enum MonsterMutationMask : byte
{
    None = 0,
    Stonehide = 1 << 0,    // Bit 0: Heavy armor + -20% Kinetic dmg taken
    Corrosive = 1 << 1,    // Bit 1: Attacks apply Corrode (-12% armor 4s)
    UmbralCloak = 1 << 2,  // Bit 2: Night stealth until attack/detector
    AegisShell = 1 << 3,   // Bit 3: +25% MaxHP as Aegis shield
    BlightBurst = 1 << 4,  // Bit 4: Explodes on death (r=3.5 tiles, 120 Arcane)
    BloodFrenzy = 1 << 5   // Bit 5: <50% HP -> +20% atk speed, +15% move speed
}

public enum WorldBossKind : byte
{
    IgnisVex = 0,    // Cinderforge Wastes — Magma Dragon Tyrant
    Glacirath = 1,   // Prismfrost Tundra — Frost Crystal Queen
    MyceliaKor = 2,  // Mycelial Canopy — Spore Broodmother
    Thalassor = 3,   // Tempest Archipelago — Storm Sea Serpent
    KragThul = 4,    // Ironspine Canyons — Basalt Fortress Dragon
    VaelNyx = 5,     // Abyssal Scar — Abyssal Sovereign (aby_sovereign)
    SolAurex = 6     // Sealed Sanctum — Astral Star-Phoenix (hidden boss)
}

public enum EggKind : byte
{
    BeastWolf = 0,
    BeastRam = 1,
    BeastCroc = 2,
    BeastHawk = 3,
    BeastSnowWolf = 4,
    BeastScorpion = 5,
    BeastStag = 6,
    BeastBloodDrake = 7,
    DragonFire = 8,
    DragonFrost = 9,
    DragonVerdant = 10,
    DragonStorm = 11,
    DragonStone = 12,
    DragonVoid = 13,
    PhoenixStar = 14
}

public enum TelegraphShape : byte
{
    Circle = 0,
    Cone = 1,
    Line = 2
}

public enum BloodEclipsePhase : byte
{
    Dormant = 0,
    EarlyWarning = 1,  // T - 12 min
    BloodDusk = 2,     // T - 90s
    EclipseActive = 3  // 300s (5 min), 3 waves
}

public struct HiveState
{
    public byte Active;
    public ushort HiveId;
    public byte TeamId;
    public int UnitSlot;
    public uint UnitGen;
    public HiveArchetypeKind Archetype;
    public byte BiomeId;
    public byte Tier;          // 1..5
    public byte RegionId;
    public MonsterMutationMask MutationMask;
    public byte LodTier;       // 0=A, 1=B, 2=C
    public float PosX;
    public float PosY;
    public float Hp;
    public float MaxHp;
    public float Biomass;
    public float SpawnCharge01;
    public ushort SpawnedAliveCount;
    public ushort TotalUnitsSpawned;
    public ushort RaidCooldownTicks;
    public ushort LureTargetFactionId;
    public uint NextSpawnTick;

    // Rolling damage tracking across 5 DamageTypes (Kinetic..SkyPiercer)
    public float Dmg0;
    public float Dmg1;
    public float Dmg2;
    public float Dmg3;
    public float Dmg4;

    // Adaptive soft resistance 0..20 (%) per DamageType
    public byte Resist0;
    public byte Resist1;
    public byte Resist2;
    public byte Resist3;
    public byte Resist4;

    public readonly byte GetResistPct(DamageType dt) => (int)dt switch
    {
        0 => Resist0,
        1 => Resist1,
        2 => Resist2,
        3 => Resist3,
        4 => Resist4,
        _ => 0
    };

    public void SetResistPct(DamageType dt, byte pct)
    {
        byte c = Math.Clamp(pct, (byte)0, (byte)20);
        switch ((int)dt)
        {
            case 0: Resist0 = c; break;
            case 1: Resist1 = c; break;
            case 2: Resist2 = c; break;
            case 3: Resist3 = c; break;
            case 4: Resist4 = c; break;
        }
    }

    public void RecordDamageType(DamageType dt, float amount)
    {
        switch ((int)dt)
        {
            case 0: Dmg0 += amount; break;
            case 1: Dmg1 += amount; break;
            case 2: Dmg2 += amount; break;
            case 3: Dmg3 += amount; break;
            case 4: Dmg4 += amount; break;
        }
    }

    public readonly float GetRecordedDamage(int idx) => idx switch
    {
        0 => Dmg0,
        1 => Dmg1,
        2 => Dmg2,
        3 => Dmg3,
        4 => Dmg4,
        _ => 0f
    };

    public void DecayRecordedDamage(float factor)
    {
        Dmg0 *= factor;
        Dmg1 *= factor;
        Dmg2 *= factor;
        Dmg3 *= factor;
        Dmg4 *= factor;
    }
}

public struct BossEncounterState
{
    public byte Active;
    public WorldBossKind BossKind;
    public byte PhaseIndex;       // 0=P1(100..70), 1=P2(70..35), 2=P3(<35), 3=Desperation(<10 Vael-Nyx)
    public byte IsGrounded;
    public byte LeashResetting;
    public byte PhoenixEggActive;
    public byte P2Triggered;
    public byte P3Triggered;
    public byte P4Triggered;
    public int BossSlot;
    public uint BossGen;
    public int HiveId;
    public float AnchorX;
    public float AnchorY;
    public float WingBreakAccum;         // 0..100
    public ushort GroundedRemainingTicks;
    public ushort StaggeredTicks;
    public ushort InterruptRemainingTicks;
    public ushort InterruptCooldownTicks;
    public ushort TelegraphCooldownTicks;
    public byte PendingSkillKind;
    public ushort ActiveObjectiveCount;
    public ushort PhoenixEggTicksLeft;
    public uint RespawnUnlockTick;

    // Up to 4 Arena Objectives (0-alloc fixed fields)
    public int ObjSlot0, ObjSlot1, ObjSlot2, ObjSlot3;
    public uint ObjGen0, ObjGen1, ObjGen2, ObjGen3;

    // Contribution tracking across teams 0..7 for Joint Crusade loot
    public float DmgTeam0, DmgTeam1, DmgTeam2, DmgTeam3, DmgTeam4, DmgTeam5, DmgTeam6, DmgTeam7;

    public void ClearObjectives()
    {
        ActiveObjectiveCount = 0;
        ObjSlot0 = ObjSlot1 = ObjSlot2 = ObjSlot3 = -1;
        ObjGen0 = ObjGen1 = ObjGen2 = ObjGen3 = 0;
    }

    public void SetObjective(int idx, int slot, uint gen)
    {
        switch (idx)
        {
            case 0: ObjSlot0 = slot; ObjGen0 = gen; break;
            case 1: ObjSlot1 = slot; ObjGen1 = gen; break;
            case 2: ObjSlot2 = slot; ObjGen2 = gen; break;
            case 3: ObjSlot3 = slot; ObjGen3 = gen; break;
        }
    }

    public readonly (int Slot, uint Gen) GetObjective(int idx) => idx switch
    {
        0 => (ObjSlot0, ObjGen0),
        1 => (ObjSlot1, ObjGen1),
        2 => (ObjSlot2, ObjGen2),
        3 => (ObjSlot3, ObjGen3),
        _ => (-1, 0u)
    };

    public void AddTeamDamage(int teamId, float dmg)
    {
        switch (teamId)
        {
            case 0: DmgTeam0 += dmg; break;
            case 1: DmgTeam1 += dmg; break;
            case 2: DmgTeam2 += dmg; break;
            case 3: DmgTeam3 += dmg; break;
            case 4: DmgTeam4 += dmg; break;
            case 5: DmgTeam5 += dmg; break;
            case 6: DmgTeam6 += dmg; break;
            case 7: DmgTeam7 += dmg; break;
        }
    }

    public readonly float GetTeamDamage(int teamId) => teamId switch
    {
        0 => DmgTeam0,
        1 => DmgTeam1,
        2 => DmgTeam2,
        3 => DmgTeam3,
        4 => DmgTeam4,
        5 => DmgTeam5,
        6 => DmgTeam6,
        7 => DmgTeam7,
        _ => 0f
    };

    public readonly float GetTotalDamageDealt()
        => DmgTeam0 + DmgTeam1 + DmgTeam2 + DmgTeam3 + DmgTeam4 + DmgTeam5 + DmgTeam6 + DmgTeam7;
}

public struct TelegraphZone
{
    public byte Active;
    public TelegraphShape Shape;
    public byte TeamId;
    public byte BossKind;
    public int SourceSlot;
    public uint SourceGen;
    public float CenterX;
    public float CenterY;
    public float AngleRad;
    public float RadiusPx;
    public float HalfAngleRad;
    public float LengthPx;
    public float Damage;
    public DamageType DmgType;
    public UnitStatusFlags ApplyStatus;
    public float ElapsedSec;
    public float DurationSec;
    public uint ColorPacked;
    public float IceIntegrityDamage;
    public float MoraleDrain;
}

public struct BloodEclipseState
{
    public BloodEclipsePhase Phase;
    public int CycleDurationTicks;     // Default 3 campaign days = 64,800 ticks
    public int CycleTicksRemaining;
    public int ActiveTicksRemaining;   // 9,000 ticks (300s)
    public byte WaveIndex;             // 0..3
    public ushort EclipseCount;
    public byte HarvestClaimedForCycle;
    public byte SettlementsDamagedInEclipse;
    public byte Wave1Fired;
    public byte Wave2Fired;
    public byte Wave3Fired;
}

public struct SeasonDirectorState
{
    public SeasonKind CurrentSeason;
    public ushort TransitionRowCursor;
    public int SeasonTicksLeft;
    public int SeasonDurationTicks;    // Default 43,200 ticks (24 min @ 30Hz)
    public ulong SeasonRngState;
    public float WinterSnowFactor;     // 0..1 smooth visual blend
    public byte BlizzardActive;
    public int MiracleWarmthTicks;     // >0 when Sanctuary Winter Miracle active
    public int CataclysmCdTicks;
}

public struct BattlefieldCarrion
{
    public byte Active;
    public float PosX;
    public float PosY;
    public float SupplyRemaining;
    public ushort TicksLeft;
}

public struct TeamEcologyLootState
{
    public int GloryTokens;
    public int CrystalCores;
    public int RelicShards;
    public int EquipmentDrops;
    public int MythicMaterials;

    // Per-biome EggPity (0..100%, +20% per dry T2+ hive clear, guaranteed 100% at 5th)
    public byte Pity0, Pity1, Pity2, Pity3, Pity4, Pity5, Pity6, Pity7;

    // Egg inventory counts across 15 EggKind entries
    public ushort Egg0, Egg1, Egg2, Egg3, Egg4, Egg5, Egg6, Egg7;
    public ushort Egg8, Egg9, Egg10, Egg11, Egg12, Egg13, Egg14;

    public readonly byte GetPity(int biomeId) => biomeId switch
    {
        0 => Pity0, 1 => Pity1, 2 => Pity2, 3 => Pity3,
        4 => Pity4, 5 => Pity5, 6 => Pity6, 7 => Pity7,
        _ => 0
    };

    public void SetPity(int biomeId, byte val)
    {
        byte c = Math.Clamp(val, (byte)0, (byte)100);
        switch (biomeId)
        {
            case 0: Pity0 = c; break; case 1: Pity1 = c; break;
            case 2: Pity2 = c; break; case 3: Pity3 = c; break;
            case 4: Pity4 = c; break; case 5: Pity5 = c; break;
            case 6: Pity6 = c; break; case 7: Pity7 = c; break;
        }
    }

    public readonly ushort GetEggCount(EggKind kind) => (int)kind switch
    {
        0 => Egg0, 1 => Egg1, 2 => Egg2, 3 => Egg3, 4 => Egg4,
        5 => Egg5, 6 => Egg6, 7 => Egg7, 8 => Egg8, 9 => Egg9,
        10 => Egg10, 11 => Egg11, 12 => Egg12, 13 => Egg13, 14 => Egg14,
        _ => 0
    };

    public void AddEgg(EggKind kind, int count = 1)
    {
        switch ((int)kind)
        {
            case 0: Egg0 += (ushort)count; break; case 1: Egg1 += (ushort)count; break;
            case 2: Egg2 += (ushort)count; break; case 3: Egg3 += (ushort)count; break;
            case 4: Egg4 += (ushort)count; break; case 5: Egg5 += (ushort)count; break;
            case 6: Egg6 += (ushort)count; break; case 7: Egg7 += (ushort)count; break;
            case 8: Egg8 += (ushort)count; break; case 9: Egg9 += (ushort)count; break;
            case 10: Egg10 += (ushort)count; break; case 11: Egg11 += (ushort)count; break;
            case 12: Egg12 += (ushort)count; break; case 13: Egg13 += (ushort)count; break;
            case 14: Egg14 += (ushort)count; break;
        }
    }

    public readonly int TotalEggs
        => Egg0 + Egg1 + Egg2 + Egg3 + Egg4 + Egg5 + Egg6 + Egg7
         + Egg8 + Egg9 + Egg10 + Egg11 + Egg12 + Egg13 + Egg14;
}
