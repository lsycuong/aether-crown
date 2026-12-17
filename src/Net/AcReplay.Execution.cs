using System;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Net;

public sealed partial class AcReplayLog
{
    public int ApplyTickCommands(SimWorld world, long tick, ref int cursor)
        => ApplyTickCommands(world, world.Registry, tick, ref cursor);

    public int ApplyTickCommands(SimWorld world, RwUnitRegistry? registry, long tick, ref int cursor)
    {
        int applied = 0;
        while (cursor < Commands.Count && Commands[cursor].Tick <= tick)
        {
            ReplayCommand c = Commands[cursor++];
            if (c.Tick == tick)
                ApplyCommand(world, registry, in c, ChatMessageReplayed);
            applied++;
        }
        return applied;
    }

    public static void ApplyCommand(
        SimWorld world,
        RwUnitRegistry? registry,
        in ReplayCommand c,
        Action<int, string>? onChat = null)
    {
        UnitStore store = world.Store;
        switch (c.Kind)
        {
            case ReplayCommandKind.Move:
                if (c.BoolArg) world.EnqueueWaypointOrder(c.UnitSlots, OrderType.Move, c.DestX, c.DestY);
                else world.IssueMoveOrder(c.UnitSlots, c.DestX, c.DestY, waitForFlowField: true);
                break;

            case ReplayCommandKind.AttackMove:
                if (c.BoolArg) world.EnqueueWaypointOrder(c.UnitSlots, OrderType.AttackMove, c.DestX, c.DestY);
                else world.IssueAttackMoveOrder(c.UnitSlots, c.DestX, c.DestY, waitForFlowField: true);
                break;

            case ReplayCommandKind.Stop:
                world.IssueStopOrder(c.UnitSlots);
                break;

            case ReplayCommandKind.HoldPosition:
                world.IssueHoldPositionOrder(c.UnitSlots);
                break;

            case ReplayCommandKind.Patrol:
                if (c.BoolArg) world.EnqueueWaypointOrder(c.UnitSlots, OrderType.Patrol, c.DestX, c.DestY);
                else world.IssuePatrolOrder(c.UnitSlots, c.DestX, c.DestY, waitForFlowField: true);
                break;

            case ReplayCommandKind.Guard:
            {
                UnitHandle tgt = ResolveTargetHandle(store, c.TargetSlot, c.TargetGen);
                world.IssueGuardOrder(c.UnitSlots, tgt, c.DestX, c.DestY, waitForFlowField: true);
                break;
            }

            case ReplayCommandKind.AttackTarget:
            {
                UnitHandle tgt = ResolveTargetHandle(store, c.TargetSlot, c.TargetGen);
                if (tgt.IsValid)
                    world.IssueAttackTargetOrder(c.UnitSlots, tgt, waitForFlowField: true);
                break;
            }

            case ReplayCommandKind.Repair:
            case ReplayCommandKind.AssistBuild:
            {
                UnitHandle tgt = ResolveTargetHandle(store, c.TargetSlot, c.TargetGen);
                if (tgt.IsValid)
                    world.IssueAssistBuildOrRepairOrder(c.UnitSlots, tgt, waitForFlowField: true);
                break;
            }

            case ReplayCommandKind.Reclaim:
            {
                UnitHandle tgt = ResolveTargetHandle(store, c.TargetSlot, c.TargetGen);
                if (tgt.IsValid)
                    world.IssueReclaimUnitOrder(c.UnitSlots, tgt, waitForFlowField: true);
                else
                    world.IssueReclaimTileOrder(c.UnitSlots, (int)c.DestX, (int)c.DestY, waitForFlowField: true);
                break;
            }

            case ReplayCommandKind.ReclaimTile:
                world.IssueReclaimTileOrder(c.UnitSlots, c.TargetSlot, (int)c.TargetGen, waitForFlowField: true);
                break;

            case ReplayCommandKind.Build:
            {
                RwUnitDef? bDef = ResolveUnitDef(registry, c.TypeId, c.StringArg);
                if (bDef == null || c.UnitSlots.Length == 0) break;
                int primary = c.UnitSlots[0];
                if ((uint)primary >= UnitStore.Capacity || (store.Flags[primary] & UnitFlags.Active) == 0) break;
                var bh = new UnitHandle(primary, store.Gen[primary]);
                UnitHandle site = world.Economy.TryStartBuild(world, bh, bDef, c.DestX, c.DestY, appendQueue: c.BoolArg);
                if (site.IsValid && c.UnitSlots.Length > 1 && (store.Flags[site.Index] & UnitFlags.UnderConstruction) != 0)
                {
                    Span<int> others = c.UnitSlots.AsSpan(1);
                    if (c.BoolArg)
                        world.EnqueueWaypointOrder(others, OrderType.Build, c.DestX, c.DestY, site.Index, site.Generation, bDef.RuntimeTypeId);
                    else
                        world.IssueAssistBuildOrRepairOrder(others, site, waitForFlowField: true);
                }
                break;
            }

            case ReplayCommandKind.Produce:
            {
                RwUnitDef? pDef = ResolveUnitDef(registry, c.TypeId, c.StringArg);
                if (pDef == null) break;
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int fs = c.UnitSlots[i];
                    if ((uint)fs >= UnitStore.Capacity || (store.Flags[fs] & UnitFlags.Active) == 0) continue;
                    world.Economy.TryEnqueueProduction(world, new UnitHandle(fs, store.Gen[fs]), pDef);
                }
                break;
            }

            case ReplayCommandKind.Upgrade:
            {
                RwUnitDef? nextDef = ResolveUnitDef(registry, c.TypeId, c.StringArg);
                if (nextDef == null) break;
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    RwUnitDef? curDef = registry?.GetUnitById(store.TypeId[s]);
                    float upgCost = c.DestX > 0f
                        ? c.DestX
                        : (curDef != null ? MathF.Max(500f, nextDef.Core.Price - curDef.Core.Price) : nextDef.Core.Price);
                    world.Economy.TryStartUpgrade(world, new UnitHandle(s, store.Gen[s]), nextDef, upgCost);
                }
                break;
            }

