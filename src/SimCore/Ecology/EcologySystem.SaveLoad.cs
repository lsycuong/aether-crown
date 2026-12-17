using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

public sealed partial class EcologySystem
{
    public void ExportState(BinaryWriter bw, Dictionary<int, int> slotToIdx)
    {
        bw.Write((byte)Season.CurrentSeason);
        bw.Write(Season.TransitionRowCursor);
        bw.Write(Season.SeasonTicksLeft);
        bw.Write(Season.SeasonDurationTicks);
        bw.Write(Season.SeasonRngState);
        bw.Write(Season.WinterSnowFactor);
        bw.Write(Season.BlizzardActive);
        bw.Write(Season.MiracleWarmthTicks);

        bw.Write((byte)Eclipse.Phase);
        bw.Write(Eclipse.CycleDurationTicks);
        bw.Write(Eclipse.CycleTicksRemaining);
        bw.Write(Eclipse.ActiveTicksRemaining);
        bw.Write(Eclipse.WaveIndex);
        bw.Write(Eclipse.EclipseCount);
        bw.Write(Eclipse.HarvestClaimedForCycle);
        bw.Write(Eclipse.SettlementsDamagedInEclipse);

        bw.Write(RngState);
        bw.Write(HiveCount);
        for (int i = 0; i < HiveCount; i++)
        {
            ref readonly var h = ref Hives[i];
            bw.Write(h.Active);
            if (h.Active == 0) continue;
            bw.Write(h.HiveId);
            bw.Write(h.TeamId);
            bw.Write(h.UnitSlot >= 0 && slotToIdx.TryGetValue(h.UnitSlot, out int uIdx) ? uIdx : -1);
            bw.Write((byte)h.Archetype);
            bw.Write(h.BiomeId);
            bw.Write(h.Tier);
            bw.Write(h.RegionId);
            bw.Write((byte)h.MutationMask);
            bw.Write(h.PosX);
            bw.Write(h.PosY);
            bw.Write(h.Hp);
            bw.Write(h.MaxHp);
            bw.Write(h.Biomass);
            bw.Write(h.Resist0); bw.Write(h.Resist1); bw.Write(h.Resist2); bw.Write(h.Resist3); bw.Write(h.Resist4);
        }

        bw.Write(MaxBossEncounters);
        for (int i = 0; i < MaxBossEncounters; i++)
        {
            ref readonly var b = ref Bosses[i];
            bw.Write(b.Active);
            if (b.Active == 0) continue;
            bw.Write((byte)b.BossKind);
            bw.Write(b.PhaseIndex);
            bw.Write(b.IsGrounded);
            bw.Write(b.BossSlot >= 0 && slotToIdx.TryGetValue(b.BossSlot, out int bIdx) ? bIdx : -1);
            bw.Write(b.AnchorX);
            bw.Write(b.AnchorY);
            bw.Write(b.WingBreakAccum);
            bw.Write(b.StaggeredTicks);
            bw.Write(b.InterruptRemainingTicks);
            bw.Write(b.ActiveObjectiveCount);
        }

        bw.Write(TeamLoot.Length);
        for (int t = 0; t < TeamLoot.Length; t++)
        {
            ref readonly var l = ref TeamLoot[t];
            bw.Write(l.GloryTokens);
            bw.Write(l.CrystalCores);
            bw.Write(l.RelicShards);
            bw.Write(l.EquipmentDrops);
            bw.Write(l.MythicMaterials);
            for (int b = 0; b < 8; b++) bw.Write(l.GetPity(b));
            for (int e = 0; e < 15; e++) bw.Write(l.GetEggCount((EggKind)e));
        }
    }

