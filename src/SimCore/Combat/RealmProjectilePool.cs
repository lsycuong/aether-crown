using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public enum RealmProjectileMotionKind : byte
{
    Homing16 = 0,
    HelixWave = 1,
    SkyRain = 2,
    GroundNova = 3
}

[Flags]
public enum RealmProjectileFlags : ushort
{
    None = 0,
    VisualOnly = 1 << 0,
    IsIceShard = 1 << 1,
    IsSwordDrop = 1 << 2,
    IsMeteorDrop = 1 << 3,
    IsStraightArrow = 1 << 4,
    IsDoubleDragon = 1 << 5,
    IsAscendingHelix = 1 << 6,
    IsBoulderArc = 1 << 7,
    IsDao5FireColumn = 1 << 8,
    IsIceShattering = 1 << 9,
    IsClanSkill = 1 << 10,
    HasPrecomputedHit = 1 << 11
}

/// <summary>Blittable flat projectile slot (0-alloc, MaxRealmProjectiles = 16,384).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmProjectileSlot
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int TargetActorIndex;
    public uint TargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte MotionKind;      // RealmProjectileMotionKind
    public sbyte ArrowIdOverride;
    public byte SectorIndex;
    public byte Frame;
    public byte Transform;       // SpriteTransform (0..7)
    public ushort Flags;         // RealmProjectileFlags
    public short DamageOverride;
    public sbyte HelixSign;
    public byte Pad0;

    public float StartX, StartY;
    public float X, Y;
    public float LastX, LastY;
    public float TargetX, TargetY;
    public float AngleDeg;
    public float VaFixed;        // Fixed-point speed (256..8192 = 0.25..8.0 px/tick)
    public float SpeedPxPerTick;
    public float GravityVy;
    public float DropDelayTicks;
    public float ArcProgress;
    public float LifeTicksFloat;
    public int LifeTicks;
    public float HelixOffset;
    public float HelixX1, HelixY1, HelixX2, HelixY2;
    public float HelixX3, HelixY3, HelixX4, HelixY4;
    public float IceShatterIndex;
    public double TickAccumSec;
    public int FirstTrailDot;    // Intrusive pool head index (-1 = none)
    public DamageCalculationResult PrecomputedHit;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool HasFlag(RealmProjectileFlags f) => (Flags & (ushort)f) != 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetFlag(RealmProjectileFlags f, bool value)
    {
        if (value) Flags |= (ushort)f;
        else Flags &= unchecked((ushort)~(ushort)f);
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct HelixTrailDotSlot
{
    public float X;
    public float Y;
    public float FollowTick;
    public int NextDot;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmBeamSegment
{
    public float X1, Y1, X2, Y2;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public unsafe struct RealmBeamRaySlot
{
    public const int MaxTargets = 11;
    public float RemainingSec;
    public float TotalSec;
    public float OriginX;
    public float OriginY;
    public uint ColorRgba;
    public byte Chained;
    public byte TargetCount;
    public short SegmentCount;
    public double RejaggedAccumSec;
    public fixed float TargetX[MaxTargets];
    public fixed float TargetY[MaxTargets];
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RealmProjectileHitEvent
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int TargetActorIndex;
    public uint TargetGen;
    public short ClassId;
    public short SkillId;
    public byte SkillLevel;
    public byte IsClanSkill;
    public byte HasPrecomputedHit;
    public byte Pad0;
    public float HitX;
    public float HitY;
    public int DamageOverride;
    public DamageCalculationResult PrecomputedHit;
}

public struct RealmProjectileSpawnArgs
{
    public int CasterActorIndex;
    public uint CasterGen;
    public int TargetActorIndex;
    public uint TargetGen;
    public SkillDefinition Skill;
    public byte SkillLevel;
    public float StartX;
    public float StartY;
    public float TargetX;
    public float TargetY;
    public CharacterDirection CasterDir;
    public RealmProjectileMotionKind MotionKind;
    public int InitialAngleDeg;
    public int DamageOverride;
    public bool HasPrecomputedHit;
    public DamageCalculationResult PrecomputedHit;
    public bool VisualOnly;
    public int ArrowIdOverride;
    public bool IsDoubleDragon;
    public bool IsAscendingHelix;
    public bool IsBoulderArc;
}

/// <summary>
/// Delegate used by <see cref="RealmProjectilePool.Step"/> to resolve live target coordinates without allocation.
/// </summary>
public delegate bool TargetPositionResolver(int targetActorIndex, uint targetGen, out float x, out float y, out int height, out float knockZ);

/// <summary>
/// Zero-allocation SoA pool of up to 16,384 projectiles, 32,768 helix trail dots, and 512 jagged beam rays.
/// 1:1 mathematical parity with source <c>ProjectileSystem</c> (<c>MagicLogic</c>, <c>HelixWave</c>,
/// <c>SkyRain</c>, <c>GroundNova</c>, <c>BeamRay</c>).
/// </summary>
public sealed partial class RealmProjectilePool
{
    public const double TickIntervalSec = 1.0 / 20.0;
    public const int MaxRealmProjectiles = 16384;
    public const int MaxHelixTrailDots = 32768;
    public const int MaxActiveBeams = 512;
    public const int MaxSegmentsPerBeam = 64;

    public readonly RealmProjectileSlot[] Projectiles = new RealmProjectileSlot[MaxRealmProjectiles];
    public readonly HelixTrailDotSlot[] HelixDots = new HelixTrailDotSlot[MaxHelixTrailDots];
    public readonly RealmBeamRaySlot[] Beams = new RealmBeamRaySlot[MaxActiveBeams];
    public readonly RealmBeamSegment[] BeamSegments = new RealmBeamSegment[MaxActiveBeams * MaxSegmentsPerBeam];

    private readonly int[] _freeDotStack = new int[MaxHelixTrailDots];
    private int _freeDotTop;
    private uint _rngState = 1337u;

    public int ActiveProjectileCount { get; private set; }
    public int ActiveBeamCount { get; private set; }
    public int TotalAscendingHelixSpawned { get; private set; }
    public int TotalProjectilesSpawned { get; private set; }

    public RealmProjectilePool()
    {
        InitDotFreeList();
    }

    public void Reset(int seed)
    {
        ActiveProjectileCount = 0;
        ActiveBeamCount = 0;
        TotalAscendingHelixSpawned = 0;
        TotalProjectilesSpawned = 0;
        InitDotFreeList();
        _rngState = seed != 0 ? (uint)seed ^ 0x9E3779B9u : 1337u;
        if (_rngState == 0u) _rngState = 1337u;
    }

    private void InitDotFreeList()
    {
        for (int i = 0; i < MaxHelixTrailDots; i++)
            _freeDotStack[i] = MaxHelixTrailDots - 1 - i;
        _freeDotTop = MaxHelixTrailDots;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int AllocDot() => _freeDotTop > 0 ? _freeDotStack[--_freeDotTop] : -1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void FreeDot(int idx)
    {
        if ((uint)idx < MaxHelixTrailDots && _freeDotTop < MaxHelixTrailDots)
            _freeDotStack[_freeDotTop++] = idx;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int NextRange(int minInclusive, int maxExclusive)
    {
        uint x = _rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rngState = x;
        int span = maxExclusive - minInclusive;
        return span <= 1 ? minInclusive : minInclusive + (int)(x % (uint)span);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FixAngle(int angle)
    {
        int a = angle % 360;
        return a < 0 ? a + 360 : a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FixAngleFloat(float angle)
    {
        float a = angle % 360f;
        return a < 0f ? a + 360f : a;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ComputeAngleDeg(float dx, float dy)
    {
        if (MathF.Abs(dx) < 1e-4f && MathF.Abs(dy) < 1e-4f) return 0;
        double rad = Math.Atan2(dy, dx);
        int deg = (int)Math.Round(rad * (180.0 / Math.PI));
        return FixAngle(deg);
    }

    public static int FindDirIndexFromAngle(RealmMasterCatalog? catalog, int angleDeg)
    {
        int a = FixAngle(angleDeg);
        int[]? thresholds = catalog?.ArrowsCatalog?.ArrowIndexAngles;
        if (thresholds == null || thresholds.Length < 2) return 0;
        for (int i = 0; i < thresholds.Length - 1; i++)
        {
            if (a >= thresholds[i] && a <= thresholds[i + 1])
                return i >= 16 ? 0 : i;
        }
        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte GetArrowFrame(RealmMasterCatalog? catalog, int sector)
    {
        int[]? map = catalog?.ArrowsCatalog?.FrameMap;
        return (map != null && (uint)sector < (uint)map.Length) ? (byte)map[sector] : (byte)0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SpriteTransform GetArrowTransform(RealmMasterCatalog? catalog, int sector)
    {
        int[]? map = catalog?.ArrowsCatalog?.TransformMap;
        int raw = (map != null && (uint)sector < (uint)map.Length) ? map[sector] : 0;
        return (SpriteTransform)Math.Clamp(raw, 0, 7);
    }

    public bool SpawnProjectile(RealmMasterCatalog? catalog, in RealmProjectileSpawnArgs req)
    {
        if (ActiveProjectileCount >= MaxRealmProjectiles || req.Skill == null)
            return false;

        SkillDefinition skill = req.Skill;
        float startAngle = req.InitialAngleDeg >= 0
            ? FixAngle(req.InitialAngleDeg)
            : req.CasterDir switch
            {
                CharacterDirection.Down => 90f,
                CharacterDirection.Up => 270f,
                CharacterDirection.Left => 180f,
                _ => 0f
            };

        float startX = req.StartX;
        float startY = req.StartY;
        float targetX = req.TargetX;
        float targetY = req.TargetY;
        float vaFixed = 256f;
        float speed = 8f;
        float gravityVy = 5f;
        float dropDelayTicks = 0f;
        bool isStraightArrow = false;

        bool isIceShard = req.MotionKind == RealmProjectileMotionKind.SkyRain
            && !string.IsNullOrEmpty(skill.SkySpriteFile)
            && skill.SkySpriteFile.Contains("muabang", StringComparison.OrdinalIgnoreCase);
        bool isSwordDrop = req.MotionKind == RealmProjectileMotionKind.SkyRain
            && !string.IsNullOrEmpty(skill.NovaSpriteFile);
        bool isMeteorDrop = req.MotionKind == RealmProjectileMotionKind.SkyRain
            && skill.SkyEffectId == 31;
        bool isBoulderArc = req.IsBoulderArc
            || (req.MotionKind == RealmProjectileMotionKind.SkyRain
                && !string.IsNullOrEmpty(skill.SkySpriteFile)
                && skill.SkySpriteFile.Contains("skill_da", StringComparison.OrdinalIgnoreCase));
        bool isDao5FireColumn = req.MotionKind == RealmProjectileMotionKind.GroundNova
            && skill.ClassId == (int)ClassId.ChienBinh
            && skill.SkillId == 7;

        if (req.MotionKind == RealmProjectileMotionKind.Homing16)
        {
            int magicType = skill.MagicBeamType;
            int[]? speeds = catalog?.ArrowsCatalog?.MagicSpeeds;
            if (speeds != null && magicType >= 0 && magicType < speeds.Length)
            {
                vaFixed = 256f * Math.Max(1, speeds[magicType]);
                speed = vaFixed / 1024f;
            }
            else
            {
                isStraightArrow = true;
                speed = 18f;
                startAngle = ComputeAngleDeg(targetX - startX, targetY - startY);
            }
        }
        else if (req.MotionKind == RealmProjectileMotionKind.SkyRain)
        {
            if (isIceShard)
            {
                targetY = req.TargetY - 10f;
                startX = targetX + 50f;
                startY = req.TargetY - 160f;
                gravityVy = 5f + NextRange(0, 10);
            }
            else if (isSwordDrop)
            {
                startX = targetX;
                startY = targetY - 120f;
                gravityVy = 5f;
                dropDelayTicks = 10f;
            }
            else if (isMeteorDrop)
            {
                startX = targetX - 100f;
                startY = targetY - 200f;
                gravityVy = 1f;
            }
            else if (isBoulderArc)
            {
                startX = req.StartX;
                startY = req.StartY;
                gravityVy = 10f;
            }
            else
            {
                startX = targetX - 80f + NextRange(-20, 21);
                startY = targetY - 170f;
                gravityVy = 5f;
            }
            speed = gravityVy;
        }
        else if (req.MotionKind == RealmProjectileMotionKind.HelixWave)
        {
            if (req.IsAscendingHelix)
            {
                startAngle = 270f;
                vaFixed = 4096f;
                speed = vaFixed / 1024f;
                TotalAscendingHelixSpawned++;
            }
            else
            {
                startAngle = FixAngle(ComputeAngleDeg(startX - targetX, -(startY - targetY)) - 180);
                vaFixed = 256f;
                speed = vaFixed / 1024f;
            }
        }
        else if (req.MotionKind == RealmProjectileMotionKind.GroundNova)
        {
            speed = skill.ImpactEffectId == 35 ? 10f : (skill.ClassId == (int)ClassId.ChienBinh ? 6f : 8f);
        }

        float initVx = MathF.Cos(startAngle * (MathF.PI / 180f));
        float initVy = MathF.Sin(startAngle * (MathF.PI / 180f));
        int sector = FindDirIndexFromAngle(catalog, ComputeAngleDeg(initVx, -initVy));
        byte frame = GetArrowFrame(catalog, sector);
        SpriteTransform tf = GetArrowTransform(catalog, sector);

        RealmProjectileFlags flags = RealmProjectileFlags.None;
        if (req.VisualOnly) flags |= RealmProjectileFlags.VisualOnly;
        if (isIceShard) flags |= RealmProjectileFlags.IsIceShard;
        if (isSwordDrop) flags |= RealmProjectileFlags.IsSwordDrop;
        if (isMeteorDrop) flags |= RealmProjectileFlags.IsMeteorDrop;
        if (isStraightArrow) flags |= RealmProjectileFlags.IsStraightArrow;
        if (req.IsDoubleDragon) flags |= RealmProjectileFlags.IsDoubleDragon;
        if (req.IsAscendingHelix) flags |= RealmProjectileFlags.IsAscendingHelix;
        if (isBoulderArc) flags |= RealmProjectileFlags.IsBoulderArc;
        if (isDao5FireColumn) flags |= RealmProjectileFlags.IsDao5FireColumn;
        if (skill.IsClanSkill) flags |= RealmProjectileFlags.IsClanSkill;
        if (req.HasPrecomputedHit) flags |= RealmProjectileFlags.HasPrecomputedHit;

        Projectiles[ActiveProjectileCount++] = new RealmProjectileSlot
        {
            CasterActorIndex = req.CasterActorIndex,
            CasterGen = req.CasterGen,
            TargetActorIndex = req.TargetActorIndex,
            TargetGen = req.TargetGen,
            ClassId = (short)skill.ClassId,
            SkillId = (short)skill.SkillId,
            SkillLevel = req.SkillLevel,
            MotionKind = (byte)req.MotionKind,
            ArrowIdOverride = (sbyte)Math.Clamp(req.ArrowIdOverride, -1, 127),
            SectorIndex = (byte)sector,
            Frame = frame,
            Transform = (byte)tf,
            Flags = (ushort)flags,
            DamageOverride = (short)Math.Clamp(req.DamageOverride, -1, short.MaxValue),
            HelixSign = -1,
            StartX = startX,
            StartY = startY,
            X = startX,
            Y = startY,
            LastX = startX,
            LastY = startY,
            TargetX = targetX,
            TargetY = targetY,
            AngleDeg = startAngle,
            VaFixed = vaFixed,
            SpeedPxPerTick = speed,
            GravityVy = gravityVy,
            DropDelayTicks = dropDelayTicks,
            ArcProgress = 0f,
            LifeTicksFloat = 0f,
            LifeTicks = 0,
            HelixOffset = 7f,
            HelixX1 = startX,
            HelixY1 = startY,
            HelixX2 = startX,
            HelixY2 = startY,
            HelixX3 = startX + 10f,
            HelixY3 = startY - 10f,
            HelixX4 = startX + 10f,
            HelixY4 = startY - 10f,
            IceShatterIndex = 0f,
            TickAccumSec = 0.0,
            FirstTrailDot = -1,
            PrecomputedHit = req.PrecomputedHit
        };

        TotalProjectilesSpawned++;
        return true;
    }
}
