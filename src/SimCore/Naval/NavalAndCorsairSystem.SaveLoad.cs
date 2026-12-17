using System;
using System.Collections.Generic;
using System.IO;

namespace AetherCrown.SimCore.Naval;

public sealed partial class NavalAndCorsairSystem
{
    public void ExportState(BinaryWriter bw, IReadOnlyList<int> savedSlots)
    {
        bw.Write((byte)CurrentTide);
        bw.Write(TideTicksLeft);
        bw.Write(TidalWarningSent);

        bw.Write(HavenCount);
        for (int i = 0; i < HavenCount; i++)
        {
            ref readonly var h = ref Havens[i];
            bw.Write(h.Active);
            if (h.Active == 0) continue;
            bw.Write(h.Alive);
            bw.Write(h.Tier);
            bw.Write(h.SkyHaven);
            bw.Write(h.FirstClearClaimed);
            bw.Write(h.TeamId);
            bw.Write(h.NemesisCommanderId);
            bw.Write(h.WorldX);
            bw.Write(h.WorldY);
            bw.Write(h.Hp);
            bw.Write(h.MaxHp);
            bw.Write(h.PlunderPoolCrowns);
            bw.Write(h.PlunderCapCrowns);
            bw.Write(h.RespawnTicksLeft);
            bw.Write(h.MarqueTargetTeam);
            bw.Write(h.MarqueSponsorTeam);
            bw.Write((byte)h.MarqueTier);
            bw.Write(h.MarqueTicksLeft);
            bw.Write(h.RaidCooldownTicks);
        }

        bw.Write(SeaMineCount);
        for (int i = 0; i < SeaMineCount; i++)
        {
            ref readonly var m = ref SeaMines[i];
            bw.Write(m.Active);
            if (m.Active == 0) continue;
            bw.Write(m.TeamId);
            bw.Write(m.Alliance);
            bw.Write(m.WorldX);
            bw.Write(m.WorldY);
            bw.Write(m.TriggerRadiusPx);
            bw.Write(m.Damage);
        }

        bw.Write(SonarBuoyCount);
        for (int i = 0; i < SonarBuoyCount; i++)
        {
            ref readonly var b = ref SonarBuoys[i];
            bw.Write(b.Active);
            if (b.Active == 0) continue;
            bw.Write(b.TeamId);
            bw.Write(b.Alliance);
            bw.Write(b.WorldX);
            bw.Write(b.WorldY);
            bw.Write(b.RevealRadiusPx);
            bw.Write(b.Hp);
            bw.Write(b.MaxHp);
        }

        bw.Write(SalvageCrateCount);
        for (int i = 0; i < SalvageCrateCount; i++)
        {
            ref readonly var c = ref SalvageCrates[i];
            bw.Write(c.Active);
            if (c.Active == 0) continue;
            bw.Write(c.ResourceKind);
            bw.Write(c.WorldX);
            bw.Write(c.WorldY);
            bw.Write(c.Amount);
            bw.Write(c.RemainingTicks);
        }

        bw.Write(OffshoreSpireCount);
        for (int i = 0; i < OffshoreSpireCount; i++)
        {
            ref readonly var s = ref OffshoreSpires[i];
            bw.Write(s.Active);
            if (s.Active == 0) continue;
            bw.Write(s.OwnerTeam);
            bw.Write(s.WorldX);
            bw.Write(s.WorldY);
            bw.Write(s.Hp);
            bw.Write(s.MaxHp);
            bw.Write(s.Shield);
            bw.Write(s.MaxShield);
            bw.Write(s.IncomeAccumSec);
        }

        for (int i = 0; i < TributeImmunityUntilTick.Length; i++)
            bw.Write(TributeImmunityUntilTick[i]);
        for (int i = 0; i < EconomyAndBuildSystem.MaxTeams; i++)
        {
            bw.Write(UnlockedMoonBrig[i]);
            bw.Write(UnlockedCloudPhantom[i]);
        }

        int subCount = 0;
        for (int i = 0; i < savedSlots.Count; i++)
            if (SubStamina[savedSlots[i]].Active != 0) subCount++;
        bw.Write(subCount);
        for (int i = 0; i < savedSlots.Count; i++)
        {
            int s = savedSlots[i];
            if (SubStamina[s].Active == 0) continue;
            bw.Write(i);
            bw.Write(SubStamina[s].IsRecharging);
            bw.Write(SubStamina[s].StaminaTicks);
        }
    }

