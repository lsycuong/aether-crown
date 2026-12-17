using System;
using System.Collections.Generic;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

/// <summary>
/// Deterministic sparse kinematics & keyframe animation solver (1:1 custom.b.h + custom.c).
/// Only tracks units whose RwUnitDef has Legs, Arms, or [animation_*] sections;
/// zero-cost O(1) exit when no tracked units exist (preserves 50k tank tick budget).
/// </summary>
public sealed class UnitKinematicsSolver
{
    private const float RadToDeg = 180f / MathF.PI;
    private const float DegToRad = MathF.PI / 180f;

    private readonly UnitKinematicsRuntime?[] _states = new UnitKinematicsRuntime?[UnitStore.Capacity];
    private readonly List<int> _activeSlots = new(256);

    public int TrackedCount => _activeSlots.Count;

    public void Reset()
    {
        for (int i = 0; i < _activeSlots.Count; i++)
            _states[_activeSlots[i]] = null;
        _activeSlots.Clear();
    }

    public UnitKinematicsRuntime? GetState(int slot)
        => (uint)slot < UnitStore.Capacity ? _states[slot] : null;

    public static bool NeedsKinematicsRuntime(RwUnitDef def)
        => def.Legs.Count > 0 || def.Arms.Count > 0 || def.Animations.Count > 0;

    public UnitKinematicsRuntime RegisterUnit(int slot, uint gen, RwUnitDef def, float posX, float posY, float headingRad)
    {
        var existing = _states[slot];
        if (existing != null && existing.Gen == gen && existing.TypeId == def.RuntimeTypeId)
            return existing;

        var rt = new UnitKinematicsRuntime
        {
            Gen = gen,
            TypeId = def.RuntimeTypeId,
            LastPosX = posX,
            LastPosY = posY,
            LastHeadingDeg = headingRad * RadToDeg,
            Legs = def.Legs.Count > 0 ? new LimbRuntimeState[def.Legs.Count] : Array.Empty<LimbRuntimeState>(),
            Arms = def.Arms.Count > 0 ? new LimbRuntimeState[def.Arms.Count] : Array.Empty<LimbRuntimeState>()
        };
        for (int i = 0; i < rt.Legs.Length; i++) rt.Legs[i].AnimAlpha = 1f;
        for (int i = 0; i < rt.Arms.Length; i++) rt.Arms[i].AnimAlpha = 1f;

        if (existing == null)
            _activeSlots.Add(slot);
        _states[slot] = rt;
        return rt;
    }

    private SimWorld? _stepWorld;
    private RwUnitRegistry? _stepRegistry;
    private float _stepDt;
    private float _stepDelta60;
    private Action<int>? _stepIndexAction;

    private void StepIndex(int idx)
    {
        SimWorld world = _stepWorld!; UnitStore store = world.Store; RwUnitRegistry registry = _stepRegistry!;
        float dt = _stepDt, delta60 = _stepDelta60;
        int s = _activeSlots[idx];
        UnitKinematicsRuntime? rt = _states[s];
        if (rt == null) return;
        RwUnitDef? def = registry.GetUnitById(store.TypeId[s]);
        if (def == null) return;
        if ((store.Flags[s] & UnitFlags.CarriedInTransport) != 0)
        {
            rt.LastPosX = store.PosX[s]; rt.LastPosY = store.PosY[s];
            rt.LastHeadingDeg = store.Heading[s] * RadToDeg;
            return;
        }
        StepAnimations(world, store, s, def, rt, dt);
        StepLimbArray(rt.Arms, def.Arms, isLegs: false, store, s, def, rt, delta60);
        StepLimbArray(rt.Legs, def.Legs, isLegs: true, store, s, def, rt, delta60);
        rt.LastPosX = store.PosX[s]; rt.LastPosY = store.PosY[s];
        rt.LastHeadingDeg = store.Heading[s] * RadToDeg;
    }

