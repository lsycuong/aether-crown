using System;

namespace AetherCrown.SimCore;

public enum ProjectileKind : byte
{
    Ballistic = 0,
    HomingMissile = 1,
    Torpedo = 2,
    InstantBeam = 3,
    LightningArc = 4,
    Nuke = 5
}

/// <summary>
/// Fixed-capacity Struct-of-Arrays container for up to 32,768 concurrent projectiles & strategic nukes.
/// Zero heap allocation per frame.
/// </summary>
public sealed class ProjectileStore
{
    public const int Capacity = 32768;

    public readonly bool[] Active = new bool[Capacity];
    public readonly int[] OwnerSlot = new int[Capacity];
    public readonly int[] TeamId = new int[Capacity];
    public readonly ProjectileKind[] Kind = new ProjectileKind[Capacity];

    public readonly float[] X = new float[Capacity];
    public readonly float[] Y = new float[Capacity];
    public readonly float[] Z = new float[Capacity];
    public readonly float[] Vx = new float[Capacity];
    public readonly float[] Vy = new float[Capacity];
    public readonly float[] Vz = new float[Capacity];
    public readonly float[] Gravity = new float[Capacity];
    public readonly float[] Speed = new float[Capacity];
    public readonly float[] TargetSpeed = new float[Capacity];
    public readonly float[] TargetSpeedAccel = new float[Capacity];
    public readonly float[] TurnSpeedRadPerSec = new float[Capacity];
    public readonly float[] TurnSpeedNearRadPerSec = new float[Capacity];
    public readonly float[] WobbleAmp = new float[Capacity];
    public readonly float[] WobbleFreq = new float[Capacity];
    public readonly float[] WobblePhase = new float[Capacity];
    public readonly float[] Life = new float[Capacity];
    public readonly float[] MaxLife = new float[Capacity];

    public readonly int[] TargetSlot = new int[Capacity];
    public readonly uint[] TargetGen = new uint[Capacity];
    public readonly float[] TargetX = new float[Capacity];
    public readonly float[] TargetY = new float[Capacity];

    public readonly float[] DirectDamage = new float[Capacity];
    public readonly float[] AreaDamage = new float[Capacity];
    public readonly float[] AreaRadius = new float[Capacity];
    public readonly float[] ShieldMultiplier = new float[Capacity];
    public readonly float[] BuildingDamageMult = new float[Capacity];
    public readonly float[] DeflectionPower = new float[Capacity];
    public readonly float[] DrawSize = new float[Capacity];
    public readonly int[] Frame = new int[Capacity];
    public readonly uint[] ColorRgba = new uint[Capacity];
    public readonly ushort[] OwnerTypeId = new ushort[Capacity];
    public readonly byte[] TurretIdx = new byte[Capacity];
    public readonly bool[] HitsUnderwater = new bool[Capacity];
    public readonly bool[] HitsAir = new bool[Capacity];
    public readonly bool[] LargeHitEffect = new bool[Capacity];
    public readonly bool[] TrailEffect = new bool[Capacity];
    public readonly float[] TrailRateSec = new float[Capacity];
    public readonly float[] TrailTimer = new float[Capacity];
    public readonly bool[] HitSound = new bool[Capacity];
    public readonly bool[] AreaHitUnderwaterAlways = new bool[Capacity];
    public readonly bool[] AreaHitAirAndLandSameTime = new bool[Capacity];
    public readonly bool[] Invisible = new bool[Capacity];
    public readonly DamageType[] ProjDamageType = new DamageType[Capacity];
    public readonly UnitStatusFlags[] StatusApply = new UnitStatusFlags[Capacity];
    public readonly float[] StatusDurationSec = new float[Capacity];
    public readonly bool[] CreatesCrater = new bool[Capacity];
    public readonly float[] CraterRadius = new float[Capacity];
    public readonly bool[] GroundsFlying = new bool[Capacity];
    public readonly float[] HealAmount = new float[Capacity];
    public readonly bool[] SanctifiesAllies = new bool[Capacity];

    public readonly int[] ActiveIndices = new int[Capacity];
    private readonly int[] _activeToSlot = new int[Capacity];
    private readonly int[] _freeStack = new int[Capacity];
    private int _freeTop;

    public int ActiveCount { get; private set; }

