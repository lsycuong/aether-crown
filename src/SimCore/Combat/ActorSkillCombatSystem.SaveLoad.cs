using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore.Combat;

public sealed partial class ActorSkillCombatSystem
{
    public unsafe void ExportV15(
        BinaryWriter bw,
        SimWorld world,
        IReadOnlyList<int> savedUnitSlots,
        IReadOnlyDictionary<int, int> unitSlotToIdx,
        IReadOnlyDictionary<int, int> monsterSlotToIdx)
    {
        bw.Write(AutoCastEnabled);
        bw.Write(_rngState);
        bw.Write(_mpRegenAccumSec);
        bw.Write(TotalSkillsCast);
        bw.Write(TotalHitsApplied);
        bw.Write(TotalAerialVolleysFired);
        bw.Write(TotalMultiBurstShotsFired);

        // Sparse passive-sync stamps for live actors
        var stamps = new List<int>(64);
        for (int i = 0; i < savedUnitSlots.Count; i++)
        {
            int a = ActorBuffCooldownStore.UnitToActorIndex(savedUnitSlots[i]);
            if (_passiveSyncedStamp[a] != 0) stamps.Add(a);
        }
        int citCount = Math.Clamp(world.Colony.VisualCitizenCount, 0, Actors.ActorMotionStore.CitizenCapacity);
        for (int i = 0; i < citCount; i++)
        {
            int a = ActorBuffCooldownStore.CitizenToActorIndex(i);
            if (_passiveSyncedStamp[a] != 0) stamps.Add(a);
        }
        bw.Write(stamps.Count);
        for (int i = 0; i < stamps.Count; i++)
        {
            int a = stamps[i];
            ActorSaveCodec.WriteActorRef(bw, world, a, 0u, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(_passiveSyncedStamp[a]);
        }

        // Pending approaches
        bw.Write(_pendingApproachCount);
        for (int i = 0; i < _pendingApproachCount; i++)
        {
            ref readonly PendingApproachSlot s = ref _pendingApproaches[i];
            ActorSaveCodec.WriteActorRef(bw, world, s.CasterActorIndex, s.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, s.TargetActorIndex, s.TargetGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(s.ClassId); bw.Write(s.SkillId); bw.Write(s.SkillLevel); bw.Write(s.IsClanSkill);
        }

        // Pending cast windup releases
        bw.Write(_pendingReleaseCount);
        for (int i = 0; i < _pendingReleaseCount; i++)
        {
            ref readonly PendingCastReleaseSlot s = ref _pendingReleases[i];
            ActorSaveCodec.WriteActorRef(bw, world, s.CasterActorIndex, s.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, s.PrimaryTargetActorIndex, s.PrimaryTargetGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(s.ClassId); bw.Write(s.SkillId); bw.Write(s.SkillLevel); bw.Write(s.IsClanSkill);
            bw.Write(s.LastWindupTickEmitted); bw.Write(s.RemainingDelaySec); bw.Write(s.ElapsedWindupSec);
        }

        // Pending multi-burst waves
        bw.Write(_pendingBurstCount);
        for (int i = 0; i < _pendingBurstCount; i++)
        {
            ref readonly PendingMultiBurstSlot s = ref _pendingBursts[i];
            ActorSaveCodec.WriteActorRef(bw, world, s.CasterActorIndex, s.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, s.TargetActorIndex, s.TargetGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(s.ClassId); bw.Write(s.SkillId); bw.Write(s.SkillLevel);
            bw.Write(s.RemainingHits); bw.Write(s.TotalHits); bw.Write(s.HitIndex);
            bw.Write(s.IntervalSec); bw.Write(s.IntervalAccumSec);
        }

        // Pending ice rain waves
        bw.Write(_pendingIceWaveCount);
        for (int i = 0; i < _pendingIceWaveCount; i++)
        {
            ref readonly PendingIceRainWaveSlot s = ref _pendingIceWaves[i];
            ActorSaveCodec.WriteActorRef(bw, world, s.CasterActorIndex, s.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            ActorSaveCodec.WriteActorRef(bw, world, s.PrimaryTargetActorIndex, s.PrimaryTargetGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(s.ClassId); bw.Write(s.SkillId); bw.Write(s.SkillLevel);
            bw.Write(s.RemainingWaves); bw.Write(s.WaveAccumSec);
        }

        // Pending aerial volley lifts (Cung 5)
        bw.Write(_pendingAerialLiftCount);
        for (int i = 0; i < _pendingAerialLiftCount; i++)
        {
            ref PendingAerialVolleyLiftSlot s = ref _pendingAerialLifts[i];
            ActorSaveCodec.WriteActorRef(bw, world, s.CasterActorIndex, s.CasterGen, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(s.ClassId); bw.Write(s.SkillId); bw.Write(s.SkillLevel);
            bw.Write(s.TargetCount); bw.Write(s.Dir);
            bw.Write(s.V); bw.Write(s.Count); bw.Write(s.Dem); bw.Write(s.Dy);
            bw.Write(s.StartDelaySec); bw.Write(s.TickAccumSec);
            int tc = Math.Clamp((int)s.TargetCount, 0, PendingAerialVolleyLiftSlot.MaxTargets);
            for (int t = 0; t < tc; t++)
                ActorSaveCodec.WriteActorRef(bw, world, s.TargetActorIndices[t], s.TargetGens[t], unitSlotToIdx, monsterSlotToIdx);
        }

        Buffs.ExportV15(bw, world, savedUnitSlots, unitSlotToIdx, monsterSlotToIdx);
        Projectiles.ExportV15(bw, world, unitSlotToIdx, monsterSlotToIdx);
        Vfx.ExportV15(bw);
    }

    public unsafe void ImportV15(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots)
    {
        Reset(world.MatchSeed);
        AutoCastEnabled = br.ReadBoolean();
        _rngState = br.ReadUInt32();
        if (_rngState == 0u) _rngState = 4242u;
        _mpRegenAccumSec = br.ReadSingle();
        TotalSkillsCast = br.ReadInt32();
        TotalHitsApplied = br.ReadInt32();
        TotalAerialVolleysFired = br.ReadInt32();
        TotalMultiBurstShotsFired = br.ReadInt32();

        int stampCount = br.ReadInt32();
        for (int i = 0; i < stampCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int actor, out _);
            ushort val = br.ReadUInt16();
            if ((uint)actor < (uint)_passiveSyncedStamp.Length)
                _passiveSyncedStamp[actor] = val;
        }

        int appCount = br.ReadInt32();
        int appKeep = 0;
        for (int i = 0; i < appCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int tIdx, out uint tGen);
            var slot = new PendingApproachSlot
            {
                CasterActorIndex = cIdx, CasterGen = cGen, TargetActorIndex = tIdx, TargetGen = tGen,
                ClassId = br.ReadInt16(), SkillId = br.ReadInt16(), SkillLevel = br.ReadByte(), IsClanSkill = br.ReadByte()
            };
            if (appKeep < MaxPendingApproaches) _pendingApproaches[appKeep++] = slot;
        }
        _pendingApproachCount = appKeep;

        int relCount = br.ReadInt32();
        int relKeep = 0;
        for (int i = 0; i < relCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int tIdx, out uint tGen);
            var slot = new PendingCastReleaseSlot
            {
                CasterActorIndex = cIdx, CasterGen = cGen, PrimaryTargetActorIndex = tIdx, PrimaryTargetGen = tGen,
                ClassId = br.ReadInt16(), SkillId = br.ReadInt16(), SkillLevel = br.ReadByte(), IsClanSkill = br.ReadByte(),
                LastWindupTickEmitted = br.ReadInt16(), RemainingDelaySec = br.ReadDouble(), ElapsedWindupSec = br.ReadDouble()
            };
            if (relKeep < MaxPendingReleases) _pendingReleases[relKeep++] = slot;
        }
        _pendingReleaseCount = relKeep;

        int burstCount = br.ReadInt32();
        int burstKeep = 0;
        for (int i = 0; i < burstCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int tIdx, out uint tGen);
            var slot = new PendingMultiBurstSlot
            {
                CasterActorIndex = cIdx, CasterGen = cGen, TargetActorIndex = tIdx, TargetGen = tGen,
                ClassId = br.ReadInt16(), SkillId = br.ReadInt16(), SkillLevel = br.ReadByte(),
                RemainingHits = br.ReadByte(), TotalHits = br.ReadByte(), HitIndex = br.ReadByte(),
                IntervalSec = br.ReadDouble(), IntervalAccumSec = br.ReadDouble()
            };
            if (burstKeep < MaxPendingBursts) _pendingBursts[burstKeep++] = slot;
        }
        _pendingBurstCount = burstKeep;

        int iceCount = br.ReadInt32();
        int iceKeep = 0;
        for (int i = 0; i < iceCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int tIdx, out uint tGen);
            var slot = new PendingIceRainWaveSlot
            {
                CasterActorIndex = cIdx, CasterGen = cGen, PrimaryTargetActorIndex = tIdx, PrimaryTargetGen = tGen,
                ClassId = br.ReadInt16(), SkillId = br.ReadInt16(), SkillLevel = br.ReadByte(),
                RemainingWaves = br.ReadByte(), WaveAccumSec = br.ReadDouble()
            };
            if (iceKeep < MaxPendingIceWaves) _pendingIceWaves[iceKeep++] = slot;
        }
        _pendingIceWaveCount = iceKeep;

        int liftCount = br.ReadInt32();
        int liftKeep = 0;
        for (int i = 0; i < liftCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int cIdx, out uint cGen);
            var slot = new PendingAerialVolleyLiftSlot
            {
                CasterActorIndex = cIdx, CasterGen = cGen,
                ClassId = br.ReadInt16(), SkillId = br.ReadInt16(), SkillLevel = br.ReadByte(),
                TargetCount = br.ReadByte(), Dir = br.ReadSByte(),
                V = br.ReadInt32(), Count = br.ReadInt32(), Dem = br.ReadInt32(), Dy = br.ReadSingle(),
                StartDelaySec = br.ReadDouble(), TickAccumSec = br.ReadDouble()
            };
            int tc = Math.Clamp((int)slot.TargetCount, 0, PendingAerialVolleyLiftSlot.MaxTargets);
            for (int t = 0; t < tc; t++)
            {
                ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int targIdx, out uint targGen);
                slot.TargetActorIndices[t] = targIdx;
                slot.TargetGens[t] = targGen;
            }
            if (liftKeep < MaxPendingAerialLifts) _pendingAerialLifts[liftKeep++] = slot;
        }
        _pendingAerialLiftCount = liftKeep;

        Buffs.ImportV15(br, world, spawnedUnits, spawnedMonsterSlots);
        Projectiles.ImportV15(br, world, spawnedUnits, spawnedMonsterSlots);
        Vfx.ImportV15(br, world.MatchSeed);
    }
}