    public void Step(SimWorld world, RwUnitRegistry? registry, float dt)
    {
        if (_activeSlots.Count == 0 || registry == null || dt <= 0f) return;
        UnitStore store = world.Store;
        float delta60 = dt * 60f;
        for (int i = _activeSlots.Count - 1; i >= 0; i--)
        {
            int s = _activeSlots[i]; UnitKinematicsRuntime? rt = _states[s];
            if (rt == null || store.Gen[s] != rt.Gen || (store.Flags[s] & UnitFlags.Active) == 0)
            {
                _states[s] = null;
                int last = _activeSlots.Count - 1;
                if (i != last) _activeSlots[i] = _activeSlots[last];
                _activeSlots.RemoveAt(last);
            }
        }
        int n = _activeSlots.Count;
        _stepWorld = world; _stepRegistry = registry; _stepDt = dt; _stepDelta60 = delta60;
        if (n <= 128) { for (int i = 0; i < n; i++) StepIndex(i); }
        else { _stepIndexAction ??= StepIndex; System.Threading.Tasks.Parallel.For(0, n, _stepIndexAction); }
    }

    private static void StepAnimations(SimWorld world, UnitStore store, int s, RwUnitDef def, UnitKinematicsRuntime rt, float dt)
    {
        rt.BodyScale = 1f;
        rt.BodyFrameOverride = -1f;
        for (int k = 0; k < rt.Legs.Length; k++)
        {
            rt.Legs[k].AnimOffsetX = 0f;
            rt.Legs[k].AnimOffsetY = 0f;
            rt.Legs[k].AnimOffsetDir = 0f;
            rt.Legs[k].AnimOffsetHeight = 0f;
            rt.Legs[k].AnimAlpha = 1f;
        }
        for (int k = 0; k < rt.Arms.Length; k++)
        {
            rt.Arms[k].AnimOffsetX = 0f;
            rt.Arms[k].AnimOffsetY = 0f;
            rt.Arms[k].AnimOffsetDir = 0f;
            rt.Arms[k].AnimOffsetHeight = 0f;
            rt.Arms[k].AnimAlpha = 1f;
        }

        if (def.Animations.Count == 0) return;

        bool underConst = (store.Flags[s] & UnitFlags.UnderConstruction) != 0;
        float speedSq = store.VelX[s] * store.VelX[s] + store.VelY[s] * store.VelY[s];
        float timeSinceAtk = store.TimeAlive[s] - store.LastAttackTime[s];

        AnimationDef? chosen = null;
        float sampleTime = 0f;
        bool loop = true;

        foreach (AnimationDef cand in def.Animations.Values)
        {
            if (cand.OnActionsQueuedUnitPlayAt >= 0f && !underConst &&
                world.Economy.TryGetHeadQueueItem(s, out _, out float qProg) &&
                qProg >= cand.OnActionsQueuedUnitPlayAt)
            {
                float dur = MathF.Max(0.25f, cand.DurationSeconds);
                chosen = cand;
                sampleTime = Math.Clamp((qProg - cand.OnActionsQueuedUnitPlayAt) / MathF.Max(0.05f, 1f - cand.OnActionsQueuedUnitPlayAt), 0f, 1f) * dur;
                loop = false;
                break;
            }
        }

        if (chosen == null)
        {
            foreach (AnimationDef cand in def.Animations.Values)
            {
                if (underConst && HasAction(cand, "underconstruction")) { chosen = cand; break; }
            }
        }
        if (chosen == null && store.LastAttackTime[s] >= 0f)
        {
            foreach (AnimationDef cand in def.Animations.Values)
            {
                if (HasAction(cand, "attack") && timeSinceAtk >= 0f && timeSinceAtk <= MathF.Max(0.25f, cand.DurationSeconds))
                {
                    chosen = cand;
                    sampleTime = timeSinceAtk;
                    loop = false;
                    break;
                }
            }
        }
        if (chosen == null && speedSq > 4f)
        {
            foreach (AnimationDef cand in def.Animations.Values)
            {
                if (HasAction(cand, "moving")) { chosen = cand; break; }
            }
        }
        if (chosen == null)
        {
            foreach (AnimationDef cand in def.Animations.Values)
            {
                if (HasAction(cand, "idle") || HasAction(cand, "created")) { chosen = cand; break; }
            }
        }

        if (chosen == null)
        {
            rt.ActiveAnimName = "";
            rt.AnimTimeSec = 0f;
            return;
        }

        if (!string.Equals(rt.ActiveAnimName, chosen.Name, StringComparison.OrdinalIgnoreCase))
        {
            rt.ActiveAnimName = chosen.Name;
            rt.AnimTimeSec = 0f;
        }
        if (loop)
        {
            rt.AnimTimeSec += dt;
            float dur = MathF.Max(0.05f, chosen.DurationSeconds);
            float t = rt.AnimTimeSec % dur;
            if (chosen.PingPong)
            {
                float cycle = rt.AnimTimeSec % (dur * 2f);
                t = cycle <= dur ? cycle : (dur * 2f - cycle);
            }
            sampleTime = t;
        }
        else
        {
            rt.AnimTimeSec = sampleTime;
        }

        EvaluateTracks(chosen, sampleTime, rt);
    }

