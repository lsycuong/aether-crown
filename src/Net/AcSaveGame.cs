using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AetherCrown.AI;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Net;

/// <summary>
/// Full compressed binary Save / Load snapshot (.acsave v6):
/// stores map path, tick, Fog state (FogMode + alliance grids + explored building snapshots),
/// 20 TeamStates + GlobalResources/Tags, every active unit slot's full kinematics/HP/turret/upgrades/order,
/// FactoryQueueState, TransportCargo, CombatSystem (turrets, projectiles, wrecks, scorch marks),
/// TriggerEngine, CustomUnitRuntime (resources, memory, buffs, attachments, action queues),
/// and AetherKingdomBrain (20 AI TeamStates, BaseZones, Squads, Goals). Backward compatible with v1..v5 saves.
/// </summary>
public static partial class AcSaveGame
{
    private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'S', (byte)'V' };
    private const int FormatVersion = 18;

    public static byte[] SaveToBytes(SimWorld world, AetherKingdomBrain? brain = null)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        using (var bw = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write(Magic);
            bw.Write(FormatVersion);
            bw.Write(world.CurrentMap?.FilePath ?? "");
            bw.Write(world.TickNumber);
            bw.Write(world.Fog.FogEnabled);
            bw.Write(world.MatchSeed);
            bw.Write(world.InstantBuildEnabled);
            bw.Write(world.SharedControl);
            bw.Write(world.IncomeMultiplier);
            bw.Write(world.WeatherOverrideTypeId);

            for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
            {
                TeamState ts = world.Economy.GetTeam(t);
                bw.Write(ts.Alliance);
                bw.Write(ts.Credits);
                bw.Write(ts.Defeated);
            }

            UnitStore store = world.Store;
            int active = store.ActiveCount;
            bw.Write(active);

            var savedSlots = new List<int>(active);
            var slotToIdx = new Dictionary<int, int>(active);
            for (int i = 0; i < active; i++)
            {
                int s = store.ActiveIndices[i];
                slotToIdx[s] = i;
                savedSlots.Add(s);
            }

            for (int i = 0; i < active; i++)
            {
                int s = savedSlots[i];
                bw.Write(store.TypeId[s]);
                bw.Write(store.TeamId[s]);
                bw.Write(store.PosX[s]);
                bw.Write(store.PosY[s]);
                bw.Write(store.Heading[s]);
                bw.Write((byte)store.MoveType[s]);
                bw.Write((uint)store.Flags[s]);
                bw.Write((byte)store.Order[s]);
                bw.Write(store.TargetX[s]);
                bw.Write(store.TargetY[s]);
                bw.Write(store.Hp[s]);
                bw.Write(store.Shield[s]);
                bw.Write(store.Energy[s]);
                bw.Write(store.Ammo[s]);
                bw.Write(store.BuildProgress[s]);
                bw.Write(store.TurretHeading[s]);
                bw.Write(store.AttackCooldown[s]);
                bw.Write(store.UpgradeTargetTypeId[s]);
                bw.Write(store.UpgradeProgress[s]);

                // v3 extended per-unit fields
                bw.Write(store.Gen[s]);
                bw.Write(store.PrevPosX[s]);
                bw.Write(store.PrevPosY[s]);
                bw.Write(store.VelX[s]);
                bw.Write(store.VelY[s]);
                bw.Write(store.TargetHeading[s]);
                bw.Write(store.TurnRate[s]);
                bw.Write(store.MaxSpeed[s]);
                bw.Write(store.Accel[s]);
                bw.Write(store.Decel[s]);
                bw.Write(store.TurnAccel[s]);
                bw.Write(store.TurnVel[s]);
                bw.Write(store.CurrentThrottle[s]);
                bw.Write(store.MoveSlidingDirRad[s]);
                bw.Write(store.ReverseSpeedPct[s]);
                bw.Write(store.SoftCollisionRadius[s]);
                bw.Write(store.Radius[s]);
                bw.Write(store.Mass[s]);
                bw.Write(store.Height[s]);
                bw.Write(store.TargetDepthHeight[s]);
                bw.Write(store.DiveSpeed[s]);
                bw.Write(store.PatrolStartX[s]);
                bw.Write(store.PatrolStartY[s]);
                bw.Write(store.WaypointX[s]);
                bw.Write(store.WaypointY[s]);
                bw.Write(store.FlowFieldId[s]);
                bw.Write(store.SquadId[s]);
                bw.Write(store.StuckTimer[s]);
                bw.Write(store.MaxHp[s]);
                bw.Write(store.MaxShield[s]);
                bw.Write(store.ColorMode[s]);
                bw.Write(store.TargetSlot[s] >= 0 && slotToIdx.TryGetValue(store.TargetSlot[s], out int tIdx) ? tIdx : -1);
                bw.Write(store.CargoParentSlot[s] >= 0 && slotToIdx.TryGetValue(store.CargoParentSlot[s], out int cpIdx) ? cpIdx : -1);
                bw.Write(store.MaxAmmo[s]);
                bw.Write(store.MaxEnergy[s]);
                bw.Write(store.IncomeTimer[s]);
                bw.Write(store.SightRange[s]);
                bw.Write(store.AttackRange[s]);
                bw.Write(store.TimeAlive[s]);
                bw.Write(store.CustomFlags[s]);
                bw.Write(store.AttachedParentSlot[s] >= 0 && slotToIdx.TryGetValue(store.AttachedParentSlot[s], out int apIdx) ? apIdx : -1);
                bw.Write(store.ShieldHitTimer[s]);
                bw.Write(store.LastDamagedTick[s]);
                bw.Write(store.LastAttackerSlot[s] >= 0 && slotToIdx.TryGetValue(store.LastAttackerSlot[s], out int laIdx) ? laIdx : -1);
                bw.Write(store.ArenaId[s]);
                bw.Write(store.ArenaSubGridOffset[s]);

                // v12 extended combat/command/status/melee fields
                bw.Write(store.CorpsId[s]);
                bw.Write(store.SquadCaptainId[s]);
                bw.Write(store.ControlLockFlags[s]);
                bw.Write(store.VeterancyRank[s]);
                bw.Write(store.VeterancyXp[s]);
                bw.Write(store.ActiveBuffMask[s]);
                bw.Write(store.BuffTierPacked[s]);
                bw.Write(store.StatusMask[s]);
                bw.Write(store.StatusBurnTicks[s]);
                bw.Write(store.StatusChillTicks[s]);
                bw.Write(store.StatusShockTicks[s]);
                bw.Write(store.StatusCorrodeTicks[s]);
                bw.Write(store.StatusStaggerTicks[s]);
                bw.Write(store.StatusSanctifiedTicks[s]);
                bw.Write(store.ShockIcdUntilTick[s]);
                bw.Write(store.StaggerIcdUntilTick[s]);
                bw.Write(store.AcidMeltdownUntilTick[s]);
                bw.Write(store.ArmorAndDmgClass[s]);
                bw.Write(store.ShieldRegenDelayTicks[s]);
                bw.Write(store.SkyPiercerStackCount[s]);
                bw.Write(store.SkyPiercerStackTick[s]);
                bw.Write(store.GroundedSavedHeight[s]);
                bw.Write(store.GroundedActive[s]);
                bw.Write(store.MeleeBlockedSec[s]);
                bw.Write(store.MeleeSlotX[s]);
                bw.Write(store.MeleeSlotY[s]);
                bw.Write(store.MeleeRingTier[s]);
                bw.Write(store.MeleeRingTargetSlot[s] >= 0 && slotToIdx.TryGetValue(store.MeleeRingTargetSlot[s], out int mrIdx) ? mrIdx : -1);
                bw.Write(store.ChargeCooldownSec[s]);
                bw.Write(store.OverheatStacks[s]);
                bw.Write(store.StationaryTicks[s]);
                bw.Write(store.TacticalTagMask[s]);
                bw.Write(store.StatusLastBurnAttacker[s] >= 0 && slotToIdx.TryGetValue(store.StatusLastBurnAttacker[s], out int sbIdx) ? sbIdx : -1);
                bw.Write(store.RightOfWayPriority[s]);
                bw.Write(store.LastAttackTime[s]);
                bw.Write(store.DetourX[s]);
                bw.Write(store.DetourY[s]);
                bw.Write(store.DetourTimer[s]);
                bw.Write(store.FlankSide[s]);
                bw.Write(store.FlankTimer[s]);
                var ffObj = store.FlowFieldId[s] > 0 ? world.Pathing.FlowCache?.GetById(store.FlowFieldId[s]) : null;
                bw.Write(ffObj != null ? (short)ffObj.GoalTileX : (short)-1);
                bw.Write(ffObj != null ? (short)ffObj.GoalTileY : (short)-1);
            }

            // Factory queues
            var queues = world.Economy.GetAllQueues();
            bw.Write(queues.Count);
            foreach (var kv in queues)
            {
                bw.Write(slotToIdx.TryGetValue(kv.Key, out int savedIdx) ? savedIdx : -1);
                bw.Write(kv.Value.InfiniteQueue);
                bw.Write(kv.Value.HasRally);
                bw.Write(kv.Value.RallyX);
                bw.Write(kv.Value.RallyY);
                bw.Write(kv.Value.DoorOpenProgress);
                bw.Write(kv.Value.DoorHoldTimer);
                bw.Write(kv.Value.Items.Count);
                foreach (var item in kv.Value.Items)
                {
                    bw.Write(item.TypeId);
                    bw.Write(item.ProgressSeconds);
                    bw.Write(item.TotalSeconds);
                }
            }

            // Transport cargo links
            var cargo = world.Economy.GetAllTransportCargo();
            bw.Write(cargo.Count);
            foreach (var kv in cargo)
            {
                bw.Write(slotToIdx.TryGetValue(kv.Key, out int trIdx) ? trIdx : -1);
                bw.Write(kv.Value.Count);
                foreach (UnitHandle ch in kv.Value)
                {
                    bw.Write(world.Store.IsAlive(ch) && slotToIdx.TryGetValue(ch.Index, out int cIdx) ? cIdx : -1);
                }
            }

            // v3 world & subsystem blocks
            bw.Write(world.MatchSeed);
            bw.Write(world.SharedControl);
            bw.Write(world.InstantBuildEnabled);

            world.Fog.ExportState(bw);
            world.Economy.ExportTeamAndCustomState(bw, world, savedSlots, slotToIdx);
            world.Combat.ExportState(bw, store, savedSlots, slotToIdx);
            world.Triggers.ExportState(bw);

            bw.Write(brain != null);
            brain?.ExportState(bw, store, slotToIdx);
            world.Ecology.ExportState(bw, slotToIdx);
            world.Empire.ExportState(bw, slotToIdx);
            world.ExportQueuedOrders(bw, slotToIdx);
            world.Director.ExportState(bw);
            world.Colony.ExportState(bw);
            world.Naval.ExportState(bw, savedSlots);
            world.Titans.ExportState(bw, slotToIdx);
            world.Dungeons.ExportState(bw, slotToIdx);
            world.Waygates.ExportState(bw);
            world.Governance.ExportState(bw);
            world.Terraforming.ExportState(bw, world.CurrentMap);
            world.WarForge.ExportState(bw);
            world.Mercenaries.ExportState(bw);
            world.Trade.ExportState(bw);
            world.Academy.ExportState(bw, slotToIdx);
            world.Progression.ExportState(bw);
            world.Commanders.ExportState(bw, slotToIdx);
            world.Clock.ExportState(bw);
            world.Gauntlet.ExportState(bw);
            world.Props.ExportRuntimeDelta(bw);
            world.ExportRecentSingleTargets(bw, slotToIdx);
            bw.Write(world.Pathing.FlowCache?.DeterministicSync ?? false);
            ExportActorProfilesAndMotions(bw, world, savedSlots, slotToIdx);
            world.WorldEcology.ExportState(bw);
            ExportRealmWorldV15(bw, world, savedSlots, slotToIdx);
            world.Colony.ExportV18LevelsAndWards(bw);

            bw.Flush();
        }
        return ms.ToArray();
    }

    public static void SaveToFile(string filePath, SimWorld world, AetherKingdomBrain? brain = null)
        => File.WriteAllBytes(filePath, SaveToBytes(world, brain));
}
