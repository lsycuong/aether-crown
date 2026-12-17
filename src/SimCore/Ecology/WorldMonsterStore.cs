using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// Data-Oriented SoA store for up to <see cref="Capacity"/> world monsters and bosses
/// derived 1:1 from <see cref="MonsterTemplate"/> and <see cref="BossSpawnDef"/>.
/// </summary>
public sealed class WorldMonsterStore
{
    public const int Capacity = 16384;
    public const int AbyssalTeamId = EcologySystem.AbyssalTeamId;

    // Lifecycle & template metadata
    public readonly byte[] Active = new byte[Capacity];
    public readonly uint[] Gen = new uint[Capacity];
    public readonly short[] TemplateId = new short[Capacity];
    public readonly byte[] IsBoss = new byte[Capacity];
    public readonly byte[] Element = new byte[Capacity];
    public readonly ushort[] Level = new ushort[Capacity];
    public readonly byte[] ZoneId = new byte[Capacity];
    public readonly byte[] RingTier = new byte[Capacity];
    public readonly byte[] IsEliteVariant = new byte[Capacity];

    // Spatial & AI tuning
    public readonly float[] PosX = new float[Capacity];
    public readonly float[] PosY = new float[Capacity];
    public readonly float[] SpawnX = new float[Capacity];
    public readonly float[] SpawnY = new float[Capacity];
    public readonly float[] Facing = new float[Capacity]; // -1f left (native sprite), +1f right (flipX)
    public readonly byte[] CanMove = new byte[Capacity];
    public readonly byte[] IsFlying = new byte[Capacity];
    public readonly float[] MoveSpeed = new float[Capacity];
    public readonly float[] AggroRange = new float[Capacity];
    public readonly float[] AttackRange = new float[Capacity];
    public readonly float[] LeashRange = new float[Capacity];
    public readonly float[] PatrolRadius = new float[Capacity];
    public readonly float[] AttackCooldownSec = new float[Capacity];
    public readonly float[] RespawnSec = new float[Capacity];

    // Combat stats (double HP handles bosses up to 2.1e9 without float precision loss)
    public readonly double[] Hp = new double[Capacity];
    public readonly double[] MaxHp = new double[Capacity];
    public readonly float[] Attack = new float[Capacity];
    public readonly float[] Defense = new float[Capacity];
    public readonly float[] MagicDefense = new float[Capacity];
    public readonly float[] CritChancePct = new float[Capacity];
    public readonly float[] DodgeChancePct = new float[Capacity];
    public readonly float[] ArmorPiercePct = new float[Capacity];

    // FSM & Damage/Assist tracking
    public readonly MonsterState[] State = new MonsterState[Capacity];
    public readonly float[] StateTimerSec = new float[Capacity];
    public readonly float[] AttackCooldownTimerSec = new float[Capacity];
    public readonly float[] HurtTimerSec = new float[Capacity];
    public readonly float[] HitFlashTimerSec = new float[Capacity];
    public readonly float[] RespawnTimerSec = new float[Capacity];
    public readonly float[] RoamTargetX = new float[Capacity];
    public readonly float[] RoamTargetY = new float[Capacity];
    public readonly int[] TargetActorIndex = new int[Capacity];
    public readonly uint[] TargetGen = new uint[Capacity];
    public readonly int[] TargetColonyBuildingIdx = new int[Capacity];
    public readonly int[] EscortBossSlot = new int[Capacity];
    public readonly uint[] EscortBossGen = new uint[Capacity];
    public readonly float[] BossRallyCooldownSec = new float[Capacity];
    public readonly byte[] BossEscortCount = new byte[Capacity];
    public readonly int[] LastAttackerActorIndex = new int[Capacity];
    public readonly uint[] LastAttackerGen = new uint[Capacity];
    public readonly byte[] LastAttackerTeam = new byte[Capacity];
    public readonly int[] SecondAttackerActorIndex = new int[Capacity];
    public readonly uint[] SecondAttackerGen = new uint[Capacity];
    public readonly float[] PrimaryDamageDealt = new float[Capacity];
    public readonly float[] SecondDamageDealt = new float[Capacity];

    // Visual animation & vertical knockup/suspension state (20Hz parity)
    public readonly float[] AnimTimeSec = new float[Capacity];
    public readonly float[] KnockZ = new float[Capacity];
    public readonly float[] KnockDz = new float[Capacity];
    public readonly byte[] IsSuspendedAirborne = new byte[Capacity];
    public readonly short[] FrameWidth = new short[Capacity];
    public readonly short[] FrameHeight = new short[Capacity];

