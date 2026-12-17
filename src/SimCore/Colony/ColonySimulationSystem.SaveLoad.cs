using System;
using System.IO;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    public void ExportState(BinaryWriter bw)
    {
        bw.Write(MatchSeed);
        bw.Write((byte)CurrentSeason);
        bw.Write(SeasonOverride.HasValue ? (byte)SeasonOverride.Value : (byte)255);
        bw.Write(AgeTicksPerYear);
        bw.Write(CitizenHungerRatePerSec);
        bw.Write(CitizenMoodDecayPerSec);
        bw.Write(VisualBirthCount);
        bw.Write(VisualDeathCount);
        bw.Write(TotalConvoyDeliveries);

        bw.Write(Settlements.SettlementCount);
        for (int i = 0; i < Settlements.SettlementCount; i++)
        {
            bw.Write(Settlements.Active[i]);
            if (!Settlements.Active[i]) continue;
            bw.Write(Settlements.OwnerTeam[i]);
            bw.Write((byte)Settlements.Tier[i]);
            bw.Write((byte)Settlements.Profession[i]);
            bw.Write((byte)Settlements.Stance[i]);
            bw.Write((byte)Settlements.StatusFlags[i]);
            bw.Write(Settlements.PosX[i]);
            bw.Write(Settlements.PosY[i]);
            bw.Write(Settlements.TileX[i]);
            bw.Write(Settlements.TileY[i]);
            bw.Write(Settlements.Hp[i]);
            bw.Write(Settlements.MaxHp[i]);
            bw.Write(Settlements.Prosperity[i]);
            bw.Write(Settlements.Loyalty[i]);
            bw.Write(Settlements.StockAlloy[i]);
            bw.Write(Settlements.StockFuel[i]);
            bw.Write(Settlements.StockRations[i]);
            bw.Write(Settlements.FestivalTimerSec[i]);
            bw.Write(Settlements.FestivalCooldownSec[i]);
            bw.Write(Settlements.HighProsperitySec[i]);
            bw.Write(Settlements.HallBuildingIdx[i]);

            ref readonly SettlementCohortSlot ch = ref Settlements.Cohorts[i];
            bw.Write(ch.SettlementId);
            bw.Write(ch.PopCap);
            bw.Write(ch.ChildrenCount);
            bw.Write(ch.AdultsCount);
            bw.Write(ch.EldersCount);
            bw.Write(ch.MaleAdults);
            bw.Write(ch.FemaleAdults);
            bw.Write(ch.SickCount);
            bw.Write(ch.StrikeCount);
            bw.Write(ch.AvgHunger);
            bw.Write(ch.AvgMood);
            bw.Write(ch.AvgFatigue);
            bw.Write(ch.KitchenSlots);
            bw.Write(ch.DanceSlots);
            bw.Write(ch.MedSlots);
            bw.Write(ch.FlowerBushAvail);
            bw.Write(ch.TombstoneCount);
            bw.Write(ch.EcoHeat);
            bw.Write(ch.RacePop0);
            bw.Write(ch.RacePop1);
            bw.Write(ch.RacePop2);
            bw.Write(ch.RacePop3);
            bw.Write(ch.RaceHarmony0);
            bw.Write(ch.RaceHarmony1);
            bw.Write(ch.RaceHarmony2);
            bw.Write(ch.RaceHarmony3);
            bw.Write(ch.BirthAccum);
            bw.Write(ch.DeathAccum);
        }

        bw.Write(Settlements.BuildingCount);
        for (int i = 0; i < Settlements.BuildingCount; i++)
        {
            ref readonly ColonyBuildingSlot b = ref Settlements.Buildings[i];
            bw.Write(b.Active);
            if (b.Active == 0) continue;
            bw.Write(b.TeamId);
            bw.Write(b.SettlementId);
            bw.Write((byte)b.Kind);
            bw.Write(b.PosX);
            bw.Write(b.PosY);
            bw.Write(b.TileX);
            bw.Write(b.TileY);
            bw.Write(b.Hp);
            bw.Write(b.MaxHp);
            bw.Write(b.MaxServiceSlots);
            bw.Write(b.OccupiedSlots);
            bw.Write(b.IsDepleted);
            bw.Write(b.RegrowTimerSec);
            bw.Write(b.HeartTimerSec);
        }

        bw.Write(RouteCount);
        for (int i = 0; i < RouteCount; i++)
        {
            ref readonly SupplyRouteSlot r = ref Routes[i];
            bw.Write(r.Active);
            if (r.Active == 0) continue;
            bw.Write(r.OwnerTeam);
            bw.Write(r.SourceSettlementId);
            bw.Write(r.DestSettlementId);
            bw.Write((byte)r.ResourceKind);
            bw.Write((byte)r.Flags);
            bw.Write(r.ConvoyAlive);
            bw.Write(r.Returning);
            bw.Write(r.ConvoyDir5);
            bw.Write(r.ConvoyFlipX);
            bw.Write(r.ConvoyX);
            bw.Write(r.ConvoyY);
            bw.Write(r.ConvoyHp);
            bw.Write(r.ConvoyMaxHp);
            bw.Write(r.CargoAmount);
            bw.Write(r.CargoCapacity);
            bw.Write(r.VirtualProgress01);
            bw.Write(r.RespawnTimerSec);
            bw.Write(r.LossWindowTimerSec);
            bw.Write(r.LossCountWindow);
            bw.Write(r.TripsCompleted);
        }

        bw.Write(VisualCitizenCount);
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly VisualCitizenSlot c = ref Citizens[i];
            bw.Write(c.Alive);
            if (c.Alive == 0) continue;
            bw.Write(c.TeamId);
            bw.Write(c.RaceId);
            bw.Write((byte)c.Gender);
            bw.Write(c.AgeYears);
            bw.Write(c.DeathAgeThreshold);
            bw.Write((byte)c.AgeGroup);
            bw.Write((byte)c.DiseaseId);
            bw.Write((byte)c.State);
            bw.Write((byte)c.PrevTaskState);
            bw.Write((byte)c.BubbleIcon);
            bw.Write(c.Dir5);
            bw.Write(c.FlipX);
            bw.Write(c.AnimFrame);
            bw.Write(c.ManualLocked);
            bw.Write((byte)c.JobId);
            bw.Write(c.JobLevel);
            bw.Write(c.JobManualLock);
            bw.Write(c.Pot0);
            bw.Write(c.Pot1);
            bw.Write(c.Pot2);
            bw.Write(c.Pot3);
            bw.Write(c.Pot4);
            bw.Write(c.Pot5);
            bw.Write(c.HomeSettlementId);
            bw.Write(c.TargetBuildingIdx);
            bw.Write(c.PartnerCitizenIdx);
            bw.Write(c.PosX);
            bw.Write(c.PosY);
            bw.Write(c.PrevPosX);
            bw.Write(c.PrevPosY);
            bw.Write(c.TargetX);
            bw.Write(c.TargetY);
            bw.Write(c.Hunger);
            bw.Write(c.Mood);
            bw.Write(c.Fatigue);
            bw.Write(c.Hp);
            bw.Write(c.MaxHp);
            bw.Write(c.JobXp);
            bw.Write(c.AgeTickAcc);
            bw.Write(c.StateTimerSec);
            bw.Write(c.CourtshipCdSec);
            bw.Write(c.AnimTimerSec);
            bw.Write(c.MoveSpeed);
        }
    }

    public void ImportState(BinaryReader br, SimWorld world)
    {
        Settlements.Clear();
        Array.Clear(Routes);
        Array.Clear(Citizens);
        ClearAllCareerXp();
        Array.Clear(PendingDispatches);
        PendingDispatchCount = 0;

        MatchSeed = br.ReadInt32();
        CurrentSeason = (SeasonKind)br.ReadByte();
        byte ov = br.ReadByte();
        SeasonOverride = ov == 255 ? null : (SeasonKind)ov;
        AgeTicksPerYear = br.ReadSingle();
        CitizenHungerRatePerSec = br.ReadSingle();
        CitizenMoodDecayPerSec = br.ReadSingle();
        VisualBirthCount = br.ReadInt32();
        VisualDeathCount = br.ReadInt32();
        TotalConvoyDeliveries = br.ReadInt32();

        int settCount = Math.Clamp(br.ReadInt32(), 0, SettlementStore.MaxSettlements);
        for (int i = 0; i < settCount; i++)
        {
            bool active = br.ReadBoolean();
            Settlements.Active[i] = active;
            if (!active) continue;
            Settlements.OwnerTeam[i] = br.ReadByte();
            Settlements.Tier[i] = (SettlementTier)br.ReadByte();
            Settlements.Profession[i] = (SettlementProfession)br.ReadByte();
            Settlements.Stance[i] = (CharterStance)br.ReadByte();
            Settlements.StatusFlags[i] = (SettlementStatusFlags)br.ReadByte();
            Settlements.PosX[i] = br.ReadSingle();
            Settlements.PosY[i] = br.ReadSingle();
            Settlements.TileX[i] = br.ReadInt32();
            Settlements.TileY[i] = br.ReadInt32();
            Settlements.Hp[i] = br.ReadSingle();
            Settlements.MaxHp[i] = br.ReadSingle();
            Settlements.Prosperity[i] = br.ReadSingle();
            Settlements.Loyalty[i] = br.ReadSingle();
            Settlements.StockAlloy[i] = br.ReadSingle();
            Settlements.StockFuel[i] = br.ReadSingle();
            Settlements.StockRations[i] = br.ReadSingle();
            Settlements.FestivalTimerSec[i] = br.ReadSingle();
            Settlements.FestivalCooldownSec[i] = br.ReadSingle();
            Settlements.HighProsperitySec[i] = br.ReadSingle();
            Settlements.HallBuildingIdx[i] = br.ReadInt32();

            ref var ch = ref Settlements.Cohorts[i];
            ch.SettlementId = br.ReadUInt16();
            ch.PopCap = br.ReadUInt16();
            ch.ChildrenCount = br.ReadUInt16();
            ch.AdultsCount = br.ReadUInt16();
            ch.EldersCount = br.ReadUInt16();
            ch.MaleAdults = br.ReadUInt16();
            ch.FemaleAdults = br.ReadUInt16();
            ch.SickCount = br.ReadUInt16();
            ch.StrikeCount = br.ReadUInt16();
            ch.AvgHunger = br.ReadByte();
            ch.AvgMood = br.ReadByte();
            ch.AvgFatigue = br.ReadByte();
            ch.KitchenSlots = br.ReadByte();
            ch.DanceSlots = br.ReadByte();
            ch.MedSlots = br.ReadByte();
            ch.FlowerBushAvail = br.ReadByte();
            ch.TombstoneCount = br.ReadByte();
            ch.EcoHeat = br.ReadByte();
            ch.RacePop0 = br.ReadUInt16();
            ch.RacePop1 = br.ReadUInt16();
            ch.RacePop2 = br.ReadUInt16();
            ch.RacePop3 = br.ReadUInt16();
            ch.RaceHarmony0 = br.ReadByte();
            ch.RaceHarmony1 = br.ReadByte();
            ch.RaceHarmony2 = br.ReadByte();
            ch.RaceHarmony3 = br.ReadByte();
            ch.BirthAccum = br.ReadSingle();
            ch.DeathAccum = br.ReadSingle();
        }

        int bldCount = Math.Clamp(br.ReadInt32(), 0, SettlementStore.MaxColonyBuildings);
        for (int i = 0; i < bldCount; i++)
        {
            byte active = br.ReadByte();
            if (active == 0) continue;
            Settlements.Buildings[i] = new ColonyBuildingSlot
            {
                Active = active,
                TeamId = br.ReadByte(),
                SettlementId = br.ReadUInt16(),
                Kind = (ColonyBuildingKind)br.ReadByte(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                TileX = br.ReadInt32(),
                TileY = br.ReadInt32(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                MaxServiceSlots = br.ReadByte(),
                OccupiedSlots = br.ReadByte(),
                IsDepleted = br.ReadByte(),
                FootprintRegistered = 0,
                RegrowTimerSec = br.ReadSingle(),
                HeartTimerSec = br.ReadSingle()
            };
        }
        Settlements.RestoreCounts(settCount, bldCount);
        Settlements.SyncBuildingFootprints(world);

        RouteCount = Math.Clamp(br.ReadInt32(), 0, MaxSupplyRoutes);
        for (int i = 0; i < RouteCount; i++)
        {
            byte active = br.ReadByte();
            if (active == 0) continue;
            Routes[i] = new SupplyRouteSlot
            {
                Active = active,
                OwnerTeam = br.ReadByte(),
                SourceSettlementId = br.ReadUInt16(),
                DestSettlementId = br.ReadUInt16(),
                ResourceKind = (ColonyResourceKind)br.ReadByte(),
                Flags = (SupplyRouteFlags)br.ReadByte(),
                ConvoyAlive = br.ReadByte(),
                Returning = br.ReadByte(),
                ConvoyDir5 = br.ReadByte(),
                ConvoyFlipX = br.ReadByte(),
                ConvoyX = br.ReadSingle(),
                ConvoyY = br.ReadSingle(),
                ConvoyHp = br.ReadSingle(),
                ConvoyMaxHp = br.ReadSingle(),
                CargoAmount = br.ReadSingle(),
                CargoCapacity = br.ReadSingle(),
                VirtualProgress01 = br.ReadSingle(),
                RespawnTimerSec = br.ReadSingle(),
                LossWindowTimerSec = br.ReadSingle(),
                LossCountWindow = br.ReadByte(),
                TripsCompleted = br.ReadUInt16()
            };
        }

        VisualCitizenCount = Math.Clamp(br.ReadInt32(), 0, MaxVisualCitizens);
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            byte alive = br.ReadByte();
            if (alive == 0) continue;
            Citizens[i] = new VisualCitizenSlot
            {
                Alive = alive,
                TeamId = br.ReadByte(),
                RaceId = br.ReadByte(),
                Gender = (CitizenGender)br.ReadByte(),
                AgeYears = br.ReadByte(),
                DeathAgeThreshold = br.ReadByte(),
                AgeGroup = (CitizenAgeGroup)br.ReadByte(),
                DiseaseId = (CitizenDisease)br.ReadByte(),
                State = (CitizenState)br.ReadByte(),
                PrevTaskState = (CitizenState)br.ReadByte(),
                BubbleIcon = (CitizenBubble)br.ReadByte(),
                Dir5 = br.ReadByte(),
                FlipX = br.ReadByte(),
                AnimFrame = br.ReadByte(),
                ManualLocked = br.ReadByte(),
                JobId = (CitizenJobKind)br.ReadByte(),
                JobLevel = br.ReadByte(),
                JobManualLock = br.ReadByte(),
                Pot0 = br.ReadByte(),
                Pot1 = br.ReadByte(),
                Pot2 = br.ReadByte(),
                Pot3 = br.ReadByte(),
                Pot4 = br.ReadByte(),
                Pot5 = br.ReadByte(),
                HomeSettlementId = br.ReadUInt16(),
                TargetBuildingIdx = br.ReadInt16(),
                PartnerCitizenIdx = br.ReadInt16(),
                PosX = br.ReadSingle(),
                PosY = br.ReadSingle(),
                PrevPosX = br.ReadSingle(),
                PrevPosY = br.ReadSingle(),
                TargetX = br.ReadSingle(),
                TargetY = br.ReadSingle(),
                Hunger = br.ReadSingle(),
                Mood = br.ReadSingle(),
                Fatigue = br.ReadSingle(),
                Hp = br.ReadSingle(),
                MaxHp = br.ReadSingle(),
                JobXp = br.ReadSingle(),
                AgeTickAcc = br.ReadSingle(),
                StateTimerSec = br.ReadSingle(),
                CourtshipCdSec = br.ReadSingle(),
                AnimTimerSec = br.ReadSingle(),
                MoveSpeed = br.ReadSingle()
            };
        }
    }

    public void ExportV18LevelsAndWards(BinaryWriter bw)
    {
        bw.Write(Settlements.SettlementCount);
        for (int i = 0; i < Settlements.SettlementCount; i++)
        {
            if (!Settlements.Active[i]) continue;
            bw.Write(Settlements.MainHallLevel[i]);
            bw.Write(Settlements.IsMainHallUpgrading[i]);
            bw.Write(Settlements.MainHallUpgradeDurationSec[i]);
            bw.Write(Settlements.MainHallUpgradeRemainingSec[i]);
        }

        bw.Write(Settlements.BuildingCount);
        for (int i = 0; i < Settlements.BuildingCount; i++)
        {
            ref readonly var b = ref Settlements.Buildings[i];
            if (b.Active == 0) continue;
            bw.Write(b.Level);
            bw.Write(b.IsUpgrading);
            bw.Write(b.UpgradeDurationSec);
            bw.Write(b.UpgradeRemainingSec);
        }
    }

    public void ImportV18LevelsAndWards(BinaryReader br)
    {
        int activeUpg = 0;
        int sCount = Math.Clamp(br.ReadInt32(), 0, SettlementStore.MaxSettlements);
        for (int i = 0; i < sCount; i++)
        {
            if (!Settlements.Active[i]) continue;
            Settlements.MainHallLevel[i] = Math.Clamp(br.ReadByte(), (byte)1, SettlementStore.MaxMainHallLevel);
            Settlements.IsMainHallUpgrading[i] = br.ReadByte();
            Settlements.MainHallUpgradeDurationSec[i] = br.ReadSingle();
            Settlements.MainHallUpgradeRemainingSec[i] = br.ReadSingle();
            if (Settlements.IsMainHallUpgrading[i] != 0) activeUpg++;
        }

        int bCount = Math.Clamp(br.ReadInt32(), 0, SettlementStore.MaxColonyBuildings);
        for (int i = 0; i < bCount; i++)
        {
            if (Settlements.Buildings[i].Active == 0) continue;
            Settlements.Buildings[i].Level = Math.Clamp(br.ReadByte(), (byte)1, SettlementStore.MaxWardBannerLevel);
            Settlements.Buildings[i].IsUpgrading = br.ReadByte();
            Settlements.Buildings[i].UpgradeDurationSec = br.ReadSingle();
            Settlements.Buildings[i].UpgradeRemainingSec = br.ReadSingle();
            if (Settlements.Buildings[i].Kind == ColonyBuildingKind.WardBanner && Settlements.Buildings[i].IsUpgrading != 0) activeUpg++;
        }
        _activeUpgradeCount = activeUpg;
    }
}
