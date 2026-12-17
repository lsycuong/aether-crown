using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Actors;

/// <summary>
/// Clean zero-allocation attack trigger hook so future skill and combat pipelines
/// can attach full skill execution when a unit or citizen enters the Attack state.
/// </summary>
public interface IActorAttackTrigger
{
    void OnUnitAttackTriggered(SimWorld world, int unitSlot, int targetSlot, byte splashType, int skillIndex);
    void OnCitizenAttackTriggered(SimWorld world, int citizenIdx, int targetUnitSlot, byte splashType, int skillIndex);
}

/// <summary>
/// Pure blittable value-type storing 1:1 20Hz animation FSM state, Mount gallop timing,
/// Jump/KnockUp virtual-Z arc physics, hit-flash timer, Pet follower state, and farm/hunt target slots.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ActorMotionState
{
    public byte AnimState;            // 0=Idle, 1=Walk, 2=Ride, 3=Attack, 4=Dead
    public byte Direction;            // 0=Down, 1=Up, 2=Left, 3=Right
    public byte CharFrame;            // 0..5
    public byte WeaponFrame;          // 0..7
    public byte MountFrameIndex;      // 0..N
    public byte LightFrameIndex;      // Index into LightFrames
    public byte AuraFrameIndex;       // 0..9
    public byte ActiveSplashType;     // Active slash/skill splash variant
    public byte WasMoving;            // Anti-slide flag for Mount/Walk start frame
    public byte IsJumpingOrAir;       // 0=Ground, 1=Active Jump/KnockUp arc, 2=Airborne suspension
    public byte PetDirection;         // 0=Down, 1=Up, 2=Left, 3=Right
    public byte PetMotionState;       // 0=Idle, 1=Follow, 2=Return
    public byte PetFrameIndex;        // 0..N
    public byte PetInitialized;       // 0=Uninitialized, 1=Initialized
    public byte HuntTargetKind;       // 0=None, 1=UnitStore enemy, 2=WorldZone camp
    public byte MotionFlags;          // Runtime bitflags (MotionFlagManualCombatTarget, MotionFlagManualHuntRoam)

    public const byte MotionFlagManualCombatTarget = 1 << 0;
    public const byte MotionFlagManualHuntRoam = 1 << 1;

    public ushort AnimTickIndex;
    public ushort AttackTickIndex;
    public ushort ActiveAttackTickCount; // 8 / 15 / 16 / 18 / 20
    public ushort LightTick;
    public ushort PetAnimTick;
    public ushort HuntSearchCooldown;    // Tick stagger to keep 512-citizen scans fast

    public short HuntTargetSlot;      // -1=None, else UnitStore slot or WorldZone index
    public short FarmTargetPropSlot;  // -1=None, else BuildingAndPropStore slot

    public float AnimStepAccum;       // 20Hz accumulator (0.05s)
    public float MountStepAccum;      // 0.15s Mount gallop accumulator
    public float JumpZ;               // <= 0 (negative elevates actor visually)
    public float JumpVz;              // Virtual-Z velocity (20Hz step units)
    public float JumpCooldownSec;     // Cooldown before next active jump
    public float HitFlashSec;         // 0.30s white hit flash @ 20Hz
    public float AttackCooldownSec;   // Cooldown between consecutive citizen/actor swings

    public float PetX;
    public float PetY;
    public float PrevPetX;
    public float PrevPetY;
    public float PetBobOffsetY;
    public float PetSineTime;
    public float PetAnimAccum;

    /// <summary>True on alternating 20Hz (0.05s) slices during the 0.30s hit-flash window.</summary>
    public readonly bool IsHitFlashing
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => HitFlashSec > 0f && (((int)MathF.Floor((HitFlashSec + 1e-6f) / 0.05f) % 2) == 0);
    }
}

/// <summary>
/// Zero-allocation SoA container for runtime motion, 20Hz animation FSM, mounts,
/// and pet follower state of all active <see cref="UnitStore"/> units and <see cref="VisualCitizenSlot"/> citizens.
/// </summary>
public sealed class ActorMotionStore
{
    public const int UnitCapacity = UnitStore.Capacity;
    public const int CitizenCapacity = ColonySimulationSystem.MaxVisualCitizens;
    public const int CitizenGridBuckets = 512;

