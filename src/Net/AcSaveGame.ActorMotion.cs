using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.Net;

public static partial class AcSaveGame
{
    private static void ExportActorProfilesAndMotions(
        BinaryWriter bw,
        SimWorld world,
        List<int> savedSlots,
        Dictionary<int, int> slotToIdx)
    {
        bw.Write(savedSlots.Count);
        for (int i = 0; i < savedSlots.Count; i++)
        {
            int s = savedSlots[i];
            ref readonly ActorProfileData p = ref world.Actors.UnitProfiles[s];
            WriteActorProfile(bw, in p);
            ref readonly ActorMotionState m = ref world.ActorMotions.UnitMotions[s];
            WriteActorMotionState(bw, in m, m.HuntTargetSlot);
        }

        int citCount = Math.Clamp(world.Colony.VisualCitizenCount, 0, ColonySimulationSystem.MaxVisualCitizens);
        bw.Write(citCount);
        ActorMotionStore citMotions = world.Colony.Motions;
        for (int i = 0; i < citCount; i++)
        {
            ref readonly ActorMotionState m = ref citMotions.CitizenMotions[i];
            short mappedHuntSlot = m.HuntTargetSlot;
            if (m.HuntTargetKind == 1)
                mappedHuntSlot = (short)(mappedHuntSlot >= 0 && slotToIdx.TryGetValue(mappedHuntSlot, out int mapped) ? mapped : -1);
            WriteActorMotionState(bw, in m, mappedHuntSlot);
            bw.Write(citMotions.CitizenDetourX[i]);
            bw.Write(citMotions.CitizenDetourY[i]);
            bw.Write(citMotions.CitizenDetourTimer[i]);
            bw.Write(citMotions.CitizenStuckTimer[i]);
            bw.Write(citMotions.CitizenAvoidX[i]);
            bw.Write(citMotions.CitizenAvoidY[i]);
            bw.Write(citMotions.CitizenFlankSide[i]);
        }
    }

    private static void ImportActorProfilesAndMotions(
        BinaryReader br,
        SimWorld world,
        UnitHandle[] spawnedHandles,
        int version = FormatVersion)
    {
        int unitCount = br.ReadInt32();
        for (int i = 0; i < unitCount; i++)
        {
            ActorProfileData p = ReadActorProfile(br, version);
            ActorMotionState m = ReadActorMotionState(br);
            if ((uint)i < (uint)spawnedHandles.Length && spawnedHandles[i].IsValid)
            {
                int s = spawnedHandles[i].Index;
                world.Actors.UnitProfiles[s] = p;
                world.ActorMotions.UnitMotions[s] = m;
            }
        }

        int citCount = br.ReadInt32();
        ActorMotionStore citMotions = world.Colony.Motions;
        for (int i = 0; i < citCount; i++)
        {
            ActorMotionState m = ReadActorMotionState(br);
            float detX = 0f, detY = 0f, detT = 0f, stuckT = 0f, avX = 0f, avY = 0f;
            sbyte flank = 0;
            if (version >= 16)
            {
                detX = br.ReadSingle();
                detY = br.ReadSingle();
                detT = br.ReadSingle();
                stuckT = br.ReadSingle();
                avX = br.ReadSingle();
                avY = br.ReadSingle();
                flank = br.ReadSByte();
            }
            if (m.HuntTargetKind == 1)
            {
                int idx = m.HuntTargetSlot;
                m.HuntTargetSlot = (short)((uint)idx < (uint)spawnedHandles.Length && spawnedHandles[idx].IsValid
                    ? spawnedHandles[idx].Index : -1);
                if (m.HuntTargetSlot < 0) m.HuntTargetKind = 0;
            }
            if ((uint)i < ColonySimulationSystem.MaxVisualCitizens)
            {
                citMotions.CitizenMotions[i] = m;
                citMotions.CitizenDetourX[i] = detX;
                citMotions.CitizenDetourY[i] = detY;
                citMotions.CitizenDetourTimer[i] = detT;
                citMotions.CitizenStuckTimer[i] = stuckT;
                citMotions.CitizenAvoidX[i] = avX;
                citMotions.CitizenAvoidY[i] = avY;
                citMotions.CitizenFlankSide[i] = flank;
            }
        }
    }

    private static void WriteActorProfile(BinaryWriter bw, in ActorProfileData p)
    {
        bw.Write(p.Enabled); bw.Write(p.ClassId); bw.Write(p.Gender); bw.Write(p.Level);
        bw.Write(p.Exp); bw.Write(p.ExpToNext);
        bw.Write(p.HeadId); bw.Write(p.BodyId); bw.Write(p.LegId); bw.Write(p.HatId); bw.Write(p.SkinIndex);
        bw.Write(p.WeaponStyleId); bw.Write(p.WeaponColorIdx); bw.Write(p.EnhanceLevel);
        bw.Write(p.MountIndex); bw.Write(p.MountKind); bw.Write(p.MountVariant); bw.Write(p.PetIndex); bw.Write(p.Flags);
        for (int k = 0; k < ActorProfileData.MaxClassSkillSlots; k++) bw.Write(p.GetSkillLevel(k));
        bw.Write(p.ClanSkillId); bw.Write(p.ClanSkillLv); bw.Write(p.UnspentSkillPts);
        bw.Write(p.MaxMp); bw.Write(p.CurrentMp); bw.Write(p.Attack); bw.Write(p.Defense); bw.Write(p.MagicDefense);
        bw.Write(p.CritChancePct); bw.Write(p.BaoKichChancePct); bw.Write(p.ArmorPiercePct); bw.Write(p.DodgeChancePct);
        bw.Write(p.Strength); bw.Write(p.Agility); bw.Write(p.Spirit); bw.Write(p.Health); bw.Write(p.Luck);
        bw.Write(p.UnspentStatPts); bw.Write(p.PackedCareerLevels);
    }

