using System;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

/// <summary>
/// Runtime kinematics state per leg or arm (1:1 port of custom.b.i).
/// Coordinates RelX/RelY are relative to the owning unit center in world pixels.
/// </summary>
public struct LimbRuntimeState
{
    public float RelX;
    public float RelY;
    public float Height;
    public float WarmUpTicks;
    public float DirDeg;
    public float SpinDeg;
    public float AnimOffsetX;
    public float AnimOffsetY;
    public float AnimOffsetDir;
    public float AnimOffsetHeight;
    public float AnimAlpha;
    public bool Stepping;
    public bool Attached;
    public bool Initialized;
}

public sealed class UnitKinematicsRuntime
{
    public uint Gen;
    public ushort TypeId;
    public float LastPosX;
    public float LastPosY;
    public float LastHeadingDeg;
    public string ActiveAnimName = "";
    public float AnimTimeSec;
    public float BodyScale = 1f;
    public float BodyFrameOverride = -1f;
    public LimbRuntimeState[] Legs = Array.Empty<LimbRuntimeState>();
    public LimbRuntimeState[] Arms = Array.Empty<LimbRuntimeState>();
}

public static class SpriteAnimationEval
{
    public readonly record struct FrameAndScale(int FrameIndex, float Scale);

    public static FrameAndScale Evaluate(
        GraphicsAnimationDef? gfxAnim,
        float timeAlive,
        float lastAttackTime,
        float speedSq,
        bool isBuilding,
        int totalFrames,
        float bodyFrameOverride = -1f,
        float bodyScaleOverride = 1f)
    {
        float scale = bodyScaleOverride;
        if (totalFrames <= 1 && (gfxAnim == null || (!gfxAnim.HasIdle && !gfxAnim.HasAttack && !gfxAnim.HasMoving)))
            return new FrameAndScale(0, scale);

        if (bodyFrameOverride >= 0f)
        {
            int forced = Math.Clamp((int)MathF.Round(bodyFrameOverride), 0, Math.Max(0, totalFrames - 1));
            return new FrameAndScale(forced, scale);
        }

        if (gfxAnim != null)
        {
            if (gfxAnim.HasAttack && lastAttackTime >= 0f)
            {
                int count = gfxAnim.AttackEnd - gfxAnim.AttackStart + 1;
                float durSec = Math.Max(0.05f, (count * gfxAnim.AttackSpeed) / 60f);
                float elapsed = timeAlive - lastAttackTime;
                if (elapsed >= 0f && elapsed <= durSec)
                {
                    float norm = elapsed / durSec;
                    int f = SampleRange(gfxAnim.AttackStart, gfxAnim.AttackEnd, norm, gfxAnim.AttackPingPong);
                    float sc = gfxAnim.AttackScaleStart + (gfxAnim.AttackScaleEnd - gfxAnim.AttackScaleStart) * norm;
                    return new FrameAndScale(Math.Clamp(f, 0, Math.Max(0, totalFrames - 1)), scale * sc);
                }
            }

            if (speedSq > 4f && gfxAnim.HasMoving)
            {
                int count = gfxAnim.MovingEnd - gfxAnim.MovingStart + 1;
                float durSec = Math.Max(0.05f, (count * gfxAnim.MovingSpeed) / 60f);
                float norm = (timeAlive % durSec) / durSec;
                int f = SampleRange(gfxAnim.MovingStart, gfxAnim.MovingEnd, norm, gfxAnim.MovingPingPong);
                return new FrameAndScale(Math.Clamp(f, 0, Math.Max(0, totalFrames - 1)), scale);
            }

            if (gfxAnim.HasIdle)
            {
                int count = gfxAnim.IdleEnd - gfxAnim.IdleStart + 1;
                float durSec = Math.Max(0.05f, (count * gfxAnim.IdleSpeed) / 60f);
                float norm = (timeAlive % durSec) / durSec;
                int f = SampleRange(gfxAnim.IdleStart, gfxAnim.IdleEnd, norm, gfxAnim.IdlePingPong);
                float pingT = gfxAnim.IdlePingPong ? (norm <= 0.5f ? norm * 2f : (1f - norm) * 2f) : norm;
                float sc = gfxAnim.IdleScaleStart + (gfxAnim.IdleScaleEnd - gfxAnim.IdleScaleStart) * pingT;
                return new FrameAndScale(Math.Clamp(f, 0, Math.Max(0, totalFrames - 1)), scale * sc);
            }
        }

        if (totalFrames <= 1)
            return new FrameAndScale(0, scale);

        int fallback = isBuilding
            ? ((int)(timeAlive * 6f)) % totalFrames
            : (speedSq > 4f ? ((int)(timeAlive * 10f)) % totalFrames : 0);
        return new FrameAndScale(fallback, scale);
    }

    private static int SampleRange(int start, int end, float norm01, bool pingPong)
    {
        int count = end - start + 1;
        if (count <= 1) return start;
        float t = Math.Clamp(norm01, 0f, 0.9999f);
        if (!pingPong)
            return start + Math.Min(count - 1, (int)(t * count));
        int span = Math.Max(1, count * 2 - 2);
        int idx = (int)(t * span);
        if (idx >= count) idx = span - idx;
        return Math.Clamp(start + idx, start, end);
    }
}
