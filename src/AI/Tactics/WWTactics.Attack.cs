using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.AI;

public static partial class WWTactics
{
    private static void UpdateAttackSquad(
        SimWorld world, AetherAiConfig cfg, WWIntel intel, WWIntel.TeamSnapshot own, AetherKingdomBrain.TeamState state,
        int teamId, AetherKingdomBrain.AiSquad sq, float dtRw, int squadListIndex)
    {
        UnitStore store = world.Store;

        if (!sq.Launched)
        {
            sq.GatherTimerRw += dtRw;
            sq.LaunchDelayRw = MathF.Max(0f, sq.LaunchDelayRw - dtRw);
            if ((sq.Members.Count == 0 && sq.GatherTimerRw > 360f) || (sq.Members.Count < 4 && sq.GatherTimerRw > 1800f))
            {
                state.Squads.RemoveAt(squadListIndex);
                return;
            }

            bool ready = (sq.LaunchDelayRw <= 0f && sq.Members.Count >= 6)
                         || (sq.Members.Count >= sq.DesiredSize)
                         || (sq.Members.Count >= Math.Max(5, sq.DesiredSize / 2) && sq.GatherTimerRw > 260f)
                         || (sq.Members.Count >= 4 && sq.GatherTimerRw > 540f);
            if (ready)
            {
                sq.Launched = true;
                state.AttackSquadsLaunched++;
                if (IsAirWing(world, sq) || sq.IsNaval || sq.Members.Count <= 10)
                {
                    sq.StagingActive = false;
                    sq.StagingSpotPicked = true;
                    sq.ReissueTimerRw = 0f;
                    sq.State = AetherKingdomBrain.SquadState.Attacking;
                }
                else
                {
                    sq.StagingActive = true;
                    sq.StagingSpotPicked = false;
                    sq.ReissueTimerRw = 0f;
                }
            }
            return;
        }

        if (!store.IsAlive(sq.TargetUnit) || (store.Flags[sq.TargetUnit.Index] & UnitFlags.CarriedInTransport) != 0)
        {
            sq.TargetUnit = PickTargetForSquad(world, intel, own, state, teamId, sq);
            if (store.IsAlive(sq.TargetUnit) && !CanSquadReach(world, sq, store.PosX[sq.TargetUnit.Index], store.PosY[sq.TargetUnit.Index]))
                sq.TargetUnit = UnitHandle.Invalid;
        }

        if (!store.IsAlive(sq.TargetUnit))
        {
            sq.ActiveAgeRw += dtRw;
            if (sq.Domain == AetherKingdomBrain.SquadDomain.Ground && !state.LandConnectedToEnemy)
            {
                if (own.TransportsList.Count > 0)
                {
                    sq.State = AetherKingdomBrain.SquadState.AmphibiousCrossing;
                    sq.ActiveAgeRw = 0f;
                    return;
                }
                // Perimeter defense fallback when island-locked with no transports
                sq.IsDefense = true;
                sq.State = AetherKingdomBrain.SquadState.Defending;
                IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.AttackMove, sq.StagingX, sq.StagingY);
                return;
            }
            if (sq.Members.Count == 0 || sq.ActiveAgeRw > 260f)
                state.Squads.RemoveAt(squadListIndex);
            return;
        }

        float tx = store.PosX[sq.TargetUnit.Index], ty = store.PosY[sq.TargetUnit.Index];

        if (sq.StagingActive)
        {
            float d2ToTarget = (sq.TargetX - tx) * (sq.TargetX - tx) + (sq.TargetY - ty) * (sq.TargetY - ty);
            if (d2ToTarget <= 2400f * 2400f)
            {
                sq.StagingActive = false;
                sq.StagingSpotPicked = true;
                sq.ReissueTimerRw = 0f;
            }
            else
            {
                sq.StagingTimeoutRw += dtRw;
                if (!sq.StagingSpotPicked)
                {
                    sq.StagingRetryRw = MathF.Max(0f, sq.StagingRetryRw - dtRw);
                    if (sq.StagingRetryRw == 0f)
                    {
                        sq.StagingRetryRw = 20f;
                        PickFlankStagingSpot(world, state, sq);
                    }
                }
                else
                {
                    int arrived = 0, damagedCount = 0, total = sq.Members.Count;
                    for (int m = 0; m < total; m++)
                    {
                        int ms = sq.Members[m].Index;
                        float dx = store.PosX[ms] - sq.StagingX, dy = store.PosY[ms] - sq.StagingY;
                        if (dx * dx + dy * dy <= 480f * 480f) arrived++;
                        if (store.LastDamagedTick[ms] >= 0 && (world.TickNumber - store.LastDamagedTick[ms]) <= 30) damagedCount++;
                    }
                    if (total > 0 && ((float)arrived / total >= 0.55f || (sq.StagingTimeoutRw > 450f && arrived >= Math.Max(2, total / 3))))
                    {
                        sq.StagingActive = false;
                        sq.ReissueTimerRw = 0f;
                    }
                    if (damagedCount >= 1)
                    {
                        sq.StagingActive = false;
                        sq.ReissueTimerRw = 0f;
                    }
                }

                if (sq.StagingTimeoutRw > 700f)
                {
                    sq.StagingActive = false;
                    sq.ReissueTimerRw = 0f;
                }
            }
        }

