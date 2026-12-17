using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Combat;

internal static class ActorSaveCodec
{
    public static void WriteActorRef(
        BinaryWriter bw,
        SimWorld world,
        int actorIndex,
        uint gen,
        IReadOnlyDictionary<int, int> unitSlotToIdx,
        IReadOnlyDictionary<int, int> monsterSlotToIdx)
    {
        if (actorIndex < 0)
        {
            bw.Write((byte)0);
            bw.Write(-1);
            bw.Write(false);
            return;
        }

        if (actorIndex < ActorBuffCooldownStore.CitizenOffset)
        {
            if (unitSlotToIdx.TryGetValue(actorIndex, out int uIdx))
            {
                bool genMatch = (uint)actorIndex < UnitStore.Capacity && world.Store.Gen[actorIndex] == gen;
                bw.Write((byte)1);
                bw.Write(uIdx);
                bw.Write(genMatch);
            }
            else
            {
                bw.Write((byte)0);
                bw.Write(-1);
                bw.Write(false);
            }
            return;
        }

        if (ActorBuffCooldownStore.IsCitizenActor(actorIndex))
        {
            int cIdx = ActorBuffCooldownStore.ActorToCitizenIndex(actorIndex);
            bw.Write((byte)2);
            bw.Write(cIdx);
            bw.Write(true);
            return;
        }

        if (ActorBuffCooldownStore.IsWorldMonsterActor(actorIndex))
        {
            int mSlot = ActorBuffCooldownStore.ActorToWorldMonsterIndex(actorIndex);
            if (monsterSlotToIdx.TryGetValue(mSlot, out int mIdx))
            {
                bool genMatch = (uint)mSlot < WorldMonsterStore.Capacity && world.WorldEcology.Monsters.Gen[mSlot] == gen;
                bw.Write((byte)3);
                bw.Write(mIdx);
                bw.Write(genMatch);
            }
            else
            {
                bw.Write((byte)0);
                bw.Write(-1);
                bw.Write(false);
            }
            return;
        }

        bw.Write((byte)0);
        bw.Write(-1);
        bw.Write(false);
    }

    public static void ReadActorRefRaw(BinaryReader br, out byte kind, out int idx, out bool genMatch)
    {
        kind = br.ReadByte();
        idx = br.ReadInt32();
        genMatch = br.ReadBoolean();
    }

    public static void ResolveActorRef(
        byte kind,
        int idx,
        bool genMatch,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots,
        out int actorIndex,
        out uint actorGen)
    {
        switch (kind)
        {
            case 1 when (uint)idx < (uint)spawnedUnits.Length && spawnedUnits[idx].IsValid:
                actorIndex = spawnedUnits[idx].Index;
                actorGen = genMatch ? spawnedUnits[idx].Generation : 0u;
                return;

            case 2 when (uint)idx < (uint)world.Colony.VisualCitizenCount:
                actorIndex = ActorBuffCooldownStore.CitizenToActorIndex(idx);
                actorGen = 0u;
                return;

            case 3 when (uint)idx < (uint)spawnedMonsterSlots.Length && spawnedMonsterSlots[idx] >= 0:
            {
                int mSlot = spawnedMonsterSlots[idx];
                actorIndex = ActorBuffCooldownStore.WorldMonsterToActorIndex(mSlot);
                uint mGen = world.WorldEcology.Monsters.Gen[mSlot];
                actorGen = genMatch ? mGen : (mGen ^ 1u);
                return;
            }

            default:
                actorIndex = -1;
                actorGen = 0u;
                return;
        }
    }

    public static void ReadActorRef(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots,
        out int actorIndex,
        out uint actorGen)
    {
        ReadActorRefRaw(br, out byte kind, out int idx, out bool genMatch);
        ResolveActorRef(kind, idx, genMatch, world, spawnedUnits, spawnedMonsterSlots, out actorIndex, out actorGen);
    }
}

