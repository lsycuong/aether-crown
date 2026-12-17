using System;
using AetherCrown.RealmData;

namespace AetherCrown.SimCore.Combat;

public sealed partial class RealmProjectilePool
{
    private void StepBeams(double dtSeconds)
    {
        float fdt = (float)dtSeconds;
        for (int i = ActiveBeamCount - 1; i >= 0; i--)
        {
            ref RealmBeamRaySlot b = ref Beams[i];
            b.RemainingSec -= fdt;
            if (b.RemainingSec <= 0f)
            {
                ActiveBeamCount--;
                if (i < ActiveBeamCount)
                {
                    Beams[i] = Beams[ActiveBeamCount];
                    Array.Copy(BeamSegments, ActiveBeamCount * MaxSegmentsPerBeam, BeamSegments, i * MaxSegmentsPerBeam, Beams[i].SegmentCount);
                }
                continue;
            }

            b.RejaggedAccumSec += dtSeconds;
            if (b.RejaggedAccumSec >= TickIntervalSec * 2.0)
            {
                b.RejaggedAccumSec -= TickIntervalSec * 2.0;
                RebuildBeamSegments(i);
            }
        }
    }

    private unsafe void RebuildBeamSegments(int beamIdx)
    {
        ref RealmBeamRaySlot beam = ref Beams[beamIdx];
        int segBase = beamIdx * MaxSegmentsPerBeam;
        int segCount = 0;
        float curX = beam.OriginX;
        float curY = beam.OriginY;
        bool chained = beam.Chained != 0;

        for (int t = 0; t < beam.TargetCount; t++)
        {
            float tx = beam.TargetX[t];
            float ty = beam.TargetY[t];
            BuildJaggedLightningSegments(curX, curY, tx, ty, segBase, ref segCount);
            if (chained)
            {
                curX = tx;
                curY = ty;
            }
        }

        beam.SegmentCount = (short)segCount;
    }

    private void BuildJaggedLightningSegments(float x1, float y1, float x2, float y2, int segBase, ref int segCount)
    {
        float dx = x2 - x1;
        float dy = y2 - y1;
        float totalDist = MathF.Sqrt(dx * dx + dy * dy);
        int steps = Math.Clamp((int)(totalDist / 18f), 2, 10);

        float prevX = x1;
        float prevY = y1;
        for (int s = 1; s < steps; s++)
        {
            float t = s / (float)steps;
            float nx = x1 + dx * t + NextRange(-7, 8);
            float ny = y1 + dy * t + NextRange(-7, 8);
            if (segCount < MaxSegmentsPerBeam)
                BeamSegments[segBase + segCount++] = new RealmBeamSegment { X1 = prevX, Y1 = prevY, X2 = nx, Y2 = ny };
            if (NextRange(0, 3) == 0 && segCount < MaxSegmentsPerBeam)
            {
                BeamSegments[segBase + segCount++] = new RealmBeamSegment
                {
                    X1 = nx,
                    Y1 = ny,
                    X2 = nx + NextRange(-12, 13),
                    Y2 = ny + NextRange(4, 14)
                };
            }
            prevX = nx;
            prevY = ny;
        }
        if (segCount < MaxSegmentsPerBeam)
            BeamSegments[segBase + segCount++] = new RealmBeamSegment { X1 = prevX, Y1 = prevY, X2 = x2, Y2 = y2 };
    }

    private void AddHelixTrailDot(ref RealmProjectileSlot p, float x, float y)
    {
        int dot = AllocDot();
        if (dot < 0) return;
        HelixDots[dot] = new HelixTrailDotSlot { X = x, Y = y, FollowTick = 0f, NextDot = p.FirstTrailDot };
        p.FirstTrailDot = dot;
    }

    private void AdvanceHelixTrailDots(ref RealmProjectileSlot p, float tickFrac, int maxFollow)
    {
        int prev = -1;
        int cur = p.FirstTrailDot;
        while (cur >= 0)
        {
            int next = HelixDots[cur].NextDot;
            HelixDots[cur].FollowTick += tickFrac;
            if (HelixDots[cur].FollowTick >= maxFollow)
            {
                if (prev < 0) p.FirstTrailDot = next;
                else HelixDots[prev].NextDot = next;
                FreeDot(cur);
            }
            else
            {
                prev = cur;
            }
            cur = next;
        }
    }

    private void FreeAllTrailDots(ref RealmProjectileSlot p)
    {
        int cur = p.FirstTrailDot;
        p.FirstTrailDot = -1;
        while (cur >= 0)
        {
            int next = HelixDots[cur].NextDot;
            FreeDot(cur);
            cur = next;
        }
    }