    private static bool HasAction(AnimationDef anim, string tag)
    {
        for (int i = 0; i < anim.OnActions.Count; i++)
            if (anim.OnActions[i] == tag) return true;
        return false;
    }

    private static void EvaluateTracks(AnimationDef anim, float sampleSec, UnitKinematicsRuntime rt)
    {
        for (int i = 0; i < anim.Tracks.Count; i++)
        {
            AnimationTrackDef tr = anim.Tracks[i];
            if (tr.Keyframes.Count == 0) continue;

            SampleTrack(tr.Keyframes, sampleSec, out float? x, out float? y, out float? dir, out float? height, out float? alpha, out float? scale, out float? frame);

            if (tr.TargetKind == AnimationTargetKind.Body)
            {
                if (scale.HasValue) rt.BodyScale = MathF.Max(0.1f, scale.Value);
                if (frame.HasValue) rt.BodyFrameOverride = frame.Value;
            }
            else if (tr.TargetKind == AnimationTargetKind.Leg && (uint)tr.TargetIndex < (uint)rt.Legs.Length)
            {
                ref var ls = ref rt.Legs[tr.TargetIndex];
                if (x.HasValue) ls.AnimOffsetX += x.Value;
                if (y.HasValue) ls.AnimOffsetY += y.Value;
                if (dir.HasValue) ls.AnimOffsetDir += dir.Value;
                if (height.HasValue) ls.AnimOffsetHeight += height.Value;
                if (alpha.HasValue) ls.AnimAlpha = Math.Clamp(alpha.Value, 0f, 1f);
            }
            else if (tr.TargetKind == AnimationTargetKind.Arm && (uint)tr.TargetIndex < (uint)rt.Arms.Length)
            {
                ref var ars = ref rt.Arms[tr.TargetIndex];
                if (x.HasValue) ars.AnimOffsetX += x.Value;
                if (y.HasValue) ars.AnimOffsetY += y.Value;
                if (dir.HasValue) ars.AnimOffsetDir += dir.Value;
                if (height.HasValue) ars.AnimOffsetHeight += height.Value;
                if (alpha.HasValue) ars.AnimAlpha = Math.Clamp(alpha.Value, 0f, 1f);
            }
        }
    }

    private static void SampleTrack(
        List<AnimationKeyframe> kfs,
        float t,
        out float? x, out float? y, out float? dir, out float? height, out float? alpha, out float? scale, out float? frame)
    {
        if (kfs.Count == 1 || t <= kfs[0].TimeSeconds)
        {
            var k = kfs[0];
            x = k.X; y = k.Y; dir = k.Dir; height = k.Height; alpha = k.Alpha; scale = k.Scale; frame = k.Frame;
            return;
        }
        int last = kfs.Count - 1;
        if (t >= kfs[last].TimeSeconds)
        {
            var k = kfs[last];
            x = k.X; y = k.Y; dir = k.Dir; height = k.Height; alpha = k.Alpha; scale = k.Scale; frame = k.Frame;
            return;
        }
        int idx = 0;
        while (idx + 1 < last && kfs[idx + 1].TimeSeconds < t) idx++;
        AnimationKeyframe a = kfs[idx], b = kfs[idx + 1];
        float span = MathF.Max(0.0001f, b.TimeSeconds - a.TimeSeconds);
        float f = (t - a.TimeSeconds) / span;
        x = LerpOpt(a.X, b.X, f);
        y = LerpOpt(a.Y, b.Y, f);
        dir = LerpOpt(a.Dir, b.Dir, f);
        height = LerpOpt(a.Height, b.Height, f);
        alpha = LerpOpt(a.Alpha, b.Alpha, f);
        scale = LerpOpt(a.Scale, b.Scale, f);
        frame = LerpOpt(a.Frame, b.Frame, f);
    }

