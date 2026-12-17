using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public enum VfxKind : byte
{
    Beam = 0,
    Lightning = 1,
    LaserIntercept = 2,
    AntiNukeIntercept = 3,
    Explosion = 4,
    NukeExplosion = 5,
    ScorchMark = 6,
    MuzzleFlash = 7,
    SmokeTrail = 8,
    WaterWake = 9,
    WaterSplash = 10,
    ShieldHit = 11,
    SubDiveRipple = 12,
    ShockwaveDisplacement = 13,
    MeleeSlash = 14,
    FireBurst = 15,
    FrostShatter = 16,
    AetherOverload = 17,
    AcidSplash = 18,
    SanctifiedPulse = 19,
    CraterScar = 20,
    ScorchedScar = 21,
    BrokenIceScar = 22,
    TelegraphRing = 23
}

public readonly record struct VfxEvent(
    VfxKind Kind,
    float X1,
    float Y1,
    float X2,
    float Y2,
    float Radius,
    int TeamId,
    float DurationSec,
    uint ColorRgba = 0xFFFFFFFFu,
    ushort UnitTypeId = 0,
    byte TurretIndex = 0);

public readonly record struct WreckEvent(
    ushort TypeId,
    float X,
    float Y,
    float Heading,
    bool IsBuilding,
    long CreatedTick);

public readonly record struct SoundEvent(
    string SfxName,
    float X,
    float Y,
    bool AlwaysPlay = false);

public readonly record struct CustomEffectEvent(
    string EffectName,
    string? ResolvedImagePath,
    float X,
    float Y,
    float H,
    float Vx,
    float Vy,
    float Vh,
    float HeadingRad,
    float LifeSeconds,
    float ScaleFrom,
    float ScaleTo,
    float Alpha,
    uint ColorRgba,
    bool AttachedToUnit,
    int AttachedSlot,
    uint AttachedGen,
    bool LiveAfterAttachedDies,
    bool DrawUnderUnits,
    bool CreateWhenZoomedOut,
    bool FadeOut,
    float FadeInTimeSeconds,
    float DelayedStartTimerSeconds,
    bool Physics,
    float PhysicsGravity,
    int TotalFrames,
    int FrameIndex);

/// <summary>
/// Full Phase 5 Combat System: true independent multi-turret kinematics (accel/decel/idleSpin/warmup/linkDelay/recoil),
/// submarine dive/surface &amp; sonar stealth rules, lead targeting, accelerating/turning/ballistic projectiles,
/// Laser Defence &amp; Anti-Nuke interception, and SFX/VFX event streams.
/// </summary>
public sealed partial class CombatSystem
{
    public const int MaxTurretsPerUnit = 12;
    private const float DegToRad = MathF.PI / 180f;
    private const float RadToDeg = 180f / MathF.PI;
    private const float LinkedBlockedCooldown = 9000f;

    private readonly record struct ShotIntent(
        int ShooterSlot,
        ushort ShooterTypeId,
        byte TurretIndex,
        int TargetSlot,
        uint TargetGen,
        int TeamId,
        float StartX,
        float StartY,
        float StartZ,
        float TargetX,
        float TargetY,
        float TargetZ,
        ProjectileKind Kind,
        float Speed,
        float TargetSpeed,
        float TargetSpeedAccel,
        float TurnSpeedRadPerSec,
        float TurnSpeedNearRadPerSec,
        float Gravity,
        float InitialVz,
        float MaxLife,
        float DirectDamage,
        float AreaDamage,
        float AreaRadius,
        float ShieldMult,
        float BuildingMult,
        float DeflectionPower,
        float DrawSize,
        int Frame,
        uint ColorRgba,
        bool Instant,
        bool HitsUnderwater,
        bool HitsAir,
        bool LargeHitEffect,
        bool TrailEffect,
        float TrailRateSec,
        bool HitSound,
        float WobbleAmp,
        float WobbleFreqSec,
        bool AreaHitUnderwaterAlways,
        bool AreaHitAirAndLandSameTime,
        bool Invisible,
        VfxKind InstantVfx,
        string SfxName,
        DamageType ProjDamageType = DamageType.Kinetic,
        UnitStatusFlags StatusApply = UnitStatusFlags.None,
        float StatusDurationSec = 0f,
        bool CreatesCrater = false,
        float CraterRadius = 0f,
        bool GroundsFlying = false,
        float HealAmount = 0f,
        bool SanctifiesAllies = false,
        bool IsMeleeStrike = false,
        float CleaveRadius = 0f,
        float CleaveAngleDeg = 120f,
        float CleaveDamageRatio = 0.55f,
        float KnockbackPx = 0f);

    public ProjectileStore Projectiles { get; } = new();

