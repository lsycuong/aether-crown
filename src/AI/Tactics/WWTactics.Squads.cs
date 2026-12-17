using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static void PruneAndAssignSquadSet(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
    {
        UnitStore store = world.Store;
        for (int i = state.Squads.Count - 1; i >= 0; i--)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            for (int m = sq.Members.Count - 1; m >= 0; m--)
            {
                UnitHandle h = sq.Members[m];
                if (!store.IsAlive(h) || (store.Flags[h.Index] & UnitFlags.Builder) != 0)
                {
                    sq.Members.RemoveAt(m);
                }
                else if (sq.State != AetherKingdomBrain.SquadState.AmphibiousCrossing &&
                         (store.Flags[h.Index] & UnitFlags.CarriedInTransport) != 0)
                {
                    sq.Members.RemoveAt(m);
                }
            }
            if (sq.Members.Count == 0 && (sq.Launched || sq.IsDefense || (world.TickNumber - sq.CreatedTick) > 360))
                state.Squads.RemoveAt(i);
        }
    }

    public static void RecruitSquad(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId, AetherKingdomBrain.AiSquad squad)
    {
        if (squad.Members.Count >= squad.DesiredSize || world.Registry == null) return;
        UnitStore store = world.Store;
        var inSquad = BuildInSquadSet(world, state);
        var recruitedSlots = new List<int>(squad.DesiredSize);

        bool wantAirOnly = !squad.IsDefense && IsAirWing(world, squad);
        bool wantHoverOnly = !squad.IsDefense && squad.Domain == AetherKingdomBrain.SquadDomain.Hover;
        bool isNavalSq = squad.IsNaval || squad.Domain == AetherKingdomBrain.SquadDomain.Naval;
        int curFront = 0, curArt = 0, curAA = 0, curEng = 0;

        for (int i = 0; i < squad.Members.Count; i++)
        {
            UnitHandle h = squad.Members[i];
            if (!store.IsAlive(h)) continue;
            var def = world.Registry.GetUnitById(store.TypeId[h.Index]);
            if (def == null) continue;
            if (!def.Attack.CanAttackFlyingUnits && def.Attack.MaxAttackRange >= 250f) curArt++;
            else if (def.Attack.CanAttackFlyingUnits && !def.Attack.CanAttackLandUnits) curAA++;
            else curFront++;
        }

        int desiredEng = (!squad.IsDefense && !isNavalSq && !wantAirOnly) ? Math.Max(1, squad.DesiredSize / 14) : 0;

        if (!squad.IsDefense && own.VipUnits.Count > 0)
        {
            for (int v = 0; v < own.VipUnits.Count && squad.Members.Count < squad.DesiredSize; v++)
            {
                UnitHandle vipH = own.VipUnits[v];
                if (!store.IsAlive(vipH)) continue;
                int vs = vipH.Index;
                if (inSquad.Contains(vs) || (store.Flags[vs] & UnitFlags.CarriedInTransport) != 0) continue;
                if (store.Order[vs] != OrderType.None && store.Order[vs] != OrderType.Patrol) continue;
                if (!CanVipOperateWithoutCatalog(world, state, vs)) continue;
                MovementType vmt = store.MoveType[vs];
                if (isNavalSq != (vmt == MovementType.Water)) continue;
                if (wantAirOnly && vmt != MovementType.Air) continue;
                if (wantHoverOnly && vmt != MovementType.Hover && vmt != MovementType.OverCliffWater && vmt != MovementType.Air) continue;
                if (!state.EscortCounts.TryGetValue(vs, out int escCnt) || escCnt <= 0) continue;
                if (vmt != MovementType.Air && !WWMapBridge.CanReachSafe(world.Pathing, store.PosX[vs], store.PosY[vs], squad.StagingX, squad.StagingY, vmt))
                    continue;

                squad.Members.Add(vipH);
                inSquad.Add(vs);
                recruitedSlots.Add(vs);
                curFront++;
            }
        }

        Span<float> radiiSq = stackalloc float[] { 3600f * 3600f, float.MaxValue };
        for (int pass = 0; pass < radiiSq.Length && squad.Members.Count < squad.DesiredSize; pass++)
        {
            float maxR2 = radiiSq[pass];
            for (int i = 0; i < own.CombatUnits.Count && squad.Members.Count < squad.DesiredSize; i++)
            {
                UnitHandle uh = own.CombatUnits[i];
                if (!store.IsAlive(uh)) continue;
                int s = uh.Index;
                if (inSquad.Contains(s) || (store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
                OrderType uOrd = store.Order[s];
                if (uOrd != OrderType.None && uOrd != OrderType.Patrol && uOrd != OrderType.Move) continue;

                MovementType mt = store.MoveType[s];
                if (isNavalSq)
                {
                    if (mt != MovementType.Water) continue;
                }
                else
                {
                    if (mt == MovementType.Water) continue;
                    if (wantAirOnly && mt != MovementType.Air) continue;
                    if (wantHoverOnly && mt != MovementType.Hover && mt != MovementType.OverCliffWater && mt != MovementType.Air) continue;
                }

                var def = world.Registry.GetUnitById(store.TypeId[s]);
                if (def == null) continue;
                bool isInterceptor = mt == MovementType.Air && def.Attack.CanAttackFlyingUnits && !def.Attack.CanAttackLandUnits;
                if (!wantAirOnly && !squad.IsDefense && isInterceptor && own.AirTotal >= 8) continue;

                float dx = store.PosX[s] - squad.StagingX, dy = store.PosY[s] - squad.StagingY;
                if (dx * dx + dy * dy > maxR2) continue;

                bool fastReach = mt == MovementType.Air || (dx * dx + dy * dy <= 520f * 520f);
                if (!fastReach && !WWMapBridge.CanReachSafe(world.Pathing, store.PosX[s], store.PosY[s], squad.StagingX, squad.StagingY, mt))
                {
                    if (squad.Members.Count == 0 || state.NextInt(0, 100) > 2) continue;
                }

                bool isArt = !def.Attack.CanAttackFlyingUnits && def.Attack.MaxAttackRange >= 250f;
                bool isGroundAA = mt != MovementType.Air && def.Attack.CanAttackFlyingUnits && !def.Attack.CanAttackLandUnits;
                if (!squad.IsDefense && !isNavalSq && !wantAirOnly && pass == 0)
                {
                    if (isArt && curArt > squad.DesiredSize * 0.30f) continue;
                    if (isGroundAA && curAA > squad.DesiredSize * 0.28f) continue;
                }

                squad.Members.Add(uh);
                inSquad.Add(s);
                recruitedSlots.Add(s);
                if (isArt) curArt++;
                else if (isGroundAA) curAA++;
                else curFront++;
            }

            if (curEng < desiredEng && squad.Members.Count < squad.DesiredSize)
            {
                for (int i = 0; i < own.EscortCandidates.Count && curEng < desiredEng && squad.Members.Count < squad.DesiredSize; i++)
                {
                    UnitHandle eh = own.EscortCandidates[i];
                    if (!store.IsAlive(eh)) continue;
                    int s = eh.Index;
                    if ((store.Flags[s] & UnitFlags.Builder) == 0) continue;
                    if (inSquad.Contains(s) || (store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
                    if (store.Order[s] != OrderType.None) continue;
                    float dx = store.PosX[s] - squad.StagingX, dy = store.PosY[s] - squad.StagingY;
                    if (dx * dx + dy * dy > maxR2) continue;
                    if (!WWMapBridge.CanReachSafe(world.Pathing, store.PosX[s], store.PosY[s], squad.StagingX, squad.StagingY, store.MoveType[s])) continue;
                    squad.Members.Add(eh);
                    inSquad.Add(s);
                    recruitedSlots.Add(s);
                    curEng++;
                }
            }
        }

        // Batch move recruited units to staging spot so IssueOrder spreads formation instead of clumping
        var moveBatch = new List<int>(recruitedSlots.Count);
        for (int i = 0; i < recruitedSlots.Count; i++)
        {
            int s = recruitedSlots[i];
            float dx = store.PosX[s] - squad.StagingX, dy = store.PosY[s] - squad.StagingY;
            if (dx * dx + dy * dy > 160f * 160f)
                moveBatch.Add(s);
        }
        IssueBatchOrder(world, moveBatch, OrderType.AttackMove, squad.StagingX, squad.StagingY);
    }

    private static void DispatchAirWings(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state,
        int teamId, GamePhase phase, int activeAirWings)
    {
        int maxAirWings = phase == GamePhase.Early ? 3 : (phase == GamePhase.Mid ? 6 : (phase == GamePhase.Late ? 9 : 14));
        if (activeAirWings >= maxAirWings) return;

        var inSquad = BuildInSquadSet(world, state);
        var idleAir = new List<UnitHandle>(own.AvailableCombatUnits.Count);
        for (int i = 0; i < own.AvailableCombatUnits.Count; i++)
        {
            UnitHandle h = own.AvailableCombatUnits[i];
            if (!world.Store.IsAlive(h)) continue;
            int s = h.Index;
            if (inSquad.Contains(s) || (world.Store.Flags[s] & UnitFlags.CarriedInTransport) != 0) continue;
            OrderType ord = world.Store.Order[s];
            if (ord != OrderType.None && ord != OrderType.Patrol) continue;
            if (world.Store.MoveType[s] == MovementType.Air)
                idleAir.Add(h);
        }
        if (idleAir.Count < 5) return;

        int minLaunch = idleAir.Count >= 18 ? 14 : idleAir.Count;
        int wingLimit = Math.Min(20, minLaunch);
        int wingsCreated = 0;
        int cursor = 0;

        while (cursor + 4 < idleAir.Count && (activeAirWings + wingsCreated) < maxAirWings && wingsCreated < 2)
        {
            int take = Math.Min(wingLimit, idleAir.Count - cursor);
            var wing = new AetherKingdomBrain.AiSquad
            {
                Id = state.NextSquadId++,
                Domain = AetherKingdomBrain.SquadDomain.AirWing,
                State = AetherKingdomBrain.SquadState.Attacking,
                IsDefense = false,
                IsNaval = false,
                DesiredSize = take,
                StagingX = own.CenterX,
                StagingY = own.CenterY,
                CreatedTick = world.TickNumber,
                LastProgressTick = world.TickNumber
            };
            var batch = new List<int>(take);
            for (int k = 0; k < take; k++)
            {
                UnitHandle h = idleAir[cursor + k];
                wing.Members.Add(h);
                batch.Add(h.Index);
            }
            cursor += take;

            UnitHandle target = PickTargetForSquad(world, intel, own, state, teamId, wing);
            if (!world.Store.IsAlive(target)) break;

            wing.Launched = true;
            wing.StagingActive = false;
            wing.StagingSpotPicked = true;
            wing.TargetUnit = target;
            wing.TargetX = world.Store.PosX[target.Index];
            wing.TargetY = world.Store.PosY[target.Index];
            wing.ReissueTimerRw = 480f;
            state.Squads.Add(wing);
            IssueBatchOrder(world, batch, OrderType.AttackMove, wing.TargetX, wing.TargetY);
            state.AttackSquadCounter++;
            state.AttackSquadsLaunched++;
            wingsCreated++;
        }
    }

    private static void StepSquads(
        SimWorld world, AetherAiConfig cfg, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId, float dtRw)
    {
        for (int i = state.Squads.Count - 1; i >= 0; i--)
        {
            AetherKingdomBrain.AiSquad sq = state.Squads[i];
            if (sq.Members.Count == 0) continue;

            sq.ReissueTimerRw = MathF.Max(0f, sq.ReissueTimerRw - dtRw);
            sq.DefendTimerRw = MathF.Max(0f, sq.DefendTimerRw - dtRw);

            if (sq.State == AetherKingdomBrain.SquadState.AmphibiousCrossing)
            {
                sq.ActiveAgeRw += dtRw;
                StepAmphibiousCrossingSquad(world, intel, own, state, teamId, sq);
            }
            else if (sq.IsDefense)
            {
                UpdateDefenseSquad(world, intel, own, state, teamId, sq);
            }
            else
            {
                UpdateAttackSquad(world, cfg, intel, own, state, teamId, sq, dtRw, i);
            }
        }
    }

    private static void UpdateDefenseSquad(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId, AetherKingdomBrain.AiSquad sq)
    {
        AetherKingdomBrain.BaseZone? anchor = null;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            if (!state.BaseZones[i].Destroyed && (sq.AnchorBaseZoneId == 0 || state.BaseZones[i].ZoneId == sq.AnchorBaseZoneId))
            {
                anchor = state.BaseZones[i];
                if (state.BaseZones[i].ZoneId == sq.AnchorBaseZoneId) break;
            }
        }

        if (anchor != null && sq.DefendTimerRw == 0f)
        {
            UnitHandle enemy = FindEnemyNearPoint(world, intel, teamId, anchor.X, anchor.Y, anchor.Radius + 180f);
            if (world.Store.IsAlive(enemy) && CanSquadReach(world, sq, world.Store.PosX[enemy.Index], world.Store.PosY[enemy.Index]))
            {
                sq.TargetUnit = enemy;
                sq.DefendTimerRw = 350f;
                sq.TargetX = world.Store.PosX[enemy.Index];
                sq.TargetY = world.Store.PosY[enemy.Index];
                sq.ReissueTimerRw = MathF.Min(sq.ReissueTimerRw, 80f);
            }
            else
            {
                sq.TargetUnit = UnitHandle.Invalid;
            }
        }

        if (sq.DefendTimerRw == 0f && sq.Members.Count > 0)
        {
            bool airWing = IsAirWing(world, sq);
            AetherKingdomBrain.BaseZone? bestBase = null;
            UnitHandle bestEnemy = UnitHandle.Invalid;
            float bestD2 = float.MaxValue;

            for (int b = 0; b < state.BaseZones.Count; b++)
            {
                AetherKingdomBrain.BaseZone bz = state.BaseZones[b];
                if (bz.Destroyed || !bz.UnderAttack) continue;
                UnitHandle enemy = FindEnemyNearPoint(world, intel, teamId, bz.X, bz.Y, bz.Radius + 160f);
                if (!world.Store.IsAlive(enemy) || !CanSquadReach(world, sq, world.Store.PosX[enemy.Index], world.Store.PosY[enemy.Index])) continue;
                float dx = sq.TargetX - bz.X, dy = sq.TargetY - bz.Y;
                float d2 = dx * dx + dy * dy;
                if (!airWing && d2 > 4800f * 4800f) continue;
                if (d2 < bestD2) { bestD2 = d2; bestBase = bz; bestEnemy = enemy; }
            }

            if (bestBase != null && world.Store.IsAlive(bestEnemy))
            {
                sq.AnchorBaseZoneId = bestBase.ZoneId;
                sq.TargetUnit = bestEnemy;
                sq.TargetX = world.Store.PosX[bestEnemy.Index];
                sq.TargetY = world.Store.PosY[bestEnemy.Index];
                sq.DefendTimerRw = 400f + (sq.Id % 10) * 15f;
                sq.ReissueTimerRw = 0f;
                IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, sq.TargetX, sq.TargetY);
            }
            else if (world.Store.IsAlive(own.AttackedBuilding))
            {
                float dx = sq.TargetX - own.AttackedBuildingX, dy = sq.TargetY - own.AttackedBuildingY;
                if ((airWing || dx * dx + dy * dy <= 4800f * 4800f) &&
                    CanSquadReach(world, sq, own.AttackedBuildingX, own.AttackedBuildingY))
                {
                    sq.TargetUnit = own.AttackedBuildingAttacker;
                    sq.TargetX = own.AttackedBuildingX;
                    sq.TargetY = own.AttackedBuildingY;
                    sq.DefendTimerRw = 350f + (sq.Id % 10) * 15f;
                    sq.ReissueTimerRw = 0f;
                    IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, sq.TargetX, sq.TargetY);
                }
            }
        }
    }
}