    public void ImportState(BinaryReader br, SimWorld world, UnitHandle[] spawnedHandles)
    {
        var savedTide = (TidalPhase)br.ReadByte();
        int ticksLeft = br.ReadInt32();
        TidalWarningSent = br.ReadByte();
        if (CurrentTide != savedTide)
        {
            CurrentTide = savedTide;
            if (world.CurrentMap != null && TidalShoalCount > 0)
                ApplyTidalTerrainFlip(world, savedTide);
        }
        TideTicksLeft = ticksLeft;

        HavenCount = Math.Clamp(br.ReadInt32(), 0, MaxHavens);
        Array.Clear(Havens);
        for (int i = 0; i < HavenCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            Havens[i] = new CorsairHavenState
            {
                Active = 1,
                Alive = br.ReadByte(),
                Tier = br.ReadByte(),
                SkyHaven = br.ReadByte(),
                FirstClearClaimed = br.ReadByte(),
                TeamId = br.ReadByte(),
                NemesisCommanderId = br.ReadUInt16(),
                WorldX = br.ReadSingle(),
                WorldY = br.ReadSingle(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                PlunderPoolCrowns = br.ReadUInt32(),
                PlunderCapCrowns = br.ReadUInt32(),
                RespawnTicksLeft = br.ReadUInt32(),
                MarqueTargetTeam = br.ReadUInt16(),
                MarqueSponsorTeam = br.ReadUInt16(),
                MarqueTier = (MarqueTier)br.ReadByte(),
                MarqueTicksLeft = br.ReadUInt16(),
                RaidCooldownTicks = br.ReadUInt16()
            };
        }

        SeaMineCount = Math.Clamp(br.ReadInt32(), 0, MaxSeaMines);
        Array.Clear(SeaMines);
        for (int i = 0; i < SeaMineCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            SeaMines[i] = new SeaMineSlot
            {
                Active = 1, TeamId = br.ReadByte(), Alliance = br.ReadUInt16(),
                WorldX = br.ReadSingle(), WorldY = br.ReadSingle(),
                TriggerRadiusPx = br.ReadSingle(), Damage = br.ReadSingle()
            };
        }

        SonarBuoyCount = Math.Clamp(br.ReadInt32(), 0, MaxSonarBuoys);
        Array.Clear(SonarBuoys);
        for (int i = 0; i < SonarBuoyCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            SonarBuoys[i] = new SonarBuoySlot
            {
                Active = 1, TeamId = br.ReadByte(), Alliance = br.ReadUInt16(),
                WorldX = br.ReadSingle(), WorldY = br.ReadSingle(),
                RevealRadiusPx = br.ReadSingle(), Hp = br.ReadSingle(), MaxHp = br.ReadSingle()
            };
        }

        SalvageCrateCount = Math.Clamp(br.ReadInt32(), 0, MaxSalvageCrates);
        Array.Clear(SalvageCrates);
        for (int i = 0; i < SalvageCrateCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            SalvageCrates[i] = new SalvageCrateSlot
            {
                Active = 1, ResourceKind = br.ReadByte(),
                WorldX = br.ReadSingle(), WorldY = br.ReadSingle(),
                Amount = br.ReadSingle(), RemainingTicks = br.ReadUInt16()
            };
        }

        OffshoreSpireCount = Math.Clamp(br.ReadInt32(), 0, MaxOffshoreSpires);
        Array.Clear(OffshoreSpires);
        for (int i = 0; i < OffshoreSpireCount; i++)
        {
            byte act = br.ReadByte();
            if (act == 0) continue;
            OffshoreSpires[i] = new OffshoreSpireSlot
            {
                Active = 1, OwnerTeam = br.ReadSByte(),
                WorldX = br.ReadSingle(), WorldY = br.ReadSingle(),
                Hp = br.ReadSingle(), MaxHp = br.ReadSingle(),
                Shield = br.ReadSingle(), MaxShield = br.ReadSingle(),
                IncomeAccumSec = br.ReadSingle()
            };
        }

        for (int i = 0; i < TributeImmunityUntilTick.Length; i++)
            TributeImmunityUntilTick[i] = br.ReadUInt32();
        for (int i = 0; i < EconomyAndBuildSystem.MaxTeams; i++)
        {
            UnlockedMoonBrig[i] = br.ReadByte();
            UnlockedCloudPhantom[i] = br.ReadByte();
        }

        Array.Clear(SubStamina);
        int subCount = br.ReadInt32();
        for (int k = 0; k < subCount; k++)
        {
            int uIdx = br.ReadInt32();
            byte rech = br.ReadByte();
            ushort stam = br.ReadUInt16();
            if ((uint)uIdx < (uint)spawnedHandles.Length && spawnedHandles[uIdx].IsValid)
            {
                SubStamina[spawnedHandles[uIdx].Index] = new SubmarineStaminaState
                {
                    Active = 1, IsRecharging = rech, StaminaTicks = stam
                };
            }
        }
    }
}
