using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static int EstimateVipEscortCap(SimWorld world, int slot)
    {
        var def = world.Registry?.GetUnitById(world.Store.TypeId[slot]);
        if (def == null) return 1;
        if (def.Core.IsExperimental || def.Core.Price >= 12000f) return 3;
        if (!def.Core.IsBuilding && def.Attack.MaxAttackRange >= 250f && def.Core.Price >= 2500f) return 2;
        return 1;
    }

    private static void CleanupAndCountEscorts(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
    {
        state.EscortCounts.Clear();
        UnitStore store = world.Store;
        var checkUnits = new List<UnitHandle>(own.CombatUnits.Count + own.BuildersList.Count);
        checkUnits.AddRange(own.CombatUnits);
        checkUnits.AddRange(own.BuildersList);

        for (int i = 0; i < checkUnits.Count; i++)
        {
            UnitHandle eh = checkUnits[i];
            if (!store.IsAlive(eh)) continue;
            int es = eh.Index;
            if ((store.Flags[es] & UnitFlags.CarriedInTransport) != 0) continue;

            OrderType ord = store.Order[es];
            if (ord != OrderType.Guard && ord != OrderType.Repair) continue;

            int ts = store.TargetSlot[es];
            var vipH = new UnitHandle(ts, store.TargetGen[es]);
            if (!store.IsAlive(vipH) || store.TeamId[ts] != store.TeamId[es])
            {
                ClearUnitOrder(store, es);
                continue;
            }
            if (ord == OrderType.Repair && (store.Flags[ts] & UnitFlags.Building) != 0)
                continue;

            MovementType vipMt = store.MoveType[ts];
            MovementType escMt = store.MoveType[es];
            bool crossMismatch = (vipMt == MovementType.Water && escMt != MovementType.Water && escMt != MovementType.Air)
                                 || (vipMt == MovementType.Air && escMt != MovementType.Air);
            bool stranded = !state.LandConnectedToEnemy && vipMt == MovementType.Land;
            int cur = state.EscortCounts.TryGetValue(ts, out int c) ? c : 0;
            int cap = EstimateVipEscortCap(world, ts);

            if (ord == OrderType.Guard && (stranded || crossMismatch || cur >= cap))
            {
                ClearUnitOrder(store, es);
                continue;
            }
            state.EscortCounts[ts] = cur + 1;
        }
    }

    private static void AssignEscorts(SimWorld world, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state)
    {
        if (own.EscortCandidates.Count == 0 || world.Registry == null) return;
        UnitStore store = world.Store;
        var inSquad = BuildInSquadSet(world, state);

        var vips = new List<UnitHandle>(8);
        for (int i = 0; i < own.VipUnits.Count && vips.Count < 8; i++)
        {
            UnitHandle vh = own.VipUnits[i];
            if (!store.IsAlive(vh)) continue;
            if (!CanVipOperateWithoutCatalog(world, state, vh.Index)) continue;
            vips.Add(vh);
        }
        for (int i = 0; i < own.BuildersList.Count && vips.Count < 8; i++)
        {
            UnitHandle bh = own.BuildersList[i];
            if (!store.IsAlive(bh)) continue;
            if (store.Order[bh.Index] == OrderType.Build &&
                CanVipOperateWithoutCatalog(world, state, bh.Index))
            {
                AetherKingdomBrain.BaseZone? bz = FindContainingBase(state, store.PosX[bh.Index], store.PosY[bh.Index]);
                if (bz != null && bz.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost)
                    vips.Add(bh);
            }
        }
        if (vips.Count == 0) return;

        var usedEscorts = new HashSet<int>();
        Span<int> one = stackalloc int[1];

        for (int vIdx = 0; vIdx < vips.Count; vIdx++)
        {
            UnitHandle vipH = vips[vIdx];
            int vs = vipH.Index;
            var vipDef = world.Registry.GetUnitById(store.TypeId[vs]);
            bool vipWoundedTitan = vipDef != null && (vipDef.Core.IsExperimental || vipDef.Core.Price >= 12000f) && store.Hp[vs] < store.MaxHp[vs] * 0.85f;
            int curEscorts = state.EscortCounts.TryGetValue(vs, out int c) ? c : 0;
            int cap = EstimateVipEscortCap(world, vs);
            if (curEscorts >= cap) continue;

            MovementType vipMt = store.MoveType[vs];
            bool vipCrossingSea = !state.LandConnectedToEnemy && vipMt != MovementType.Air && vipMt != MovementType.Water;

            for (int eIdx = 0; eIdx < own.EscortCandidates.Count && curEscorts < cap; eIdx++)
            {
                UnitHandle escH = own.EscortCandidates[eIdx];
                if (!store.IsAlive(escH)) continue;
                int es = escH.Index;
                if (es == vs || usedEscorts.Contains(es) || inSquad.Contains(es)) continue;
                if (store.Order[es] != OrderType.None) continue;

                MovementType escMt = store.MoveType[es];
                if (vipMt == MovementType.Water && escMt != MovementType.Water && escMt != MovementType.Air) continue;
                if (vipMt == MovementType.Air && escMt != MovementType.Air) continue;
                if (vipCrossingSea && escMt != MovementType.Air && escMt != MovementType.Hover && escMt != MovementType.OverCliffWater) continue;

                float dx = store.PosX[es] - store.PosX[vs];
                float dy = store.PosY[es] - store.PosY[vs];
                if (dx * dx + dy * dy > 1600f * 1600f) continue;

                one[0] = es;
                if ((store.Flags[es] & UnitFlags.Builder) != 0 && vipWoundedTitan)
                    world.IssueAssistBuildOrRepairOrder(one, vipH);
                else
                    world.IssueGuardOrder(one, vipH, store.PosX[vs], store.PosY[vs]);

                usedEscorts.Add(es);
                curEscorts++;
                state.EscortCounts[vs] = curEscorts;
            }
        }
    }

    private static void PushEscortedVipsToFront(
        SimWorld world, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state, int teamId)
    {
        if (state.DefensivePersonality || own.VipUnits.Count == 0 || state.EscortCounts.Count == 0) return;
        UnitStore store = world.Store;
        var inSquad = BuildInSquadMap(world, state);

        UnitHandle cachedPrimary = UnitHandle.Invalid;
        bool resolvedPrimary = false;
        int pushed = 0;
        Span<int> one = stackalloc int[1];

        for (int vIdx = 0; vIdx < own.VipUnits.Count && pushed < 4; vIdx++)
        {
            UnitHandle vipH = own.VipUnits[vIdx];
            if (!store.IsAlive(vipH)) continue;
            int vs = vipH.Index;
            if (!state.EscortCounts.TryGetValue(vs, out int escCnt) || escCnt <= 0) continue;
            if (!CanVipOperateWithoutCatalog(world, state, vs)) continue;
            if (store.Hp[vs] < store.MaxHp[vs] * 0.60f) continue;
            if (store.Order[vs] != OrderType.None) continue;

            inSquad.TryGetValue(vs, out AetherKingdomBrain.AiSquad? existingSq);
            if (existingSq != null && !existingSq.IsDefense && existingSq.Launched && !existingSq.StagingActive)
                continue;

            if (!resolvedPrimary)
            {
                resolvedPrimary = true;
                cachedPrimary = (store.IsAlive(state.PrimaryTarget) &&
                                 world.AreTeamsHostile(teamId, store.TeamId[state.PrimaryTarget.Index]))
                    ? state.PrimaryTarget
                    : PickStrategicTarget(world, intel, own, state, teamId);
            }

            UnitHandle target = FindReachableTargetForUnit(world, intel, state, teamId, vs, cachedPrimary);
            if (!store.IsAlive(target)) continue;
            float tx = store.PosX[target.Index], ty = store.PosY[target.Index];

            if (existingSq == null)
            {
                AetherKingdomBrain.AiSquad? joined = null;
                for (int sIdx = 0; sIdx < state.Squads.Count; sIdx++)
                {
                    AetherKingdomBrain.AiSquad sq = state.Squads[sIdx];
                    if (sq.IsDefense || !sq.Launched || sq.StagingActive || !store.IsAlive(sq.TargetUnit)) continue;
                    if ((sq.Domain == AetherKingdomBrain.SquadDomain.Naval) != (store.MoveType[vs] == MovementType.Water)) continue;
                    if (sq.Domain == AetherKingdomBrain.SquadDomain.AirWing && store.MoveType[vs] != MovementType.Air) continue;
                    if (sq.Members.Count >= Math.Max(sq.DesiredSize + 4, 24)) continue;
                    float dx = sq.StagingX - store.PosX[vs], dy = sq.StagingY - store.PosY[vs];
                    if (dx * dx + dy * dy > 3200f * 3200f) continue;
                    if (!WWMapBridge.CanReachSafe(world.Pathing, store.PosX[vs], store.PosY[vs],
                        store.PosX[sq.TargetUnit.Index], store.PosY[sq.TargetUnit.Index], store.MoveType[vs]))
                        continue;

                    sq.Members.Add(vipH);
                    one[0] = vs;
                    world.IssueAttackMoveOrder(one, store.PosX[sq.TargetUnit.Index], store.PosY[sq.TargetUnit.Index]);
                    joined = sq;
                    break;
                }
                if (joined != null) continue;
            }
            else if (existingSq.IsDefense)
            {
                existingSq.Members.Remove(vipH);
            }
            else
            {
                continue;
            }

            if (state.Squads.Count >= 26) continue;

            var spear = new AetherKingdomBrain.AiSquad
            {
                Id = state.NextSquadId++,
                Domain = store.MoveType[vs] == MovementType.Water ? AetherKingdomBrain.SquadDomain.Naval
                    : (store.MoveType[vs] == MovementType.Air ? AetherKingdomBrain.SquadDomain.AirWing : AetherKingdomBrain.SquadDomain.Ground),
                IsDefense = false,
                IsNaval = store.MoveType[vs] == MovementType.Water,
                DesiredSize = Math.Max(6, 4 + escCnt * 2),
                Launched = true,
                StagingActive = false,
                State = AetherKingdomBrain.SquadState.Attacking,
                TargetUnit = target,
                TargetX = tx,
                TargetY = ty,
                StagingX = tx,
                StagingY = ty,
                ReissueTimerRw = 540f,
                CreatedTick = world.TickNumber,
                LastProgressTick = world.TickNumber
            };
            spear.Members.Add(vipH);

            var batch = new List<int>(8) { vs };
            int pulled = 0;
            for (int uIdx = 0; uIdx < own.AvailableCombatUnits.Count && pulled < 6; uIdx++)
            {
                UnitHandle suH = own.AvailableCombatUnits[uIdx];
                if (!store.IsAlive(suH)) continue;
                int su = suH.Index;
                if (su == vs || inSquad.ContainsKey(su)) continue;
                OrderType suOrd = store.Order[su];
                if (suOrd != OrderType.None && suOrd != OrderType.Patrol) continue;
                if (spear.IsNaval != (store.MoveType[su] == MovementType.Water)) continue;
                if (!CanVipOperateWithoutCatalog(world, state, su)) continue;
                float dx = store.PosX[su] - store.PosX[vs], dy = store.PosY[su] - store.PosY[vs];
                if (dx * dx + dy * dy > 1600f * 1600f) continue;
                if (store.MoveType[su] != store.MoveType[vs] && store.MoveType[su] != MovementType.Air &&
                    !WWMapBridge.CanReachSafe(world.Pathing, store.PosX[su], store.PosY[su], tx, ty, store.MoveType[su]))
                    continue;
                spear.Members.Add(suH);
                inSquad[su] = spear;
                batch.Add(su);
                pulled++;
            }

            state.Squads.Add(spear);
            IssueBatchOrder(world, batch, OrderType.AttackMove, tx, ty);
            state.AttackSquadCounter++;
            state.AttackSquadsLaunched++;
            pushed++;
        }
    }
}
