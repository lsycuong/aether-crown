using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Actors;

/// <summary>Mount category matching <c>mounts.json</c> (None / NormalMount / Dragon / ThanThu).</summary>
public enum MountCategory : byte
{
    None = 0,
    NormalMount = 1,
    Dragon = 2,
    ThanThu = 3
}

/// <summary>Bitflags for per-actor progression and manual gear overrides.</summary>
[Flags]
public enum ActorProfileFlags : byte
{
    None = 0,
    ManualGearLock = 1 << 0,
    IsCommander = 1 << 1,
    IsOfficer = 1 << 2,
    IsCitizen = 1 << 3,
    FromColonyCitizen = 1 << 4
}

/// <summary>
/// Pure blittable value-type character profile (0-alloc, fixed 96 bytes/slot).
/// Embedded directly in <c>VisualCitizenSlot</c> and stored flat in <see cref="ActorProfileStore.UnitProfiles"/>
/// for all <c>UnitStore[65536]</c> soldiers and commanders.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ActorProfileData
{
    public const int MaxClassSkillSlots = 11; // PhapSu has 11 skills (0..10), others 9..10
    public const byte MaxSkillLevel = 10;
    public const byte MaxLevel = 150;
    public const byte NoClanSkill = 255;

    public byte Enabled;           // 1 = entity uses realm character progression & visual rig
    public byte ClassId;           // 0=KiemKhach, 1=ChienBinh, 2=PhapSu, 3=DauSi, 4=CungThu
    public byte Gender;            // 1=Male, 2=Female (deterministic random on spawn)
    public byte Level;             // 1..150 (newborn/novice starts at 1)
    public uint Exp;               // Current XP
    public uint ExpToNext;         // XP required for next level
    public short HeadId;           // char/head/{id}
    public short BodyId;           // char/body/{id}
    public short LegId;            // char/leg/{id}
    public short HatId;            // -1 = no hat, >=0 = char/hat/{id}
    public short SkinIndex;        // -1 = no coat/skin, >=0 = index in AllSkins
    public byte WeaponStyleId;     // styleId in weapons.json for ClassId
    public byte WeaponColorIdx;    // color sheet index derived from EnhanceLevel
    public byte EnhanceLevel;      // 0..15 (>=9 activates foot aura + weapon glow)
    public sbyte MountIndex;       // -1 = on foot, 0..N = index into AllMounts/AllDragons/AllThanThus
    public byte MountKind;         // 0=None, 1=NormalMount, 2=Dragon, 3=ThanThu
    public byte MountVariant;      // mount variant / color sheet index
    public sbyte PetIndex;         // -1 = no pet, 0..41 = index into 42 pets
    public byte Flags;             // ActorProfileFlags (bit 0 = ManualGearLock)

    // Fixed skill levels (0..10 per class skill, supports up to 11 class skills including PhapSu c2_s10)
    public byte SkillLv0, SkillLv1, SkillLv2, SkillLv3, SkillLv4;
    public byte SkillLv5, SkillLv6, SkillLv7, SkillLv8, SkillLv9, SkillLv10;
    public byte ClanSkillId;       // 255 = none, 0..7 = clan skill unlocked at Lv40+ / Officer / Commander
    public byte ClanSkillLv;       // 0..10
    public byte UnspentSkillPts;   // Auto-allocated immediately on level-up

    // Derived combat stats from Level + Gear + Class + Skills
    public int MaxMp;
    public int CurrentMp;
    public int Attack;
    public int Defense;
    public int MagicDefense;
    public float CritChancePct;
    public float BaoKichChancePct;
    public float ArmorPiercePct;
    public float DodgeChancePct;

    // Primary attributes (+1 all & +5 potential pts/lv auto-allocated) + 6x 4-bit career mastery
    public ushort Strength;
    public ushort Agility;
    public ushort Spirit;
    public ushort Health;
    public ushort Luck;
    public ushort UnspentStatPts;
    public uint PackedCareerLevels;

    public readonly bool IsEnabled => Enabled != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly int GetCareerLevel(int careerIndex)
        => (uint)careerIndex >= 6u ? 1 : (int)(((PackedCareerLevels >> (careerIndex * 4)) & 0xFu) + 1u);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetCareerLevel(int careerIndex, int level)
    {
        if ((uint)careerIndex >= 6u) return;
        uint stored = (uint)(Math.Clamp(level, 1, 10) - 1);
        uint mask = 0xFu << (careerIndex * 4);
        PackedCareerLevels = (PackedCareerLevels & ~mask) | (stored << (careerIndex * 4));
    }
    public readonly bool HasAuraPlus9 => EnhanceLevel >= 9;
    public readonly bool ManualGearLock => (Flags & (byte)ActorProfileFlags.ManualGearLock) != 0;
    public readonly CharacterGender GenderEnum => Gender == (byte)CharacterGender.Female ? CharacterGender.Female : CharacterGender.Male;
    public readonly ClassId ClassEnum => ClassId <= (byte)RealmData.ClassId.CungThu ? (ClassId)ClassId : RealmData.ClassId.KiemKhach;
    public readonly MountCategory MountKindEnum => (MountCategory)MountKind;

    public void SetManualGearLock(bool locked)
    {
        if (locked) Flags |= (byte)ActorProfileFlags.ManualGearLock;
        else Flags &= unchecked((byte)~(byte)ActorProfileFlags.ManualGearLock);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly byte GetSkillLevel(int skillId) => skillId switch
    {
        0 => SkillLv0,
        1 => SkillLv1,
        2 => SkillLv2,
        3 => SkillLv3,
        4 => SkillLv4,
        5 => SkillLv5,
        6 => SkillLv6,
        7 => SkillLv7,
        8 => SkillLv8,
        9 => SkillLv9,
        10 => SkillLv10,
        _ => 0
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetSkillLevel(int skillId, byte level)
    {
        byte clamped = level > MaxSkillLevel ? MaxSkillLevel : level;
        switch (skillId)
        {
            case 0: SkillLv0 = clamped; break;
            case 1: SkillLv1 = clamped; break;
            case 2: SkillLv2 = clamped; break;
            case 3: SkillLv3 = clamped; break;
            case 4: SkillLv4 = clamped; break;
            case 5: SkillLv5 = clamped; break;
            case 6: SkillLv6 = clamped; break;
            case 7: SkillLv7 = clamped; break;
            case 8: SkillLv8 = clamped; break;
            case 9: SkillLv9 = clamped; break;
            case 10: SkillLv10 = clamped; break;
        }
    }

    public readonly int GetTotalSkillLevels()
        => SkillLv0 + SkillLv1 + SkillLv2 + SkillLv3 + SkillLv4
         + SkillLv5 + SkillLv6 + SkillLv7 + SkillLv8 + SkillLv9 + SkillLv10;

    public readonly CombatantStats ToCombatantStats(int maxHp, int currentHp, bool isEliteOrBoss = false)
        => new(
            Attack,
            Defense,
            MagicDefense,
            maxHp,
            currentHp,
            MaxMp,
            CurrentMp,
            CritChancePct,
            BaoKichChancePct,
            ArmorPiercePct,
            DodgeChancePct,
            isEliteOrBoss);
}

/// <summary>Zero-alloc event emitted on level-up so Phase 07 can spawn level-up VFX + "LEN CAP!" popup.</summary>
public struct ActorLevelUpEvent
{
    public byte IsCitizen;
    public byte NewLevel;
    public byte ClassId;
    public byte TeamId;
    public int SlotIndex;
    public float WorldX;
    public float WorldY;
}

/// <summary>
/// Zero-allocation SoA store holding actor progression state for all 65,536 <see cref="UnitStore"/> slots
/// plus precomputed data-driven gear progression tiers and level-up event stream.
/// </summary>
public struct SoldierCivilianMeta
{
    public ushort HomeSettlementId;
    public byte AgeYears;
    public byte DeathAgeThreshold;
    public byte RaceId;
    public byte Gender;
    public byte Pot0, Pot1, Pot2, Pot3, Pot4, Pot5;
    public byte Valid;
}

public sealed class ActorProfileStore
{
    public const int MaxLevelUpEvents = 256;

    public readonly ActorProfileData[] UnitProfiles = new ActorProfileData[UnitStore.Capacity];
    public readonly SoldierCivilianMeta[] UnitCivilianMetas = new SoldierCivilianMeta[UnitStore.Capacity];
    public readonly ActorLevelUpEvent[] LevelUpEvents = new ActorLevelUpEvent[MaxLevelUpEvents];

    public int LevelUpEventCount { get; private set; }
    public int TotalLevelUps { get; private set; }

    public RealmMasterCatalog? Catalog { get; private set; }
    public ActorGearTierTable? GearTiers { get; private set; }

    public void BindCatalog(RealmMasterCatalog? catalog)
    {
        if (ReferenceEquals(Catalog, catalog) && (catalog == null || GearTiers != null))
            return;
        Catalog = catalog;
        GearTiers = catalog != null ? ActorGearTierTable.Build(catalog) : null;
    }

    public void Clear()
    {
        Array.Clear(UnitProfiles, 0, UnitProfiles.Length);
        Array.Clear(UnitCivilianMetas, 0, UnitCivilianMetas.Length);
        Array.Clear(LevelUpEvents, 0, LevelUpEvents.Length);
        LevelUpEventCount = 0;
        TotalLevelUps = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearUnitSlot(int slot)
    {
        if ((uint)slot < UnitStore.Capacity)
        {
            UnitProfiles[slot] = default;
            UnitCivilianMetas[slot] = default;
        }
    }

    public void PushLevelUpEvent(bool isCitizen, int slotIndex, byte newLevel, byte classId, byte teamId, float wx, float wy)
    {
        TotalLevelUps++;
        if (LevelUpEventCount >= MaxLevelUpEvents)
            return;
        LevelUpEvents[LevelUpEventCount++] = new ActorLevelUpEvent
        {
            IsCitizen = (byte)(isCitizen ? 1 : 0),
            NewLevel = newLevel,
            ClassId = classId,
            TeamId = teamId,
            SlotIndex = slotIndex,
            WorldX = wx,
            WorldY = wy
        };
    }

    public int DrainLevelUpEvents(Span<ActorLevelUpEvent> dest)
    {
        int n = Math.Min(LevelUpEventCount, dest.Length);
        for (int i = 0; i < n; i++)
            dest[i] = LevelUpEvents[i];
        if (n < LevelUpEventCount)
        {
            for (int i = n; i < LevelUpEventCount; i++)
                LevelUpEvents[i - n] = LevelUpEvents[i];
            LevelUpEventCount -= n;
        }
        else
        {
            LevelUpEventCount = 0;
        }
        return n;
    }
}