    // Per-turret SoA state (12 turrets * 65536 slots)
    public readonly float[] TurretCooldowns = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly float[] TurretHeadings = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly float[] TurretTurnVelocities = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly float[] TurretWarmups = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly float[] TurretRecoilElapsed = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly int[] TurretTargetSlots = new int[UnitStore.Capacity * MaxTurretsPerUnit];
    public readonly uint[] TurretTargetGens = new uint[UnitStore.Capacity * MaxTurretsPerUnit];
    private readonly byte[] _turretOddShot = new byte[UnitStore.Capacity * MaxTurretsPerUnit];
    private readonly float[] _turretIdleHold = new float[UnitStore.Capacity * MaxTurretsPerUnit];
    private readonly uint[] _initUnitGen = new uint[UnitStore.Capacity];
    private readonly ushort[] _initUnitType = new ushort[UnitStore.Capacity];

    public readonly List<VfxEvent> RecentVfx = new(512);
    public readonly List<CustomEffectEvent> RecentCustomEffects = new(256);
    public readonly List<VfxEvent> ScorchMarks = new(512);
    public readonly List<WreckEvent> Wrecks = new(256);
    public readonly List<SoundEvent> RecentSounds = new(128);
    public int MaxScorchMarks { get; set; } = 350;
    public int MaxWrecks { get; set; } = 256;

    private const int TargetChunkSize = 512;
    private const int MaxTargetChunks = (UnitStore.Capacity + TargetChunkSize - 1) / TargetChunkSize;
    private const int ProjChunkSize = 512;
    private const int MaxProjChunks = (ProjectileStore.Capacity + ProjChunkSize - 1) / ProjChunkSize;

    private readonly List<ShotIntent>[] _chunkShotIntents = CreateShardLists<ShotIntent>(MaxTargetChunks, 32);
    private readonly List<int>[] _chunkDefenseSlots = CreateShardLists<int>(MaxTargetChunks, 4);
    private readonly List<(int Slot, bool Submerged)>[] _chunkDiveRipples = CreateShardLists<(int Slot, bool Submerged)>(MaxTargetChunks, 4);

    private readonly List<int>[] _projDetonateShards = CreateShardLists<int>(MaxProjChunks, 16);
    private readonly List<int>[] _projDespawnShards = CreateShardLists<int>(MaxProjChunks, 16);
    private readonly List<VfxEvent>[] _projTrailShards = CreateShardLists<VfxEvent>(MaxProjChunks, 16);
    private readonly int[] _teamAlliances = new int[EconomyAndBuildSystem.MaxTeams];
    private readonly List<int> _nukeProjSlots = new(16);

    private const float ProjGridCellSize = 128f;
    private int _projGridW;
    private int _projGridH;
    private int[] _projCellCounts = Array.Empty<int>();
    private int[] _projCellStart = Array.Empty<int>();
    private int[] _projCellWrite = Array.Empty<int>();
    private readonly int[] _projSortedSlots = new int[ProjectileStore.Capacity];

    private static List<T>[] CreateShardLists<T>(int count, int initialCap)
    {
        var arr = new List<T>[count];
        for (int i = 0; i < count; i++)
            arr[i] = new List<T>(initialCap);
        return arr;
    }

    public int InterceptedByLaserCount { get; private set; }
    public int InterceptedNukesCount { get; private set; }
    public int KillCount { get; internal set; }
    public float CombatIntensity { get; private set; }
    private readonly long[] _lastTeamDamagedTick = new long[32];

    public bool IsTeamUnderAttack(int teamId, long currentTick, int windowTicks = 150)
        => (uint)teamId < (uint)_lastTeamDamagedTick.Length &&
           _lastTeamDamagedTick[teamId] >= 0 &&
           (currentTick - _lastTeamDamagedTick[teamId]) <= windowTicks;

    public void RecordExternalCombatDamage(int victimTeam, long currentTick, float damage)
    {
        if ((uint)victimTeam < (uint)_lastTeamDamagedTick.Length)
            _lastTeamDamagedTick[victimTeam] = currentTick;
        CombatIntensity = MathF.Min(10f, CombatIntensity + Math.Clamp(damage * 0.008f, 0.08f, 1.5f));
    }