    private static bool StepProjectileContinuous(RealmMasterCatalog? catalog, ref RealmProjectileSlot p, float tickFrac)
    {
        p.LifeTicksFloat += tickFrac;
        p.LastX = p.X;
        p.LastY = p.Y;

        switch ((RealmProjectileMotionKind)p.MotionKind)
        {
            case RealmProjectileMotionKind.Homing16:
            case RealmProjectileMotionKind.HelixWave:
            {
                float dx = p.TargetX - p.X;
                float dy = p.TargetY - p.Y;
                float distSq = dx * dx + dy * dy;
                if ((MathF.Abs(dx) < 16f && MathF.Abs(dy) < 16f) || p.LifeTicksFloat > 60f)
                    return true;

                if (p.HasFlag(RealmProjectileFlags.IsStraightArrow))
                {
                    float dist = MathF.Sqrt(distSq);
                    float step = p.SpeedPxPerTick * tickFrac;
                    if (dist <= step + 8f)
                    {
                        p.X = p.TargetX;
                        p.Y = p.TargetY;
                        return true;
                    }
                    float vxArrow = (dx / dist) * step;
                    float vyArrow = (dy / dist) * step;
                    p.X += vxArrow;
                    p.Y += vyArrow;
                    int sec = FindDirIndexFromAngle(catalog, ComputeAngleDeg(vxArrow, -vyArrow));
                    p.SectorIndex = (byte)sec;
                    p.Frame = GetArrowFrame(catalog, sec);
                    p.Transform = (byte)GetArrowTransform(catalog, sec);
                    return false;
                }

                // Exact MagicLogic.updateAngle: turn <= 15 deg/tick toward desired angle
                float desiredAngle = ComputeAngleDeg(dx, dy);
                float signedDiff = ((desiredAngle - p.AngleDeg + 540f) % 360f) - 180f;
                if (MathF.Abs(signedDiff) < 90f || distSq > 4096f)
                {
                    float maxTurn = 15f * tickFrac;
                    if (MathF.Abs(signedDiff) <= maxTurn)
                        p.AngleDeg = desiredAngle;
                    else
                        p.AngleDeg = FixAngleFloat(p.AngleDeg + MathF.Sign(signedDiff) * maxTurn);
                }

                // Exact fixed-point accel: va += 1024/tick up to 8192 (8 px/tick max)
                if (p.VaFixed < 8192f)
                    p.VaFixed = MathF.Min(8192f, p.VaFixed + 1024f * tickFrac);
                p.SpeedPxPerTick = p.VaFixed / 1024f;

                double rad = p.AngleDeg * (Math.PI / 180.0);
                float vx = (float)(p.SpeedPxPerTick * Math.Cos(rad)) * tickFrac;
                float vy = (float)(p.SpeedPxPerTick * Math.Sin(rad)) * tickFrac;
                p.X += vx;
                p.Y += vy;

                if (MathF.Abs(vx) > 1e-4f || MathF.Abs(vy) > 1e-4f)
                {
                    int sec = FindDirIndexFromAngle(catalog, ComputeAngleDeg(vx, -vy));
                    p.SectorIndex = (byte)sec;
                    p.Frame = GetArrowFrame(catalog, sec);
                    p.Transform = (byte)GetArrowTransform(catalog, sec);
                }

                if ((RealmProjectileMotionKind)p.MotionKind == RealmProjectileMotionKind.HelixWave)
                {
                    int travelAngle = ComputeAngleDeg(-vx, vy);
                    double a1 = FixAngle(travelAngle + 90) * (Math.PI / 180.0);
                    double a2 = FixAngle(travelAngle - 90) * (Math.PI / 180.0);

                    p.HelixX1 = p.X + (float)(p.HelixOffset * Math.Cos(a1));
                    p.HelixY1 = p.Y - (float)(p.HelixOffset * Math.Sin(a1));
                    p.HelixX2 = p.X + (float)(p.HelixOffset * Math.Cos(a2));
                    p.HelixY2 = p.Y - (float)(p.HelixOffset * Math.Sin(a2));

                    if (p.HasFlag(RealmProjectileFlags.IsDoubleDragon))
                    {
                        double a3 = FixAngle(travelAngle + 135) * (Math.PI / 180.0);
                        double a4 = FixAngle(travelAngle - 135) * (Math.PI / 180.0);
                        p.HelixX3 = p.X + (float)(p.HelixOffset * Math.Cos(a3)) + 10f;
                        p.HelixY3 = p.Y - (float)(p.HelixOffset * Math.Sin(a3)) - 10f;
                        p.HelixX4 = p.X + (float)(p.HelixOffset * Math.Cos(a4)) + 10f;
                        p.HelixY4 = p.Y - (float)(p.HelixOffset * Math.Sin(a4)) - 10f;
                    }

                    p.HelixOffset += p.HelixSign * 3f * tickFrac;
                    if (p.HelixOffset > 9f)
                    {
                        p.HelixOffset = 9f;
                        p.HelixSign = -1;
                    }
                    else if (p.HelixOffset < -9f)
                    {
                        p.HelixOffset = -9f;
                        p.HelixSign = 1;
                    }
                }

                return false;
            }

            case RealmProjectileMotionKind.SkyRain:
            {
                if (p.HasFlag(RealmProjectileFlags.IsBoulderArc))
                {
                    p.ArcProgress += 0.085f * tickFrac;
                    float t = Math.Clamp(p.ArcProgress, 0f, 1f);
                    float arcLift = 4f * 95f * t * (1f - t);
                    p.X = p.StartX + (p.TargetX - p.StartX) * t;
                    p.Y = p.StartY + (p.TargetY - p.StartY) * t - arcLift;
                    return t >= 1f;
                }

                bool isIce = p.HasFlag(RealmProjectileFlags.IsIceShard);
                if (isIce && p.HasFlag(RealmProjectileFlags.IsIceShattering))
                {
                    p.IceShatterIndex += tickFrac;
                    return p.IceShatterIndex >= 12f;
                }

                if (p.DropDelayTicks > 0f)
                {
                    p.DropDelayTicks = MathF.Max(0f, p.DropDelayTicks - tickFrac);
                    return false;
                }

                float accel = p.HasFlag(RealmProjectileFlags.IsSwordDrop) ? 5f : (p.HasFlag(RealmProjectileFlags.IsMeteorDrop) ? 1f : 2f);
                p.GravityVy += accel * tickFrac;
                float dx = p.TargetX - p.X;
                float dy = p.TargetY - p.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float step = p.GravityVy * tickFrac;

                if (dist <= MathF.Max(step + 6f, isIce ? 14f : 8f) || (isIce && p.Y >= p.TargetY) || p.LifeTicksFloat > 60f)
                {
                    p.X = p.TargetX;
                    p.Y = p.TargetY;
                    if (isIce)
                    {
                        p.SetFlag(RealmProjectileFlags.IsIceShattering, true);
                        p.IceShatterIndex = 4f;
                        return false;
                    }
                    return true;
                }

                if (dist > 1e-4f)
                {
                    p.X += (dx / dist) * step;
                    p.Y += (dy / dist) * step;
                }
                return false;
            }

            default: // GroundNova
            {
                float dx = p.TargetX - p.X;
                float dy = p.TargetY - p.Y;
                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float step = p.SpeedPxPerTick * tickFrac;
                if (dist <= step + 6f || p.LifeTicksFloat > 45f)
                {
                    p.X = p.TargetX;
                    p.Y = p.TargetY;
                    return true;
                }

                if (dist > 1e-4f)
                {
                    p.X += (dx / dist) * step;
                    p.Y += (dy / dist) * step;
                }
                return false;
            }
        }
    }