    private static float? LerpOpt(float? a, float? b, float t)
        => a.HasValue && b.HasValue ? a.Value + (b.Value - a.Value) * t : (b ?? a);

    private static void StepLimbArray<T>(
        LimbRuntimeState[] states,
        IReadOnlyList<T> defs,
        bool isLegs,
        UnitStore store,
        int s,
        RwUnitDef def,
        UnitKinematicsRuntime rt,
        float delta60) where T : LimbDef
    {
        if (states.Length == 0) return;

        float scale = def.Graphics.ImageScale;
        float baseRad = isLegs && def.Graphics.Animation.LockLegRotationWithMainTurret
            ? store.TurretHeading[s]
            : store.Heading[s];
        float baseDeg = baseRad * RadToDeg;
        float cos = MathF.Cos(baseRad);
        float sin = MathF.Sin(baseRad);

        float bodyDx = store.PosX[s] - rt.LastPosX;
        float bodyDy = store.PosY[s] - rt.LastPosY;
        float dAngDeg = WrapDeg(baseDeg - rt.LastHeadingDeg);
        float dAngRad = dAngDeg * DegToRad;
        float dCos = MathF.Cos(dAngRad);
        float dSin = MathF.Sin(dAngRad);

        float unitVelX = store.VelX[s];
        float unitVelY = store.VelY[s];

        int movingCount = 0;
        float furthestSq = -1f;
        int furthestIdx = -1;

        for (int i = 0; i < states.Length; i++)
        {
            T limb = defs[i];
            ref LimbRuntimeState st = ref states[i];

            float idealLocalX = (limb.X + st.AnimOffsetX) * scale;
            float idealLocalY = (limb.Y + st.AnimOffsetY) * scale;
            float targetX = cos * idealLocalY - sin * idealLocalX;
            float targetY = sin * idealLocalY + cos * idealLocalX;

            if (!st.Initialized)
            {
                st.Initialized = true;
                st.RelX = targetX;
                st.RelY = targetY;
                st.Height = limb.TargetHeight;
                st.DirDeg = baseDeg + limb.EndDirOffset + st.AnimOffsetDir;
                st.Attached = true;
            }

            if (limb.SpinRate != 0f)
                st.SpinDeg = (st.SpinDeg + limb.SpinRate * delta60) % 360f;

            if (limb.LockMovement)
            {
                st.RelX = targetX;
                st.RelY = targetY;
                st.DirDeg = baseDeg + limb.EndDirOffset + st.AnimOffsetDir;
                st.Height = limb.TargetHeight + st.AnimOffsetHeight;
                st.Stepping = false;
                st.Attached = true;
                continue;
            }

            // World-anchored foot relative to moving body
            st.RelX -= bodyDx;
            st.RelY -= bodyDy;

            float leadX = targetX + (unitVelX * 0.22f) * limb.EstimatingPositionMultiplier;
            float leadY = targetY + (unitVelY * 0.22f) * limb.EstimatingPositionMultiplier;
            float ex = leadX - st.RelX;
            float ey = leadY - st.RelY;
            float distSq = ex * ex + ey * ey;

            if (limb.HardLimit > 0f)
            {
                float hard = limb.HardLimit * scale;
                if (distSq > hard * hard)
                {
                    float dist = MathF.Sqrt(distSq);
                    float inv = hard / dist;
                    st.RelX = leadX - ex * inv;
                    st.RelY = leadY - ey * inv;
                    distSq = hard * hard;
                    st.Stepping = true;
                }
            }

            if (st.Stepping) movingCount++;
            else if (distSq > furthestSq) { furthestSq = distSq; furthestIdx = i; }
            _ = dCos; _ = dSin;
        }

        // Trigger/advance step pass (1:1 custom.b.h)
        for (int i = 0; i < states.Length; i++)
        {
            T limb = defs[i];
            if (limb.LockMovement || limb.Hidden) continue;

            ref LimbRuntimeState st = ref states[i];
            float idealLocalX = (limb.X + st.AnimOffsetX) * scale;
            float idealLocalY = (limb.Y + st.AnimOffsetY) * scale;
            float leadX = (cos * idealLocalY - sin * idealLocalX) + (unitVelX * 0.22f) * limb.EstimatingPositionMultiplier;
            float leadY = (sin * idealLocalY + cos * idealLocalX) + (unitVelY * 0.22f) * limb.EstimatingPositionMultiplier;

            float dx = leadX - st.RelX;
            float dy = leadY - st.RelY;
            float distSq = dx * dx + dy * dy;

            float baseH = limb.TargetHeight + st.AnimOffsetHeight;
            float liftH = baseH + limb.LiftingHeightOffset;

            if (!st.Stepping && st.Height <= baseH + 0.1f && movingCount < limb.HoldDisMinMaxMovingLegs &&
                (!limb.HoldMoveOnlyIfFurthest || i == furthestIdx))
            {
                bool neighbourStepping = false;
                if (limb.HoldDisMinCheckNeighbours)
                {
                    for (int n = 0; n < states.Length; n++)
                    {
                        if (n == i || !states[n].Stepping) continue;
                        if (!limb.FavourOppositeSideNeighbours || MathF.Sign(defs[n].AttachX) != MathF.Sign(limb.AttachX))
                        {
                            neighbourStepping = true;
                            break;
                        }
                    }
                }

                float thresh = (neighbourStepping ? limb.HoldDisMax : limb.HoldDisMin) * scale;
                float dirDiff = MathF.Abs(WrapDeg((baseDeg + limb.EndDirOffset) - st.DirDeg));
                if (distSq > thresh * thresh || (limb.ResetAngle > 0f && dirDiff > limb.ResetAngle))
                {
                    st.Stepping = true;
                    st.WarmUpTicks = 0f;
                    movingCount++;
                }
            }

            if (st.Stepping)
            {
                st.WarmUpTicks += delta60;
                if (st.WarmUpTicks >= limb.MoveWarmUpTicks)
                {
                    st.Height = MathF.Min(liftH, st.Height + limb.HeightSpeed * delta60);
                    float stepLen = MathF.Max(0.1f, limb.MoveSpeed * scale * delta60);
                    float dist = MathF.Sqrt(distSq);
                    if (dist <= stepLen)
                    {
                        st.RelX = leadX;
                        st.RelY = leadY;
                        st.Stepping = false;
                    }
                    else
                    {
                        float inv = stepLen / dist;
                        st.RelX += dx * inv;
                        st.RelY += dy * inv;
                    }

                    float targetDir = baseDeg + limb.EndDirOffset + st.AnimOffsetDir;
                    float angDiff = WrapDeg(targetDir - st.DirDeg);
                    float angStep = limb.RotateSpeed * delta60;
                    st.DirDeg = MathF.Abs(angDiff) <= angStep ? targetDir : WrapDeg(st.DirDeg + MathF.Sign(angDiff) * angStep);
                    st.Attached = false;
                }
            }
            else
            {
                if (st.Height > baseH)
                    st.Height = MathF.Max(baseH, st.Height - limb.HeightSpeed * delta60);
                if (st.Height <= baseH + 0.05f)
                    st.Attached = true;
            }
        }
    }

    private static float WrapDeg(float deg)
    {
        while (deg > 180f) deg -= 360f;
        while (deg < -180f) deg += 360f;
        return deg;
    }
}
