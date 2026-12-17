using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore.Combat;

public sealed partial class RealmProjectilePool
{
    public void ExportV15(
        BinaryWriter bw,
        SimWorld world,
        IReadOnlyDictionary<int, int> unitSlotToIdx,
        IReadOnlyDictionary<int, int> monsterSlotToIdx)
    {
        bw.Write(_rngState);
        bw.Write(TotalAscendingHelixSpawned);
        bw.Write(TotalProjectilesSpawned);

        bw.Write(ActiveProjectileCount);
        for (int i = 0; i < ActiveProjectileCount; i++)
        {
            ref readonly RealmProjectileSlot p = ref Projectiles[i];
            ActorSaveCodec.WriteActorRef(bw, world, p.CasterActorIndex, p.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, p.TargetActorIndex, p.TargetGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(p.ClassId);
            bw.Write(p.SkillId);
            bw.Write(p.SkillLevel);
            bw.Write(p.MotionKind);
            bw.Write(p.ArrowIdOverride);
            bw.Write(p.SectorIndex);
            bw.Write(p.Frame);
            bw.Write(p.Transform);
            bw.Write(p.Flags);
            bw.Write(p.DamageOverride);
            bw.Write(p.HelixSign);
            bw.Write(p.StartX);
            bw.Write(p.StartY);
            bw.Write(p.X);
            bw.Write(p.Y);
            bw.Write(p.LastX);
            bw.Write(p.LastY);
            bw.Write(p.TargetX);
            bw.Write(p.TargetY);
            bw.Write(p.AngleDeg);
            bw.Write(p.VaFixed);
            bw.Write(p.SpeedPxPerTick);
            bw.Write(p.GravityVy);
            bw.Write(p.DropDelayTicks);
            bw.Write(p.ArcProgress);
            bw.Write(p.LifeTicksFloat);
            bw.Write(p.LifeTicks);
            bw.Write(p.HelixOffset);
            bw.Write(p.HelixX1); bw.Write(p.HelixY1); bw.Write(p.HelixX2); bw.Write(p.HelixY2);
            bw.Write(p.HelixX3); bw.Write(p.HelixY3); bw.Write(p.HelixX4); bw.Write(p.HelixY4);
            bw.Write(p.IceShatterIndex);
            bw.Write(p.TickAccumSec);

            bool hasPre = p.HasFlag(RealmProjectileFlags.HasPrecomputedHit);
            bw.Write(hasPre);
            if (hasPre)
            {
                bw.Write(p.PrecomputedHit.FinalDamage);
                bw.Write(p.PrecomputedHit.TrueDamageBonus);
                bw.Write(p.PrecomputedHit.IsCrit);
                bw.Write(p.PrecomputedHit.IsBaoKich);
                bw.Write(p.PrecomputedHit.IsArmorPierce);
                bw.Write(p.PrecomputedHit.IsMiss);
                bw.Write((byte)p.PrecomputedHit.PopupKind);
            }

            // Linked helix trail dots
            int dotCount = 0;
            int cur = p.FirstTrailDot;
            while (cur >= 0 && dotCount < MaxHelixTrailDots)
            {
                dotCount++;
                cur = HelixDots[cur].NextDot;
            }
            bw.Write(dotCount);
            cur = p.FirstTrailDot;
            for (int d = 0; d < dotCount; d++)
            {
                bw.Write(HelixDots[cur].X);
                bw.Write(HelixDots[cur].Y);
                bw.Write(HelixDots[cur].FollowTick);
                cur = HelixDots[cur].NextDot;
            }
        }

        ExportBeamsV15(bw);
    }

    private unsafe void ExportBeamsV15(BinaryWriter bw)
    {
        bw.Write(ActiveBeamCount);
        for (int i = 0; i < ActiveBeamCount; i++)
        {
            ref RealmBeamRaySlot b = ref Beams[i];
            bw.Write(b.RemainingSec);
            bw.Write(b.TotalSec);
            bw.Write(b.OriginX);
            bw.Write(b.OriginY);
            bw.Write(b.ColorRgba);
            bw.Write(b.Chained);
            bw.Write(b.TargetCount);
            bw.Write(b.SegmentCount);
            bw.Write(b.RejaggedAccumSec);
            int tc = Math.Clamp((int)b.TargetCount, 0, RealmBeamRaySlot.MaxTargets);
            for (int t = 0; t < tc; t++)
            {
                bw.Write(b.TargetX[t]);
                bw.Write(b.TargetY[t]);
            }
            int sc = Math.Clamp((int)b.SegmentCount, 0, MaxSegmentsPerBeam);
            int baseSeg = i * MaxSegmentsPerBeam;
            for (int s = 0; s < sc; s++)
            {
                bw.Write(BeamSegments[baseSeg + s].X1);
                bw.Write(BeamSegments[baseSeg + s].Y1);
                bw.Write(BeamSegments[baseSeg + s].X2);
                bw.Write(BeamSegments[baseSeg + s].Y2);
            }
        }
    }

    public void ImportV15(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots)
    {
        Reset(world.MatchSeed);
        _rngState = br.ReadUInt32();
        if (_rngState == 0u) _rngState = 1337u;
        TotalAscendingHelixSpawned = br.ReadInt32();
        TotalProjectilesSpawned = br.ReadInt32();

        int pCount = br.ReadInt32();
        int keep = 0;
        for (int i = 0; i < pCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int tIdx, out uint tGen);
            var p = new RealmProjectileSlot
            {
                CasterActorIndex = cIdx,
                CasterGen = cGen,
                TargetActorIndex = tIdx,
                TargetGen = tGen,
                ClassId = br.ReadInt16(),
                SkillId = br.ReadInt16(),
                SkillLevel = br.ReadByte(),
                MotionKind = br.ReadByte(),
                ArrowIdOverride = br.ReadSByte(),
                SectorIndex = br.ReadByte(),
                Frame = br.ReadByte(),
                Transform = br.ReadByte(),
                Flags = br.ReadUInt16(),
                DamageOverride = br.ReadInt16(),
                HelixSign = br.ReadSByte(),
                StartX = br.ReadSingle(),
                StartY = br.ReadSingle(),
                X = br.ReadSingle(),
                Y = br.ReadSingle(),
                LastX = br.ReadSingle(),
                LastY = br.ReadSingle(),
                TargetX = br.ReadSingle(),
                TargetY = br.ReadSingle(),
                AngleDeg = br.ReadSingle(),
                VaFixed = br.ReadSingle(),
                SpeedPxPerTick = br.ReadSingle(),
                GravityVy = br.ReadSingle(),
                DropDelayTicks = br.ReadSingle(),
                ArcProgress = br.ReadSingle(),
                LifeTicksFloat = br.ReadSingle(),
                LifeTicks = br.ReadInt32(),
                HelixOffset = br.ReadSingle(),
                HelixX1 = br.ReadSingle(), HelixY1 = br.ReadSingle(),
                HelixX2 = br.ReadSingle(), HelixY2 = br.ReadSingle(),
                HelixX3 = br.ReadSingle(), HelixY3 = br.ReadSingle(),
                HelixX4 = br.ReadSingle(), HelixY4 = br.ReadSingle(),
                IceShatterIndex = br.ReadSingle(),
                TickAccumSec = br.ReadDouble(),
                FirstTrailDot = -1
            };

            bool hasPre = br.ReadBoolean();
            if (hasPre)
            {
                p.PrecomputedHit = new RealmData.DamageCalculationResult(
                    br.ReadInt32(),
                    br.ReadInt32(),
                    br.ReadBoolean(),
                    br.ReadBoolean(),
                    br.ReadBoolean(),
                    br.ReadBoolean(),
                    (RealmData.DamagePopupKind)br.ReadByte());
            }

            int dotCount = br.ReadInt32();
            int tailDot = -1;
            for (int d = 0; d < dotCount; d++)
            {
                float dx = br.ReadSingle();
                float dy = br.ReadSingle();
                float ft = br.ReadSingle();
                if (keep < MaxRealmProjectiles)
                {
                    int dotIdx = AllocDot();
                    if (dotIdx >= 0)
                    {
                        HelixDots[dotIdx] = new HelixTrailDotSlot { X = dx, Y = dy, FollowTick = ft, NextDot = -1 };
                        if (p.FirstTrailDot < 0) p.FirstTrailDot = dotIdx;
                        else HelixDots[tailDot].NextDot = dotIdx;
                        tailDot = dotIdx;
                    }
                }
            }

            if (keep < MaxRealmProjectiles)
                Projectiles[keep++] = p;
        }
        ActiveProjectileCount = keep;

        ImportBeamsV15(br);
    }