    public void Reset(int maxScorchMarks = 350)
    {
        Projectiles.Clear();
        Array.Clear(TurretCooldowns);
        Array.Clear(TurretHeadings);
        Array.Clear(TurretTurnVelocities);
        Array.Clear(TurretWarmups);
        Array.Fill(TurretRecoilElapsed, 999f);
        Array.Fill(TurretTargetSlots, -1);
        Array.Clear(TurretTargetGens);
        Array.Clear(_turretOddShot);
        Array.Clear(_turretIdleHold);
        Array.Clear(_initUnitGen);
        Array.Clear(_initUnitType);
        RecentVfx.Clear();
        RecentCustomEffects.Clear();
        ScorchMarks.Clear();
        Wrecks.Clear();
        RecentSounds.Clear();
        MaxScorchMarks = maxScorchMarks;
        InterceptedByLaserCount = 0;
        InterceptedNukesCount = 0;
        KillCount = 0;
        CombatIntensity = 0f;
        Array.Fill(_lastTeamDamagedTick, -9999L);
        for (int i = 0; i < MaxTargetChunks; i++)
        {
            _chunkShotIntents[i].Clear();
            _chunkDefenseSlots[i].Clear();
            _chunkDiveRipples[i].Clear();
        }
        for (int i = 0; i < MaxProjChunks; i++)
        {
            _projDetonateShards[i].Clear();
            _projDespawnShards[i].Clear();
            _projTrailShards[i].Clear();
        }
        _nukeProjSlots.Clear();
        ResetMeleeRingAndSynergies();
    }

    public bool TryQueueAntiNukeAmmo(SimWorld world, UnitHandle launcher)
    {
        if (!world.Store.IsAlive(launcher)) return false;
        int s = launcher.Index;
        if (world.Store.MaxAmmo[s] <= 0) world.Store.MaxAmmo[s] = 12;
        if (world.Store.Ammo[s] >= world.Store.MaxAmmo[s]) return false;

        TeamState team = world.Economy.GetTeam(world.Store.TeamId[s]);
        if (team.Credits < 1500.0) return false;
        team.Credits -= 1500.0;
        world.Store.Ammo[s]++;
        return true;
    }

    public int LaunchNuke(SimWorld world, UnitHandle silo, float targetX, float targetY)
    {
        if (!world.Store.IsAlive(silo)) return -1;
        int s = silo.Index;
        if (world.Store.Ammo[s] <= 0) return -1;
        world.Store.Ammo[s]--;

        float sx = world.Store.PosX[s];
        float sy = world.Store.PosY[s];
        RecentSounds.Add(new SoundEvent("nuke_launch", sx, sy, AlwaysPlay: true));
        RecentSounds.Add(new SoundEvent("warning", sx, sy, AlwaysPlay: true));

        return Projectiles.Spawn(
            s,
            world.Store.TeamId[s],
            ProjectileKind.Nuke,
            sx,
            sy,
            targetX,
            targetY,
            -1,
            0u,
            speedPxPerSec: 175f,
            maxLifeSec: 120f,
            directDamage: 5400f,
            areaDamage: 5400f,
            areaRadius: 320f,
            largeHitEffect: true,
            trailEffect: true,
            deflectionPower: -1f);
    }

    /// <summary>
    /// Commands a submarine/amphibious-dive unit to surface (+1) or submerge (-8).
    /// </summary>
    public bool SetSubmarineSubmerged(UnitStore store, UnitHandle handle, bool submerged)
    {
        if (!store.IsAlive(handle)) return false;
        int s = handle.Index;
        store.TargetDepthHeight[s] = submerged ? -8f : 1f;
        store.DiveSpeed[s] = 4.8f;
        return true;
    }

    /// <summary>
    /// Computes the world mount position (with body rotation &amp; recoil applied) for a unit's turret slot.
    /// RW local +Y points forward (+cos(body), +sin(body)) and +X points right (-sin(body), +cos(body)).
    /// </summary>
    public float ComputeTurretWorldMount(
        UnitStore store,
        RwUnitDef def,
        int unitSlot,
        int turretIndex,
        out float mountX,
        out float mountY)
    {
        float bodyAng = def.Core.IsBuilding ? 0f : store.Heading[unitSlot];
        float tAng = TurretHeadings[unitSlot * MaxTurretsPerUnit + turretIndex];
        float ux = store.PosX[unitSlot];
        float uy = store.PosY[unitSlot];

        if ((uint)turretIndex >= (uint)def.Turrets.Count)
        {
            mountX = ux;
            mountY = uy;
            return tAng;
        }

        TurretDef td = def.Turrets[turretIndex];
        float scale = def.Graphics.ImageScale;
        float lx = td.X * scale;
        float ly = td.Y * scale;

        if (td.AttachedToTurretIndex >= 0 && td.AttachedToTurretIndex < def.Turrets.Count)
        {
            ComputeTurretMountBase(store, def, unitSlot, td.AttachedToTurretIndex, out float px, out float py, out float pAng);
            float pCos = MathF.Cos(pAng);
            float pSin = MathF.Sin(pAng);
            mountX = px + pCos * ly - pSin * lx;
            mountY = py + pSin * ly + pCos * lx;
        }
        else
        {
            float bCos = MathF.Cos(bodyAng);
            float bSin = MathF.Sin(bodyAng);
            mountX = ux + bCos * ly - bSin * lx;
            mountY = uy + bSin * ly + bCos * lx;
        }

        float recoil = ComputeRecoilOffset(td, TurretRecoilElapsed[unitSlot * MaxTurretsPerUnit + turretIndex]) * scale;
        if (MathF.Abs(recoil) > 0.001f)
        {
            mountX += MathF.Cos(tAng) * recoil;
            mountY += MathF.Sin(tAng) * recoil;
        }
        return tAng;
    }

