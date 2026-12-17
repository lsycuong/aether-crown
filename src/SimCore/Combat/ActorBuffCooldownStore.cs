using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Combat;

/// <summary>
/// Blittable active buff/debuff/passive instance stored flat in <see cref="ActorBuffCooldownStore"/> (0-alloc).
/// Mirrors 1:1 <c>ActiveBuffInstance</c> fields and semantics.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ActorActiveBuff
{
    public int BuffId;
    public int SourceActorIndex;
    public int Value;
    public int SecondaryValue;
    public short EffectId;
    public byte Kind;          // BuffKind
    public byte Level;         // 1..10
    public byte Flags;         // bit0=Active, bit1=IsDebuff, bit2=IsPassive, bit3=IsCenter
    public byte Pad0;
    public short Pad1;
    public float RemainingSec;
    public float TotalDurationSec;
    public double PeriodicAccumSec;

    public const byte FlagActive = 1 << 0;
    public const byte FlagDebuff = 1 << 1;
    public const byte FlagPassive = 1 << 2;
    public const byte FlagCenter = 1 << 3;

    public readonly bool IsActive => (Flags & FlagActive) != 0;
    public readonly bool IsDebuff => (Flags & FlagDebuff) != 0;
    public readonly bool IsPassive => (Flags & FlagPassive) != 0;
    public readonly bool IsCenter => (Flags & FlagCenter) != 0;
    public readonly BuffKind KindEnum => (BuffKind)Kind;
}

/// <summary>
/// Aggregated passive and active buff modifiers for one actor at the current tick.
/// Exact 1:1 fields and aggregation rules with source <c>BuffModifiers</c>.
/// </summary>
public readonly record struct ActorBuffModifiers(
    int AttackPercent,
    int DefensePercent,
    int ArmorReductionPercent,
    int DamageReductionPercent,
    int ReflectChancePercent,
    int ReflectDamagePercent,
    int CritPercent,
    int DodgePercent,
    int MaxHpPercent,
    int MaxMpPercent,
    int CurrentHpDamagePercent,
    int MaxMpDamagePercent,
    int TrueDamageFlat,
    int TrueDamageAttackPercent,
    int ArmorPierceChancePercent,
    int PoisonCritBonusPercent,
    int MpShieldAbsorbPercent,
    int MpToHpHealPercent,
    bool HasPoisonArrow,
    int PoisonArrowPercent,
    int PoisonArrowDurationSec,
    bool IsStunned,
    bool IsPetrified,
    bool IsFrozen,
    bool IsBlinded,
    bool IsDeepWounded,
    bool IsElectrified,
    bool IsPoisoned
)
{
    public bool IsCrowdControlled => IsStunned || IsPetrified || IsFrozen;
}

/// <summary>Blittable periodic DoT/HoT tick emitted every 1.0s (Poison / MaxHpRegenPassive).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly struct PeriodicBuffTick
{
    public readonly int ActorIndex;
    public readonly int BuffId;
    public readonly int DeltaHp;
    public readonly int SourceActorIndex;
    public readonly BuffKind Kind;

    public PeriodicBuffTick(int actorIndex, int buffId, BuffKind kind, int deltaHp, int sourceActorIndex)
    {
        ActorIndex = actorIndex;
        BuffId = buffId;
        Kind = kind;
        DeltaHp = deltaHp;
        SourceActorIndex = sourceActorIndex;
    }
}

/// <summary>
/// Zero-allocation SoA buff and skill-cooldown store covering all <see cref="UnitStore.Capacity"/> units
/// (<c>0..65535</c>) plus <see cref="ActorMotionStore.CitizenCapacity"/> citizens (<c>65536..66047</c>).
/// Supports all 21 <see cref="BuffKind"/> categories and 29 buff definitions from <c>buffs.json</c>.
/// </summary>
public sealed partial class ActorBuffCooldownStore
{
    public const int UnitOffset = 0;
    public const int CitizenOffset = UnitStore.Capacity;
    public const int WorldMonsterOffset = UnitStore.Capacity + ActorMotionStore.CitizenCapacity;
    public const int Capacity = WorldMonsterOffset + Ecology.WorldMonsterStore.Capacity;

    public const int MaxSkillSlotsPerActor = 12; // 0..10 class skills + slot 11 clan skill
    public const int ClanSkillCooldownSlot = 11;
    public const int MaxActiveBuffsPerActor = 8;
    public const double PeriodicIntervalSec = 1.0;
    public const double RegenOutOfCombatSec = 10.0;