public sealed partial class ActorBuffCooldownStore
{
    public void ExportV15(
        BinaryWriter bw,
        SimWorld world,
        IReadOnlyList<int> savedUnitSlots,
        IReadOnlyDictionary<int, int> unitSlotToIdx,
        IReadOnlyDictionary<int, int> monsterSlotToIdx)
    {
        bw.Write(_elapsedSec);

        // 1. Active skill cooldowns (sparse via _cooldownActors)
        bw.Write(_cooldownActorCount);
        for (int i = 0; i < _cooldownActorCount; i++)
        {
            int actor = _cooldownActors[i];
            ActorSaveCodec.WriteActorRef(bw, world, actor, 0u, unitSlotToIdx, monsterSlotToIdx);
            int baseIdx = actor * MaxSkillSlotsPerActor;
            for (int s = 0; s < MaxSkillSlotsPerActor; s++)
                bw.Write(SkillCooldowns[baseIdx + s]);
        }

        // 2. Active buffs/debuffs (sparse via _buffedActors)
        bw.Write(_buffedActorCount);
        for (int i = 0; i < _buffedActorCount; i++)
        {
            int actor = _buffedActors[i];
            ActorSaveCodec.WriteActorRef(bw, world, actor, 0u, unitSlotToIdx, monsterSlotToIdx);
            byte count = ActiveBuffCount[actor];
            bw.Write(count);
            int baseIdx = actor * MaxActiveBuffsPerActor;
            for (int b = 0; b < count; b++)
            {
                ref readonly ActorActiveBuff inst = ref ActiveBuffs[baseIdx + b];
                bw.Write(inst.BuffId);
                ActorSaveCodec.WriteActorRef(bw, world, inst.SourceActorIndex, 0u, unitSlotToIdx, monsterSlotToIdx);
                bw.Write(inst.Value);
                bw.Write(inst.SecondaryValue);
                bw.Write(inst.EffectId);
                bw.Write(inst.Kind);
                bw.Write(inst.Level);
                bw.Write(inst.Flags);
                bw.Write(inst.RemainingSec);
                bw.Write(inst.TotalDurationSec);
                bw.Write(inst.PeriodicAccumSec);
            }
        }

        // 3. LastDamagedTimeSec for non-default live actors (MaxHpRegenPassive out-of-combat check)
        var damagedActors = new List<int>(64);
        for (int i = 0; i < savedUnitSlots.Count; i++)
        {
            int a = UnitToActorIndex(savedUnitSlots[i]);
            if (LastDamagedTimeSec[a] > -990.0) damagedActors.Add(a);
        }
        int citCount = Math.Clamp(world.Colony.VisualCitizenCount, 0, Actors.ActorMotionStore.CitizenCapacity);
        for (int i = 0; i < citCount; i++)
        {
            int a = CitizenToActorIndex(i);
            if (LastDamagedTimeSec[a] > -990.0) damagedActors.Add(a);
        }
        var monsters = world.WorldEcology.Monsters;
        for (int i = 0; i < monsters.ActiveCount; i++)
        {
            int a = WorldMonsterToActorIndex(monsters.ActiveSlots[i]);
            if (LastDamagedTimeSec[a] > -990.0) damagedActors.Add(a);
        }

        bw.Write(damagedActors.Count);
        for (int i = 0; i < damagedActors.Count; i++)
        {
            int a = damagedActors[i];
            ActorSaveCodec.WriteActorRef(bw, world, a, 0u, unitSlotToIdx, monsterSlotToIdx);
            bw.Write(LastDamagedTimeSec[a]);
        }
    }

    public void ImportV15(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedUnits,
        int[] spawnedMonsterSlots)
    {
        Reset();
        _elapsedSec = br.ReadDouble();

        int cdCount = br.ReadInt32();
        for (int i = 0; i < cdCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int actor, out _);
            bool valid = (uint)actor < Capacity;
            int baseIdx = valid ? actor * MaxSkillSlotsPerActor : 0;
            bool anyPos = false;
            for (int s = 0; s < MaxSkillSlotsPerActor; s++)
            {
                float rem = br.ReadSingle();
                if (valid)
                {
                    SkillCooldowns[baseIdx + s] = rem;
                    if (rem > 0f) anyPos = true;
                }
            }
            if (valid && anyPos && _cooldownActorDensePos[actor] < 0)
            {
                _cooldownActorDensePos[actor] = _cooldownActorCount;
                _cooldownActors[_cooldownActorCount++] = actor;
            }
        }

        int buffedCount = br.ReadInt32();
        for (int i = 0; i < buffedCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int actor, out _);
            byte count = br.ReadByte();
            bool validActor = (uint)actor < Capacity;
            int clamped = validActor ? Math.Min((int)count, MaxActiveBuffsPerActor) : 0;
            int baseIdx = validActor ? actor * MaxActiveBuffsPerActor : 0;

            for (int b = 0; b < count; b++)
            {
                int buffId = br.ReadInt32();
                ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int srcActor, out _);
                int val = br.ReadInt32();
                int secVal = br.ReadInt32();
                short efId = br.ReadInt16();
                byte kind = br.ReadByte();
                byte lv = br.ReadByte();
                byte flags = br.ReadByte();
                float rem = br.ReadSingle();
                float tot = br.ReadSingle();
                double perAcc = br.ReadDouble();

                if (b < clamped)
                {
                    ActiveBuffs[baseIdx + b] = new ActorActiveBuff
                    {
                        BuffId = buffId,
                        SourceActorIndex = srcActor,
                        Value = val,
                        SecondaryValue = secVal,
                        EffectId = efId,
                        Kind = kind,
                        Level = lv,
                        Flags = flags,
                        RemainingSec = rem,
                        TotalDurationSec = tot,
                        PeriodicAccumSec = perAcc
                    };
                }
            }

            if (clamped > 0)
            {
                ActiveBuffCount[actor] = (byte)clamped;
                if (_buffedActorDensePos[actor] < 0)
                {
                    _buffedActorDensePos[actor] = _buffedActorCount;
                    _buffedActors[_buffedActorCount++] = actor;
                }
            }
        }

        int dmgCount = br.ReadInt32();
        for (int i = 0; i < dmgCount; i++)
        {
            ActorSaveCodec.ReadActorRef(br, world, spawnedUnits, spawnedMonsterSlots, out int actor, out _);
            double t = br.ReadDouble();
            if ((uint)actor < Capacity)
                LastDamagedTimeSec[actor] = t;
        }
    }
}
