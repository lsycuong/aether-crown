using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

/// <summary>
/// Aether Crown AI subsystem: (core coordinator, builder/unit recall, squad spawning,
/// clearance/region-validated staging, and batch movement orders).
/// </summary>
public static partial class WWTactics
{
    public static void TickTactics(
        SimWorld world,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        int teamId,
        float elapsedSec = 2.0f)
    {
        if (world.CurrentMap == null) return;
        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        if (!own.Alive || state.IsDefeated) return;

        float dtRw = MathF.Max(1f, elapsedSec * 60f);

        // 1. Recall idle / hijacked / stuck builders and clear wedged combat orders
        RecallStrayBuildersAndStuckUnits(world, own, state);

        // 2. Retreat damaged titans (< 45% HP) back toward repair bay or safe base
        if (cfg.AllowRetreatMicro && own.DamagedTitans.Count > 0)
            RetreatDamagedTitans(world, own, state);

        // 3. Manage Dropships, Hovercraft transports, and Flying Fortresses
        ManageCargoTransportsAndFortresses(world, teamId, own, intel, state);

        // 4. Staggered escort, ally rescue, and patrol subsystems (before squad recruitment so VIP escorts aren't drafted as fodder)
        if (cfg.EnableEscortsAndPatrols)
        {
            state.EscortTimerRw += dtRw;
            if (state.EscortTimerRw >= 360f)
            {
                state.EscortTimerRw = 0f;
                CleanupAndCountEscorts(world, own, state);
                AssignEscorts(world, own, state);
                PushEscortedVipsToFront(world, intel, own, state, teamId);
            }
        }

        if (cfg.EnableAllyDefense)
        {
            state.AllyRescueTimerRw += dtRw;
            if (state.AllyRescueTimerRw >= 420f)
            {
                state.AllyRescueTimerRw = 0f;
                DefendAllies(world, intel, own, state, teamId);
            }
        }

        if (cfg.EnableEscortsAndPatrols)
        {
            state.PatrolTimerRw += dtRw;
            if (state.PatrolTimerRw >= 600f)
            {
                state.PatrolTimerRw = 0f;
                AssignSectorPatrols(world, intel, own, state, teamId);
            }
        }

        // 5. Prune dead/carried members and recruit Defense/Attack squads BEFORE outpost scramble
        TeamState simTeam = world.Economy.GetTeam(teamId);
        if (!simTeam.AiDisabled)
        {
            PruneAndAssignSquadSet(world, own, state);

            CountSquadBreakdown(
                state,
                out int defCount,
                out int recruitingLandAir,
                out int totalLandAirAtk,
                out int totalSeaAtk,
                out int activeAirWings,
                out int recruitingSea);

            // 5. Maintain defense squads anchored on main & uncovered frontline bases
            GamePhase phase = cfg.GetPhase(simTeam, own, world.TickNumber);
            bool splitTrans = state.DefensivePersonality;
            int desiredDefGroups = 1 + (splitTrans ? 1 : 0);
            int baseCount = own.BaseCount;
            if (baseCount >= 16) desiredDefGroups = 5 + (splitTrans ? 1 : 0);
            else if (baseCount >= 10) desiredDefGroups = 4 + (splitTrans ? 1 : 0);
            else if (baseCount >= 5) desiredDefGroups = 3 + (splitTrans ? 1 : 0);
            else if (baseCount >= 2) desiredDefGroups = 2 + (splitTrans ? 1 : 0);

            if (defCount < desiredDefGroups && own.AvailableCombatUnits.Count > 0)
            {
                AetherKingdomBrain.BaseZone? anchor = FindUncoveredFrontBase(state) ?? FindBestDefaultBase(state);
                float sx = anchor != null ? anchor.X : own.CenterX;
                float sy = anchor != null ? anchor.Y : own.CenterY;
                GetValidatedStagingSpot(world, intel, own, state, teamId, MovementType.Land, sx, sy, out sx, out sy);

                var def = new AetherKingdomBrain.AiSquad
                {
                    Id = state.NextSquadId++,
                    Domain = AetherKingdomBrain.SquadDomain.Ground,
                    State = AetherKingdomBrain.SquadState.Defending,
                    IsDefense = true,
                    DesiredSize = phase == GamePhase.Early ? 5 : (phase == GamePhase.Mid ? 8 : 12),
                    AnchorBaseZoneId = anchor?.ZoneId ?? 0,
                    StagingX = sx,
                    StagingY = sy,
                    TargetX = sx,
                    TargetY = sy,
                    CreatedTick = world.TickNumber,
                    LastProgressTick = world.TickNumber
                };
                state.Squads.Add(def);
                RecruitSquad(world, intel, own, state, teamId, def);
                if (def.Members.Count == 0) state.Squads.Remove(def);
                else state.DefenseSquadCounter++;
            }

            // 6. Spawn coordinated Land/Hover/Air/Titan attack squads
            int maxRecruitingLandAir = own.AvailableCombatUnits.Count >= 36 ? 2 : 1;
            int maxTotalLandAir = phase == GamePhase.Early ? 3
                : (phase == GamePhase.Mid ? 7 : (phase == GamePhase.Late ? 14 : 22));
            if (own.TotalCombatUnits >= 200)
                maxTotalLandAir = Math.Min(30, maxTotalLandAir + 6);

            bool allowAttack = !splitTrans;
            int freeAvailCount = 0;
            if (allowAttack && recruitingLandAir < maxRecruitingLandAir && totalLandAirAtk < maxTotalLandAir)
            {
                var inSq = BuildInSquadSet(world, state);
                for (int u = 0; u < own.CombatUnits.Count; u++)
                {
                    UnitHandle uh = own.CombatUnits[u];
                    if (!world.Store.IsAlive(uh)) continue;
                    int s = uh.Index;
                    if (inSq.Contains(s) || (world.Store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
                    if (world.Store.MoveType[s] == MovementType.Water) continue;
                    OrderType ord = world.Store.Order[s];
                    if (ord == OrderType.None || ord == OrderType.Patrol || ord == OrderType.Move)
                        freeAvailCount++;
                }
            }
            if (allowAttack && recruitingLandAir < maxRecruitingLandAir && totalLandAirAtk < maxTotalLandAir &&
                (freeAvailCount >= 4 || (totalLandAirAtk == 0 && freeAvailCount >= 2)))
            {
                int squadId = state.NextSquadId++;
                bool airHint = (squadId % 4 == 2);
                bool hoverHint = !airHint && !state.LandConnectedToEnemy && own.HoverCombat >= 4 && (squadId % 2 == 0 || own.TransportsList.Count == 0);
                bool titanHint = squadId % 5 == 4;
                int rawSize;
                if (state.AttackSquadCounter < 2) rawSize = 5 + state.NextInt(0, 3);
                else if (phase == GamePhase.Early) rawSize = 6 + state.NextInt(0, 4);
                else if (phase == GamePhase.Mid) rawSize = 11 + state.NextInt(0, 6);
                else if (phase == GamePhase.Late) rawSize = 16 + state.NextInt(0, 9);
                else rawSize = 22 + state.NextInt(0, 13);

                if (airHint) rawSize = Math.Max(5, (int)(rawSize * 0.60f));
                if (titanHint && own.Experimentals >= 2) rawSize = Math.Max(8, rawSize / 2);

                AetherKingdomBrain.BaseZone? rally = FindBestFrontRallyBase(world, intel, own, state, teamId) ?? FindBestDefaultBase(state);
                float rx = rally != null ? rally.X : own.CenterX;
                float ry = rally != null ? rally.Y : own.CenterY;
                MovementType stageMove = airHint ? MovementType.Air : (hoverHint ? MovementType.Hover : MovementType.Land);
                GetValidatedStagingSpot(world, intel, own, state, teamId, stageMove, rx, ry, out float stageX, out float stageY);

                var atk = new AetherKingdomBrain.AiSquad
                {
                    Id = squadId,
                    Domain = airHint ? AetherKingdomBrain.SquadDomain.AirWing : (hoverHint ? AetherKingdomBrain.SquadDomain.Hover : AetherKingdomBrain.SquadDomain.Ground),
                    State = AetherKingdomBrain.SquadState.Gathering,
                    IsDefense = false,
                    IsNaval = false,
                    DesiredSize = Math.Max(5, (int)MathF.Round(rawSize * cfg.AggressionScale)),
                    AnchorBaseZoneId = rally?.ZoneId ?? 0,
                    StagingX = stageX,
                    StagingY = stageY,
                    TargetX = stageX,
                    TargetY = stageY,
                    LaunchDelayRw = 300f,
                    CreatedTick = world.TickNumber,
                    LastProgressTick = world.TickNumber
                };
                state.Squads.Add(atk);
                RecruitSquad(world, intel, own, state, teamId, atk);
                if (atk.Members.Count == 0)
                {
                    state.Squads.Remove(atk);
                }
                else
                {
                    atk.Domain = InferSquadDomain(world, atk);
                    state.AttackSquadCounter++;
                }
            }

            // 7. Dedicated Air Wing sweep (bypasses terrain & defensive locks)
            DispatchAirWings(world, intel, own, state, teamId, phase, activeAirWings);

            // 8. Dedicated Naval attack squads
            int maxSeaAtk = phase == GamePhase.WorldWar ? 10 : (phase == GamePhase.Late ? 7 : 4);
            if (state.HasWaterAccess && recruitingSea < 2 && totalSeaAtk < maxSeaAtk && allowAttack &&
                own.NavalSurface + own.NavalSub + own.NavalSiege + own.NavalAA >= 4)
            {
                float sx = own.CenterX, sy = own.CenterY;
                GetValidatedStagingSpot(world, intel, own, state, teamId, MovementType.Water, sx, sy, out sx, out sy);
                var sea = new AetherKingdomBrain.AiSquad
                {
                    Id = state.NextSquadId++,
                    Domain = AetherKingdomBrain.SquadDomain.Naval,
                    State = AetherKingdomBrain.SquadState.Gathering,
                    IsDefense = false,
                    IsNaval = true,
                    DesiredSize = phase == GamePhase.Early ? 6 : (phase == GamePhase.Mid ? 10 : 14),
                    StagingX = sx,
                    StagingY = sy,
                    TargetX = sx,
                    TargetY = sy,
                    LaunchDelayRw = 120f,
                    CreatedTick = world.TickNumber,
                    LastProgressTick = world.TickNumber
                };
                state.Squads.Add(sea);
                RecruitSquad(world, intel, own, state, teamId, sea);
                if (sea.Members.Count == 0) state.Squads.Remove(sea);
            }

            // 9. Top off gathering attack squads up to launch threshold first, then remaining squads
            for (int i = 0; i < state.Squads.Count; i++)
            {
                AetherKingdomBrain.AiSquad sq = state.Squads[i];
                if (!sq.IsDefense && !sq.Launched && sq.State == AetherKingdomBrain.SquadState.Gathering && sq.Members.Count < sq.DesiredSize)
                    RecruitSquad(world, intel, own, state, teamId, sq);
            }
            for (int i = 0; i < state.Squads.Count; i++)
            {
                AetherKingdomBrain.AiSquad sq = state.Squads[i];
                if (sq.IsDefense && sq.Members.Count < sq.DesiredSize)
                    RecruitSquad(world, intel, own, state, teamId, sq);
            }

            StepSquads(world, cfg, intel, own, state, teamId, dtRw);
        }

        // 10. Outpost & attacked-building defense scramble on remaining reserves
        state.OutpostDefendTimerRw += dtRw;
        if (state.OutpostDefendTimerRw >= 220f)
        {
            state.OutpostDefendTimerRw = 0f;
            DefendThreatenedOutposts(world, intel, own, state, teamId);
        }
    }

    private static void RecallStrayBuildersAndStuckUnits(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
    {
        UnitStore store = world.Store;
        var recallTargets = new Dictionary<int, List<int>>(4);

        for (int i = 0; i < own.BuildersList.Count; i++)
        {
            UnitHandle bh = own.BuildersList[i];
            if (!store.IsAlive(bh)) continue;
            int s = bh.Index;
            if ((store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;

            OrderType ord = store.Order[s];
            AetherKingdomBrain.BaseZone? inBase = FindContainingBase(state, store.PosX[s], store.PosY[s]);

            if (ord == OrderType.AttackMove || ord == OrderType.AttackTarget || ord == OrderType.Patrol ||
                (ord == OrderType.Guard && inBase == null))
            {
                ClearUnitOrder(store, s);
                ord = OrderType.None;
            }
            if (ord == OrderType.Patrol || ord == OrderType.Guard) continue;

            if (ord == OrderType.None && store.TargetSlot[s] < 0 && inBase == null)
            {
                int bIdx = FindBaseZoneIndexNeedingBuilder(world, state, s);
                if (bIdx >= 0)
                {
                    if (!recallTargets.TryGetValue(bIdx, out var list))
                    {
                        list = new List<int>(4);
                        recallTargets[bIdx] = list;
                    }
                    list.Add(s);
                }
            }

            if (store.StuckTimer[s] > 40f && (ord != OrderType.Build || store.StuckTimer[s] >= 400f))
                ClearUnitOrder(store, s);
            else if (ord == OrderType.Build && store.StuckTimer[s] > 28f)
                ClearUnitOrder(store, s);
        }

        for (int bIdx = 0; bIdx < state.BaseZones.Count; bIdx++)
        {
            if (!recallTargets.TryGetValue(bIdx, out var batch) || batch.Count == 0) continue;
            AetherKingdomBrain.BaseZone bz = state.BaseZones[bIdx];
            IssueBatchOrder(world, batch, OrderType.Move, bz.X, bz.Y);
        }

        for (int i = 0; i < own.CombatUnits.Count; i++)
        {
            UnitHandle ch = own.CombatUnits[i];
            if (!store.IsAlive(ch)) continue;
            int s = ch.Index;
            OrderType ord = store.Order[s];
            if (ord == OrderType.Patrol || ord == OrderType.Guard) continue;
            if (store.StuckTimer[s] > 150f)
                ClearUnitOrder(store, s);
        }
    }

    internal static void ClearUnitOrder(UnitStore store, int s)
    {
        store.Order[s] = OrderType.None;
        store.TargetSlot[s] = -1;
        store.TargetGen[s] = 0u;
        store.FlowFieldId[s] = -1;
        store.StuckTimer[s] = 0f;
        store.Flags[s] &= ~(UnitFlags.Moving | UnitFlags.AttackMove | UnitFlags.Patrol | UnitFlags.Holding | UnitFlags.HasQueuedWaypoint);
    }

    internal static void IssueBatchOrder(SimWorld world, List<int> slots, OrderType orderType, float destX, float destY)
    {
        if (slots.Count == 0) return;
        ReadOnlySpan<int> span = CollectionsMarshal.AsSpan(slots);
        switch (orderType)
        {
            case OrderType.AttackMove:
                world.IssueAttackMoveOrder(span, destX, destY);
                break;
            case OrderType.Patrol:
                world.IssuePatrolOrder(span, destX, destY);
                break;
            default:
                world.IssueMoveOrder(span, destX, destY);
                break;
        }
    }

    internal static void GetValidatedStagingSpot(
        SimWorld world,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        int teamId,
        MovementType moveType,
        float anchorX,
        float anchorY,
        out float stageX,
        out float stageY)
    {
        stageX = anchorX;
        stageY = anchorY;
        if (world.CurrentMap == null) return;

        float baseAngle = 0f;
        if (TryPickStrategicTarget(world, teamId, own, intel, MovementType.Air, out float ex, out float ey))
            baseAngle = MathF.Atan2(ey - anchorY, ex - anchorX);

        if (moveType == MovementType.Air || moveType == MovementType.None)
        {
            stageX = Math.Clamp(anchorX + MathF.Cos(baseAngle) * 200f, 40f, world.CurrentMap.WorldWidth - 40f);
            stageY = Math.Clamp(anchorY + MathF.Sin(baseAngle) * 200f, 40f, world.CurrentMap.WorldHeight - 40f);
            return;
        }

        ReadOnlySpan<float> dists = stackalloc float[] { 180f, 140f, 220f, 120f };
        ReadOnlySpan<float> degOffsets = stackalloc float[] { 0f, 35f, -35f, 70f, -70f, 120f, -120f, 180f };
        const float DegToRad = MathF.PI / 180f;

        for (int d = 0; d < dists.Length; d++)
        {
            float r = dists[d];
            for (int a = 0; a < degOffsets.Length; a++)
            {
                float ang = baseAngle + degOffsets[a] * DegToRad;
                float cx = Math.Clamp(anchorX + MathF.Cos(ang) * r, 40f, world.CurrentMap.WorldWidth - 40f);
                float cy = Math.Clamp(anchorY + MathF.Sin(ang) * r, 40f, world.CurrentMap.WorldHeight - 40f);
                if (WWPathBoost.TryFindOpenTileInRegion(world.Pathing, moveType, anchorX, anchorY, cx, cy, minClearance: 2, searchRadiusTiles: 6, out float sx, out float sy))
                {
                    stageX = sx;
                    stageY = sy;
                    return;
                }
            }
        }

        WWPathBoost.TryClampToReachableTile(world.Pathing, moveType, anchorX, anchorY, anchorX, anchorY, out stageX, out stageY);
    }
}
