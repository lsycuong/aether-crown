using System;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    public int SpawnVisualCitizenRandomGender(
        byte teamId,
        ushort settlementId,
        byte ageYears,
        float wx,
        float wy,
        long seedSalt = 0)
    {
        int serial = ++_citizenSpawnSerial;
        CharacterGender actorGender = GenderGearResolver.RollDeterministicGender(MatchSeed, seedSalt, serial);
        CitizenGender citGender = GenderGearResolver.ToCitizenGender((byte)actorGender);
        return SpawnVisualCitizen(teamId, settlementId, citGender, ageYears, wx, wy, seedSalt);
    }

    public int SpawnVisualCitizen(
        byte teamId,
        ushort settlementId,
        CitizenGender gender,
        byte ageYears,
        float wx,
        float wy,
        long seedSalt = 0)
    {
        if ((uint)settlementId >= SettlementStore.MaxSettlements || !Settlements.Active[settlementId])
            return -1;

        int cap = Math.Clamp(EffectiveVisualCitizenCap, 1, MaxVisualCitizens);
        int activeVis = 0;
        for (int k = 0; k < VisualCitizenCount; k++)
            if (Citizens[k].Alive != 0) activeVis++;
        if (activeVis >= cap) return -1;

        for (int i = 0; i < cap; i++)
        {
            if (Citizens[i].Alive != 0) continue;

            CitizenAgeGroup grp = ageYears < 12
                ? CitizenAgeGroup.Child
                : (ageYears >= 70 ? CitizenAgeGroup.Elder : CitizenAgeGroup.Adult);
            uint h = DeterministicHash(MatchSeed, seedSalt + i, settlementId);
            byte deathAge = (byte)(90 + (h % 11)); // 90..100 years

            Citizens[i] = new VisualCitizenSlot
            {
                Alive = 1, TeamId = teamId, Gender = gender, AgeYears = ageYears,
                DeathAgeThreshold = deathAge, AgeGroup = grp, DiseaseId = CitizenDisease.None,
                State = grp == CitizenAgeGroup.Child ? CitizenState.ChildPlay : CitizenState.Idle,
                PrevTaskState = CitizenState.Work,
                BubbleIcon = grp == CitizenAgeGroup.Elder ? CitizenBubble.Elder : CitizenBubble.None,
                Dir5 = 4, FlipX = 0, AnimFrame = 0, ManualLocked = 0,
                JobId = CitizenJobKind.None, JobLevel = (byte)(grp == CitizenAgeGroup.Child ? 0 : 1), JobManualLock = 0,
                HomeSettlementId = settlementId, TargetBuildingIdx = -1, PartnerCitizenIdx = -1,
                PosX = wx, PosY = wy, PrevPosX = wx, PrevPosY = wy, TargetX = wx, TargetY = wy,
                Hunger = 18f, Mood = 78f, Fatigue = 12f,
                Hp = grp == CitizenAgeGroup.Child ? 30f : 55f, MaxHp = grp == CitizenAgeGroup.Child ? 30f : 55f,
                JobXp = 0f, AgeTickAcc = 0f, StateTimerSec = 0f, CourtshipCdSec = 0f, AnimTimerSec = 0f,
                MoveSpeed = grp == CitizenAgeGroup.Elder ? 44f : (grp == CitizenAgeGroup.Child ? 36f : 56f)
            };
            ClearCareerXpForSlot(i);
            RollCitizenPotentials(ref Citizens[i], settlementId, seedSalt + i);
            if (grp != CitizenAgeGroup.Child)
            {
                Citizens[i].JobId = SelectBestJobByPotentialAndNeed(in Citizens[i], settlementId);
                Citizens[i].JobLevel = 1;
            }
            ActorProgressionSystem.InitNewbornOrNovice(_actorStore, ref Citizens[i], i, MatchSeed, seedSalt, rollRandomGender: false);
            ActorProgressionSystem.RecomputeStats(ref Citizens[i].Profile, out int initDerivedHp);
            float unifiedHp = ActorProgressionSystem.ComputeCitizenTargetMaxHp(in Citizens[i], initDerivedHp);
            Citizens[i].MaxHp = unifiedHp;
            Citizens[i].Hp = unifiedHp;
            if (grp != CitizenAgeGroup.Child && Citizens[i].Profile.MountKind != (byte)MountCategory.None && Citizens[i].Profile.MountIndex >= 0)
                Citizens[i].MoveSpeed = MathF.Max(Citizens[i].MoveSpeed, ActorProgressionSystem.ComputeMountMoveSpeed(_actorStore?.Catalog, in Citizens[i].Profile));
            Motions.ClearCitizenSlot(i);
            _citizenCarcassGen[i] = 0;
            if (i >= VisualCitizenCount) VisualCitizenCount = i + 1;
            SyncCohortStatsForSettlement(settlementId);
            return i;
        }
        return -1;
    }

    private void StepCitizens(SimWorld world, long tick, float dt)
    {
        // 1. Distant/Cohort 5-second deterministic step (0-alloc, staggered per settlement)
        for (int sid = 0; sid < Settlements.SettlementCount; sid++)
        {
            if (!Settlements.Active[sid]) continue;
            if (((tick + sid * 3) % 150) == 0)
            {
                StepDistantCohort(sid, tick, 5.0f);
            }
        }

        // 2. VisualCitizenPool 30Hz step (max 512 citizens, 0-alloc)
        _citizenAStarBudget = VisualCitizenCount <= 64 ? 4 : 2;
        RebuildCitizenSpatialHash();
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref var u = ref Citizens[i];
            if (u.Alive == 0) continue;

            u.PrevPosX = u.PosX;
            u.PrevPosY = u.PosY;

            int sid = u.HomeSettlementId;
            if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid])
            {
                u.Alive = 0;
                continue;
            }

            if (u.CourtshipCdSec > 0f)
                u.CourtshipCdSec = MathF.Max(0f, u.CourtshipCdSec - dt);

            // Biological age progression (AgeTicksPerYear ticks = 1 year)
            u.AgeTickAcc += dt * 30f;
            while (u.AgeTickAcc >= AgeTicksPerYear)
            {
                u.AgeTickAcc -= AgeTicksPerYear;
                if (u.AgeYears < 110) u.AgeYears++;

                if (u.AgeYears >= 12 && u.AgeGroup == CitizenAgeGroup.Child)
                {
                    u.AgeGroup = CitizenAgeGroup.Adult;
                    ActorProgressionSystem.RecomputeStats(ref u.Profile, out int gradMaxHp);
                    u.MaxHp = ActorProgressionSystem.ComputeCitizenTargetMaxHp(in u, gradMaxHp);
                    u.Hp = u.MaxHp;
                    u.MoveSpeed = u.Profile.MountKind != (byte)MountCategory.None && u.Profile.MountIndex >= 0
                        ? MathF.Max(56f, ActorProgressionSystem.ComputeMountMoveSpeed(_actorStore?.Catalog, in u.Profile))
                        : 56f;
                    u.State = CitizenState.Work;
                    u.PrevTaskState = CitizenState.Work;
                    if (u.JobManualLock == 0 || u.JobId == CitizenJobKind.None)
                        u.JobId = SelectBestJobByPotentialAndNeed(in u, sid);
                    u.JobLevel = Math.Max((byte)1, u.JobLevel);
                    if (u.JobId >= CitizenJobKind.FarmerGatherer && u.JobId <= CitizenJobKind.MilitiaSoldier)
                        u.Profile.SetCareerLevel((int)u.JobId - 1, u.JobLevel);
                    PushDispatch(PendingColonyDispatchKind.ChildGraduated, (short)sid, u.PosX, u.PosY);
                }
                else if (u.AgeYears >= 70 && u.AgeGroup != CitizenAgeGroup.Elder)
                {
                    u.AgeGroup = CitizenAgeGroup.Elder;
                    u.MoveSpeed = 44f;
                    u.BubbleIcon = CitizenBubble.Elder;
                }

                if (u.AgeYears >= u.DeathAgeThreshold)
                {
                    ActorMotionSystem.Die(ref Motions.CitizenMotions[i]);
                    HandleCitizenNaturalDeath(ref u, sid);
                    break;
                }
            }
            if (u.Alive == 0) continue;

            // Career JobXp + actor work XP progression while working/farming/hunting (0-alloc)
            if (u.AgeGroup != CitizenAgeGroup.Child && u.JobId != CitizenJobKind.None &&
                u.State is CitizenState.Work or CitizenState.FarmResource or CitizenState.AutoHuntMonster or CitizenState.Attack or CitizenState.CarryFlower or CitizenState.Heal)
            {
                AdvanceCitizenJobXp(i, ref u, sid, dt);
                if (((tick + i) % 30) == 0 && u.Profile.Enabled != 0)
                {
                    uint workXp = (uint)(2 + u.GetPotential(u.JobId));
                    ActorProgressionSystem.GrantCitizenExp(world, i, workXp);
                }
            }

            // Needs accumulation
            u.Hunger = MathF.Min(100f, u.Hunger + CitizenHungerRatePerSec * dt);
            if (u.State is CitizenState.Work or CitizenState.Move or CitizenState.CarryFlower or CitizenState.FarmResource)
                u.Fatigue = MathF.Min(100f, u.Fatigue + 0.14f * dt);
            else if (u.State is CitizenState.AutoHuntMonster or CitizenState.Attack)
                u.Fatigue = MathF.Min(100f, u.Fatigue + 0.22f * dt);

            bool festivalOn = Settlements.FestivalTimerSec[sid] > 0f;
            if (festivalOn)
            {
                u.Mood = MathF.Min(100f, u.Mood + 2.5f * dt);
            }
            else if (u.State != CitizenState.Dance && u.State != CitizenState.TentHeart)
            {
                float decay = CitizenMoodDecayPerSec * (Settlements.Stance[sid] == CharterStance.WarRequisition ? 2.2f : 1.0f);
                u.Mood = MathF.Max(0f, u.Mood - decay * dt);
            }

            // Seasonal Winter cold disease chance if hungry/no hospital and unmitigated by Warmth Miracle
            if (CurrentSeason == SeasonKind.Winter && world.Ecology.Season.MiracleWarmthTicks == 0 &&
                u.DiseaseId == CitizenDisease.None && (tick + i * 17) % 900 == 0)
            {
                bool coldRisk = Settlements.StockRations[sid] < 15f ||
                                (Settlements.StockRations[sid] < 35f && Settlements.Cohorts[sid].MedSlots == 0);
                if (coldRisk && (DeterministicHash(MatchSeed, tick, i) & 7) == 0)
                    u.DiseaseId = CitizenDisease.WinterCold;
            }
            if (u.DiseaseId != CitizenDisease.None && u.State != CitizenState.Heal)
            {
                u.Hp = MathF.Max(5f, u.Hp - 0.35f * dt);
            }

            // Strike check (Hunger >= 95 or Mood <= 5)
            bool strikeCondition =
                (u.Hunger >= 95f && (Settlements.Cohorts[sid].KitchenSlots == 0 || Settlements.StockRations[sid] <= 0.1f)) ||
                (u.Mood <= 5f && Settlements.Cohorts[sid].DanceSlots == 0 && !festivalOn);

            if (strikeCondition && u.AgeGroup != CitizenAgeGroup.Child && u.State != CitizenState.TentHeart)
            {
                if (u.State != CitizenState.Strike)
                {
                    ReleaseCitizenBuildingSlot(ref u);
                    u.PartnerCitizenIdx = -1;
                    u.State = CitizenState.Strike;
                    u.BubbleIcon = CitizenBubble.Strike;
                    TryAddCitizenSound(world, "civ_strike_grumble", u.PosX, u.PosY);
                }
            }
            else if (u.State == CitizenState.Strike && u.Hunger < 80f && u.Mood > 15f)
            {
                u.State = CitizenState.Idle;
                u.BubbleIcon = CitizenBubble.None;
            }

            // Need-based autonomous transitions (if Adult/Elder and not in courtship/strike/manual lock)
            if (u.AgeGroup != CitizenAgeGroup.Child &&
                u.ManualLocked == 0 &&
                u.State is CitizenState.Idle or CitizenState.Work or CitizenState.Move
                    or CitizenState.FarmResource or CitizenState.AutoHuntMonster or CitizenState.Attack)
            {
                if (u.State is CitizenState.AutoHuntMonster or CitizenState.Attack)
                {
                    if (u.Hp < u.MaxHp * 0.35f || u.Hunger >= 75f || u.Fatigue >= 80f)
                    {
                        ref ActorMotionState hm = ref Motions.CitizenMotions[i];
                        hm.HuntTargetKind = 0;
                        hm.HuntTargetSlot = -1;
                        TryTriggerNeedRecovery(i, ref u, sid);
                        if (u.State is CitizenState.AutoHuntMonster or CitizenState.Attack)
                        {
                            u.State = CitizenState.Flee;
                            u.TargetX = Settlements.PosX[sid];
                            u.TargetY = Settlements.PosY[sid];
                            u.BubbleIcon = CitizenBubble.None;
                        }
                    }
                }
                else
                {
                    TryTriggerNeedRecovery(i, ref u, sid);
                }
            }

            // State execution + 1:1 20Hz Animation FSM, Mount cadence, JumpZ & Pet Follower
            TickCitizenState(world, i, ref u, sid, tick, dt);

            ref ActorMotionState cm = ref Motions.CitizenMotions[i];
            bool movedThisTick =
                u.State is not (CitizenState.TentHeart or CitizenState.GiftFlower or CitizenState.Strike or CitizenState.Attack) &&
                cm.AnimState != (byte)CharacterAnimState.Attack &&
                ((u.PosX - u.PrevPosX) * (u.PosX - u.PrevPosX) + (u.PosY - u.PrevPosY) * (u.PosY - u.PrevPosY)) > 0.0001f;
            float moveSpeedPx = u.Profile.PetIndex >= 0
                ? ActorMotionSystem.ResolveCitizenMoveSpeedFast(_actorStore?.Catalog, in u.Profile, 0f, 0f)
                : ActorMotionSystem.DefaultBaseWalkSpeedPxPerSec;
            ActorMotionSystem.StepCitizenVisualAndPet(ref u, ref cm, _actorStore?.Catalog, moveSpeedPx, movedThisTick, dt);
        }

        // 3. Camera-angle personal space + obstacle clamp (30Hz for smooth mutual avoidance, 0-alloc)
        ResolveCitizenPersonalSpace(world, dt);

        // 4. Periodic courtship pairing + single-pass cohort sync every 15 ticks (0.5s, O(N))
        if ((tick % 15) == 0)
        {
            TryPairCourtshipCouples(tick);
            SyncAllCohortStatsSinglePass();
        }
    }

    private void TryTriggerNeedRecovery(int citizenIdx, ref VisualCitizenSlot u, int sid)
    {
        if (u.Hunger >= 75f && Settlements.StockRations[sid] >= 1f)
        {
            int k = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.Kitchen, u.PosX, u.PosY);
            if (k >= 0)
            {
                BeginBuildingVisit(citizenIdx, ref u, CitizenState.Eat, k, CitizenBubble.Hungry);
                return;
            }
        }
        if (u.Mood <= 30f)
        {
            int d = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.DanceFloor, u.PosX, u.PosY);
            if (d >= 0)
            {
                BeginBuildingVisit(citizenIdx, ref u, CitizenState.Dance, d, CitizenBubble.Sad);
                return;
            }
        }
        if (u.Fatigue >= 80f)
        {
            int t = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.Tent, u.PosX, u.PosY);
            if (t >= 0)
            {
                BeginBuildingVisit(citizenIdx, ref u, CitizenState.Rest, t, CitizenBubble.None);
                return;
            }
        }
        if (u.DiseaseId != CitizenDisease.None || u.Hp < u.MaxHp * 0.66f)
        {
            int m = Settlements.FindNearestAvailableBuilding(sid, ColonyBuildingKind.HospitalSanctum, u.PosX, u.PosY);
            if (m >= 0)
            {
                BeginBuildingVisit(citizenIdx, ref u, CitizenState.Heal, m, CitizenBubble.Sick);
            }
        }
    }

    private void BeginBuildingVisit(int citizenIdx, ref VisualCitizenSlot u, CitizenState nextState, int buildingIdx, CitizenBubble bubble)
    {
        ReleaseCitizenBuildingSlot(ref u);
        if (u.State is CitizenState.Idle or CitizenState.Work or CitizenState.FarmResource
            or CitizenState.AutoHuntMonster or CitizenState.Attack)
            u.PrevTaskState = CitizenState.Work;
        u.State = nextState;
        u.TargetBuildingIdx = (short)buildingIdx;
        Settlements.GetBuildingInteractionPoint(buildingIdx, citizenIdx, out u.TargetX, out u.TargetY);
        u.BubbleIcon = bubble;
        u.StateTimerSec = 0f;
        Settlements.Buildings[buildingIdx].OccupiedSlots++;
    }

    private void ReleaseCitizenBuildingSlot(ref VisualCitizenSlot u)
    {
        int bIdx = u.TargetBuildingIdx;
        if (bIdx >= 0 && bIdx < Settlements.BuildingCount && Settlements.Buildings[bIdx].OccupiedSlots > 0)
            Settlements.Buildings[bIdx].OccupiedSlots--;
        u.TargetBuildingIdx = -1;
    }

    private void TickCitizenState(SimWorld world, int idx, ref VisualCitizenSlot u, int sid, long tick, float dt)
    {
        switch (u.State)
        {
            case CitizenState.Strike:
                u.BubbleIcon = CitizenBubble.Strike;
                break;

            case CitizenState.ChildPlay:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    u.StateTimerSec -= dt;
                    if (u.StateTimerSec <= 0f)
                    {
                        uint h = DeterministicHash(MatchSeed, tick + idx * 31, sid);
                        float ang = (h & 255) / 255f * MathF.Tau;
                        float rad = 28f + ((h >> 8) & 31);
                        float candX = Settlements.PosX[sid] + MathF.Cos(ang) * rad;
                        float candY = Settlements.PosY[sid] + MathF.Sin(ang) * rad;
                        ClampPointOutsideObstaclesFast(world, ref candX, ref candY, CitizenCollisionRadius);
                        u.TargetX = candX;
                        u.TargetY = candY;
                        u.StateTimerSec = 1.8f + ((h >> 16) & 3);
                    }
                }
                UpdateStandardCitizenBubble(ref u);
                break;

            case CitizenState.Idle:
                if (u.ManualLocked != 0)
                {
                    UpdateStandardCitizenBubble(ref u);
                    break;
                }
                StepCitizenFarmAndHuntAi(world, idx, ref u, ref Motions.CitizenMotions[idx], sid, tick, dt);
                break;

            case CitizenState.Work:
            case CitizenState.FarmResource:
            case CitizenState.AutoHuntMonster:
            case CitizenState.Attack:
            case CitizenState.Flee:
                StepCitizenFarmAndHuntAi(world, idx, ref u, ref Motions.CitizenMotions[idx], sid, tick, dt);
                break;

            case CitizenState.Move:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    if (u.PartnerCitizenIdx >= 0 && u.TargetBuildingIdx >= 0)
                    {
                        u.StateTimerSec = 0f;
                    }
                    else
                    {
                        u.State = CitizenState.Idle;
                        u.PrevTaskState = CitizenState.Idle;
                    }
                }
                break;

            case CitizenState.Eat:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    if (u.StateTimerSec <= 0f)
                    {
                        byte meal = (uint)sid < SettlementStore.MaxSettlements ? Settlements.KitchenMealMode[sid] : (byte)1;
                        float rationCost = meal == 0 ? 0.7f : (meal == 2 ? 1.6f : 1.0f);
                        if (Settlements.StockRations[sid] >= rationCost)
                        {
                            Settlements.StockRations[sid] -= rationCost;
                            float hungerDrop = meal == 0 ? 50f : (meal == 2 ? 85f : 65f);
                            float moodGain = meal == 0 ? 2f : (meal == 2 ? 16f : 8f);
                            u.Hunger = MathF.Max(0f, u.Hunger - hungerDrop);
                            u.Mood = MathF.Min(100f, u.Mood + moodGain);
                            TryAddCitizenSound(world, "civ_kitchen_sizzle", u.PosX, u.PosY);
                        }
                        u.StateTimerSec = 1.5f;
                    }
                    else
                    {
                        u.StateTimerSec -= dt;
                        if (u.StateTimerSec <= 0f)
                        {
                            ReleaseCitizenBuildingSlot(ref u);
                            u.State = u.PrevTaskState;
                            u.BubbleIcon = CitizenBubble.None;
                        }
                    }
                }
                break;

            case CitizenState.Rest:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    u.Fatigue = MathF.Max(0f, u.Fatigue - 28f * dt);
                    u.Hp = MathF.Min(u.MaxHp, u.Hp + 3f * dt);
                    if (u.Fatigue <= 5f)
                    {
                        ReleaseCitizenBuildingSlot(ref u);
                        u.State = u.PrevTaskState;
                        u.BubbleIcon = CitizenBubble.None;
                    }
                }
                break;

            case CitizenState.Dance:
                if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
                {
                    if (u.StateTimerSec <= 0f)
                    {
                        u.StateTimerSec = 2.5f;
                        TryAddCitizenSound(world, "civ_dance_flute_loop", u.PosX, u.PosY);
                    }
                    ref ActorMotionState dm = ref Motions.CitizenMotions[idx];
                    if (dm.JumpCooldownSec <= 0f && ((tick + idx) % 15 == 0))
                    {
                        ActorMotionSystem.TriggerActiveJump(ref dm, doubleJump: false);
                        dm.JumpCooldownSec = 2.2f;
                    }
                    u.Mood = MathF.Min(100f, u.Mood + 24f * dt);
                    if (u.Mood >= 82f)
                    {
                        ReleaseCitizenBuildingSlot(ref u);
                        u.State = u.PrevTaskState;
                        u.BubbleIcon = CitizenBubble.None;
                    }
                }
                break;

            case CitizenState.Heal:
            case CitizenState.PickFlower:
            case CitizenState.CarryFlower:
            case CitizenState.GiftFlower:
            case CitizenState.TentHeart:
                StepVisualCitizenHealingOrCourtship(world, idx, ref u, sid, tick, dt);
                break;
        }
    }
}
