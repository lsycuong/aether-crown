using System;

namespace AetherCrown.Rendering.Rig;

public struct RigChannelState
{
    public byte Initialized;
    public RigAnimState CurState;
    public RigAnimState PrevState;
    public float CrossFade01;
    public float WheelAngleRad;
    public float PrevX;
    public float PrevY;
    public float LagX;
    public float LagY;
    public float ActionTimerSec;
    public float ActionDurationSec;
    public float HurtTimerSec;
    public float LastHp;
    public float LastAttackTime;
}

public struct RigDeathGhostSlot
{
    public byte Active;
    public RigArchetypeKind Archetype;
    public byte Dir5;
    public byte FlipX;
    public byte CitizenJobId;
    public float PosX;
    public float PosY;
    public float BaseSizePx;
    public float ElapsedSec;
    public float DurationSec;
    public float TintR;
    public float TintG;
    public float TintB;
    public uint SeedSalt;
    public int BaseHullSlot; // Optional hull cell for UnitStore buildings
}

/// <summary>
/// Fixed-capacity 0-alloc per-entity animation state tracker:
/// handles smooth 60-144 FPS Cross-Fade between states, wheel angle integration from velocity,
/// damped secondary motion (cloak/hair inertia), hurt flash decay, and Death/Collapse ghosts.
/// </summary>
public sealed class RigRuntimeTracker
{
    public const int MaxDeathGhosts = 64;
    public const float DefaultCrossFadeSec = 0.14f;

    public readonly RigChannelState[] Channels;
    public readonly RigDeathGhostSlot[] DeathGhosts = new RigDeathGhostSlot[MaxDeathGhosts];
    private int _nextGhostWrite;

    public float ClockSec { get; private set; }

    public RigRuntimeTracker(int capacity)
    {
        Channels = new RigChannelState[capacity];
    }

    public void AdvanceClock(float renderDeltaSec)
    {
        if (renderDeltaSec <= 0f) return;
        float dt = MathF.Min(renderDeltaSec, 0.10f);
        ClockSec += dt;

        for (int i = 0; i < MaxDeathGhosts; i++)
        {
            if (DeathGhosts[i].Active == 0) continue;
            DeathGhosts[i].ElapsedSec += dt;
            if (DeathGhosts[i].ElapsedSec >= DeathGhosts[i].DurationSec)
                DeathGhosts[i].Active = 0;
        }
    }