    public void ImportState(BinaryReader br, UnitStore store, UnitHandle[] spawnedHandles)
    {
        Season.CurrentSeason = (SeasonKind)br.ReadByte();
        Season.TransitionRowCursor = br.ReadUInt16();
        Season.SeasonTicksLeft = br.ReadInt32();
        Season.SeasonDurationTicks = br.ReadInt32();
        Season.SeasonRngState = br.ReadUInt64();
        Season.WinterSnowFactor = br.ReadSingle();
        Season.BlizzardActive = br.ReadByte();
        Season.MiracleWarmthTicks = br.ReadInt32();

        Eclipse.Phase = (BloodEclipsePhase)br.ReadByte();
        Eclipse.CycleDurationTicks = br.ReadInt32();
        Eclipse.CycleTicksRemaining = br.ReadInt32();
        Eclipse.ActiveTicksRemaining = br.ReadInt32();
        Eclipse.WaveIndex = br.ReadByte();
        Eclipse.EclipseCount = br.ReadUInt16();
        Eclipse.HarvestClaimedForCycle = br.ReadByte();
        Eclipse.SettlementsDamagedInEclipse = br.ReadByte();

        RngState = br.ReadUInt64();
        Array.Fill(UnitSlotToHiveIdx, (sbyte)-1);
        Array.Fill(UnitSlotToBossIdx, (sbyte)-1);
        Array.Fill(UnitSlotToObjBossIdx, (sbyte)-1);
        Array.Fill(UnitSlotSpawnedByHiveIdx, (sbyte)-1);

        HiveCount = Math.Clamp(br.ReadInt32(), 0, MaxHives);
        for (int i = 0; i < HiveCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) { Hives[i].Active = 0; continue; }
            ushort hid = br.ReadUInt16();
            byte tid = br.ReadByte();
            int uIdx = br.ReadInt32();
            UnitHandle uh = (uint)uIdx < (uint)spawnedHandles.Length ? spawnedHandles[uIdx] : UnitHandle.Invalid;
            Hives[i] = new HiveState
            {
                Active = 1,
                HiveId = hid,
                TeamId = tid,
                UnitSlot = uh.IsValid ? uh.Index : -1,
                UnitGen = uh.IsValid ? uh.Generation : 0u,
                Archetype = (HiveArchetypeKind)br.ReadByte(),
                BiomeId = br.ReadByte(),
                Tier = br.ReadByte(),
                RegionId = br.ReadByte(),
                MutationMask = (MonsterMutationMask)br.ReadByte(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                Biomass = br.ReadSingle(),
                Resist0 = br.ReadByte(),
                Resist1 = br.ReadByte(),
                Resist2 = br.ReadByte(),
                Resist3 = br.ReadByte(),
                Resist4 = br.ReadByte()
            };
            if (uh.IsValid) UnitSlotToHiveIdx[uh.Index] = (sbyte)i;
        }

        int bossMax = br.ReadInt32();
        ActiveBossCount = 0;
        for (int i = 0; i < bossMax; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) { if (i < MaxBossEncounters) Bosses[i].Active = 0; continue; }
            var bk = (WorldBossKind)br.ReadByte();
            byte phase = br.ReadByte();
            byte grd = br.ReadByte();
            int bIdx = br.ReadInt32();
            float ax = br.ReadSingle();
            float ay = br.ReadSingle();
            float wb = br.ReadSingle();
            ushort stg = br.ReadUInt16();
            ushort itr = br.ReadUInt16();
            ushort objC = br.ReadUInt16();
            if (i >= MaxBossEncounters) continue;
            UnitHandle bh = (uint)bIdx < (uint)spawnedHandles.Length ? spawnedHandles[bIdx] : UnitHandle.Invalid;
            Bosses[i] = new BossEncounterState
            {
                Active = 1,
                BossKind = bk,
                PhaseIndex = phase,
                IsGrounded = grd,
                BossSlot = bh.IsValid ? bh.Index : -1,
                BossGen = bh.IsValid ? bh.Generation : 0u,
                AnchorX = ax,
                AnchorY = ay,
                WingBreakAccum = wb,
                StaggeredTicks = stg,
                InterruptRemainingTicks = itr,
                ActiveObjectiveCount = objC
            };
            Bosses[i].ClearObjectives();
            if (bh.IsValid)
            {
                UnitSlotToBossIdx[bh.Index] = (sbyte)i;
                ActiveBossCount++;
            }
        }

        int lootLen = br.ReadInt32();
        for (int t = 0; t < lootLen; t++)
        {
            int g = br.ReadInt32(), c = br.ReadInt32(), r = br.ReadInt32(), eq = br.ReadInt32(), mm = br.ReadInt32();
            if (t < TeamLoot.Length)
            {
                TeamLoot[t] = new TeamEcologyLootState
                {
                    GloryTokens = g,
                    CrystalCores = c,
                    RelicShards = r,
                    EquipmentDrops = eq,
                    MythicMaterials = mm
                };
            }
            for (int b = 0; b < 8; b++)
            {
                byte p = br.ReadByte();
                if (t < TeamLoot.Length) TeamLoot[t].SetPity(b, p);
            }
            for (int e = 0; e < 15; e++)
            {
                ushort cnt = br.ReadUInt16();
                if (t < TeamLoot.Length && cnt > 0) TeamLoot[t].AddEgg((EggKind)e, cnt);
            }
        }
    }
}
