using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;

namespace AetherCrown.SimCore;

/// <summary>
/// Data-oriented Struct-of-Arrays (SoA) container for up to 65,536 active simulation units.
/// Zero heap allocation after construction; supports cache-hot dense iteration over ActiveIndices
/// and O(1) spawn/despawn via generational free-list stack + swap-remove.
/// </summary>
public sealed class UnitStore
{
    public const int Capacity = 65536;
    public const uint CustomFlagCommander = 1u << 28;
    public const uint CustomFlagAuxUnit = 1u << 27;
    public const uint CustomFlagCrisisWave = 1u << 26;
    public const uint CustomFlagTitan = 1u << 25;
    public const uint CustomFlagCampaignCh2Malakor = 1u << 24;
    public const uint CustomFlagCampaignCh3Krag = 1u << 23;
    public const uint CustomFlagCampaignCh3MalakorFort = 1u << 22;

    // Generational safety
    public readonly uint[] Gen = new uint[Capacity];

    // Spatial kinematics (double-buffered position for race-free parallel reads)
    public readonly float[] PosX = new float[Capacity];
    public readonly float[] PosY = new float[Capacity];
    public readonly float[] PrevPosX = new float[Capacity];
    public readonly float[] PrevPosY = new float[Capacity];
    public readonly float[] VelX = new float[Capacity];
    public readonly float[] VelY = new float[Capacity];
    public readonly float[] Heading = new float[Capacity];
    public readonly float[] TargetHeading = new float[Capacity];

    // Mobility parameters
    public readonly float[] TurnRate = new float[Capacity];
    public readonly float[] MaxSpeed = new float[Capacity];
    public readonly float[] Accel = new float[Capacity];
    public readonly float[] Decel = new float[Capacity];
    public readonly float[] TurnAccel = new float[Capacity];
    public readonly float[] TurnVel = new float[Capacity];
    public readonly float[] CurrentThrottle = new float[Capacity];
    public readonly float[] MoveSlidingDirRad = new float[Capacity];
    public readonly float[] ReverseSpeedPct = new float[Capacity];
    public readonly float[] SoftCollisionRadius = new float[Capacity];
    public bool HasSoftCollisionOverride { get; set; }
    public float MaxUnitRadius { get; set; }
    public readonly float[] Radius = new float[Capacity];
    public readonly float[] Mass = new float[Capacity];
    public readonly float[] Height = new float[Capacity];

    // Navigation & orders
    public readonly float[] TargetX = new float[Capacity];
    public readonly float[] TargetY = new float[Capacity];
    public readonly float[] PatrolStartX = new float[Capacity];
    public readonly float[] PatrolStartY = new float[Capacity];
    public readonly float[] WaypointX = new float[Capacity];
    public readonly float[] WaypointY = new float[Capacity];
    public readonly int[] FlowFieldId = new int[Capacity];
    public readonly int[] SquadId = new int[Capacity];
    public readonly float[] StuckTimer = new float[Capacity];
    public readonly float[] DetourX = new float[Capacity];
    public readonly float[] DetourY = new float[Capacity];
    public readonly float[] DetourTimer = new float[Capacity];
    public readonly sbyte[] FlankSide = new sbyte[Capacity];
    public readonly float[] FlankTimer = new float[Capacity];

    // Identity & combat state
    public readonly int[] TeamId = new int[Capacity];
    public readonly ushort[] TypeId = new ushort[Capacity];
    public readonly MovementType[] MoveType = new MovementType[Capacity];
    public readonly UnitFlags[] Flags = new UnitFlags[Capacity];
    public readonly OrderType[] Order = new OrderType[Capacity];
    public readonly float[] Hp = new float[Capacity];
    public readonly float[] MaxHp = new float[Capacity];
    public readonly float[] Shield = new float[Capacity];
    public readonly float[] MaxShield = new float[Capacity];
    public readonly byte[] ColorMode = new byte[Capacity];