    public void UpdateChannel(
        int slot,
        float renderDeltaSec,
        float posX,
        float posY,
        float hp,
        float lastAttackTime,
        bool attackTriggered,
        RigAnimState desiredState,
        float wheelRadiusPx,
        float actionDurationSec,
        out RigAnimState outPrevState,
        out float outCrossFade01,
        out float outActionPhase01,
        out float outHurtFlash01,
        out float outWheelAngle,
        out float outLagX,
        out float outLagY)
    {
        float dt = Math.Clamp(renderDeltaSec, 0f, 0.10f);
        ref var ch = ref Channels[slot];
        if (ch.Initialized == 0)
        {
            ch.Initialized = 1;
            ch.CurState = desiredState;
            ch.PrevState = desiredState;
            ch.CrossFade01 = 1f;
            ch.PrevX = posX;
            ch.PrevY = posY;
            ch.LastHp = hp;
            ch.LastAttackTime = lastAttackTime;
            ch.ActionDurationSec = actionDurationSec > 0.05f ? actionDurationSec : 0.42f;
        }

        // Detect damage -> trigger Hurt impulse
        if (hp < ch.LastHp - 0.25f)
            ch.HurtTimerSec = 0.20f;
        ch.LastHp = hp;

        if (ch.HurtTimerSec > 0f)
            ch.HurtTimerSec = MathF.Max(0f, ch.HurtTimerSec - dt);

        // Detect new attack/fire -> restart Anticipation -> Strike -> Follow-Through curve
        if (attackTriggered || (lastAttackTime > ch.LastAttackTime + 0.02f))
        {
            ch.LastAttackTime = lastAttackTime;
            ch.ActionTimerSec = 0.001f;
            ch.ActionDurationSec = actionDurationSec > 0.05f ? actionDurationSec : 0.42f;
        }

        if (ch.ActionTimerSec > 0f)
        {
            ch.ActionTimerSec += dt;
            if (ch.ActionTimerSec >= ch.ActionDurationSec)
                ch.ActionTimerSec = 0f;
        }

        // Smooth wheel rotation proportional to actual displacement
        float dx = posX - ch.PrevX;
        float dy = posY - ch.PrevY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (wheelRadiusPx > 0.5f && dist > 0.01f)
            ch.WheelAngleRad = (ch.WheelAngleRad + dist / wheelRadiusPx) % MathF.Tau;
        ch.PrevX = posX;
        ch.PrevY = posY;

        // Damped secondary motion inertia for cloak / hair
        float targetLagX = dt > 1e-4f ? Math.Clamp(-dx / (dt * 60f), -2.5f, 2.5f) : 0f;
        float targetLagY = dt > 1e-4f ? Math.Clamp(-dy / (dt * 60f), -2.5f, 2.5f) : 0f;
        float damp = Math.Clamp(dt * 10f, 0f, 1f);
        ch.LagX += (targetLagX - ch.LagX) * damp;
        ch.LagY += (targetLagY - ch.LagY) * damp;

        // Override desired state when Hurt or AttackWorkFire curve active
        RigAnimState effective = desiredState;
        if (ch.HurtTimerSec > 0.05f && desiredState != RigAnimState.DeathCollapse)
            effective = RigAnimState.Hurt;
        else if (ch.ActionTimerSec > 0f && desiredState != RigAnimState.DeathCollapse && desiredState != RigAnimState.SkillTelegraph && desiredState != RigAnimState.Staggered)
            effective = RigAnimState.AttackWorkFire;

        if (effective != ch.CurState)
        {
            ch.PrevState = ch.CurState;
            ch.CurState = effective;
            ch.CrossFade01 = 0f;
        }
        else if (ch.CrossFade01 < 1f)
        {
            ch.CrossFade01 = MathF.Min(1f, ch.CrossFade01 + dt / DefaultCrossFadeSec);
        }

        outPrevState = ch.PrevState;
        outCrossFade01 = ch.CrossFade01;
        outActionPhase01 = ch.ActionTimerSec > 0f && ch.ActionDurationSec > 0f
            ? Math.Clamp(ch.ActionTimerSec / ch.ActionDurationSec, 0f, 1f)
            : (desiredState == RigAnimState.AttackWorkFire ? ((ClockSec * 1.45f + (slot & 7) * 0.17f) % 1f) : 0f);
        outHurtFlash01 = ch.HurtTimerSec > 0f ? Math.Clamp(ch.HurtTimerSec / 0.20f, 0f, 1f) : 0f;
        outWheelAngle = ch.WheelAngleRad;
        outLagX = ch.LagX;
        outLagY = ch.LagY;
    }

    public void SpawnDeathGhost(
        RigArchetypeKind archetype,
        float x, float y, float sizePx,
        byte dir5, byte flipX, byte jobId,
        float r, float g, float b,
        uint seedSalt,
        int baseHullSlot = 0)
    {
        int idx = _nextGhostWrite;
        _nextGhostWrite = (_nextGhostWrite + 1) % MaxDeathGhosts;
        DeathGhosts[idx] = new RigDeathGhostSlot
        {
            Active = 1,
            Archetype = archetype,
            Dir5 = dir5,
            FlipX = flipX,
            CitizenJobId = jobId,
            PosX = x,
            PosY = y,
            BaseSizePx = sizePx,
            ElapsedSec = 0f,
            DurationSec = ProceduralBoneRigEvaluator.GetGroup(archetype) == RigGroupKind.Building ? 0.90f : 0.78f,
            TintR = r,
            TintG = g,
            TintB = b,
            SeedSalt = seedSalt,
            BaseHullSlot = baseHullSlot
        };
    }

    public void ResetAll()
    {
        Array.Clear(Channels);
        Array.Clear(DeathGhosts);
        _nextGhostWrite = 0;
        ClockSec = 0f;
    }
}