    public readonly float[] SkillCooldowns = new float[Capacity * MaxSkillSlotsPerActor];
    public readonly ActorActiveBuff[] ActiveBuffs = new ActorActiveBuff[Capacity * MaxActiveBuffsPerActor];
    public readonly byte[] ActiveBuffCount = new byte[Capacity];
    public readonly double[] LastDamagedTimeSec = new double[Capacity];

    // Dense active actor lists for O(active) 0-alloc per-tick updates
    private readonly int[] _buffedActors = new int[Capacity];
    private readonly int[] _buffedActorDensePos = new int[Capacity];
    private int _buffedActorCount;

    private readonly int[] _cooldownActors = new int[Capacity];
    private readonly int[] _cooldownActorDensePos = new int[Capacity];
    private int _cooldownActorCount;

    private double _elapsedSec;

    public double ElapsedSec => _elapsedSec;
    public int BuffedActorCount => _buffedActorCount;
    public int CooldownActorCount => _cooldownActorCount;

    public ActorBuffCooldownStore()
    {
        Array.Fill(_buffedActorDensePos, -1);
        Array.Fill(_cooldownActorDensePos, -1);
        Array.Fill(LastDamagedTimeSec, -999.0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int UnitToActorIndex(int unitSlot) => unitSlot;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CitizenToActorIndex(int citizenIdx) => CitizenOffset + citizenIdx;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCitizenActor(int actorIndex) => actorIndex >= CitizenOffset && actorIndex < WorldMonsterOffset;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ActorToCitizenIndex(int actorIndex) => actorIndex - CitizenOffset;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int WorldMonsterToActorIndex(int monsterSlot) => WorldMonsterOffset + monsterSlot;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsWorldMonsterActor(int actorIndex) => actorIndex >= WorldMonsterOffset && actorIndex < Capacity;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ActorToWorldMonsterIndex(int actorIndex) => actorIndex - WorldMonsterOffset;

    public void Reset()
    {
        for (int i = 0; i < _buffedActorCount; i++)
        {
            int a = _buffedActors[i];
            int baseIdx = a * MaxActiveBuffsPerActor;
            Array.Clear(ActiveBuffs, baseIdx, MaxActiveBuffsPerActor);
            ActiveBuffCount[a] = 0;
            _buffedActorDensePos[a] = -1;
            LastDamagedTimeSec[a] = -999.0;
        }
        _buffedActorCount = 0;

        for (int i = 0; i < _cooldownActorCount; i++)
        {
            int a = _cooldownActors[i];
            Array.Clear(SkillCooldowns, a * MaxSkillSlotsPerActor, MaxSkillSlotsPerActor);
            _cooldownActorDensePos[a] = -1;
        }
        _cooldownActorCount = 0;
        _elapsedSec = 0.0;
    }

    public void ClearActor(int actorIndex)
    {
        if ((uint)actorIndex >= Capacity) return;

        int bPos = _buffedActorDensePos[actorIndex];
        if (bPos >= 0)
        {
            Array.Clear(ActiveBuffs, actorIndex * MaxActiveBuffsPerActor, MaxActiveBuffsPerActor);
            ActiveBuffCount[actorIndex] = 0;
            RemoveBuffedActorDense(actorIndex);
        }

        int cPos = _cooldownActorDensePos[actorIndex];
        if (cPos >= 0)
        {
            Array.Clear(SkillCooldowns, actorIndex * MaxSkillSlotsPerActor, MaxSkillSlotsPerActor);
            RemoveCooldownActorDense(actorIndex);
        }

        LastDamagedTimeSec[actorIndex] = -999.0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void NotifyActorDamaged(int actorIndex)
    {
        if ((uint)actorIndex < Capacity)
            LastDamagedTimeSec[actorIndex] = _elapsedSec;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ResolveCooldownSlot(int skillId, bool isClanSkill)
        => isClanSkill ? ClanSkillCooldownSlot : Math.Clamp(skillId, 0, MaxSkillSlotsPerActor - 2);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetCooldownRemaining(int actorIndex, int skillId, bool isClanSkill = false)
    {
        if ((uint)actorIndex >= Capacity) return 0f;
        int slot = ResolveCooldownSlot(skillId, isClanSkill);
        return SkillCooldowns[actorIndex * MaxSkillSlotsPerActor + slot];
    }

    public void SetCooldown(int actorIndex, int skillId, bool isClanSkill, float durationSec)
    {
        if ((uint)actorIndex >= Capacity || durationSec <= 0f) return;
        int slot = ResolveCooldownSlot(skillId, isClanSkill);
        SkillCooldowns[actorIndex * MaxSkillSlotsPerActor + slot] = durationSec;
        if (_cooldownActorDensePos[actorIndex] < 0)
        {
            _cooldownActorDensePos[actorIndex] = _cooldownActorCount;
            _cooldownActors[_cooldownActorCount++] = actorIndex;
        }
    }

    public void TickCooldowns(float dt)
    {
        if (dt <= 0f || _cooldownActorCount == 0) return;

        for (int i = _cooldownActorCount - 1; i >= 0; i--)
        {
            int actor = _cooldownActors[i];
            int baseIdx = actor * MaxSkillSlotsPerActor;
            bool anyRemaining = false;
            for (int s = 0; s < MaxSkillSlotsPerActor; s++)
            {
                float rem = SkillCooldowns[baseIdx + s];
                if (rem > 0f)
                {
                    rem -= dt;
                    if (rem <= 0f)
                        SkillCooldowns[baseIdx + s] = 0f;
                    else
                    {
                        SkillCooldowns[baseIdx + s] = rem;
                        anyRemaining = true;
                    }
                }
            }

            if (!anyRemaining)
                RemoveCooldownActorDense(actor);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadLevelValue(int[]? table, int skillLevel)
    {
        if (table == null || table.Length == 0) return 0;
        int idx = Math.Clamp(skillLevel, 0, table.Length - 1);
        return table[idx];
    }

    public bool ApplyBuff(
        int actorIndex,
        BuffDefinition def,
        int level,
        int sourceActorIndex,
        int overrideValue = int.MinValue,
        float overrideDurationSec = -1f)
    {
        if ((uint)actorIndex >= Capacity || def == null) return false;

        int clampedLevel = Math.Clamp(level, 1, 10);
        float durationSec = def.IsPassive
            ? 0f
            : (overrideDurationSec > 0f ? overrideDurationSec : Math.Max(1, ReadLevelValue(def.DurationsByLevelSec, clampedLevel)));
        int val = overrideValue != int.MinValue ? overrideValue : ReadLevelValue(def.ValuesByLevel, clampedLevel);
        int val2 = ReadLevelValue(def.SecondaryValuesByLevel, clampedLevel);

        int baseIdx = actorIndex * MaxActiveBuffsPerActor;
        int count = ActiveBuffCount[actorIndex];

        // Match exact BuffSystem.cs replacement semantics:
        // remove existing entries with same BuffId OR same Kind when IsDebuff
        for (int i = count - 1; i >= 0; i--)
        {
            ref ActorActiveBuff existing = ref ActiveBuffs[baseIdx + i];
            if (existing.BuffId == def.Id || (existing.KindEnum == def.Kind && def.IsDebuff))
            {
                count--;
                if (i < count)
                    ActiveBuffs[baseIdx + i] = ActiveBuffs[baseIdx + count];
                ActiveBuffs[baseIdx + count] = default;
            }
        }

        // If all 8 slots are full, evict the shortest remaining non-passive buff (or slot 0)
        if (count >= MaxActiveBuffsPerActor)
        {
            int evictIdx = 0;
            float minRem = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                ref readonly ActorActiveBuff cur = ref ActiveBuffs[baseIdx + i];
                if (!cur.IsPassive && cur.RemainingSec < minRem)
                {
                    minRem = cur.RemainingSec;
                    evictIdx = i;
                }
            }
            count--;
            if (evictIdx < count)
                ActiveBuffs[baseIdx + evictIdx] = ActiveBuffs[baseIdx + count];
        }

        byte flags = ActorActiveBuff.FlagActive;
        if (def.IsDebuff) flags |= ActorActiveBuff.FlagDebuff;
        if (def.IsPassive) flags |= ActorActiveBuff.FlagPassive;
        if (def.IsCenter) flags |= ActorActiveBuff.FlagCenter;

        ActiveBuffs[baseIdx + count] = new ActorActiveBuff
        {
            BuffId = def.Id,
            SourceActorIndex = sourceActorIndex,
            Value = val,
            SecondaryValue = val2,
            EffectId = (short)def.EffectId,
            Kind = (byte)def.Kind,
            Level = (byte)clampedLevel,
            Flags = flags,
            RemainingSec = durationSec,
            TotalDurationSec = durationSec,
            PeriodicAccumSec = 0.0
        };
        ActiveBuffCount[actorIndex] = (byte)(count + 1);

        if (_buffedActorDensePos[actorIndex] < 0)
        {
            _buffedActorDensePos[actorIndex] = _buffedActorCount;
            _buffedActors[_buffedActorCount++] = actorIndex;
        }
        return true;
    }

    public bool TryConsumeBuff(int actorIndex, BuffKind kind, out ActorActiveBuff removed)
    {
        removed = default;
        if ((uint)actorIndex >= Capacity) return false;
        int count = ActiveBuffCount[actorIndex];
        if (count == 0) return false;

        int baseIdx = actorIndex * MaxActiveBuffsPerActor;
        byte targetKind = (byte)kind;
        for (int i = count - 1; i >= 0; i--)
        {
            if (ActiveBuffs[baseIdx + i].Kind == targetKind)
            {
                removed = ActiveBuffs[baseIdx + i];
                count--;
                if (i < count)
                    ActiveBuffs[baseIdx + i] = ActiveBuffs[baseIdx + count];
                ActiveBuffs[baseIdx + count] = default;
                ActiveBuffCount[actorIndex] = (byte)count;
                if (count == 0)
                    RemoveBuffedActorDense(actorIndex);
                return true;
            }
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasBuff(int actorIndex, BuffKind kind)
    {
        if ((uint)actorIndex >= Capacity) return false;
        int count = ActiveBuffCount[actorIndex];
        if (count == 0) return false;
        int baseIdx = actorIndex * MaxActiveBuffsPerActor;
        byte targetKind = (byte)kind;
        for (int i = 0; i < count; i++)
        {
            if (ActiveBuffs[baseIdx + i].Kind == targetKind)
                return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsCrowdControlled(int actorIndex)
    {
        if ((uint)actorIndex >= Capacity) return false;
        int count = ActiveBuffCount[actorIndex];
        if (count == 0) return false;
        int baseIdx = actorIndex * MaxActiveBuffsPerActor;
        for (int i = 0; i < count; i++)
        {
            BuffKind k = ActiveBuffs[baseIdx + i].KindEnum;
            if (k is BuffKind.Stun or BuffKind.Freeze or BuffKind.Petrify)
                return true;
        }
        return false;
    }

    public int Update(double dtSeconds, Span<PeriodicBuffTick> outTicks)
    {
        if (dtSeconds <= 0.0) return 0;
        _elapsedSec += dtSeconds;

        int emitted = 0;
        for (int aIdx = _buffedActorCount - 1; aIdx >= 0; aIdx--)
        {
            int actor = _buffedActors[aIdx];
            int baseIdx = actor * MaxActiveBuffsPerActor;
            int count = ActiveBuffCount[actor];

            for (int i = count - 1; i >= 0; i--)
            {
                ref ActorActiveBuff b = ref ActiveBuffs[baseIdx + i];
                if (!b.IsPassive)
                {
                    b.RemainingSec -= (float)dtSeconds;
                    if (b.RemainingSec <= 0f)
                    {
                        count--;
                        if (i < count)
                            ActiveBuffs[baseIdx + i] = ActiveBuffs[baseIdx + count];
                        ActiveBuffs[baseIdx + count] = default;
                        continue;
                    }
                }

                BuffKind kind = b.KindEnum;
                if (kind == BuffKind.Poison || kind == BuffKind.MaxHpRegenPassive)
                {
                    b.PeriodicAccumSec += dtSeconds;
                    while (b.PeriodicAccumSec >= PeriodicIntervalSec)
                    {
                        b.PeriodicAccumSec -= PeriodicIntervalSec;
                        if (kind == BuffKind.Poison)
                        {
                            int dmg = Math.Max(1, b.Value);
                            if (emitted < outTicks.Length)
                                outTicks[emitted++] = new PeriodicBuffTick(actor, b.BuffId, kind, -dmg, b.SourceActorIndex);
                        }
                        else if (kind == BuffKind.MaxHpRegenPassive)
                        {
                            double lastHit = LastDamagedTimeSec[actor];
                            if (_elapsedSec - lastHit >= RegenOutOfCombatSec)
                            {
                                if (emitted < outTicks.Length)
                                    outTicks[emitted++] = new PeriodicBuffTick(actor, b.BuffId, kind, b.SecondaryValue, b.SourceActorIndex);
                            }
                        }
                    }
                }
            }

            ActiveBuffCount[actor] = (byte)count;
            if (count == 0)
                RemoveBuffedActorDense(actor);
        }

        return emitted;
    }
}
