using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Actors;

/// <summary>
/// 1:1 zero-allocation motion, virtual-Z jump/knockup physics, 20Hz animation FSM,
/// Mount gallop cadence, Pet follower logic, and collision slide helpers.
/// </summary>
public static partial class ActorMotionSystem
{
    public const float DefaultBaseWalkSpeedPxPerSec = 80f; // 1:1 char.js speed=4 px/tick @ 20Hz; strictly slower than mounts (120..180 px/s)
    public const float DefaultAnimFps = 20f;
    public const float AnimStepSec = 0.05f;
    public const float MountSpeedBonusPxPerLevel = 20f;
    public const float DefaultMountStepSec = 0.15f;
    public const float PetAnimFps = 12f;
    public const float PetAnimStepSec = 1f / 12f;
    public const float CollisionHalfWidth = 8f;
    public const float CollisionHalfHeight = 6f;
    public const int DefaultTileSize = 24;
    public const int AuraFrameCount = 10;
    public const float HitFlashDurationSec = 0.30f;

    public static readonly int[] DefaultStandFrames = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1 };
    public static readonly int[] DefaultRunFramesWalk = { 2, 2, 2, 0, 0, 3, 3, 3, 0, 0 };
    public static readonly int[] DefaultRunFramesRide = { 2, 2, 2, 0, 0, 0, 3, 3, 3, 0, 0, 0 };
    public static readonly int[] DefaultLightFrames = { 0, 1, 2, 3, 2, 1 };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte DirectionFromDelta(float dx, float dy, byte fallbackDirection = 0)
    {
        if (dx == 0f && dy == 0f) return fallbackDirection;
        if (MathF.Abs(dx) >= MathF.Abs(dy))
            return dx >= 0f ? (byte)CharacterDirection.Right : (byte)CharacterDirection.Left;
        return dy >= 0f ? (byte)CharacterDirection.Down : (byte)CharacterDirection.Up;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NormalizeDirectionDelta(float dx, float dy, out float nx, out float ny)
    {
        float dSq = dx * dx + dy * dy;
        if (dSq > 1e-8f)
        {
            float inv = 1f / MathF.Sqrt(dSq);
            nx = dx * inv;
            ny = dy * inv;
            return;
        }
        nx = 0f;
        ny = 0f;
    }

    /// <summary>
    /// Normalized walk speed carries 0 distance catchup boost so unmounted actors always move at
    /// 80 px/s regardless of distance or diagonal angle, keeping mounts (120..180 px/s) distinctly faster.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ComputeDistanceSpeedBoostPxPerSec(float absDx, float absDy)
    {
        _ = absDx;
        _ = absDy;
        return 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ClampWeaponIdleFrame(byte charFrame) => charFrame == 1 ? (byte)1 : (byte)0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort GetDefaultAttackTickCount(byte classId) => classId switch
    {
        (byte)ClassId.KiemKhach => 8,
        (byte)ClassId.ChienBinh => 16,
        (byte)ClassId.PhapSu => 8,
        (byte)ClassId.DauSi => 20,
        (byte)ClassId.CungThu => 8,
        _ => 8
    };

    public static void ResolveMountMeta(
        RealmMasterCatalog? catalog,
        in ActorProfileData actor,
        out bool isMounted,
        out bool isFlying,
        out int frameCount,
        out int speedBonusLevel)
    {
        if (actor.MountKind == (byte)MountCategory.None || actor.MountIndex < 0)
        {
            isMounted = false;
            isFlying = false;
            frameCount = 1;
            speedBonusLevel = 0;
            return;
        }

        isMounted = true;
        if (actor.MountKind == (byte)MountCategory.Dragon)
        {
            speedBonusLevel = 5;
            isFlying = true;
            frameCount = 8;
            return;
        }

        if (actor.MountKind == (byte)MountCategory.ThanThu)
        {
            ThanThuDef? tt = catalog?.GetThanThu(actor.MountIndex);
            speedBonusLevel = 5;
            isFlying = false;
            int seqLen = tt?.Sequence?.Length ?? 0;
            frameCount = seqLen > 0 ? seqLen : Math.Max(1, tt?.Frames?.Count ?? 4);
            return;
        }

        MountDef? m = catalog?.GetMount(actor.MountIndex);
        speedBonusLevel = m?.SpeedBonus ?? 2;
        isFlying = m?.IsFlying ?? false;
        frameCount = Math.Max(1, m?.FrameCount ?? 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ResolveActorMoveSpeedPxPerSec(
        RealmMasterCatalog? catalog,
        in ActorProfileData actor,
        float absDxToTarget,
        float absDyToTarget,
        out bool isMountedFlying)
    {
        _ = absDxToTarget;
        _ = absDyToTarget;
        ResolveMountMeta(catalog, in actor, out _, out isMountedFlying, out _, out int speedBonusLevel);
        return DefaultBaseWalkSpeedPxPerSec + speedBonusLevel * MountSpeedBonusPxPerLevel;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void TriggerKnockUp(ref ActorMotionState m, bool doubleJump = false)
    {
        if (m.AnimState == (byte)CharacterAnimState.Dead) return;
        if (m.IsJumpingOrAir != 2)
        {
            m.JumpVz = doubleJump ? -6f : -4f;
            m.JumpZ = doubleJump ? -5f : -3f;
            m.IsJumpingOrAir = 1;
        }
        m.HitFlashSec = HitFlashDurationSec;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void TriggerActiveJump(ref ActorMotionState m, bool doubleJump = true)
    {
        if (m.AnimState == (byte)CharacterAnimState.Dead) return;
        if (m.IsJumpingOrAir == 0)
        {
            m.JumpVz = doubleJump ? -6f : -4f;
            m.JumpZ = doubleJump ? -5f : -3f;
            m.IsJumpingOrAir = 1;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetAirborneSuspension(ref ActorMotionState m, float knockZ, bool suspended)
    {
        if (m.AnimState == (byte)CharacterAnimState.Dead)
        {
            m.IsJumpingOrAir = 0;
            m.JumpZ = 0f;
            m.JumpVz = 0f;
            return;
        }

        if (suspended)
        {
            m.IsJumpingOrAir = 2;
            m.JumpZ = MathF.Min(0f, knockZ);
            m.JumpVz = 0f;
        }
        else if (m.IsJumpingOrAir == 2)
        {
            m.IsJumpingOrAir = m.JumpZ < 0f ? (byte)1 : (byte)0;
            if (m.JumpZ >= 0f)
            {
                m.JumpZ = 0f;
                m.JumpVz = 0f;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void StepJumpAndHitFlash(ref ActorMotionState m, float dt)
    {
        if (m.HitFlashSec > 0f)
            m.HitFlashSec = MathF.Max(0f, m.HitFlashSec - dt);
        if (m.JumpCooldownSec > 0f)
            m.JumpCooldownSec = MathF.Max(0f, m.JumpCooldownSec - dt);
        if (m.AttackCooldownSec > 0f)
            m.AttackCooldownSec = MathF.Max(0f, m.AttackCooldownSec - dt);

        if (m.IsJumpingOrAir != 2 && (m.JumpZ < 0f || m.JumpVz != 0f))
        {
            float tickFrac = dt / AnimStepSec;
            m.JumpZ += m.JumpVz * tickFrac;
            m.JumpVz += 2f * tickFrac;
            if (m.JumpZ >= 0f)
            {
                m.JumpZ = 0f;
                m.JumpVz = 0f;
                m.IsJumpingOrAir = 0;
            }
        }
    }

    public static void Die(ref ActorMotionState m)
    {
        m.AnimState = (byte)CharacterAnimState.Dead;
        m.CharFrame = 0;
        m.WeaponFrame = 0;
        m.AttackTickIndex = 0;
        m.WasMoving = 0;
        m.IsJumpingOrAir = 0;
        m.JumpZ = 0f;
        m.JumpVz = 0f;
    }

    public static void Revive(ref ActorMotionState m, in ActorProfileData actor, RealmMasterCatalog? catalog)
    {
        ResolveMountMeta(catalog, in actor, out bool isMounted, out _, out _, out _);
        m.AnimState = isMounted ? (byte)CharacterAnimState.Ride : (byte)CharacterAnimState.Idle;
        m.AttackTickIndex = 0;
        m.CharFrame = 0;
        m.WeaponFrame = 0;
        m.IsJumpingOrAir = 0;
        m.JumpZ = 0f;
        m.JumpVz = 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static CharacterClassDef? ResolveClassDef(RealmMasterCatalog? catalog, byte classId)
    {
        if (catalog?.ClassesById == null) return null;
        int idx = classId <= (byte)ClassId.CungThu ? classId : 0;
        return (uint)idx < (uint)catalog.ClassesById.Length ? catalog.ClassesById[idx] : null;
    }

    public static void StartAttack(
        ref ActorMotionState m,
        in ActorProfileData actor,
        RealmMasterCatalog? catalog,
        byte splashType = 0,
        ushort? overrideAttackTicks = null)
    {
        if (m.AnimState == (byte)CharacterAnimState.Dead) return;
        CharacterClassDef? cls = ResolveClassDef(catalog, actor.ClassId);
        ushort totalTicks = overrideAttackTicks ??
            (ushort)(cls != null && cls.AttackTickCount > 0
                ? cls.AttackTickCount
                : GetDefaultAttackTickCount(actor.ClassId));
        m.AnimState = (byte)CharacterAnimState.Attack;
        m.AttackTickIndex = 0;
        m.ActiveAttackTickCount = Math.Max((ushort)1, totalTicks);
        m.ActiveSplashType = splashType;
        m.WasMoving = 0;
        m.AnimStepAccum = 0f;
        ComputeAttackFrames(cls, actor.ClassId, 0, m.ActiveAttackTickCount, out int cf, out int wf);
        m.CharFrame = (byte)cf;
        m.WeaponFrame = (byte)wf;
    }

    public static void ComputeAttackFrames(
        CharacterClassDef? cls,
        byte classId,
        int tickIndex,
        int totalTicks,
        out int charFrame,
        out int weaponFrame)
    {
        if (cls != null && cls.AttackTickCount == totalTicks && cls.AttackSteps != null && cls.AttackSteps.Count > 0)
        {
            var steps = cls.AttackSteps;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Tick == tickIndex)
                {
                    charFrame = steps[i].CharFrame;
                    weaponFrame = steps[i].WeaponFrame;
                    return;
                }
            }
        }

        if (totalTicks == 18)
        {
            if (tickIndex >= 6) { charFrame = 5; weaponFrame = 7; }
            else if (tickIndex >= 4) { charFrame = 5; weaponFrame = 6; }
            else if (tickIndex >= 2) { charFrame = 4; weaponFrame = 5; }
            else { charFrame = 4; weaponFrame = 4; }
            return;
        }
        if (totalTicks == 16)
        {
            if (tickIndex >= 14) { charFrame = 5; weaponFrame = 7; }
            else if (tickIndex >= 12) { charFrame = 5; weaponFrame = 6; }
            else if (tickIndex >= 10) { charFrame = 4; weaponFrame = 5; }
            else { charFrame = 4; weaponFrame = 4; }
            return;
        }
        if (totalTicks == 15)
        {
            if (classId == (byte)ClassId.DauSi)
            {
                if (tickIndex >= 11) { charFrame = 5; weaponFrame = 7; }
                else if (tickIndex >= 9) { charFrame = 5; weaponFrame = 6; }
                else if (tickIndex >= 7) { charFrame = 4; weaponFrame = 5; }
                else { charFrame = 4; weaponFrame = 4; }
                return;
            }
            if (tickIndex >= 13) { charFrame = 5; weaponFrame = 7; }
            else if (tickIndex >= 11) { charFrame = 5; weaponFrame = 6; }
            else if (tickIndex >= 9) { charFrame = 4; weaponFrame = 5; }
            else { charFrame = 4; weaponFrame = 4; }
            return;
        }
        if (totalTicks >= 20)
        {
            if (tickIndex >= 16) { charFrame = 5; weaponFrame = 7; }
            else if (tickIndex >= 14) { charFrame = 5; weaponFrame = 6; }
            else if (tickIndex >= 12) { charFrame = 4; weaponFrame = 5; }
            else { charFrame = 4; weaponFrame = 4; }
            return;
        }

        // Standard 8-tick profile (KiemKhach / PhapSu / CungThu)
        if (tickIndex >= 6) { charFrame = 5; weaponFrame = 7; }
        else if (tickIndex >= 4) { charFrame = 5; weaponFrame = 6; }
        else if (tickIndex >= 2) { charFrame = 4; weaponFrame = 5; }
        else { charFrame = 4; weaponFrame = 4; }
    }

    public static void AdvanceAnimationAndMount(
        ref ActorMotionState m,
        in ActorProfileData actor,
        RealmMasterCatalog? catalog,
        bool isMoving,
        float dt)
    {
        if (m.AnimState == (byte)CharacterAnimState.Dead)
        {
            m.CharFrame = 0;
            m.WeaponFrame = 0;
            return;
        }

        ClassesConfig? cfg = catalog?.ClassesConfig;
        int[] standFrames = cfg?.StandFrames is { Length: > 0 } ? cfg.StandFrames : DefaultStandFrames;
        int[] runWalk = cfg?.RunFramesWalk is { Length: > 0 } ? cfg.RunFramesWalk : DefaultRunFramesWalk;
        int[] lightFrames = cfg?.LightFrames is { Length: > 0 } ? cfg.LightFrames : DefaultLightFrames;
        CharacterClassDef? cls = ResolveClassDef(catalog, actor.ClassId);

        ResolveMountMeta(catalog, in actor, out bool isMounted, out bool isFlying, out int mountFrameCount, out _);

        // Immediate Walk / Ride response on the very first tick of movement
        if (m.AnimState != (byte)CharacterAnimState.Attack)
        {
            if (isMounted)
            {
                m.AnimState = (byte)CharacterAnimState.Ride;
                m.CharFrame = 0;
                m.WeaponFrame = 0;
            }
            else if (isMoving)
            {
                if (m.WasMoving == 0)
                {
                    m.AnimState = (byte)CharacterAnimState.Walk;
                    m.AnimTickIndex = 0;
                    m.AnimStepAccum = 0f;
                    m.CharFrame = (byte)runWalk[0];
                    m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
                }
            }
            else if (m.AnimState == (byte)CharacterAnimState.Walk || m.WasMoving != 0)
            {
                m.AnimState = (byte)CharacterAnimState.Idle;
                m.CharFrame = (byte)standFrames[m.AnimTickIndex % standFrames.Length];
                m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
            }
        }

        // Mount gallop cadence (0.15s per frame; flying mounts flap continuously while idle)
        if (!isMounted)
        {
            m.MountFrameIndex = 0;
            m.MountStepAccum = 0f;
            m.WasMoving = isMoving ? (byte)1 : (byte)0;
        }
        else if (!isMoving && !isFlying)
        {
            m.MountFrameIndex = 0;
            m.MountStepAccum = 0f;
            m.WasMoving = 0;
        }
        else if (isMoving && m.WasMoving == 0 && !isFlying && mountFrameCount > 1)
        {
            m.MountFrameIndex = 1;
            m.MountStepAccum = 0f;
            m.WasMoving = 1;
        }
        else
        {
            m.WasMoving = isMoving ? (byte)1 : (byte)0;
            m.MountStepAccum += dt;
            while (m.MountStepAccum >= DefaultMountStepSec)
            {
                m.MountStepAccum -= DefaultMountStepSec;
                m.MountFrameIndex = (byte)((m.MountFrameIndex + 1) % mountFrameCount);
            }
        }

        // Fixed 20Hz animation FSM step (independent of 30Hz simulation tick rate)
        m.AnimStepAccum += dt;
        while (m.AnimStepAccum >= AnimStepSec)
        {
            m.AnimStepAccum -= AnimStepSec;
            m.AnimTickIndex++;
            m.LightTick++;
            if ((m.LightTick & 1) == 0)
            {
                m.LightFrameIndex = (byte)((m.LightFrameIndex + 1) % lightFrames.Length);
                m.AuraFrameIndex = (byte)((m.AuraFrameIndex + 1) % AuraFrameCount);
            }

            if (m.AnimState == (byte)CharacterAnimState.Attack)
            {
                int total = m.ActiveAttackTickCount > 0
                    ? m.ActiveAttackTickCount
                    : GetDefaultAttackTickCount(actor.ClassId);
                ComputeAttackFrames(cls, actor.ClassId, m.AttackTickIndex, total, out int cf, out int wf);
                m.CharFrame = (byte)cf;
                m.WeaponFrame = (byte)wf;
                m.AttackTickIndex++;
                if (m.AttackTickIndex >= total)
                {
                    m.AttackTickIndex = 0;
                    if (isMounted)
                    {
                        m.AnimState = (byte)CharacterAnimState.Ride;
                        m.CharFrame = 0;
                        m.WeaponFrame = 0;
                    }
                    else if (isMoving)
                    {
                        m.AnimState = (byte)CharacterAnimState.Walk;
                        m.CharFrame = (byte)runWalk[m.AnimTickIndex % runWalk.Length];
                        m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
                    }
                    else
                    {
                        m.AnimState = (byte)CharacterAnimState.Idle;
                        m.CharFrame = (byte)standFrames[m.AnimTickIndex % standFrames.Length];
                        m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
                    }
                }
            }
            else if (isMounted)
            {
                m.AnimState = (byte)CharacterAnimState.Ride;
                m.CharFrame = 0;
                m.WeaponFrame = 0;
            }
            else if (isMoving)
            {
                m.AnimState = (byte)CharacterAnimState.Walk;
                m.CharFrame = (byte)runWalk[m.AnimTickIndex % runWalk.Length];
                m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
            }
            else
            {
                m.AnimState = (byte)CharacterAnimState.Idle;
                m.CharFrame = (byte)standFrames[m.AnimTickIndex % standFrames.Length];
                m.WeaponFrame = ClampWeaponIdleFrame(m.CharFrame);
            }
        }
    }
}