    private void EmitTrailEffects20Hz(RealmMasterCatalog? catalog, ref RealmProjectileSlot p, SkillDefinition skill, RealmVfxAndPopupStore vfx)
    {
        switch ((RealmProjectileMotionKind)p.MotionKind)
        {
            case RealmProjectileMotionKind.HelixWave:
                AddHelixTrailDot(ref p, p.HelixX1, p.HelixY1);
                AddHelixTrailDot(ref p, p.HelixX2, p.HelixY2);
                if (p.HasFlag(RealmProjectileFlags.IsDoubleDragon))
                {
                    AddHelixTrailDot(ref p, p.HelixX3, p.HelixY3);
                    AddHelixTrailDot(ref p, p.HelixX4, p.HelixY4);
                }
                break;

            case RealmProjectileMotionKind.Homing16:
                if (skill.MagicBeamType == 3)
                {
                    vfx.SpawnClassicEffect(catalog, 6, p.X, p.Y, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 7, p.X, p.Y, CombatEffectLayer.High);
                }
                else if (skill.TrailEffectId >= 0)
                {
                    vfx.SpawnClassicEffect(catalog, skill.TrailEffectId, p.X, p.Y, CombatEffectLayer.High);
                }
                break;

            case RealmProjectileMotionKind.SkyRain:
                if (p.HasFlag(RealmProjectileFlags.IsMeteorDrop) && skill.TrailEffectId >= 0)
                {
                    vfx.SpawnClassicEffect(catalog, skill.TrailEffectId, p.X, p.Y, CombatEffectLayer.High);
                }
                else if (p.HasFlag(RealmProjectileFlags.IsBoulderArc))
                {
                    vfx.SpawnClassicEffect(catalog, 4, p.X - 5f, p.Y - 8f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 4, p.X + 5f, p.Y - 4f, CombatEffectLayer.High);
                    vfx.SpawnClassicEffect(catalog, 4, p.X, p.Y - 10f, CombatEffectLayer.High);
                }
                else if (!p.HasFlag(RealmProjectileFlags.IsIceShard) && !p.HasFlag(RealmProjectileFlags.IsSwordDrop) && skill.TrailEffectId >= 0 && (p.LifeTicks & 1) == 0)
                {
                    vfx.SpawnClassicEffect(catalog, skill.TrailEffectId, p.X, p.Y, CombatEffectLayer.High);
                }
                break;

            case RealmProjectileMotionKind.GroundNova:
                if (p.HasFlag(RealmProjectileFlags.IsDao5FireColumn))
                {
                    vfx.SpawnClassicEffect(catalog, 15, p.X - 4f, p.Y - 4f, CombatEffectLayer.Low);
                    vfx.SpawnClassicEffect(catalog, 15, p.X + 4f, p.Y - 8f, CombatEffectLayer.High);
                }
                else if (skill.TrailEffectId >= 0)
                {
                    vfx.SpawnClassicEffect(catalog, skill.TrailEffectId, p.X, p.Y, CombatEffectLayer.Low);
                }
                break;
        }
    }
}