    public readonly ActorMotionState[] UnitMotions = new ActorMotionState[UnitCapacity];
    public readonly ActorMotionState[] CitizenMotions = new ActorMotionState[CitizenCapacity];
    internal readonly float[] StepPrevVelX = new float[UnitCapacity];
    internal readonly float[] StepPrevVelY = new float[UnitCapacity];
    internal readonly OrderType[] StepPrevOrders = new OrderType[UnitCapacity];
    internal readonly float[] CitizenDetourX = new float[CitizenCapacity];
    internal readonly float[] CitizenDetourY = new float[CitizenCapacity];
    internal readonly float[] CitizenDetourTimer = new float[CitizenCapacity];
    internal readonly float[] CitizenStuckTimer = new float[CitizenCapacity];
    internal readonly float[] CitizenAvoidX = new float[CitizenCapacity];
    internal readonly float[] CitizenAvoidY = new float[CitizenCapacity];
    internal readonly sbyte[] CitizenFlankSide = new sbyte[CitizenCapacity];
    internal readonly short[] CitizenGridHead = new short[CitizenGridBuckets];
    internal readonly short[] CitizenGridNext = new short[CitizenCapacity];

    /// <summary>Optional external skill/attack callback invoked when an attack starts.</summary>
    public IActorAttackTrigger? AttackTrigger { get; set; }

    // Pre-bound zero-alloc parallel runner state per SimWorld instance
    internal SimWorld? StepWorld;
    internal int StepActiveCount;
    internal long StepTickNumber;
    internal float StepDt;
    internal float StepWorldW;
    internal float StepWorldH;
    internal int StepTileW;
    internal int StepTileH;
    internal float StepInvTileW;
    internal float StepInvTileH;
    internal float StepGridInvCell;
    internal int StepGridW;
    internal int StepGridH;
    internal FlowFieldCache? StepFlowCache;
    internal LocalAStar? StepLocalAStar;

    internal void SnapshotParallelReadState(UnitStore store)
    {
        int count = store.ActiveCount;
        int[] active = store.ActiveIndices;
        float[] vx = store.VelX;
        float[] vy = store.VelY;
        OrderType[] ord = store.Order;
        for (int i = 0; i < count; i++)
        {
            int s = active[i];
            StepPrevVelX[s] = vx[s];
            StepPrevVelY[s] = vy[s];
            StepPrevOrders[s] = ord[s];
        }
    }

    public void Clear()
    {
        Array.Clear(UnitMotions);
        Array.Clear(CitizenMotions);
        Array.Clear(CitizenDetourX);
        Array.Clear(CitizenDetourY);
        Array.Clear(CitizenDetourTimer);
        Array.Clear(CitizenStuckTimer);
        Array.Clear(CitizenAvoidX);
        Array.Clear(CitizenAvoidY);
        Array.Clear(CitizenFlankSide);
        Array.Fill(CitizenGridHead, (short)-1);
        Array.Fill(CitizenGridNext, (short)-1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearCitizenPathState(int citizenIdx)
    {
        if ((uint)citizenIdx >= CitizenCapacity) return;
        CitizenDetourX[citizenIdx] = 0f;
        CitizenDetourY[citizenIdx] = 0f;
        CitizenDetourTimer[citizenIdx] = 0f;
        CitizenStuckTimer[citizenIdx] = 0f;
        CitizenAvoidX[citizenIdx] = 0f;
        CitizenAvoidY[citizenIdx] = 0f;
        CitizenFlankSide[citizenIdx] = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearUnitSlot(int slot)
    {
        if ((uint)slot < UnitCapacity)
            UnitMotions[slot] = default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearCitizenSlot(int citizenIdx)
    {
        if ((uint)citizenIdx < CitizenCapacity)
        {
            CitizenMotions[citizenIdx] = default;
            ClearCitizenPathState(citizenIdx);
        }
    }
}
