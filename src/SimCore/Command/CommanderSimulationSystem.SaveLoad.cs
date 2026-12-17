using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore.Command;

public sealed partial class CommanderSimulationSystem
{
    public void ExportState(BinaryWriter bw, IReadOnlyDictionary<int, int> slotToIdx)
    {
        bw.Write(SimTimeSec);
        bw.Write(_teamLastCommissionSec.Length);
        for (int i = 0; i < _teamLastCommissionSec.Length; i++)
            bw.Write(_teamLastCommissionSec[i]);

        bw.Write(Store.CommanderCount);
        for (int i = 0; i < Store.CommanderCount; i++)
        {
            ref readonly var c = ref Store.Commanders[i];
            bw.Write(c.Active);
            if (c.Active == 0) continue;
            bw.Write(c.TeamId);
            bw.Write((byte)c.Archetype);
            bw.Write((byte)c.Race);
            bw.Write((byte)c.RoleMode);
            bw.Write((byte)c.Tier);
            bw.Write(c.IsFieldOfficer);
            bw.Write(c.Level);
            bw.Write(c.StarRank);
            bw.Write(c.Dir5);
            bw.Write(c.FlipX);
            bw.Write(c.AnimFrame);
            bw.Write(c.SkillCastAnimTicks);
            bw.Write(c.UnitSlot >= 0 && slotToIdx.TryGetValue(c.UnitSlot, out int uIdx) ? uIdx : -1);
            bw.Write(c.AssignedSettlementId);
            bw.Write(c.CorpsId);
            bw.Write((byte)c.PrimaryStance);
            bw.Write((byte)c.AutoToggles);
            bw.Write(c.PosX);
            bw.Write(c.PosY);
            bw.Write(c.Hp);
            bw.Write(c.MaxHp);
            bw.Write(c.Xp);
            bw.Write(c.Energy);
            bw.Write(c.Loyalty);
            bw.Write(c.WoundedTimerSec);
            bw.Write(c.SkillQCdSec);
            bw.Write(c.SkillWCdSec);
            bw.Write(c.SkillECdSec);
            bw.Write(c.AttackCdSec);
            bw.Write(c.AnimTimerSec);
            bw.Write(c.BudgetCapRatio);
            bw.Write(c.PatrolX);
            bw.Write(c.PatrolY);
            bw.Write(c.PatrolRadius);
            bw.Write(c.SkillTreeBits);
            bw.Write(c.TraitMask);
            bw.Write(c.OriginKind);
            bw.Write(c.WeaponVisualId);
            bw.Write(c.ArmorVisualId);
            bw.Write(c.MountSpeciesId);
            bw.Write(c.GenerationNumber);
            bw.Write(c.AgeYears);
            bw.Write(c.ElderCounselorCount);
            bw.Write((byte)c.AcademyOriginId);
            bw.Write((byte)c.EpithetId);
            bw.Write((byte)c.LearnedMentorTrait);
            bw.Write((byte)c.LearnedSkillW);
            bw.Write(c.MentorCommanderId);
            bw.Write(c.IsElderRetired);
            bw.Write(c.SuccessionDeferTicks);
            bw.Write(c.SuccessionPendingTicksLeft);
            bw.Write(c.DynastyNodeId);
            bw.Write(c.PortraitSeed);
            bw.Write(c.AgeTickAcc);
            bw.Write(c.RetrainCooldownSec);

            int gearBase = i * CommanderStore.GearSlotsPerCommander;
            for (int g = 0; g < CommanderStore.GearSlotsPerCommander; g++)
                bw.Write(Store.EquippedItems[gearBase + g]);
        }

        bw.Write(Store.CorpsCount);
        for (int i = 0; i < Store.CorpsCount; i++)
        {
            ref readonly var cp = ref Store.Corps[i];
            bw.Write(cp.Active);
            if (cp.Active == 0) continue;
            bw.Write(cp.TeamId);
            bw.Write(cp.CommanderId);
            bw.Write(cp.SupplyUsed);
            bw.Write(cp.SupplyCap);
            bw.Write(cp.Morale);
            bw.Write(cp.RetreatTimerSec);
            bw.Write((byte)cp.StandingStance);
            bw.Write((byte)cp.AutoToggles);
            bw.Write(cp.PatrolX);
            bw.Write(cp.PatrolY);
            bw.Write(cp.PatrolRadius);
        }

        for (int i = 0; i < Store.RoyalCabinet.Length; i++)
            bw.Write(Store.RoyalCabinet[i]);

        bw.Write(_telegraphs.Length);
        for (int i = 0; i < _telegraphs.Length; i++)
        {
            ref readonly var tg = ref _telegraphs[i];
            bw.Write(tg.Active);
            if (tg.Active == 0) continue;
            bw.Write(tg.TeamId);
            bw.Write(tg.CommanderId);
            bw.Write((byte)tg.Archetype);
            bw.Write(tg.TargetX);
            bw.Write(tg.TargetY);
            bw.Write(tg.DelayLeftSec);
        }
    }