    // Phase 4-5 Economy, Construction, Combat & Sight extensions
    public readonly float[] BuildProgress = new float[Capacity]; // 0..1 (<1 when under construction)
    public readonly int[] TargetSlot = new int[Capacity];
    public readonly uint[] TargetGen = new uint[Capacity];
    public readonly int[] CargoParentSlot = new int[Capacity];
    public readonly int[] Ammo = new int[Capacity];
    public readonly int[] MaxAmmo = new int[Capacity];
    public readonly float[] Energy = new float[Capacity];
    public readonly float[] MaxEnergy = new float[Capacity];
    public readonly float[] TurretHeading = new float[Capacity];
    public readonly float[] AttackCooldown = new float[Capacity];
    public readonly float[] IncomeTimer = new float[Capacity];
    public readonly ushort[] UpgradeTargetTypeId = new ushort[Capacity];
    public readonly float[] UpgradeProgress = new float[Capacity];
    public readonly float[] SightRange = new float[Capacity];
    public readonly float[] AttackRange = new float[Capacity];
    public readonly float[] TimeAlive = new float[Capacity];
    public readonly uint[] CustomFlags = new uint[Capacity];
    public readonly int[] AttachedParentSlot = new int[Capacity];
    public readonly uint[] AttachedParentGen = new uint[Capacity];
    public readonly float[] TargetDepthHeight = new float[Capacity];
    public readonly float[] DiveSpeed = new float[Capacity];
    public readonly float[] ShieldHitTimer = new float[Capacity];
    public readonly long[] LastDamagedTick = new long[Capacity];
    public readonly int[] LastAttackerSlot = new int[Capacity];
    public readonly float[] LastAttackTime = new float[Capacity];
    public readonly float[] HpDelta = new float[Capacity];
    public readonly long[] HpDeltaTick = new long[Capacity];

    // Phase 03/23 Commanders, Corps, ControlLock & Veterancy extensions (0-alloc SoA)
    public readonly ushort[] CorpsId = new ushort[Capacity];
    public readonly ushort[] SquadCaptainId = new ushort[Capacity];
    public readonly uint[] ControlLockFlags = new uint[Capacity];
    public readonly byte[] VeterancyRank = new byte[Capacity];
    public readonly ushort[] VeterancyXp = new ushort[Capacity];
    public readonly ushort[] ActiveBuffMask = new ushort[Capacity];
    public readonly byte[] BuffTierPacked = new byte[Capacity];

    // Phase 04/08 Combat Synergies, Melee Ring, Statuses & Tactical Tags (0-alloc SoA)
    public readonly byte[] StatusMask = new byte[Capacity];
    public readonly ushort[] StatusBurnTicks = new ushort[Capacity];
    public readonly ushort[] StatusChillTicks = new ushort[Capacity];
    public readonly ushort[] StatusShockTicks = new ushort[Capacity];
    public readonly ushort[] StatusCorrodeTicks = new ushort[Capacity];
    public readonly ushort[] StatusStaggerTicks = new ushort[Capacity];
    public readonly ushort[] StatusSanctifiedTicks = new ushort[Capacity];
    public readonly int[] ShockIcdUntilTick = new int[Capacity];
    public readonly int[] StaggerIcdUntilTick = new int[Capacity];
    public readonly int[] AcidMeltdownUntilTick = new int[Capacity];
    public readonly int[] LastComboTick = new int[Capacity * 12];
    public readonly byte[] ArmorAndDmgClass = new byte[Capacity]; // High 4-bit: ArmorClass, Low 4-bit: DamageType
    public readonly ushort[] ShieldRegenDelayTicks = new ushort[Capacity];
    public readonly byte[] SkyPiercerStackCount = new byte[Capacity];
    public readonly int[] SkyPiercerStackTick = new int[Capacity];
    public readonly float[] GroundedSavedHeight = new float[Capacity];
    public readonly byte[] GroundedActive = new byte[Capacity];
    public readonly float[] MeleeBlockedSec = new float[Capacity];
    public readonly float[] MeleeSlotX = new float[Capacity];
    public readonly float[] MeleeSlotY = new float[Capacity];
    public readonly byte[] MeleeRingTier = new byte[Capacity];
    public readonly int[] MeleeRingTargetSlot = new int[Capacity];
    public readonly float[] ChargeCooldownSec = new float[Capacity];
    public readonly byte[] OverheatStacks = new byte[Capacity];
    public readonly ushort[] StationaryTicks = new ushort[Capacity];
    public readonly ushort[] TacticalTagMask = new ushort[Capacity];
    public readonly int[] StatusLastBurnAttacker = new int[Capacity];
    public readonly byte[] RightOfWayPriority = new byte[Capacity];
    public readonly byte[] ArenaId = new byte[Capacity];            // 0 = Overworld, 1..4 = Vault Arena
    public readonly ushort[] ArenaSubGridOffset = new ushort[Capacity];

    // Dense active list for tight SIMD/parallel iteration
    public readonly int[] ActiveIndices = new int[Capacity];
    private readonly int[] _activeToDense = new int[Capacity];
    private readonly int[] _freeStack = new int[Capacity];
    private int _freeTop;