        if (!sq.StagingActive)
        {
            sq.State = AetherKingdomBrain.SquadState.Attacking;
            sq.ActiveAgeRw += dtRw;

            if (sq.ReissueTimerRw == 0f)
            {
                sq.ReissueTimerRw = 540f + (sq.Id % 12) * 18f;

                if (cfg.AllowRetreatMicro && ShouldRetreat(world, intel, teamId, sq))
                {
                    AetherKingdomBrain.BaseZone? safeBase = FindSafeRepairBase(state, sq);
                    if (safeBase != null)
                    {
                        IssueBatchOrder(world, CollectAliveSlots(world, sq.Members), OrderType.Move, safeBase.X, safeBase.Y);
                        sq.TargetX = safeBase.X;
                        sq.TargetY = safeBase.Y;
                        sq.StagingX = safeBase.X;
                        sq.StagingY = safeBase.Y;
                        sq.ActiveAgeRw = 2900f;
                        sq.StagingActive = true;
                        sq.StagingSpotPicked = true;
                        sq.StagingTimeoutRw = 250f;
                        sq.State = AetherKingdomBrain.SquadState.Retreating;
                        sq.ReissueTimerRw = 420f + (sq.Id % 10) * 15f;
                        return;
                    }
                }

                float sdx = sq.TargetX - tx, sdy = sq.TargetY - ty;
                bool targetMovedFar = sdx * sdx + sdy * sdy > 560f * 560f;
                int reachableCombat = 0;
                int anchorSlot = -1;
                int woundedLead = -1;
                var combatList = new List<int>(sq.Members.Count);
                var engList = new List<int>(2);

                for (int m = 0; m < sq.Members.Count; m++)
                {
                    UnitHandle uh = sq.Members[m];
                    if (!store.IsAlive(uh)) continue;
                    int s = uh.Index;
                    if ((store.Flags[s] & UnitFlags.Builder) != 0)
                    {
                        if (store.Order[s] == OrderType.None || targetMovedFar) engList.Add(s);
                        continue;
                    }
                    if (woundedLead < 0 && store.Hp[s] < store.MaxHp[s] * 0.85f) woundedLead = s;
                    if (WWMapBridge.CanReachSafe(world.Pathing, store.PosX[s], store.PosY[s], tx, ty, store.MoveType[s], snapRadius: 8) &&
                        CanUnitEngageTarget(world, s, sq.TargetUnit.Index))
                    {
                        reachableCombat++;
                        if (anchorSlot < 0) anchorSlot = s;
                        if (store.Order[s] == OrderType.None || targetMovedFar || store.Order[s] == OrderType.Move)
                            combatList.Add(s);
                    }
                }

                if (reachableCombat == 0)
                {
                    sq.StagingActive = false;
                    sq.TargetUnit = UnitHandle.Invalid;
                }
                else
                {
                    if (combatList.Count > 0)
                    {
                        if (state.NextInt(0, 100) < 82)
                            IssueBatchOrder(world, combatList, OrderType.AttackMove, tx, ty);
                        else
                            world.IssueAttackTargetOrder(CollectionsMarshal.AsSpan(combatList), sq.TargetUnit);
                        sq.TargetX = tx;
                        sq.TargetY = ty;
                    }
                    if (engList.Count > 0)
                    {
                        if (woundedLead >= 0)
                        {
                            world.IssueAssistBuildOrRepairOrder(
                                CollectionsMarshal.AsSpan(engList),
                                new UnitHandle(woundedLead, store.Gen[woundedLead]));
                        }
                        else if (anchorSlot >= 0)
                        {
                            IssueBatchOrder(world, engList, OrderType.AttackMove, store.PosX[anchorSlot], store.PosY[anchorSlot]);
                        }
                    }
                }
            }
        }