    private void ComputeTurretMountBase(
        UnitStore store,
        RwUnitDef def,
        int unitSlot,
        int turretIndex,
        out float mx,
        out float my,
        out float ang)
    {
        float bodyAng = def.Core.IsBuilding ? 0f : store.Heading[unitSlot];
        ang = TurretHeadings[unitSlot * MaxTurretsPerUnit + turretIndex];
        TurretDef td = def.Turrets[turretIndex];
        float scale = def.Graphics.ImageScale;
        float bCos = MathF.Cos(bodyAng);
        float bSin = MathF.Sin(bodyAng);
        mx = store.PosX[unitSlot] + bCos * (td.Y * scale) - bSin * (td.X * scale);
        my = store.PosY[unitSlot] + bSin * (td.Y * scale) + bCos * (td.X * scale);
        float recoil = ComputeRecoilOffset(td, TurretRecoilElapsed[unitSlot * MaxTurretsPerUnit + turretIndex]) * scale;
        if (MathF.Abs(recoil) > 0.001f)
        {
            mx += MathF.Cos(ang) * recoil;
            my += MathF.Sin(ang) * recoil;
        }
    }

    public static float ComputeRecoilOffset(TurretDef td, float elapsedSec)
    {
        if (td.RecoilOffset == 0f || elapsedSec < 0f) return 0f;
        float outT = MathF.Max(0.01f, td.RecoilOutTimeSeconds);
        float retT = MathF.Max(0.01f, td.RecoilReturnTimeSeconds);
        if (elapsedSec < outT)
            return (elapsedSec / outT) * td.RecoilOffset;
        if (elapsedSec < outT + retT)
            return td.RecoilOffset * (1f - (elapsedSec - outT) / retT);
        return 0f;
    }

    public static uint ParseHexColorRgba(string? hex, uint fallbackRgba)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallbackRgba;
        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.StartsWith("#")) s = s[1..];
        if (s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
            return (rgb << 8) | 0xFFu;
        if (s.Length == 8 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint argb))
            return (argb << 8) | (argb >> 24);
        return fallbackRgba;
    }

    private static float WrapAngle(float a)
    {
        while (a > MathF.PI) a -= MathF.Tau;
        while (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    private static float MoveTowards(float cur, float target, float maxDelta)
    {
        float diff = target - cur;
        return MathF.Abs(diff) <= maxDelta ? target : cur + MathF.Sign(diff) * maxDelta;
    }

    private static string ResolveFireSfx(RwUnitDef def, TurretDef td, bool isLightning, bool instant, ProjectileKind kind, float dmg)
    {
        if (!string.IsNullOrEmpty(td.CachedShootSfx))
            return td.CachedShootSfx;
        if (!string.IsNullOrEmpty(td.ShootSound))
            return td.CachedShootSfx = System.IO.Path.GetFileNameWithoutExtension(td.ShootSound);
        if (def.Core.IsBug) return "bug_attack";
        if ((def.Attack.CachedFlags & UnitCombatCacheFlags.IsMelee) != 0)
            return ((def.RuntimeTypeId + td.TurretIndex) & 1) == 0 ? "wpn_sword_clash1" : "wpn_sword_clash2";
        if (isLightning) return "lighting_burst";
        if (instant) return dmg >= 150f ? "plasma_fire2" : "plasma_fire";
        if (def.Core.DamageType == DamageType.Pierce && kind == ProjectileKind.Ballistic && dmg < 65f)
            return dmg >= 32f ? "wpn_crossbow_snap" : "wpn_bow_twang";
        if (def.Core.DamageType == DamageType.Siege && kind == ProjectileKind.Ballistic && dmg >= 55f)
            return "wpn_mortar_thump";
        if (kind == ProjectileKind.HomingMissile || kind == ProjectileKind.Torpedo) return "missile_fire";
        if (dmg >= 140f) return td.TurretIndex % 2 == 0 ? "large_gun_fire1" : "large_gun_fire2";
        if (dmg >= 80f) return "cannon_firing";
        if (dmg >= 35f) return td.TurretIndex % 2 == 0 ? "tank_firing" : "firing3";
        return dmg >= 18f ? "firing4" : "gun_fire";
    }
}