    private unsafe void ImportBeamsV15(BinaryReader br)
    {
        int bCount = br.ReadInt32();
        int keep = 0;
        for (int i = 0; i < bCount; i++)
        {
            var b = new RealmBeamRaySlot
            {
                RemainingSec = br.ReadSingle(),
                TotalSec = br.ReadSingle(),
                OriginX = br.ReadSingle(),
                OriginY = br.ReadSingle(),
                ColorRgba = br.ReadUInt32(),
                Chained = br.ReadByte(),
                TargetCount = br.ReadByte(),
                SegmentCount = br.ReadInt16(),
                RejaggedAccumSec = br.ReadDouble()
            };
            int tc = Math.Clamp((int)b.TargetCount, 0, RealmBeamRaySlot.MaxTargets);
            for (int t = 0; t < tc; t++)
            {
                b.TargetX[t] = br.ReadSingle();
                b.TargetY[t] = br.ReadSingle();
            }
            int sc = Math.Clamp((int)b.SegmentCount, 0, MaxSegmentsPerBeam);
            int baseSeg = keep * MaxSegmentsPerBeam;
            for (int s = 0; s < sc; s++)
            {
                float x1 = br.ReadSingle(), y1 = br.ReadSingle(), x2 = br.ReadSingle(), y2 = br.ReadSingle();
                if (keep < MaxActiveBeams)
                    BeamSegments[baseSeg + s] = new RealmBeamSegment { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
            }
            if (keep < MaxActiveBeams)
                Beams[keep++] = b;
        }
        ActiveBeamCount = keep;
    }
}