    public int ActiveCount { get; private set; }
    public int ActiveBuildingCount { get; private set; }

    public void RecomputeActiveBuildingCount()
    {
        int cnt = 0;
        for (int i = 0; i < ActiveCount; i++)
        {
            int s = ActiveIndices[i];
            if ((Flags[s] & UnitFlags.Building) != 0) cnt++;
        }
        ActiveBuildingCount = cnt;
    }

    public UnitStore()
    {
        Clear();
    }

    public void Clear()
    {
        Array.Clear(Flags, 0, Capacity);
        Array.Clear(Order, 0, Capacity);
        Array.Clear(CustomFlags, 0, Capacity);
        Array.Clear(DetourTimer, 0, Capacity);
        Array.Clear(FlankTimer, 0, Capacity);
        Array.Clear(FlankSide, 0, Capacity);
        Array.Fill(AttachedParentSlot, -1);
        Array.Clear(AttachedParentGen, 0, Capacity);
        Array.Fill(CorpsId, (ushort)0xFFFF);
        Array.Fill(SquadCaptainId, (ushort)0xFFFF);
        Array.Clear(ControlLockFlags, 0, Capacity);
        Array.Clear(VeterancyRank, 0, Capacity);
        Array.Clear(VeterancyXp, 0, Capacity);
        Array.Clear(ActiveBuffMask, 0, Capacity);
        Array.Clear(BuffTierPacked, 0, Capacity);
        Array.Clear(StatusMask, 0, Capacity);
        Array.Clear(StatusBurnTicks, 0, Capacity);
        Array.Clear(StatusChillTicks, 0, Capacity);
        Array.Clear(StatusShockTicks, 0, Capacity);
        Array.Clear(StatusCorrodeTicks, 0, Capacity);
        Array.Clear(StatusStaggerTicks, 0, Capacity);
        Array.Clear(StatusSanctifiedTicks, 0, Capacity);
        Array.Fill(ShockIcdUntilTick, -10000);
        Array.Fill(StaggerIcdUntilTick, -10000);
        Array.Fill(AcidMeltdownUntilTick, -10000);
        Array.Fill(LastComboTick, -10000);
        Array.Clear(ArmorAndDmgClass, 0, Capacity);
        Array.Clear(ShieldRegenDelayTicks, 0, Capacity);
        Array.Clear(SkyPiercerStackCount, 0, Capacity);
        Array.Fill(SkyPiercerStackTick, -10000);
        Array.Clear(GroundedSavedHeight, 0, Capacity);
        Array.Clear(GroundedActive, 0, Capacity);
        Array.Clear(MeleeBlockedSec, 0, Capacity);
        Array.Clear(MeleeSlotX, 0, Capacity);
        Array.Clear(MeleeSlotY, 0, Capacity);
        Array.Fill(MeleeRingTier, (byte)255);
        Array.Fill(MeleeRingTargetSlot, -1);
        Array.Clear(ChargeCooldownSec, 0, Capacity);
        Array.Clear(OverheatStacks, 0, Capacity);
        Array.Clear(StationaryTicks, 0, Capacity);
        Array.Clear(TacticalTagMask, 0, Capacity);
        Array.Fill(StatusLastBurnAttacker, -1);
        Array.Clear(RightOfWayPriority, 0, Capacity);
        Array.Clear(ArenaId, 0, Capacity);
        Array.Clear(ArenaSubGridOffset, 0, Capacity);
        HasSoftCollisionOverride = false;
        MaxUnitRadius = 0f;
        Array.Fill(_activeToDense, -1);

        // Push indices descending so first spawns receive 0, 1, 2...
        for (int i = 0; i < Capacity; i++)
        {
            if (Gen[i] == 0) Gen[i] = 1;
            _freeStack[i] = (Capacity - 1) - i;
        }
        _freeTop = Capacity;
        ActiveCount = 0;
        ActiveBuildingCount = 0;
    }