    public ProjectileStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Active, 0, Capacity);
        Array.Fill(_activeToSlot, -1);
        for (int i = 0; i < Capacity; i++)
            _freeStack[i] = (Capacity - 1) - i;
        _freeTop = Capacity;
        ActiveCount = 0;
    }

    public int Spawn(
        int ownerSlot,
        int teamId,
        ProjectileKind kind,
        float x,
        float y,
        float targetX,
        float targetY,
        int targetSlot,
        uint targetGen,
        float speedPxPerSec,
        float maxLifeSec,
        float directDamage,
        float areaDamage,
        float areaRadius,
        float shieldMult = 1.0f,
        float targetSpeedPxPerSec = -1f,
        float targetSpeedAccelPxPerSec2 = 0f,
        float turnSpeedRadPerSec = 0f,
        float turnSpeedNearRadPerSec = 0f,
        float z = 0f,
        float vz = 0f,
        float gravity = 0f,
        float drawSize = 1.0f,
        int frame = -1,
        uint colorRgba = 0xFFFFFFFFu,
        ushort ownerTypeId = 0,
        byte turretIdx = 0,
        bool hitsUnderwater = false,
        bool hitsAir = true,
        bool largeHitEffect = false,
        bool trailEffect = false,
        float trailRateSec = 0.05f,
        bool hitSound = true,
        float deflectionPower = 1f,
        float buildingDamageMult = 1f,
        float wobbleAmp = 0f,
        float wobbleFreqSec = 1f,
        bool areaHitUnderwaterAlways = false,
        bool areaHitAirAndLandSameTime = false,
        bool invisible = false,
        DamageType damageType = DamageType.Kinetic,
        UnitStatusFlags statusApply = UnitStatusFlags.None,
        float statusDurationSec = 0f,
        bool createsCrater = false,
        float craterRadius = 0f,
        bool groundsFlying = false,
        float healAmount = 0f,
        bool sanctifiesAllies = false)
    {
        if (_freeTop <= 0) return -1;
        int s = _freeStack[--_freeTop];

        Active[s] = true;
        OwnerSlot[s] = ownerSlot;
        TeamId[s] = teamId;
        Kind[s] = kind;
        X[s] = x;
        Y[s] = y;
        Z[s] = z;
        Vz[s] = vz;
        Gravity[s] = gravity;
        TargetX[s] = targetX;
        TargetY[s] = targetY;
        TargetSlot[s] = targetSlot;
        TargetGen[s] = targetGen;
        Speed[s] = MathF.Max(6f, speedPxPerSec);
        TargetSpeed[s] = targetSpeedPxPerSec;
        TargetSpeedAccel[s] = targetSpeedAccelPxPerSec2;
        TurnSpeedRadPerSec[s] = turnSpeedRadPerSec;
        TurnSpeedNearRadPerSec[s] = turnSpeedNearRadPerSec;
        WobbleAmp[s] = wobbleAmp;
        WobbleFreq[s] = MathF.Max(0.05f, wobbleFreqSec);
        WobblePhase[s] = (s & 15) * 0.41f;
        Life[s] = 0f;
        MaxLife[s] = MathF.Max(0.2f, maxLifeSec);
        DirectDamage[s] = directDamage;
        AreaDamage[s] = areaDamage;
        AreaRadius[s] = areaRadius;
        ShieldMultiplier[s] = shieldMult;
        BuildingDamageMult[s] = buildingDamageMult;
        DeflectionPower[s] = deflectionPower;
        DrawSize[s] = MathF.Max(0.1f, drawSize);
        Frame[s] = frame;
        ColorRgba[s] = colorRgba;
        OwnerTypeId[s] = ownerTypeId;
        TurretIdx[s] = turretIdx;
        HitsUnderwater[s] = hitsUnderwater || kind == ProjectileKind.Torpedo;
        HitsAir[s] = hitsAir;
        LargeHitEffect[s] = largeHitEffect;
        TrailEffect[s] = trailEffect || kind == ProjectileKind.HomingMissile || kind == ProjectileKind.Torpedo || kind == ProjectileKind.Nuke;
        TrailRateSec[s] = MathF.Max(0.02f, trailRateSec);
        TrailTimer[s] = 0f;
        HitSound[s] = hitSound;
        AreaHitUnderwaterAlways[s] = areaHitUnderwaterAlways;
        AreaHitAirAndLandSameTime[s] = areaHitAirAndLandSameTime;
        Invisible[s] = invisible;
        ProjDamageType[s] = damageType;
        StatusApply[s] = statusApply;
        StatusDurationSec[s] = statusDurationSec;
        CreatesCrater[s] = createsCrater;
        CraterRadius[s] = craterRadius;
        GroundsFlying[s] = groundsFlying;
        HealAmount[s] = healAmount;
        SanctifiesAllies[s] = sanctifiesAllies;

        float dx = targetX - x;
        float dy = targetY - y;
        float mag = MathF.Sqrt(dx * dx + dy * dy);
        if (mag > 0.001f)
        {
            Vx[s] = (dx / mag) * Speed[s];
            Vy[s] = (dy / mag) * Speed[s];
        }
        else
        {
            Vx[s] = Speed[s];
            Vy[s] = 0f;
        }

        int dense = ActiveCount++;
        ActiveIndices[dense] = s;
        _activeToSlot[s] = dense;
        return s;
    }

    public void Despawn(int slot)
    {
        if ((uint)slot >= Capacity || !Active[slot]) return;
        Active[slot] = false;

        int dense = _activeToSlot[slot];
        int last = --ActiveCount;
        if (dense != last)
        {
            int moved = ActiveIndices[last];
            ActiveIndices[dense] = moved;
            _activeToSlot[moved] = dense;
        }
        _activeToSlot[slot] = -1;
        _freeStack[_freeTop++] = slot;
    }
}