    public void ImportState(BinaryReader br, UnitHandle[] spawnedHandles)
    {
        Reset();
        SimTimeSec = br.ReadSingle();
        int commLen = br.ReadInt32();
        for (int i = 0; i < commLen; i++)
        {
            float v = br.ReadSingle();
            if (i < _teamLastCommissionSec.Length) _teamLastCommissionSec[i] = v;
        }

        int cmdCount = Math.Clamp(br.ReadInt32(), 0, CommanderStore.MaxCommanders);
        for (int i = 0; i < cmdCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) { Store.Commanders[i].Active = 0; continue; }
            byte teamId = br.ReadByte();
            var arch = (CommanderArchetype)br.ReadByte();
            var race = (CommanderRace)br.ReadByte();
            var role = (CommanderRoleMode)br.ReadByte();
            var tier = (CommandTier)br.ReadByte();
            byte isFo = br.ReadByte(), lvl = br.ReadByte(), star = br.ReadByte();
            byte dir5 = br.ReadByte(), flipX = br.ReadByte(), af = br.ReadByte(), cast = br.ReadByte();
            int uIdx = br.ReadInt32();
            UnitHandle uh = (uint)uIdx < (uint)spawnedHandles.Length ? spawnedHandles[uIdx] : UnitHandle.Invalid;

            Store.Commanders[i] = new CommanderSlot
            {
                Active = 1,
                TeamId = teamId,
                Archetype = arch,
                Race = race,
                RoleMode = role,
                Tier = tier,
                IsFieldOfficer = isFo,
                Level = lvl,
                StarRank = star,
                Dir5 = dir5,
                FlipX = flipX,
                AnimFrame = af,
                SkillCastAnimTicks = cast,
                UnitSlot = uh.IsValid ? (short)uh.Index : (short)-1,
                UnitGen = uh.IsValid ? uh.Generation : 0u,
                AssignedSettlementId = br.ReadInt16(),
                CorpsId = br.ReadInt16(),
                PrimaryStance = (StandingOrderStance)br.ReadByte(),
                AutoToggles = (StandingOrderFlags)br.ReadByte(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                Xp = br.ReadSingle(),
                Energy = br.ReadSingle(),
                Loyalty = br.ReadSingle(),
                WoundedTimerSec = br.ReadSingle(),
                SkillQCdSec = br.ReadSingle(),
                SkillWCdSec = br.ReadSingle(),
                SkillECdSec = br.ReadSingle(),
                AttackCdSec = br.ReadSingle(),
                AnimTimerSec = br.ReadSingle(),
                BudgetCapRatio = br.ReadSingle(),
                PatrolX = br.ReadSingle(),
                PatrolY = br.ReadSingle(),
                PatrolRadius = br.ReadSingle(),
                SkillTreeBits = br.ReadUInt32(),
                TraitMask = br.ReadUInt32(),
                OriginKind = br.ReadByte(),
                WeaponVisualId = br.ReadByte(),
                ArmorVisualId = br.ReadByte(),
                MountSpeciesId = br.ReadByte(),
                GenerationNumber = br.ReadByte(),
                AgeYears = br.ReadByte(),
                ElderCounselorCount = br.ReadByte(),
                AcademyOriginId = (OfficerOriginId)br.ReadByte(),
                EpithetId = (OfficerEpithetId)br.ReadByte(),
                LearnedMentorTrait = (MentorTraitId)br.ReadByte(),
                LearnedSkillW = (OfficerSkillWId)br.ReadByte(),
                MentorCommanderId = br.ReadInt16(),
                IsElderRetired = br.ReadByte(),
                SuccessionDeferTicks = br.ReadByte(),
                SuccessionPendingTicksLeft = br.ReadUInt16(),
                DynastyNodeId = br.ReadUInt16(),
                PortraitSeed = br.ReadUInt32(),
                AgeTickAcc = br.ReadSingle(),
                RetrainCooldownSec = br.ReadSingle()
            };
            int gearBase = i * CommanderStore.GearSlotsPerCommander;
            for (int g = 0; g < CommanderStore.GearSlotsPerCommander; g++)
                Store.EquippedItems[gearBase + g] = br.ReadInt32();
        }

        int corpsCount = Math.Clamp(br.ReadInt32(), 0, CommanderStore.MaxCorps);
        for (int i = 0; i < corpsCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) { Store.Corps[i].Active = 0; continue; }
            Store.Corps[i] = new CorpsSlot
            {
                Active = 1,
                TeamId = br.ReadByte(),
                CommanderId = br.ReadInt16(),
                SupplyUsed = br.ReadUInt16(),
                SupplyCap = br.ReadUInt16(),
                Morale = br.ReadSingle(),
                RetreatTimerSec = br.ReadSingle(),
                StandingStance = (StandingOrderStance)br.ReadByte(),
                AutoToggles = (StandingOrderFlags)br.ReadByte(),
                PatrolX = br.ReadSingle(),
                PatrolY = br.ReadSingle(),
                PatrolRadius = br.ReadSingle()
            };
        }
        Store.RestoreCounts(cmdCount, corpsCount);

        for (int i = 0; i < Store.RoyalCabinet.Length; i++)
            Store.RoyalCabinet[i] = br.ReadInt16();

        int tgLen = br.ReadInt32();
        for (int i = 0; i < tgLen; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            byte tid = br.ReadByte();
            short cid = br.ReadInt16();
            var arch = (CommanderArchetype)br.ReadByte();
            float tx = br.ReadSingle(), ty = br.ReadSingle(), dl = br.ReadSingle();
            if (i < _telegraphs.Length)
            {
                _telegraphs[i] = new PendingSkillTelegraph
                {
                    Active = 1, TeamId = tid, CommanderId = cid, Archetype = arch,
                    TargetX = tx, TargetY = ty, DelayLeftSec = dl
                };
            }
        }
    }
}