    private static ActorProfileData ReadActorProfile(BinaryReader br, int version = FormatVersion)
    {
        ActorProfileData p = new()
        {
            Enabled = br.ReadByte(), ClassId = br.ReadByte(), Gender = br.ReadByte(), Level = br.ReadByte(),
            Exp = br.ReadUInt32(), ExpToNext = br.ReadUInt32(),
            HeadId = br.ReadInt16(), BodyId = br.ReadInt16(), LegId = br.ReadInt16(), HatId = br.ReadInt16(), SkinIndex = br.ReadInt16(),
            WeaponStyleId = br.ReadByte(), WeaponColorIdx = br.ReadByte(), EnhanceLevel = br.ReadByte(),
            MountIndex = br.ReadSByte(), MountKind = br.ReadByte(), MountVariant = br.ReadByte(), PetIndex = br.ReadSByte(), Flags = br.ReadByte()
        };
        for (int k = 0; k < ActorProfileData.MaxClassSkillSlots; k++) p.SetSkillLevel(k, br.ReadByte());
        p.ClanSkillId = br.ReadByte(); p.ClanSkillLv = br.ReadByte(); p.UnspentSkillPts = br.ReadByte();
        p.MaxMp = br.ReadInt32(); p.CurrentMp = br.ReadInt32(); p.Attack = br.ReadInt32(); p.Defense = br.ReadInt32(); p.MagicDefense = br.ReadInt32();
        p.CritChancePct = br.ReadSingle(); p.BaoKichChancePct = br.ReadSingle(); p.ArmorPiercePct = br.ReadSingle(); p.DodgeChancePct = br.ReadSingle();
        if (version >= 17)
        {
            p.Strength = br.ReadUInt16(); p.Agility = br.ReadUInt16(); p.Spirit = br.ReadUInt16();
            p.Health = br.ReadUInt16(); p.Luck = br.ReadUInt16(); p.UnspentStatPts = br.ReadUInt16();
            p.PackedCareerLevels = br.ReadUInt32();
        }
        return p;
    }

    private static void WriteActorMotionState(BinaryWriter bw, in ActorMotionState m, short huntSlot)
    {
        bw.Write(m.AnimState); bw.Write(m.Direction); bw.Write(m.CharFrame); bw.Write(m.WeaponFrame);
        bw.Write(m.MountFrameIndex); bw.Write(m.LightFrameIndex); bw.Write(m.AuraFrameIndex); bw.Write(m.ActiveSplashType);
        bw.Write(m.WasMoving); bw.Write(m.IsJumpingOrAir); bw.Write(m.PetDirection); bw.Write(m.PetMotionState);
        bw.Write(m.PetFrameIndex); bw.Write(m.PetInitialized); bw.Write(m.HuntTargetKind); bw.Write(m.MotionFlags);
        bw.Write(m.AnimTickIndex); bw.Write(m.AttackTickIndex); bw.Write(m.ActiveAttackTickCount);
        bw.Write(m.LightTick); bw.Write(m.PetAnimTick); bw.Write(m.HuntSearchCooldown);
        bw.Write(huntSlot); bw.Write(m.FarmTargetPropSlot);
        bw.Write(m.AnimStepAccum); bw.Write(m.MountStepAccum); bw.Write(m.JumpZ); bw.Write(m.JumpVz);
        bw.Write(m.JumpCooldownSec); bw.Write(m.HitFlashSec); bw.Write(m.AttackCooldownSec);
        bw.Write(m.PetX); bw.Write(m.PetY); bw.Write(m.PrevPetX); bw.Write(m.PrevPetY);
        bw.Write(m.PetBobOffsetY); bw.Write(m.PetSineTime); bw.Write(m.PetAnimAccum);
    }

    private static ActorMotionState ReadActorMotionState(BinaryReader br) => new()
    {
        AnimState = br.ReadByte(), Direction = br.ReadByte(), CharFrame = br.ReadByte(), WeaponFrame = br.ReadByte(),
        MountFrameIndex = br.ReadByte(), LightFrameIndex = br.ReadByte(), AuraFrameIndex = br.ReadByte(), ActiveSplashType = br.ReadByte(),
        WasMoving = br.ReadByte(), IsJumpingOrAir = br.ReadByte(), PetDirection = br.ReadByte(), PetMotionState = br.ReadByte(),
        PetFrameIndex = br.ReadByte(), PetInitialized = br.ReadByte(), HuntTargetKind = br.ReadByte(), MotionFlags = br.ReadByte(),
        AnimTickIndex = br.ReadUInt16(), AttackTickIndex = br.ReadUInt16(), ActiveAttackTickCount = br.ReadUInt16(),
        LightTick = br.ReadUInt16(), PetAnimTick = br.ReadUInt16(), HuntSearchCooldown = br.ReadUInt16(),
        HuntTargetSlot = br.ReadInt16(), FarmTargetPropSlot = br.ReadInt16(),
        AnimStepAccum = br.ReadSingle(), MountStepAccum = br.ReadSingle(), JumpZ = br.ReadSingle(), JumpVz = br.ReadSingle(),
        JumpCooldownSec = br.ReadSingle(), HitFlashSec = br.ReadSingle(), AttackCooldownSec = br.ReadSingle(),
        PetX = br.ReadSingle(), PetY = br.ReadSingle(), PrevPetX = br.ReadSingle(), PrevPetY = br.ReadSingle(),
        PetBobOffsetY = br.ReadSingle(), PetSineTime = br.ReadSingle(), PetAnimAccum = br.ReadSingle()
    };
}