    public UnitHandle Spawn(
        float x,
        float y,
        int teamId,
        MovementType moveType,
        float maxSpeed = 65f,
        float turnRate = 5.5f,
        float radius = 11f,
        float maxHp = 210f,
        ushort typeId = 0,
        bool isBuilding = false)
    {
        if (_freeTop <= 0)
            return UnitHandle.Invalid;

        int slot = _freeStack[--_freeTop];
        uint gen = Gen[slot];

        PosX[slot] = x;
        PosY[slot] = y;
        PrevPosX[slot] = x;
        PrevPosY[slot] = y;
        VelX[slot] = 0f;
        VelY[slot] = 0f;
        Heading[slot] = 0f;
        TargetHeading[slot] = 0f;

        TurnRate[slot] = turnRate;
        MaxSpeed[slot] = maxSpeed;
        Accel[slot] = maxSpeed * 4.0f;
        Decel[slot] = 0.14f * 3600f;
        TurnAccel[slot] = 0.35f * (MathF.PI / 180f) * 3600f;
        TurnVel[slot] = 0f;
        CurrentThrottle[slot] = 0f;
        MoveSlidingDirRad[slot] = -1f;
        ReverseSpeedPct[slot] = 0.6f;
        SoftCollisionRadius[slot] = 0f;
        Radius[slot] = radius;
        if (radius > MaxUnitRadius) MaxUnitRadius = radius;
        Mass[slot] = isBuilding ? 9999f : Math.Max(1f, radius * 0.2f);
        Height[slot] = moveType == MovementType.Air ? 24f : 0f;

        TargetX[slot] = x;
        TargetY[slot] = y;
        PatrolStartX[slot] = x;
        PatrolStartY[slot] = y;
        WaypointX[slot] = x;
        WaypointY[slot] = y;
        FlowFieldId[slot] = -1;
        SquadId[slot] = -1;
        StuckTimer[slot] = 0f;
        DetourX[slot] = x;
        DetourY[slot] = y;
        DetourTimer[slot] = 0f;
        FlankSide[slot] = 0;
        FlankTimer[slot] = 0f;

        TeamId[slot] = teamId;
        TypeId[slot] = typeId;
        MoveType[slot] = moveType;
        UnitFlags flags = UnitFlags.Active;
        if (isBuilding)
        {
            flags |= UnitFlags.Building;
            ActiveBuildingCount++;
        }
        if (moveType == MovementType.Air) flags |= UnitFlags.Air;
        if (moveType == MovementType.Hover) flags |= UnitFlags.MoveSlidingMode | UnitFlags.MoveIgnoringBody;
        Flags[slot] = flags;
        Order[slot] = OrderType.None;

        Hp[slot] = maxHp;
        MaxHp[slot] = maxHp;
        Shield[slot] = 0f;
        MaxShield[slot] = 0f;
        ColorMode[slot] = 0;

        BuildProgress[slot] = 1f;
        TargetSlot[slot] = -1;
        TargetGen[slot] = 0u;
        CargoParentSlot[slot] = -1;
        Ammo[slot] = 0;
        MaxAmmo[slot] = 0;
        Energy[slot] = 0f;
        MaxEnergy[slot] = 0f;
        TurretHeading[slot] = 0f;
        AttackCooldown[slot] = 0f;
        IncomeTimer[slot] = 0f;
        UpgradeTargetTypeId[slot] = 0;
        UpgradeProgress[slot] = 0f;
        SightRange[slot] = 14f;
        AttackRange[slot] = 0f;
        TimeAlive[slot] = 0f;
        CustomFlags[slot] = 0u;
        AttachedParentSlot[slot] = -1;
        AttachedParentGen[slot] = 0u;
        TargetDepthHeight[slot] = Height[slot];
        DiveSpeed[slot] = 0f;
        ShieldHitTimer[slot] = 0f;
        LastDamagedTick[slot] = -99999L;
        LastAttackerSlot[slot] = -1;
        LastAttackTime[slot] = -100f;
        HpDelta[slot] = 0f;
        HpDeltaTick[slot] = -99999L;
        CorpsId[slot] = 0xFFFF;
        SquadCaptainId[slot] = 0xFFFF;
        ControlLockFlags[slot] = 0u;
        VeterancyRank[slot] = 0;
        VeterancyXp[slot] = 0;
        ActiveBuffMask[slot] = 0;
        BuffTierPacked[slot] = 0;
        StatusMask[slot] = 0;
        StatusBurnTicks[slot] = 0;
        StatusChillTicks[slot] = 0;
        StatusShockTicks[slot] = 0;
        StatusCorrodeTicks[slot] = 0;
        StatusStaggerTicks[slot] = 0;
        StatusSanctifiedTicks[slot] = 0;
        ShockIcdUntilTick[slot] = -10000;
        StaggerIcdUntilTick[slot] = -10000;
        AcidMeltdownUntilTick[slot] = -10000;
        int cBase = slot * 12;
        for (int ci = 0; ci < 12; ci++) LastComboTick[cBase + ci] = -10000;
        ArmorAndDmgClass[slot] = 0;
        ShieldRegenDelayTicks[slot] = 0;
        SkyPiercerStackCount[slot] = 0;
        SkyPiercerStackTick[slot] = -10000;
        GroundedSavedHeight[slot] = 0f;
        GroundedActive[slot] = 0;
        MeleeBlockedSec[slot] = 0f;
        MeleeSlotX[slot] = x;
        MeleeSlotY[slot] = y;
        MeleeRingTier[slot] = 255;
        MeleeRingTargetSlot[slot] = -1;
        ChargeCooldownSec[slot] = 0f;
        OverheatStacks[slot] = 0;
        StationaryTicks[slot] = 0;
        TacticalTagMask[slot] = 0;
        StatusLastBurnAttacker[slot] = -1;
        RightOfWayPriority[slot] = 0;
        ArenaId[slot] = 0;
        ArenaSubGridOffset[slot] = 0;

        int denseIdx = ActiveCount++;
        ActiveIndices[denseIdx] = slot;
        _activeToDense[slot] = denseIdx;

        return new UnitHandle(slot, gen);
    }