        if (sq.Members.Count == 0 || (sq.ActiveAgeRw > 1000f && sq.Members.Count < 3) || sq.ActiveAgeRw > 11000f)
            state.Squads.RemoveAt(squadListIndex);
    }

    private static void PickFlankStagingSpot(SimWorld world, AetherKingdomBrain.TeamState state, AetherKingdomBrain.AiSquad sq)
    {
        if (!world.Store.IsAlive(sq.TargetUnit) || world.CurrentMap == null) return;
        float tx = world.Store.PosX[sq.TargetUnit.Index], ty = world.Store.PosY[sq.TargetUnit.Index];
        float baseAngle = MathF.Atan2(sq.StagingY - ty, sq.StagingX - tx);
        int flankSlot = sq.Id % 3;
        float primaryOff = (flankSlot == 1 ? 48f : (flankSlot == 2 ? -48f : 0f)) * (MathF.PI / 180f);
        Span<float> offsets = stackalloc float[]
        {
            primaryOff, primaryOff * 0.5f, -primaryOff, 0f,
            primaryOff + 0.488f, -primaryOff - 0.488f, 1.5708f, -1.5708f
        };

        float rawDist = MathF.Sqrt((sq.StagingX - tx) * (sq.StagingX - tx) + (sq.StagingY - ty) * (sq.StagingY - ty));
        float maxR = MathF.Max(720f, rawDist * 0.55f);
        bool hasLand = false, hasSea = false;
        for (int i = 0; i < sq.Members.Count; i++)
        {
            if (!world.Store.IsAlive(sq.Members[i])) continue;
            MovementType mt = world.Store.MoveType[sq.Members[i].Index];
            if (mt == MovementType.Land) hasLand = true;
            if (mt == MovementType.Water) hasSea = true;
        }

        for (int a = 0; a < offsets.Length; a++)
        {
            float ang = baseAngle + offsets[a];
            float dist = state.NextFloat(MathF.Min(360f, maxR * 0.65f), maxR);
            float candX = Math.Clamp(tx + MathF.Cos(ang) * dist, 40f, world.CurrentMap.WorldWidth - 40f);
            float candY = Math.Clamp(ty + MathF.Sin(ang) * dist, 40f, world.CurrentMap.WorldHeight - 40f);

            if (hasLand && !WWPathBoost.TryFindOpenTileInRegion(world.Pathing, MovementType.Land, tx, ty, candX, candY, 2, 6, out candX, out candY))
                continue;
            if (hasSea && !WWMapBridge.CanReachSafe(world.Pathing, candX, candY, tx, ty, MovementType.Water, 8))
                continue;

            sq.StagingX = candX;
            sq.StagingY = candY;
            sq.ReissueTimerRw = 0f;
            sq.StagingSpotPicked = true;
            var moveBatch = new List<int>(sq.Members.Count);
            for (int m = 0; m < sq.Members.Count; m++)
            {
                if (!world.Store.IsAlive(sq.Members[m])) continue;
                int ms = sq.Members[m].Index;
                if (world.Store.MoveType[ms] == MovementType.Air ||
                    WWMapBridge.CanReachSafe(world.Pathing, world.Store.PosX[ms], world.Store.PosY[ms], candX, candY, world.Store.MoveType[ms]))
                {
                    moveBatch.Add(ms);
                }
            }
            IssueBatchOrder(world, moveBatch, OrderType.AttackMove, candX, candY);
            return;
        }

        sq.StagingSpotPicked = true;
        sq.StagingActive = false;
        sq.ReissueTimerRw = 0f;
    }

    private static bool ShouldRetreat(SimWorld world, WWIntel intel, int teamId, AetherKingdomBrain.AiSquad sq)
    {
        if (sq.Members.Count < 4 || sq.Members.Count > 14 || !world.Store.IsAlive(sq.TargetUnit) || sq.ActiveAgeRw > 2800f)
            return false;
        int ts = sq.TargetUnit.Index;
        if (world.Store.Hp[ts] < world.Store.MaxHp[ts] * 0.30f) return false;

        float squadPower = 0f;
        double sumX = 0.0, sumY = 0.0, sumHp = 0.0, sumMaxHp = 0.0;
        for (int i = 0; i < sq.Members.Count; i++)
        {
            UnitHandle h = sq.Members[i];
            if (!world.Store.IsAlive(h)) continue;
            int s = h.Index;
            sumX += world.Store.PosX[s];
            sumY += world.Store.PosY[s];
            sumHp += world.Store.Hp[s];
            sumMaxHp += world.Store.MaxHp[s];
            squadPower += 1f + world.Store.MaxHp[s] / 450f;
        }
        double avgHp = sumMaxHp > 0.0 ? sumHp / sumMaxHp : 1.0;
        if (avgHp >= 0.45) return false;

        float cx = (float)(sumX / sq.Members.Count);
        float cy = (float)(sumY / sq.Members.Count);
        float enemyPower = intel.GetEnemyPowerAt(world, teamId, cx, cy, 1);
        return enemyPower > 35f && squadPower < enemyPower * 0.28f;
    }

    private static AetherKingdomBrain.BaseZone? FindSafeRepairBase(AetherKingdomBrain.TeamState state, AetherKingdomBrain.AiSquad sq)
    {
        AetherKingdomBrain.BaseZone? best = null;
        float bestD2 = float.MaxValue;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone bz = state.BaseZones[i];
            if (bz.Destroyed || bz.UnderAttack) continue;
            float d2 = bz.DistSq(sq.TargetX, sq.TargetY);
            if (d2 < bestD2) { bestD2 = d2; best = bz; }
        }
        return best;
    }
}