            case ReplayCommandKind.CancelQueue:
            {
                if (registry == null) break;
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    var h = new UnitHandle(s, store.Gen[s]);
                    bool cancelled = c.TypeId != 0
                        ? world.Economy.TryCancelLastQueueItemByType(world, registry, h, c.TypeId)
                        : world.Economy.TryCancelQueueItem(world, registry, h, c.TargetSlot >= 0 ? c.TargetSlot : 0);
                    if (!cancelled && c.TypeId == 0)
                        world.Economy.TryCancelHeadAction(world, registry, h);
                }
                break;
            }

            case ReplayCommandKind.CancelBuild:
            {
                if (registry == null) break;
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    world.Economy.TryCancelBuilding(world, registry, new UnitHandle(s, store.Gen[s]));
                }
                break;
            }

            case ReplayCommandKind.ExecuteAction:
            {
                if (registry == null || string.IsNullOrEmpty(c.StringArg)) break;
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    RwUnitDef? uDef = registry.GetUnitById(store.TypeId[s]);
                    if (uDef == null) continue;
                    ActionDef? act = FindAction(uDef, c.StringArg);
                    if (act != null)
                        world.Economy.TryExecuteAction(world, registry, new UnitHandle(s, store.Gen[s]), act, c.DestX, c.DestY);
                }
                break;
            }

            case ReplayCommandKind.SetRally:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    world.Economy.SetFactoryRally(new UnitHandle(s, store.Gen[s]), c.DestX, c.DestY);
                }
                break;

            case ReplayCommandKind.LoadTransport:
            {
                UnitHandle tr = ResolveTargetHandle(store, c.TargetSlot, c.TargetGen);
                if (tr.IsValid)
                    world.IssueLoadIntoTransportOrder(c.UnitSlots, tr, waitForFlowField: true);
                break;
            }

            case ReplayCommandKind.UnloadTransport:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    var th = new UnitHandle(s, store.Gen[s]);
                    if (c.BoolArg && !float.IsNaN(c.DestX) && !float.IsNaN(c.DestY))
                        world.Economy.OrderTransportUnloadAt(world, th, c.DestX, c.DestY);
                    else if (registry != null)
                        world.Economy.UnloadAllCargo(world, registry, th, store.PosX[s], store.PosY[s]);
                }
                break;

            case ReplayCommandKind.NukeLaunch:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    world.Combat.LaunchNuke(world, new UnitHandle(s, store.Gen[s]), c.DestX, c.DestY);
                }
                break;

            case ReplayCommandKind.Chat:
                if (!string.IsNullOrEmpty(c.StringArg))
                    onChat?.Invoke(c.TeamId, c.StringArg);
                break;

            case ReplayCommandKind.Surrender:
                world.SurrenderTeam(c.TeamId);
                break;

            case ReplayCommandKind.MapPing:
                world.Triggers.RecentPings.Add(new MinimapPingEvent(c.DestX, c.DestY, c.BoolArg ? "ping_ally" : "ping"));
                break;

            case ReplayCommandKind.InfiniteQueueToggle:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int s = c.UnitSlots[i];
                    if ((uint)s >= UnitStore.Capacity || (store.Flags[s] & UnitFlags.Active) == 0) continue;
                    world.Economy.ToggleInfiniteQueue(new UnitHandle(s, store.Gen[s]), world);
                }
                break;

            case ReplayCommandKind.AdvanceEmpireEraOrder:
                world.Empire.TryAdvanceEra(world, c.TeamId, usePeacefulFallback: c.BoolArg);
                break;

            case ReplayCommandKind.HatcheryActionOrder:
                if (c.TypeId == 0) world.Empire.InsertEggIntoIncubator(world, c.TeamId, (SimCore.Empire.BeastSpeciesId)c.TargetSlot);
                else if (c.TypeId == 1) world.Empire.TryFeedIncubator(world, c.TeamId, c.TargetSlot);
                else if (c.TypeId == 2) world.Empire.TryCrossbreedF1(world, c.TeamId, c.TargetSlot, (int)c.TargetGen);
                else if (c.TypeId == 3) world.Empire.TryAssignBeastToCommanderMount(world, c.TeamId, c.TargetSlot, (int)c.TargetGen);
                break;

            case ReplayCommandKind.SelectPatronDeityOrder:
                world.Empire.SelectPatronDeity(world, c.TeamId, (SimCore.Empire.GuardianDeityId)c.TypeId);
                break;

            case ReplayCommandKind.CastDeityMiracleOrder:
                world.Empire.TryCastMiracle(world, c.TeamId, c.TypeId, c.DestX, c.DestY);
                break;

            case ReplayCommandKind.SetRacePolicyOrder:
                world.Empire.SetPerRacePolicy(world, c.TeamId, c.TargetSlot, (SimCore.Empire.RacePolicyMode)c.TypeId);
                break;

            case ReplayCommandKind.HoldGrandUnityFestivalOrder:
                world.Empire.TryHoldGrandUnityFestival(world, c.TargetSlot, out _);
                break;

            case ReplayCommandKind.MultiracialDoctrineOrAuxOrder:
                if (c.TargetSlot == 0) world.Empire.TrySetHybridDoctrine(world, c.TeamId, (SimCore.Empire.HybridDoctrineId)c.TypeId);
                else world.Empire.TryRecruitNativeEnvoy(world, (int)c.TargetGen, c.TypeId);
                break;

            case ReplayCommandKind.CommanderSkillCast:
                world.Commanders.TryCastSkill(world, c.TargetSlot, (SimCore.Command.CommanderSkillSlot)c.TypeId, c.DestX, c.DestY);
                break;

            case ReplayCommandKind.SetStandingOrder:
                world.Commanders.SetCommanderStandingOrder(c.TargetSlot, (SimCore.Command.StandingOrderStance)c.TypeId, SimCore.Command.StandingOrderFlags.AutoUpkeep | SimCore.Command.StandingOrderFlags.CivicCare);
                break;

            case ReplayCommandKind.ReleaseManualLock:
                world.Commanders.ReleaseManualLock(world, c.UnitSlots);
                break;

            case ReplayCommandKind.CivicActionTrigger:
                if (c.TypeId == 0) world.Colony.TryHoldFestival(world, c.TargetSlot);
                else world.Colony.TryPumpEmergencyRations(world, c.TargetSlot);
                break;

            case ReplayCommandKind.DeityMiracleCast:
                world.Empire.TryCastMiracle(world, c.TeamId, c.TypeId, c.DestX, c.DestY);
                break;

            case ReplayCommandKind.CoopShareSupply:
            {
                int dstTeam = c.TargetSlot;
                if ((uint)dstTeam < EconomyAndBuildSystem.MaxTeams && dstTeam != c.TeamId)
                {
                    float amt = Math.Max(0f, c.DestX);
                    if (c.TypeId == 1) // Rations aid to ally settlement
                    {
                        int srcSid = world.Colony.Settlements.FindNearestSettlement(c.TeamId, c.DestX, c.DestY);
                        int dstSid = world.Colony.Settlements.FindNearestSettlement(dstTeam, c.DestX, c.DestY);
                        if (srcSid >= 0 && dstSid >= 0 && world.Colony.Settlements.StockRations[srcSid] >= amt)
                        {
                            world.Colony.Settlements.StockRations[srcSid] -= amt;
                            world.Colony.Settlements.StockRations[dstSid] += amt;
                        }
                    }
                    else
                    {
                        TeamState src = world.Economy.GetTeam(c.TeamId);
                        if (src.Credits >= amt)
                        {
                            src.Credits -= amt;
                            world.Economy.GetTeam(dstTeam).Credits += amt;
                        }
                    }
                }
                break;
            }

            case ReplayCommandKind.FlagJointCrusade:
                world.Triggers.RecentPings.Add(new MinimapPingEvent(c.DestX, c.DestY, "ping_ally"));
                break;

            case ReplayCommandKind.EventChoiceOrder:
                world.Director.ResolveDynamicEventChoice(world, c.TeamId, c.TypeId, (byte)Math.Clamp(c.TargetSlot, 0, 2));
                break;

            case ReplayCommandKind.CampaignChoiceOrder:
                world.Director.ApplyCampaignChoice(world, c.TeamId, (byte)c.TypeId, (byte)Math.Clamp(c.TargetSlot, 0, 2));
                break;

            case ReplayCommandKind.SandboxCommandOrder:
                if (c.TypeId == 1) world.Director.ApplyVeteranSkip(world, c.TeamId);
                else if (c.TypeId == 2) world.RevealAllMap();
                else if (c.TypeId == 3) world.UnlockAllTech = !world.UnlockAllTech;
                break;

            case ReplayCommandKind.TitanDeployOrRefitOrder:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int ts = c.UnitSlots[i];
                    if (c.TargetSlot <= 0) world.Titans.BeginToggleDeployByUnit(world, ts);
                    else
                    {
                        int tIdx = world.Titans.FindTitanIndexByUnit(ts);
                        if (tIdx >= 0) world.Titans.TryMountModule(world, tIdx, c.TargetSlot - 1, (SimCore.Titans.TitanModuleId)c.TypeId, fieldRefit: c.BoolArg);
                    }
                }
                break;

            case ReplayCommandKind.RuneRailOrder:
                world.Titans.PlaceRuneRailSpline(world, c.TeamId, c.TargetSlot, (int)c.TargetGen, (int)c.DestX, (int)c.DestY, c.BoolArg);
                break;

            case ReplayCommandKind.CorsairContractOrBounty:
                if (c.TypeId == 0) world.Naval.TryPayCorsairTribute(world, c.TeamId, c.TargetSlot);
                else world.Naval.TrySignLetterOfMarque(world, c.TeamId, (int)c.DestX, c.TargetSlot, (SimCore.Naval.MarqueTier)c.TypeId, out _);
                break;

            case ReplayCommandKind.SetPortOrSkyMode:
                for (int i = 0; i < c.UnitSlots.Length; i++)
                {
                    int us = c.UnitSlots[i];
                    if (c.TypeId == 0) world.Naval.ToggleSubmarineDive(world, us);
                    else if (c.TypeId == 1) world.Naval.TryDeploySeaMineCluster(world, c.TeamId, c.DestX, c.DestY, c.BoolArg);
                    else world.Naval.TryDeploySonarBuoy(world, c.TeamId, c.DestX, c.DestY, c.BoolArg);
                }
                break;

            case ReplayCommandKind.MultiModalRouteOrder:
                world.Colony.CreateMultiModalSupplyRoute(world, (byte)c.TeamId, c.TargetSlot, (int)c.TargetGen,
                    (SimCore.Colony.ColonyResourceKind)c.TypeId, c.DestX, c.DestY, c.DestX + 120f, c.DestY);
                break;

            case ReplayCommandKind.DungeonEnterOrExtract:
                if (c.TypeId == 0) world.Dungeons.TryEnterVault(world, c.TargetSlot, c.TeamId, c.UnitSlots);
                else if (c.TypeId == 1) world.Dungeons.BeginRecallExtract(world, c.TargetSlot);
                else if (c.TypeId == 2) world.Dungeons.TryDelveDeeper(world, c.TargetSlot);
                else if (c.TypeId == 3) world.Dungeons.BeginCoopAbort(world, c.TargetSlot);
                else if (c.TypeId == 4) world.Dungeons.TryPinEmergencyItem(c.TargetSlot, (byte)c.TargetGen);
                break;

            case ReplayCommandKind.WaygateLinkAndJump:
                world.Waygates.TryBeginWaygateJump(world, c.TargetSlot, (int)c.TargetGen, c.TeamId, c.UnitSlots);
                break;

            case ReplayCommandKind.WaygateUpgradeOrSealAction:
                if (c.TypeId == 0) world.Waygates.TryActivateWaygate(world, c.TargetSlot, c.TeamId);
                else if (c.TypeId == 1) world.Waygates.TryUpgradeWaygate(world, c.TargetSlot, c.TeamId);
                else if (c.TypeId == 2) world.Waygates.TryPulseSealPillar(world, c.TargetSlot, c.TeamId);
                else if (c.TypeId == 3) world.Waygates.TryDeployBeaconT4(world, c.TeamId, (int)c.DestX, (int)c.DestY);
                else world.Waygates.TryBuildSealPillar(world, c.TeamId, (int)c.DestX, (int)c.DestY);
                break;

            case ReplayCommandKind.SanctumInteractAction:
                world.Waygates.TryInteractSanctumSecret(world, c.TargetSlot, c.TeamId, (int)c.TargetGen);
                break;

            case ReplayCommandKind.ToggleRoyalEdict:
                world.Governance.TryToggleLaw(world, c.TeamId, c.TypeId, c.BoolArg);
                break;

            case ReplayCommandKind.ResolveTribunal:
                world.Governance.ResolveTribunal(world, c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.CouncilVoteOrLobby:
                if (c.TypeId == 0)
                    world.Governance.TryCastCouncilVote(c.TeamId, (SimCore.Governance.CouncilVoteChoice)Math.Clamp(c.TargetSlot, 0, 3));
                else if (c.TypeId == 1)
                    world.Governance.TryLobbyAiMember(world, c.TeamId, c.TargetSlot, c.BoolArg, (int)c.TargetGen);
                else if (c.TypeId == 2)
                    world.Governance.TryRepentRogueHegemon(world, c.TeamId);
                break;

            case ReplayCommandKind.TriggerTerraformingAct:
                if (c.TypeId == 0) world.Terraforming.TryTriggerDamSluice(world, c.TeamId, c.TargetSlot);
                else if (c.TypeId == 1) world.Terraforming.TryBlowBridge(world, c.TeamId, c.TargetSlot);
                else if (c.TypeId == 2) world.Terraforming.TryActivateSmokescreen(world, c.TeamId, c.TargetSlot);
                break;

            case ReplayCommandKind.ActivateGeoEngineSpire:
                world.Terraforming.TryActivateGeoEngineSpire(world, c.TeamId, c.TargetSlot,
                    (SimCore.Terraforming.GeoEngineMode)Math.Clamp((int)c.TypeId, 0, 3), (int)c.DestX, (int)c.DestY);
                break;

            default:
                ApplyExtendedReplayCommand(world, in c);
                break;
        }
    }
}