    public bool Despawn(UnitHandle handle)
    {
        if (!IsAlive(handle))
            return false;

        int slot = handle.Index;
        int denseIdx = _activeToDense[slot];
        int lastDense = --ActiveCount;

        if (denseIdx != lastDense)
        {
            int movedSlot = ActiveIndices[lastDense];
            ActiveIndices[denseIdx] = movedSlot;
            _activeToDense[movedSlot] = denseIdx;
        }

        if ((Flags[slot] & UnitFlags.Building) != 0 && ActiveBuildingCount > 0)
            ActiveBuildingCount--;
        _activeToDense[slot] = -1;
        Flags[slot] = UnitFlags.Dead;
        Order[slot] = OrderType.None;
        FlowFieldId[slot] = -1;
        DetourTimer[slot] = 0f;
        FlankSide[slot] = 0;
        FlankTimer[slot] = 0f;

        uint nextGen = Gen[slot] + 1u;
        Gen[slot] = nextGen == 0u ? 1u : nextGen;
        _freeStack[_freeTop++] = slot;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsAlive(UnitHandle handle)
    {
        int idx = handle.Index;
        return (uint)idx < Capacity
               && Gen[idx] == handle.Generation
               && (Flags[idx] & (UnitFlags.Active | UnitFlags.Dead)) == UnitFlags.Active;
    }

    public void SnapshotPositions()
    {
        int count = ActiveCount;
        for (int i = 0; i < count; i++)
        {
            int slot = ActiveIndices[i];
            PrevPosX[slot] = PosX[slot];
            PrevPosY[slot] = PosY[slot];
        }
    }

    public void ApplyMovementDef(int slot, Units.RwUnitDef def)
    {
        float softRad = MathF.Max(0f, def.Core.SoftCollisionOnAll);
        SoftCollisionRadius[slot] = softRad;
        if (softRad > 0f)
        {
            HasSoftCollisionOverride = true;
            if (softRad > MaxUnitRadius) MaxUnitRadius = softRad;
        }

        if (def.Core.IsBuilding)
            return;

        const float DegToRad = MathF.PI / 180f;
        float moveAccel = MathF.Max(0.002f, def.Movement.MoveAccelerationSpeed);
        float moveDecel = MathF.Max(0.002f, def.Movement.MoveDecelerationSpeed);
        Accel[slot] = moveAccel * 3600f;
        Decel[slot] = moveDecel * 3600f;
        TurnAccel[slot] = def.Movement.TurnAcceleration > 0f
            ? def.Movement.TurnAcceleration * DegToRad * 3600f
            : 0f;
        MoveSlidingDirRad[slot] = def.Movement.MoveSlidingDir >= 0f
            ? def.Movement.MoveSlidingDir * DegToRad
            : -1f;
        ReverseSpeedPct[slot] = Math.Clamp(def.Movement.ReverseSpeedPercentage, 0f, 1.5f);

        UnitFlags extraMove = UnitFlags.None;
        if (def.Movement.MoveSlidingMode) extraMove |= UnitFlags.MoveSlidingMode;
        if (def.Movement.MoveIgnoringBody) extraMove |= UnitFlags.MoveIgnoringBody;
        if (def.Movement.MoveSlidingDir >= 0f) extraMove |= UnitFlags.HasCustomSlidingDir;
        Flags[slot] |= extraMove;
    }
}
