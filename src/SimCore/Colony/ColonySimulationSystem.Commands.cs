using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.UI;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    public bool CancelCitizenCurrentTask(int citizenIndex, bool lockManualIdle = true)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0) return false;

        ReleaseCitizenBuildingSlot(ref u);
        u.PartnerCitizenIdx = -1;
        ref ActorMotionState m = ref Motions.CitizenMotions[citizenIndex];
        m.FarmTargetPropSlot = -1;
        m.HuntTargetKind = 0;
        m.HuntTargetSlot = -1;
        m.MotionFlags = 0;
        _citizenCarcassGen[citizenIndex] = 0;
        if (m.AnimState == (byte)CharacterAnimState.Attack)
            ActorMotionSystem.Revive(ref m, in u.Profile, _actorStore?.Catalog);
        Motions.ClearCitizenPathState(citizenIndex);
        if (_boundWorld != null)
            _boundWorld.SkillCombatOrNull?.CancelActorCombat(_boundWorld, Combat.ActorBuffCooldownStore.CitizenToActorIndex(citizenIndex));

        u.TargetX = u.PosX;
        u.TargetY = u.PosY;
        u.StateTimerSec = 0f;
        u.PrevTaskState = lockManualIdle ? CitizenState.Idle : CitizenState.Work;
        u.State = CitizenState.Idle;
        u.BubbleIcon = u.AgeGroup == CitizenAgeGroup.Elder ? CitizenBubble.Elder : CitizenBubble.None;
        u.ManualLocked = (byte)(lockManualIdle ? 1 : 0);
        return true;
    }

    public bool ReleaseCitizenManualLock(int citizenIndex)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0 || u.ManualLocked == 0) return false;

        u.ManualLocked = 0;
        Motions.CitizenMotions[citizenIndex].MotionFlags = 0;
        u.PrevTaskState = CitizenState.Work;
        if (u.State == CitizenState.Idle)
            u.State = u.AgeGroup == CitizenAgeGroup.Child ? CitizenState.ChildPlay : CitizenState.Work;
        return true;
    }

    public bool TryCommandVisualCitizenMove(int citizenIndex, float worldX, float worldY)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0) return false;
        if (u.State == CitizenState.Strike) return false; // Strikers refuse player orders!

        CancelCitizenCurrentTask(citizenIndex, lockManualIdle: true);
        if (_boundWorld != null)
            ClampPointOutsideObstaclesFast(_boundWorld, ref worldX, ref worldY, CitizenCollisionRadius);
        u.TargetX = worldX;
        u.TargetY = worldY;
        u.PrevTaskState = CitizenState.Idle;
        u.State = CitizenState.Move;
        u.ManualLocked = 1;
        return true;
    }

    public bool TryUpgradeSettlement(SimWorld world, int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;
        SettlementTier cur = Settlements.Tier[sid];
        if (cur >= SettlementTier.CitadelT3) return false;

        float alloyCost = SettlementStore.GetUpgradeAlloyCost(cur);
        double crownsCost = SettlementStore.GetUpgradeCrownsCost(cur);
        TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < crownsCost || Settlements.StockAlloy[sid] < alloyCost)
                return false;
            team.Credits -= crownsCost;
            Settlements.StockAlloy[sid] -= alloyCost;
        }

        SettlementTier next = (SettlementTier)((int)cur + 1);
        Settlements.Tier[sid] = next;
        byte minLvForTier = SettlementStore.GetDefaultHallLevelForTier(next);
        if (Settlements.MainHallLevel[sid] < minLvForTier)
            Settlements.MainHallLevel[sid] = minLvForTier;
        Settlements.MaxHp[sid] = MathF.Max(SettlementStore.GetTierMaxHp(next), SettlementStore.GetMainHallMaxHp(Settlements.MainHallLevel[sid]));
        Settlements.Hp[sid] = Settlements.MaxHp[sid];
        int hallIdx = Settlements.HallBuildingIdx[sid];
        if (hallIdx >= 0 && hallIdx < Settlements.BuildingCount)
        {
            ref var hb = ref Settlements.Buildings[hallIdx];
            hb.Level = Settlements.MainHallLevel[sid]; hb.MaxHp = Settlements.MaxHp[sid]; hb.Hp = Settlements.MaxHp[sid]; hb.FootprintRegistered = 0;
        }
        Settlements.SyncBuildingFootprints(world);
        Settlements.RecalculateSettlementInfrastructure(sid);
        world.Combat.RecentSounds.Add(new SoundEvent("dynasty_succession_bell", Settlements.PosX[sid], Settlements.PosY[sid]));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, Settlements.PosX[sid], Settlements.PosY[sid], Settlements.PosX[sid], Settlements.PosY[sid], 84f, Settlements.OwnerTeam[sid], 0.85f, 0xFFDD66FFu));
        return true;
    }

    public static void GetColonyBuildingCost(ColonyBuildingKind kind, out float alloyCost, out double crownsCost)
    {
        (alloyCost, crownsCost) = kind switch
        {
            ColonyBuildingKind.SettlementHall => (220f, 300.0),
            ColonyBuildingKind.Tent => (45f, 25.0),
            ColonyBuildingKind.Farm4Season => (55f, 35.0),
            ColonyBuildingKind.Kitchen => (65f, 40.0),
            ColonyBuildingKind.DanceFloor => (95f, 70.0),
            ColonyBuildingKind.HospitalSanctum => (130f, 110.0),
            ColonyBuildingKind.Cemetery => (50f, 35.0),
            ColonyBuildingKind.FlowerBush => (10f, 5.0),
            ColonyBuildingKind.Hatchery => (110f, 90.0),
            ColonyBuildingKind.BreedingPen => (240f, 180.0),
            ColonyBuildingKind.GrandSanctum => (220f, 200.0),
            ColonyBuildingKind.Wayshrine => (55f, 40.0),
            ColonyBuildingKind.WardBanner => (80f, 90.0),
            _ => (60f, 40.0)
        };
    }

    public bool SetKitchenMealMode(int sid, byte mode)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;
        Settlements.KitchenMealMode[sid] = Math.Clamp(mode, (byte)0, (byte)2);
        return true;
    }

    public bool CanPlaceColonyBuildingAtWorld(SimWorld world, int sid, ColonyBuildingKind kind, float wx, float wy)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid] || world.CurrentMap == null)
            return false;
        if (wx < 36f || wy < 36f || wx > world.CurrentMap.WorldWidth - 36f || wy > world.CurrentMap.WorldHeight - 36f)
            return false;

        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        if (!world.Pathing.GetLayer(MovementType.Building).IsPassable(tx, ty))
            return false;

        if (kind == ColonyBuildingKind.SettlementHall)
        {
            if (SingleMainHallPerTeam && Settlements.CountTeamSettlements(Settlements.OwnerTeam[sid]) >= 1)
                return false;
            for (int i = 0; i < Settlements.SettlementCount; i++)
            {
                if (!Settlements.Active[i]) continue;
                float hdx = Settlements.PosX[i] - wx, hdy = Settlements.PosY[i] - wy;
                if (hdx * hdx + hdy * hdy < 360f * 360f) return false;
            }
            for (int i = 0; i < Settlements.BuildingCount; i++)
            {
                ref readonly var b = ref Settlements.Buildings[i];
                if (b.Active == 0 || b.Kind == ColonyBuildingKind.FlowerBush) continue;
                float dx = b.PosX - wx, dy = b.PosY - wy;
                if (dx * dx + dy * dy < 72f * 72f) return false;
            }
            return true;
        }

        float maxR = SettlementStore.GetSupplyRadiusPx(Settlements.Tier[sid]) + 80f;
        float sdx = wx - Settlements.PosX[sid], sdy = wy - Settlements.PosY[sid];
        bool inRange = sdx * sdx + sdy * sdy <= maxR * maxR;
        if (!inRange && kind == ColonyBuildingKind.WardBanner)
        {
            // Ward Banners can be chained outward adjacent to any existing ward of the same team!
            float chainMargin = SettlementStore.GetWardBannerHalfExtentPx(1) + 120f;
            inRange = Settlements.IsPointNearTeamWard(Settlements.OwnerTeam[sid], wx, wy, chainMargin);
        }
        if (!inRange)
            return false;

        float minSep = kind == ColonyBuildingKind.Farm4Season ? 52f : 44f;
        for (int i = 0; i < Settlements.BuildingCount; i++)
        {
            ref readonly var b = ref Settlements.Buildings[i];
            if (b.Active == 0 || b.Kind == ColonyBuildingKind.FlowerBush) continue;
            float dx = b.PosX - wx, dy = b.PosY - wy;
            if (dx * dx + dy * dy < minSep * minSep) return false;
        }
        return true;
    }

    public int TryConstructColonyBuildingAtWorld(SimWorld world, int sid, ColonyBuildingKind kind, float wx, float wy)
    {
        if (!CanPlaceColonyBuildingAtWorld(world, sid, kind, wx, wy)) return -1;
        GetColonyBuildingCost(kind, out float alloyCost, out double crownsCost);
        byte ownerTeam = Settlements.OwnerTeam[sid];
        TeamState team = world.Economy.GetTeam(ownerTeam);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < crownsCost || Settlements.StockAlloy[sid] < alloyCost)
                return -1;
            team.Credits -= crownsCost;
            Settlements.StockAlloy[sid] -= alloyCost;
        }

        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        int bIdx;
        if (kind == ColonyBuildingKind.SettlementHall)
        {
            int newSid = Settlements.CreateSettlement(
                ownerTeam, SettlementTier.HamletT1, SettlementProfession.CaravanBazaar,
                wx, wy, tx, ty, initialRations: 120f, initialAlloy: 150f, initialFuel: 20f);
            bIdx = newSid >= 0 ? Settlements.HallBuildingIdx[newSid] : -1;
            if (newSid >= 0)
                SpawnStarterCitizens(ownerTeam, newSid, wx, wy, count: 4);
        }
        else
        {
            bIdx = Settlements.AddBuilding(sid, kind, wx, wy, tx, ty);
        }

        if (bIdx < 0)
        {
            if (!world.InstantBuildEnabled)
            {
                team.Credits += crownsCost;
                Settlements.StockAlloy[sid] += alloyCost;
            }
            return -1;
        }
        Settlements.SyncBuildingFootprints(world);
        world.Director.NotifyPlayerBuiltColonyBuilding(ownerTeam, kind);
        world.Combat.RecentSounds.Add(new SoundEvent("forge_anvil_clang", wx, wy));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, wx, wy, wx, wy, 36f, ownerTeam, 0.50f, 0xFFE088FFu));
        return bIdx;
    }

    public bool TryConstructColonyBuilding(SimWorld world, int sid, ColonyBuildingKind kind)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;

        GetColonyBuildingCost(kind, out float alloyCost, out double crownsCost);

        TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < crownsCost || Settlements.StockAlloy[sid] < alloyCost)
                return false;
            team.Credits -= crownsCost;
            Settlements.StockAlloy[sid] -= alloyCost;
        }

        int idx = Settlements.CountBuildings(sid, kind);
        float angle = ((int)kind * 0.95f) + idx * 0.85f;
        float dist = kind == ColonyBuildingKind.Farm4Season ? 115f + (idx % 3) * 28f : 72f + (idx % 3) * 26f;
        float wx = Settlements.PosX[sid] + MathF.Cos(angle) * dist;
        float wy = Settlements.PosY[sid] + MathF.Sin(angle) * dist;
        if (world.CurrentMap != null)
        {
            wx = Math.Clamp(wx, 40f, world.CurrentMap.WorldWidth - 40f);
            wy = Math.Clamp(wy, 40f, world.CurrentMap.WorldHeight - 40f);
        }
        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);
        int bIdx = Settlements.AddBuilding(sid, kind, wx, wy, tx, ty);
        if (bIdx < 0) return false;
        Settlements.SyncBuildingFootprints(world);
        world.Director.NotifyPlayerBuiltColonyBuilding(Settlements.OwnerTeam[sid], kind);
        world.Combat.RecentSounds.Add(new SoundEvent("forge_anvil_clang", wx, wy));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, wx, wy, wx, wy, 36f, Settlements.OwnerTeam[sid], 0.50f, 0xFFE088FFu));
        return true;
    }

    public bool TryHoldFestival(SimWorld world, int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;
        if (Settlements.FestivalCooldownSec[sid] > 0f) return false;
        if (Settlements.CountBuildings(sid, ColonyBuildingKind.DanceFloor) == 0) return false;

        TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
        if (!world.InstantBuildEnabled)
        {
            if (team.Credits < 80.0 || Settlements.StockRations[sid] < 60f) return false;
            team.Credits -= 80.0;
            Settlements.StockRations[sid] -= 60f;
        }
        Settlements.FestivalTimerSec[sid] = 30f;
        Settlements.FestivalCooldownSec[sid] = 240f;
        Settlements.StatusFlags[sid] |= SettlementStatusFlags.FestivalActive;
        world.Combat.RecentSounds.Add(new SoundEvent("civ_dance_flute_loop", Settlements.PosX[sid], Settlements.PosY[sid]));
        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, Settlements.PosX[sid], Settlements.PosY[sid], Settlements.PosX[sid], Settlements.PosY[sid], 72f, Settlements.OwnerTeam[sid], 0.80f, 0xFFCC55FFu));
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            if (Citizens[i].Alive != 0 && Citizens[i].HomeSettlementId == sid)
                Citizens[i].Mood = MathF.Min(100f, Citizens[i].Mood + 30f);
        }
        int faithGain = Settlements.CountBuildings(sid, ColonyBuildingKind.EnclaveElf) > 0 ? 75 : 60;
        float lawFaithMult = world.Governance.TeamLaws[Settlements.OwnerTeam[sid]].Multipliers.FaithRateMult;
        world.Empire.AddFaith(Settlements.OwnerTeam[sid], (int)(faithGain * MathF.Max(0.5f, lawFaithMult)), Settlements.PosX[sid], Settlements.PosY[sid]);
        world.Governance.GrantInfluence(Settlements.OwnerTeam[sid], 15);
        if (Settlements.Cohorts[sid].TotalRacePop > 0)
        {
            for (int r = 1; r < 4; r++)
                if (Settlements.Cohorts[sid].GetRacePop(r) > 0)
                    Settlements.Cohorts[sid].SetRaceHarmony(r, (byte)Math.Min(100, Settlements.Cohorts[sid].GetRaceHarmony(r) + 8));
        }
        return true;
    }

    public bool TryPumpEmergencyRations(SimWorld world, int sid)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid]) return false;
        TeamState team = world.Economy.GetTeam(Settlements.OwnerTeam[sid]);
        if (!world.InstantBuildEnabled) { if (team.Credits < 50.0) return false; team.Credits -= 50.0; }
        Settlements.StockRations[sid] += 120f;
        return true;
    }

    public void BootstrapDefaultColonyWorld(SimWorld world, int playerTeam, int seed, bool spawnRivalSettlement = true)
    {
        Reset(seed);
        if (world.CurrentMap == null) return;

        RwTmxMap map = world.CurrentMap;
        PathLayerGrid land = world.Pathing.GetLayer(MovementType.Land);

        int homeTx = map.Width / 2;
        int homeTy = map.Height / 2;
        if (map.Regions.Count > 0)
        {
            homeTx = map.Regions[0].CenterTileX;
            homeTy = map.Regions[0].CenterTileY;
        }
        PathingWorld.TryFindNearestPassableTile(land, homeTx, homeTy, 40, out homeTx, out homeTy);
        float hx = (homeTx + 0.5f) * map.TileWidth;
        float hy = (homeTy + 0.5f) * map.TileHeight;

        int sid0 = Settlements.CreateSettlement(
            (byte)playerTeam, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead,
            hx, hy, homeTx, homeTy, initialRations: 380f, initialAlloy: 520f, initialFuel: 90f, initialHallLevel: 1);

        // Core starter civic layout: 2 Farms, 1 Kitchen, 2 Tents, 1 DanceFloor, 1 Hospital, 1 Cemetery, 2 FlowerBushes
        PopulateStarterVillageBuildings(world, sid0, hx, hy, includeFullAmenities: true);

        // Single Main Hall per player: spawn starter Chibi citizens directly around the sole Main Hall
        SpawnStarterCitizens(playerTeam, sid0, hx, hy, count: 14);

        if (spawnRivalSettlement)
        {
            int rTx = map.Regions.Count > 1 ? map.Regions[1].CenterTileX : Math.Clamp(homeTx - 48, 12, map.Width - 12);
            int rTy = map.Regions.Count > 1 ? map.Regions[1].CenterTileY : Math.Clamp(homeTy - 32, 12, map.Height - 12);
            PathingWorld.TryFindNearestPassableTile(land, rTx, rTy, 40, out rTx, out rTy);
            float rx = (rTx + 0.5f) * map.TileWidth;
            float ry = (rTy + 0.5f) * map.TileHeight;
            int rivalSid = Settlements.CreateSettlement(
                1, SettlementTier.HamletT1, SettlementProfession.VanguardCanton,
                rx, ry, rTx, rTy, initialRations: 200f, initialAlloy: 300f, initialFuel: 40f);
            PopulateStarterVillageBuildings(world, rivalSid, rx, ry, includeFullAmenities: false);
            SpawnStarterCitizens(1, rivalSid, rx, ry, count: 6);
        }
        Settlements.SyncBuildingFootprints(world);
    }

    private void PopulateStarterVillageBuildings(SimWorld world, int sid, float cx, float cy, bool includeFullAmenities)
    {
        void Place(ColonyBuildingKind k, float ox, float oy)
        {
            float wx = cx + ox;
            float wy = cy + oy;
            Settlements.AddBuilding(sid, k, wx, wy, world.Pathing.WorldToTileX(wx), world.Pathing.WorldToTileY(wy));
        }

        Place(ColonyBuildingKind.Farm4Season, -165f, -80f);
        Place(ColonyBuildingKind.Farm4Season, -165f, +40f);
        Place(ColonyBuildingKind.Kitchen, +115f, -68f);
        Place(ColonyBuildingKind.Tent, +110f, +68f);
        Place(ColonyBuildingKind.FlowerBush, +52f, +106f);
        Place(ColonyBuildingKind.FlowerBush, -56f, +110f);

        if (includeFullAmenities)
        {
            Place(ColonyBuildingKind.Tent, +182f, +68f);
            Place(ColonyBuildingKind.DanceFloor, -18f, -138f);
            Place(ColonyBuildingKind.HospitalSanctum, +188f, -68f);
            Place(ColonyBuildingKind.Cemetery, -94f, +132f);
        }
    }

    private void SpawnStarterCitizens(int teamId, int sid, float cx, float cy, int count)
    {
        for (int i = 0; i < count; i++)
        {
            byte age = (i % 6) switch
            {
                0 => 22,
                1 => 20,
                2 => 28,
                3 => 74, // Elder with cane!
                4 => 8,  // Child!
                _ => 34
            };
            float ang = (i / (float)Math.Max(1, count)) * MathF.Tau;
            float ox = MathF.Cos(ang) * 64f;
            float oy = MathF.Sin(ang) * 64f;
            SpawnVisualCitizenRandomGender((byte)teamId, (ushort)sid, age, cx + ox, cy + oy, sid * 97L + i * 13L);
        }
    }

    public void SyncToUiSnapshot(UiViewStateSnapshot snap, int playerTeamId)
    {
        int totalPop = 0, popCap = 0, rations = 0, alloy = 0, fuel = 0;
        int moodSum = 0, sCount = 0, strikes = 0, sick = 0, tombs = 0;

        for (int sid = 0; sid < Settlements.SettlementCount; sid++)
        {
            if (!Settlements.Active[sid] || Settlements.OwnerTeam[sid] != playerTeamId) continue;
            ref readonly var c = ref Settlements.Cohorts[sid];
            int pop = c.TotalPopulation;
            totalPop += pop;
            popCap += c.PopCap;
            rations += (int)MathF.Floor(Settlements.StockRations[sid]);
            alloy += (int)MathF.Floor(Settlements.StockAlloy[sid]);
            fuel += (int)MathF.Floor(Settlements.StockFuel[sid]);
            moodSum += c.AvgMood;
            strikes += c.StrikeCount;
            sick += c.SickCount;
            tombs += c.TombstoneCount;

            if (sCount < UiViewStateSnapshot.MaxSettlementSummaries)
            {
                snap.Settlements[sCount] = new SettlementSummaryState
                {
                    Active = true,
                    SettlementId = (ushort)sid,
                    Tier = (byte)Settlements.Tier[sid],
                    MainHallLevel = Math.Clamp(Settlements.MainHallLevel[sid], (byte)1, SettlementStore.MaxMainHallLevel),
                    IsMainHallUpgrading = Settlements.IsMainHallUpgrading[sid],
                    MainHallUpgradeProgressPct = Settlements.IsMainHallUpgrading[sid] != 0 && Settlements.MainHallUpgradeDurationSec[sid] > 0.01f
                        ? (byte)Math.Clamp((int)MathF.Round((1f - Settlements.MainHallUpgradeRemainingSec[sid] / Settlements.MainHallUpgradeDurationSec[sid]) * 100f), 0, 100)
                        : (byte)0,
                    Population = (ushort)pop,
                    PopCap = c.PopCap,
                    Rations = (int)MathF.Floor(Settlements.StockRations[sid]),
                    Alloy = (int)MathF.Floor(Settlements.StockAlloy[sid]),
                    AvgMood = c.AvgMood,
                    StrikeCount = c.StrikeCount,
                    SickCount = c.SickCount,
                    TombstoneCount = c.TombstoneCount,
                    StatusMask = (byte)Settlements.StatusFlags[sid],
                    WorldX = Settlements.PosX[sid],
                    WorldY = Settlements.PosY[sid]
                };
            }
            sCount++;
        }
        for (int k = sCount; k < UiViewStateSnapshot.MaxSettlementSummaries; k++)
            snap.Settlements[k].Active = false;

        int activeConvoys = 0;
        for (int i = 0; i < RouteCount; i++)
        {
            if (Routes[i].Active != 0 && Routes[i].OwnerTeam == playerTeamId && (Routes[i].Flags & SupplyRouteFlags.Suspended) == 0)
                activeConvoys++;
        }

        snap.CitizenTotal = totalPop;
        snap.PopCap = Math.Max(18, popCap);
        snap.HappinessAvg = sCount > 0 ? (byte)(moodSum / sCount) : (byte)78;
        snap.RationsTotal = rations;
        snap.AlloyTotal = alloy;
        snap.AetherFuelTotal = fuel;
        snap.SettlementCount = (byte)sCount;
        snap.ActiveConvoyCount = (byte)activeConvoys;
        snap.TotalStrikeCount = (ushort)strikes;
        snap.TotalSickCount = (ushort)sick;
        snap.TotalTombstoneCount = (ushort)tombs;
        snap.SeasonIndex = (byte)CurrentSeason;
    }
}
