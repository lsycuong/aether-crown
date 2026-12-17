using System;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private const float CitizenHuntMaxFromVillagePx = 740f;
    private const float CitizenHuntGiveUpFromVillagePx = 1120f;
    private const int CitizenHuntLevelBand = 8;

    private void StepCitizenFarmAndHuntAi(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick,
        float dt)
    {
        if (m.HuntSearchCooldown > 0)
            m.HuntSearchCooldown--;

        if (world.IsActorCrowdControlled(ActorBuffCooldownStore.CitizenToActorIndex(idx)))
        {
            UpdateStandardCitizenBubble(ref u);
            return;
        }

        if (u.State == CitizenState.Flee)
        {
            u.TargetX = Settlements.PosX[sid];
            u.TargetY = Settlements.PosY[sid];
            if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
            {
                u.Hp = MathF.Min(u.MaxHp, u.Hp + 8f * dt);
                u.Fatigue = MathF.Max(0f, u.Fatigue - 12f * dt);
                if (u.Hp >= u.MaxHp * 0.60f && u.Hunger < 70f && u.Fatigue < 70f)
                    u.State = CitizenState.FarmResource;
            }
            UpdateStandardCitizenBubble(ref u);
            return;
        }

        if (u.State is CitizenState.Idle or CitizenState.Work && u.ManualLocked == 0)
        {
            if (!TryAssignHuntTarget(world, idx, ref u, ref m, sid, radiusPx: CitizenHuntMaxFromVillagePx, centerX: Settlements.PosX[sid], centerY: Settlements.PosY[sid]))
            {
                u.State = CitizenState.FarmResource;
                u.StateTimerSec = 0f;
                AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
            }
        }

        if (u.State is CitizenState.AutoHuntMonster or CitizenState.Attack)
        {
            StepAutoHuntAndAttack(world, idx, ref u, ref m, sid, tick, dt);
        }
        else
        {
            StepFarmResource(world, idx, ref u, ref m, sid, tick, dt);
        }

        UpdateStandardCitizenBubble(ref u);
    }

    private void StepFarmResource(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick,
        float dt)
    {
        bool preferCarcassFirst = m.HuntTargetKind == 4 && u.State == CitizenState.FarmResource;

        // Periodically check whether healthy eligible villagers should defend or hunt nearby level-matched mobs
        if (!preferCarcassFirst && m.HuntSearchCooldown == 0 &&
            TryAssignHuntTarget(world, idx, ref u, ref m, sid, radiusPx: CitizenHuntMaxFromVillagePx, centerX: Settlements.PosX[sid], centerY: Settlements.PosY[sid]))
        {
            StepAutoHuntAndAttack(world, idx, ref u, ref m, sid, tick, dt);
            return;
        }

        if (m.HuntTargetKind == 4)
        {
            StepHarvestWorldCarcass(world, idx, ref u, ref m, sid, tick, dt);
            return;
        }

        if (m.FarmTargetPropSlot >= 0)
        {
            int pSlot = m.FarmTargetPropSlot;
            if ((uint)pSlot >= BuildingAndPropStore.Capacity ||
                world.Props.IsHarvestable[pSlot] == 0 ||
                world.Props.Amount[pSlot] <= 0.01f)
            {
                m.FarmTargetPropSlot = -1;
                u.StateTimerSec = 0f;
            }
        }

        if (u.StateTimerSec <= 0f && m.FarmTargetPropSlot < 0 && m.AnimState != (byte)CharacterAnimState.Attack)
            AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);

        if (m.AnimState == (byte)CharacterAnimState.Attack)
        {
            u.StateTimerSec = MathF.Max(0f, u.StateTimerSec - dt);
            return;
        }

        if (MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt))
        {
            if (u.StateTimerSec <= 0f)
                ExecuteFarmSwingAndHarvest(world, idx, ref u, ref m, sid, tick);
            else
            {
                u.StateTimerSec -= dt;
                if (u.StateTimerSec <= 0f)
                {
                    if ((DeterministicHash(MatchSeed, tick, idx) & 3) == 0) m.FarmTargetPropSlot = -1;
                    AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
                }
            }
        }
    }

    private void ExecuteFarmSwingAndHarvest(SimWorld world, int idx, ref VisualCitizenSlot u, ref ActorMotionState m, int sid, long tick)
    {
        m.Direction = ActorMotionSystem.DirectionFromDelta(u.TargetX - u.PosX, u.TargetY - u.PosY, m.Direction);
        ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
        ActorMotionSystem.StartAttack(ref m, in u.Profile, _actorStore?.Catalog, splashType: 0, overrideAttackTicks: 8);
        u.StateTimerSec = 1.45f;
        if (((idx + tick) % 5) == 0)
            TryAddCitizenSound(world, u.JobId == CitizenJobKind.BuilderForester ? "civ_axe_chop" : "civ_hoe_dig", u.PosX, u.PosY);

        float seasonFarmMult = GetSeasonFarmMultiplier(CurrentSeason);
        int pSlot = m.FarmTargetPropSlot;
        if (pSlot >= 0 && (uint)pSlot < BuildingAndPropStore.Capacity &&
            world.Props.TryHarvestSlot(world, pSlot, 12f, out float credits, out bool depleted))
        {
            PropKind kind = world.Props.Kind[pSlot];
            if (kind == PropKind.AetherDeposit) Settlements.StockFuel[sid] += MathF.Max(0.25f, credits * 0.08f);
            else if (kind == PropKind.Rock) Settlements.StockAlloy[sid] += MathF.Max(0.30f, credits * 0.10f);
            else Settlements.StockRations[sid] += 0.55f * seasonFarmMult;
            if (depleted) m.FarmTargetPropSlot = -1;
        }
        else if (Settlements.CountBuildings(sid, ColonyBuildingKind.Farm4Season) > 0)
            Settlements.StockRations[sid] += 0.65f * seasonFarmMult;
        else
            Settlements.StockRations[sid] += 0.35f * seasonFarmMult;

        if (u.Profile.Enabled != 0)
            ActorProgressionSystem.GrantCitizenExp(world, idx, (uint)(7 + u.GetPotential(u.JobId) * 2));
    }

    private void AssignNextFarmTarget(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick)
    {
        m.FarmTargetPropSlot = -1;
        float homeX = Settlements.PosX[sid];
        float homeY = Settlements.PosY[sid];

        // 0. Prioritize dropped monster carcasses (Meat -> Rations -> Bones -> Alloy/Credits) near settlement
        if (TryAssignCarcassHarvestTarget(world, idx, ref u, ref m, sid, homeX, homeY, maxOriginRadiusPx: 540f))
            return;

        // 1. Prefer nearby harvestable tree / mushroom / rock / aether deposit prop in village sector
        BuildingAndPropStore props = world.Props;
        if (props.ActiveCount > 0 && props.SectorsX > 0 && world.CurrentMap != null)
        {
            int tw = world.CurrentMap.TileWidth;
            int th = world.CurrentMap.TileHeight;
            int sx = Math.Clamp((int)(homeX / tw) / BuildingAndPropStore.SectorSize, 0, props.SectorsX - 1);
            int sy = Math.Clamp((int)(homeY / th) / BuildingAndPropStore.SectorSize, 0, props.SectorsY - 1);
            int sec = sy * props.SectorsX + sx;
            int start = props.SectorStart[sec];
            int end = props.SectorStart[sec + 1];
            int count = end - start;
            if (count > 0)
            {
                int stride = count > 24 ? (idx % count) : 0;
                int limit = Math.Min(count, 24);
                int bestProp = -1;
                float bestScore = float.MaxValue;
                bool preferMineral = u.JobId is CitizenJobKind.BlacksmithCrafter or CitizenJobKind.MerchantCaravan;

                for (int k = 0; k < limit; k++)
                {
                    int ps = props.SectorPropSlots[start + ((stride + k) % count)];
                    if (props.IsHarvestable[ps] == 0 || props.Amount[ps] <= 0.01f) continue;
                    float dx = props.WorldX[ps] - homeX;
                    float dy = props.WorldY[ps] - homeY;
                    float dSq = dx * dx + dy * dy;
                    if (dSq > 320f * 320f) continue;

                    PropKind pk = props.Kind[ps];
                    float bias = preferMineral
                        ? (pk is PropKind.Rock or PropKind.AetherDeposit ? 0.55f : 1.15f)
                        : (pk is PropKind.Tree or PropKind.MushroomTree ? 0.65f : 1.0f);
                    float score = dSq * bias;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestProp = ps;
                    }
                }

                if (bestProp >= 0)
                {
                    m.FarmTargetPropSlot = (short)bestProp;
                    float px = props.WorldX[bestProp];
                    float py = props.WorldY[bestProp];
                    float vx = px - u.PosX;
                    float vy = py - u.PosY;
                    float vLen = MathF.Sqrt(vx * vx + vy * vy);
                    if (vLen > 1f)
                    {
                        float standOff = BuildingAndPropStore.GetPropBlockRadius(props.Kind[bestProp]) + 11f;
                        px -= (vx / vLen) * standOff;
                        py -= (vy / vLen) * standOff;
                    }
                    ClampPointOutsideObstaclesFast(world, ref px, ref py, CitizenCollisionRadius);
                    u.TargetX = px;
                    u.TargetY = py;
                    u.StateTimerSec = 1.6f;
                    return;
                }
            }
        }

        // 2. Otherwise tend a nearby Farm4Season building in this settlement
        int farmIdx = Settlements.FindNearestAvailableBuilding(
            sid, ColonyBuildingKind.Farm4Season, u.PosX, u.PosY, requireFreeSlot: false, requireNonDepleted: false);
        if (farmIdx >= 0 && ((idx + tick) & 1) == 0)
        {
            uint fh = DeterministicHash(MatchSeed, tick + idx * 19, sid);
            float fdx = ((fh & 31) / 31f - 0.5f) * 38f;
            float fdy = (((fh >> 5) & 31) / 31f - 0.5f) * 28f;
            float fx = Settlements.Buildings[farmIdx].PosX + fdx;
            float fy = Settlements.Buildings[farmIdx].PosY + fdy;
            ClampPointOutsideObstaclesFast(world, ref fx, ref fy, CitizenCollisionRadius);
            u.TargetX = fx;
            u.TargetY = fy;
            u.StateTimerSec = 1.5f;
            return;
        }

        // 3. Fallback: village perimeter crop/resource gathering point outside solid footprints
        uint h = DeterministicHash(MatchSeed, tick + idx * 31, sid);
        float ang = (h & 255) / 255f * MathF.Tau;
        float rad = 42f + ((h >> 8) & 63);
        float candX = homeX + MathF.Cos(ang) * rad;
        float candY = homeY + MathF.Sin(ang) * rad;
        ClampPointOutsideObstaclesFast(world, ref candX, ref candY, CitizenCollisionRadius);
        u.TargetX = candX;
        u.TargetY = candY;
        u.StateTimerSec = 1.6f;
    }

    private bool TryAssignHuntTarget(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        float radiusPx,
        float centerX,
        float centerY)
    {
        if (u.AgeGroup == CitizenAgeGroup.Child || u.AgeYears < 12) return false;
        if (u.Hp < u.MaxHp * 0.60f || u.Hunger >= 70f || u.Fatigue >= 72f) return false;
        bool explicitCombat = u.State is CitizenState.AutoHuntMonster or CitizenState.Attack ||
                              u.JobId is CitizenJobKind.MilitiaSoldier or CitizenJobKind.HealerMage;
        if (!explicitCombat && Settlements.StockRations[sid] < 8f) return false;
        if (m.HuntSearchCooldown > 0) return false;
        float effRadius = explicitCombat ? radiusPx : MathF.Min(radiusPx, 180f);

        m.HuntSearchCooldown = (ushort)(explicitCombat ? (18 + (idx & 7)) : (48 + (idx & 15)));

        int citLv = Math.Max(1, (int)u.Profile.Level);
        if (TryAssignWorldMonsterHuntTarget(world, idx, ref u, ref m, sid, effRadius, centerX, centerY, citLv))
            return true;

        UnitStore store = world.Store;
        if (store.ActiveCount > 0 && world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells)
        {
            Span<int> hits = stackalloc int[24];
            int n = world.SpatialGrid.QueryRadius(store, centerX, centerY, effRadius, SpatialHashGrid.PlaneGround, hits);
            int bestMob = -1;
            float bestScore = float.MaxValue;

            for (int i = 0; i < n; i++)
            {
                int ms = hits[i];
                UnitFlags mFlags = store.Flags[ms];
                if ((mFlags & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active)
                    continue;
                if (store.ArenaId[ms] != 0) continue;

                int mTeam = store.TeamId[ms];
                bool hostile = world.DiplomacyMaskActive
                    ? world.AreTeamsHostile(u.TeamId, mTeam)
                    : (mTeam != u.TeamId);
                if (!hostile) continue;

                int mobLv = (_actorStore != null && _actorStore.UnitProfiles[ms].Enabled != 0)
                    ? Math.Max(1, (int)_actorStore.UnitProfiles[ms].Level)
                    : 1;
                if (Math.Abs(mobLv - citLv) > CitizenHuntLevelBand)
                    continue;

                float dx = store.PosX[ms] - u.PosX;
                float dy = store.PosY[ms] - u.PosY;
                float dSq = dx * dx + dy * dy;
                // Strongly prefer mobile monsters over static hives when both exist
                if ((mFlags & UnitFlags.Building) != 0) dSq *= 2.5f;
                if (dSq < bestScore)
                {
                    bestScore = dSq;
                    bestMob = ms;
                }
            }

            if (bestMob >= 0)
            {
                m.HuntTargetKind = 1;
                m.HuntTargetSlot = (short)bestMob;
                m.FarmTargetPropSlot = -1;
                u.State = CitizenState.AutoHuntMonster;
                u.TargetX = store.PosX[bestMob];
                u.TargetY = store.PosY[bestMob];
                return true;
            }
        }

        // Patrol nearby level-matched wilderness monster camp when stocked
        if (Settlements.StockRations[sid] >= 12f &&
            (u.State is CitizenState.AutoHuntMonster or CitizenState.Attack || u.JobId is CitizenJobKind.MilitiaSoldier or CitizenJobKind.HealerMage) &&
            world.CurrentMap != null && world.CurrentMap.WorldZones.Count > 0)
        {
            var zones = world.CurrentMap.WorldZones;
            int tw = world.CurrentMap.TileWidth;
            int th = world.CurrentMap.TileHeight;
            int zCount = Math.Min(zones.Count, 32);
            int bestZone = -1;
            float bestZoneDistSq = 860f * 860f;
            for (int z = 0; z < zCount; z++)
            {
                WorldZoneMetadata zm = zones[z];
                if (zm.IsVillageSafeZone) continue;
                if (citLv < zm.RecommendedLevelMin - CitizenHuntLevelBand ||
                    citLv > zm.RecommendedLevelMax + CitizenHuntLevelBand)
                    continue;

                float zx = zm.CenterTileX * tw;
                float zy = zm.CenterTileY * th;
                float dSq = (zx - centerX) * (zx - centerX) + (zy - centerY) * (zy - centerY);
                if (dSq < bestZoneDistSq)
                {
                    bestZoneDistSq = dSq;
                    bestZone = z;
                }
            }

            if (bestZone >= 0)
            {
                WorldZoneMetadata targetZone = zones[bestZone];
                m.HuntTargetKind = 2;
                m.HuntTargetSlot = (short)bestZone;
                m.FarmTargetPropSlot = -1;
                u.State = CitizenState.AutoHuntMonster;
                u.TargetX = targetZone.CenterTileX * tw;
                u.TargetY = targetZone.CenterTileY * th;
                u.StateTimerSec = 5.0f;
                return true;
            }
        }

        return false;
    }

    private void StepAutoHuntAndAttack(
        SimWorld world,
        int idx,
        ref VisualCitizenSlot u,
        ref ActorMotionState m,
        int sid,
        long tick,
        float dt)
    {
        if (m.HuntTargetKind == 2)
        {
            // Patrolling wilderness zone: engage any level-matched hostile mob discovered nearby
            if (TryAssignHuntTarget(world, idx, ref u, ref m, sid, radiusPx: 280f, centerX: u.PosX, centerY: u.PosY))
                return;

            MoveTowards(world, idx, ref u, u.TargetX, u.TargetY, dt);
            u.StateTimerSec -= dt;
            if (u.StateTimerSec <= 0f)
            {
                m.HuntTargetKind = 0;
                m.HuntTargetSlot = -1;
                u.State = CitizenState.FarmResource;
                AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
            }
            return;
        }

        if (m.HuntTargetKind == 3)
        {
            StepAutoHuntWorldMonster(world, idx, ref u, ref m, sid, tick, dt);
            return;
        }

        UnitStore store = world.Store;
        int ms = m.HuntTargetSlot;
        bool manualTarget = (m.MotionFlags & ActorMotionState.MotionFlagManualCombatTarget) != 0;
        bool manualOrder = manualTarget || (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0 || u.ManualLocked != 0;
        bool validMob = m.HuntTargetKind == 1 && ms >= 0 && ms < UnitStore.Capacity &&
            (store.Flags[ms] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) == UnitFlags.Active &&
            store.ArenaId[ms] == 0;

        int mobLv = 1;
        if (validMob)
        {
            int mTeam = store.TeamId[ms];
            bool hostile = world.DiplomacyMaskActive ? world.AreTeamsHostile(u.TeamId, mTeam) : (mTeam != u.TeamId);
            mobLv = (_actorStore != null && _actorStore.UnitProfiles[ms].Enabled != 0)
                ? Math.Max(1, (int)_actorStore.UnitProfiles[ms].Level)
                : 1;
            int citLv = Math.Max(1, (int)u.Profile.Level);
            if (!hostile)
                validMob = false;
            else if (!manualTarget && (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) == 0)
            {
                float distHomeSq = (store.PosX[ms] - Settlements.PosX[sid]) * (store.PosX[ms] - Settlements.PosX[sid]) +
                                   (store.PosY[ms] - Settlements.PosY[sid]) * (store.PosY[ms] - Settlements.PosY[sid]);
                if (Math.Abs(mobLv - citLv) > CitizenHuntLevelBand || distHomeSq > CitizenHuntGiveUpFromVillagePx * CitizenHuntGiveUpFromVillagePx)
                    validMob = false;
            }
        }

        if (!validMob)
        {
            m.MotionFlags &= unchecked((byte)~ActorMotionState.MotionFlagManualCombatTarget);
            m.HuntTargetKind = 0;
            m.HuntTargetSlot = -1;
            if (manualOrder)
            {
                int citLv = Math.Max(1, (int)u.Profile.Level);
                float roamR = (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0 ? 480f : 300f;
                if (!TryAssignWorldMonsterHuntTarget(world, idx, ref u, ref m, sid, roamR, u.PosX, u.PosY, citLv, ignoreLevelBand: (m.MotionFlags & ActorMotionState.MotionFlagManualHuntRoam) != 0))
                {
                    u.State = CitizenState.Idle;
                    u.PrevTaskState = CitizenState.Idle;
                    u.TargetX = u.PosX;
                    u.TargetY = u.PosY;
                }
                return;
            }
            if (!TryAssignHuntTarget(world, idx, ref u, ref m, sid, radiusPx: 300f, centerX: u.PosX, centerY: u.PosY))
            {
                u.State = CitizenState.FarmResource;
                AssignNextFarmTarget(world, idx, ref u, ref m, sid, tick);
            }
            return;
        }

        StepCitizenCombatMobTarget(world, idx, ref u, ref m, store, ms, mobLv, dt);
    }
}