    // Dense active iteration & O(1) free list
    public readonly int[] ActiveSlots = new int[Capacity];
    private readonly int[] _activePos = new int[Capacity];
    private readonly int[] _freeSlots = new int[Capacity];
    private int _freeTop;

    public int ActiveCount { get; private set; }
    public int AliveCount { get; internal set; }
    public int BossCount { get; private set; }
    public readonly WorldMonsterSpatialGrid Grid = new();

    public WorldMonsterStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Active);
        Array.Fill(TargetActorIndex, -1);
        Array.Fill(TargetColonyBuildingIdx, -1);
        Array.Fill(EscortBossSlot, -1);
        Array.Clear(EscortBossGen);
        Array.Clear(BossRallyCooldownSec);
        Array.Clear(BossEscortCount);
        Array.Fill(LastAttackerActorIndex, -1);
        Array.Fill(SecondAttackerActorIndex, -1);
        Array.Fill(_activePos, -1);

        _freeTop = Capacity;
        for (int i = 0; i < Capacity; i++)
        {
            _freeSlots[i] = Capacity - 1 - i;
            if (Gen[i] == 0) Gen[i] = 1;
        }
        ActiveCount = 0;
        AliveCount = 0;
        BossCount = 0;
        Grid.Clear();
    }

    public int Spawn(
        MonsterTemplate tpl,
        float spawnX,
        float spawnY,
        byte zoneId,
        byte ringTier,
        bool useOriginalBossStats,
        float initialFacing = -1f,
        byte element = 0)
    {
        if (_freeTop <= 0) return -1;
        int s = _freeSlots[--_freeTop];

        uint g = Gen[s] + 1;
        if (g == 0) g = 1;
        Gen[s] = g;

        Active[s] = 1;
        TemplateId[s] = (short)tpl.Id;
        IsBoss[s] = tpl.IsBoss ? (byte)1 : (byte)0;
        Element[s] = (byte)(element % 5);
        ZoneId[s] = zoneId;
        RingTier[s] = ringTier;
        IsEliteVariant[s] = 0;

        ComputeStats(tpl, useOriginalBossStats, out ushort lvl, out double maxHp,
            out float atk, out float def, out float mdef, out float crit, out float dodge, out float ap);
        Level[s] = lvl;
        MaxHp[s] = maxHp;
        Hp[s] = maxHp;
        Attack[s] = atk;
        Defense[s] = def;
        MagicDefense[s] = mdef;
        CritChancePct[s] = crit;
        DodgeChancePct[s] = dodge;
        ArmorPiercePct[s] = ap;

        PosX[s] = spawnX;
        PosY[s] = spawnY;
        SpawnX[s] = spawnX;
        SpawnY[s] = spawnY;
        Facing[s] = initialFacing >= 0f ? 1f : -1f;

        CanMove[s] = tpl.Ai.CanMove ? (byte)1 : (byte)0;
        IsFlying[s] = tpl.Ai.IsFlying ? (byte)1 : (byte)0;
        MoveSpeed[s] = tpl.Ai.MoveSpeed > 0f
            ? MathF.Max(tpl.IsBoss ? 72f : 56f, tpl.Ai.MoveSpeed * 1.15f)
            : (tpl.IsBoss ? 78f : 58f);
        AggroRange[s] = IsAmbientNonThreat(tpl) ? 0f : MathF.Max(140f, tpl.Ai.AggroRange * 1.1f);
        AttackRange[s] = MathF.Max(28f, tpl.Ai.AttackRange);
        PatrolRadius[s] = MathF.Max(tpl.IsBoss ? 240f : 165f, tpl.Ai.PatrolRadius * 2.0f);
        LeashRange[s] = MathF.Max(PatrolRadius[s] + 180f, MathF.Max(AttackRange[s] + 120f, tpl.Ai.LeashRange * 1.45f));
        AttackCooldownSec[s] = Math.Clamp(tpl.Ai.AttackCooldownSec * 0.72f, 0.55f, 1.25f);

        float respawn = tpl.IsBoss && tpl.BossSpawn != null && tpl.BossSpawn.RespawnSec > 0f
            ? tpl.BossSpawn.RespawnSec
            : tpl.Ai.RespawnSec;
        RespawnSec[s] = MathF.Max(2.5f, respawn * 0.55f);

        State[s] = MonsterState.Idle;
        StateTimerSec[s] = 0.6f + ((s * 37) % 18) * 0.1f;
        AttackCooldownTimerSec[s] = 0f;
        HurtTimerSec[s] = 0f;
        HitFlashTimerSec[s] = 0f;
        RespawnTimerSec[s] = 0f;
        RoamTargetX[s] = spawnX;
        RoamTargetY[s] = spawnY;
        TargetActorIndex[s] = -1;
        TargetGen[s] = 0;
        TargetColonyBuildingIdx[s] = -1;
        EscortBossSlot[s] = -1;
        EscortBossGen[s] = 0;
        BossRallyCooldownSec[s] = 0f;
        BossEscortCount[s] = 0;
        LastAttackerActorIndex[s] = -1;
        LastAttackerGen[s] = 0;
        LastAttackerTeam[s] = 0;
        SecondAttackerActorIndex[s] = -1;
        SecondAttackerGen[s] = 0;
        PrimaryDamageDealt[s] = 0f;
        SecondDamageDealt[s] = 0f;

        AnimTimeSec[s] = ((s * 13) % 23) * 0.05f;
        KnockZ[s] = 0f;
        KnockDz[s] = 0f;
        IsSuspendedAirborne[s] = 0;
        FrameWidth[s] = (short)Math.Clamp(tpl.SpriteLayout.FrameWidth, 16, 512);
        FrameHeight[s] = (short)Math.Clamp(tpl.SpriteLayout.FrameHeight, 16, 512);

        _activePos[s] = ActiveCount;
        ActiveSlots[ActiveCount++] = s;
        AliveCount++;
        if (tpl.IsBoss) BossCount++;
        return s;
    }

    public bool Remove(int slot)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0) return false;
        if (State[slot] != MonsterState.Dead && AliveCount > 0) AliveCount--;
        if (IsBoss[slot] != 0 && BossCount > 0) BossCount--;

        Active[slot] = 0;
        Gen[slot]++;
        int pos = _activePos[slot];
        int last = ActiveSlots[--ActiveCount];
        if (pos >= 0 && pos < ActiveCount)
        {
            ActiveSlots[pos] = last;
            _activePos[last] = pos;
        }
        _activePos[slot] = -1;
        _freeSlots[_freeTop++] = slot;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsAliveSlot(int slot, uint expectedGen = 0)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0 || State[slot] == MonsterState.Dead)
            return false;
        return expectedGen == 0 || Gen[slot] == expectedGen;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsHitFlashing(int slot)
    {
        float t = HitFlashTimerSec[slot];
        return t > 0f && (((int)MathF.Floor((t + 1e-5f) / 0.05f) & 1) == 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void TriggerKnockUp(int slot, bool doubleJump)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0 || IsSuspendedAirborne[slot] != 0)
            return;
        KnockDz[slot] = doubleJump ? -6f : -4f;
        KnockZ[slot] = doubleJump ? -5f : -3f;
        HitFlashTimerSec[slot] = 0.30f;
        HurtTimerSec[slot] = MathF.Max(HurtTimerSec[slot], 0.25f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetAirborneKnockZ(int slot, float knockZ, bool suspended)
    {
        if ((uint)slot >= Capacity || Active[slot] == 0) return;
        IsSuspendedAirborne[slot] = suspended ? (byte)1 : (byte)0;
        KnockZ[slot] = MathF.Min(0f, knockZ);
        if (suspended)
        {
            KnockDz[slot] = 0f;
            HurtTimerSec[slot] = MathF.Max(HurtTimerSec[slot], 0.25f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsAmbientNonThreat(MonsterTemplate tpl)
        => !tpl.IsBoss && tpl.MaxHp <= 10;

    /// <summary>
    /// Normalizes mis-leveled catalog entries (e.g. multi-million HP castle guardians tagged Lv1,
    /// siege structures tagged Lv1, or high-level critters with 1 HP) into a monotonic Lv 1..145 ladder.
    /// </summary>
    public static int ResolveEffectiveLevel(MonsterTemplate tpl)
    {
        if (IsAmbientNonThreat(tpl))
            return Math.Clamp(tpl.Level, 1, 12);

        int eff = Math.Clamp(tpl.Level, 1, 145);

        if (tpl.MaxHp >= 100_000_000)
            eff = Math.Max(eff, 95);
        else if (tpl.MaxHp >= 25_000_000)
            eff = Math.Max(eff, 75);
        else if (tpl.MaxHp >= 5_000_000)
            eff = Math.Max(eff, 58);
        else if (tpl.MaxHp >= 2_000_000)
            eff = Math.Max(eff, 48);

        if (!tpl.Ai.CanMove && tpl.MaxHp >= 500 && eff <= 12)
            eff = Math.Max(eff, 34);

        if (tpl.IsBoss && eff < 8)
            eff = 8;

        return eff;
    }

    public static void ComputeStats(
        MonsterTemplate tpl,
        bool useOriginalBossStats,
        out ushort effLevel,
        out double effMaxHp,
        out float atk,
        out float def,
        out float mdef,
        out float critPct,
        out float dodgePct,
        out float apPct)
    {
        if (useOriginalBossStats)
        {
            int rawLevel = tpl.BossSpawn?.LevelOverride ?? tpl.Level;
            effLevel = (ushort)Math.Clamp(rawLevel, 1, ushort.MaxValue);
            effMaxHp = tpl.IsBoss && tpl.BossSpawn?.HpOverride is > 0
                ? tpl.BossSpawn.HpOverride.Value
                : Math.Max(10, tpl.MaxHp);

            double origDame = effLevel * 60.0;
            if (effLevel > 30 && effLevel <= 50) origDame *= 1.3;
            else if (effLevel > 50 && effLevel <= 70) origDame *= 1.6;
            else if (effLevel > 70 && effLevel <= 100) origDame *= 1.9;
            else if (effLevel > 100) origDame *= Math.Max(2.0, effLevel / 12.0);
            if (tpl.IsBoss)
                origDame *= Math.Max(1.0, (effLevel * 10.0) / 15.0);

            atk = MathF.Max(18f, (float)(origDame * 0.65));
            def = effLevel * (tpl.IsBoss ? 3.5f : 2.0f);
            mdef = effLevel * (tpl.IsBoss ? 3.2f : 1.9f);
            critPct = tpl.IsBoss ? 12f : 5f;
            dodgePct = 8f;
            apPct = tpl.IsBoss ? 14f : 5f;
            return;
        }

        int balancedLv = ResolveEffectiveLevel(tpl);
        effLevel = (ushort)balancedLv;
        float lvl = balancedLv;

        if (IsAmbientNonThreat(tpl))
        {
            effMaxHp = Math.Round(36.0 + balancedLv * 4.0);
            atk = 2f + lvl * 0.25f;
            def = lvl * 0.30f;
            mdef = lvl * 0.30f;
            critPct = 0f;
            dodgePct = 1f;
            apPct = 0f;
            return;
        }

        // Canonical Realm base HP (using template MaxHp when within non-event range) & zone damage formula
        double hsoCurveHp = 180.0 + balancedLv * 110.0 + balancedLv * balancedLv * 18.0;
        double canonicalHp = (tpl.MaxHp > 0 && tpl.MaxHp <= 800_000) ? tpl.MaxHp : hsoCurveHp;

        double hsoDameBase = balancedLv * 60.0;
        if (balancedLv > 30 && balancedLv <= 50) hsoDameBase *= 1.3;
        else if (balancedLv > 50 && balancedLv <= 70) hsoDameBase *= 1.6;
        else if (balancedLv > 70 && balancedLv <= 100) hsoDameBase *= 1.9;
        else if (balancedLv > 100) hsoDameBase *= Math.Min(4.2, 1.9 + (balancedLv - 100) * 0.055);
        float hsoNetAtk = (float)(hsoDameBase * 0.65);

        if (tpl.IsBoss)
        {
            double bossHpMult = Math.Clamp(3.2 + balancedLv * 0.04, 3.2, 7.0);
            effMaxHp = Math.Clamp(Math.Round(canonicalHp * bossHpMult), 2_500.0, 1_500_000.0);
            atk = MathF.Max(45f, hsoNetAtk * (1.35f + MathF.Min(1.65f, lvl / 60f)));
            def = 14f + lvl * 6.5f;
            mdef = 14f + lvl * 6.0f;
            critPct = 16f;
            dodgePct = 8f;
            apPct = 22f;
        }
        else
        {
            effMaxHp = Math.Round(canonicalHp);
            atk = MathF.Max(18f, hsoNetAtk);
            def = 4f + lvl * 4.2f;
            mdef = 4f + lvl * 3.9f;
            critPct = 10f;
            dodgePct = 8f;
            apPct = 14f;
        }
    }
}
