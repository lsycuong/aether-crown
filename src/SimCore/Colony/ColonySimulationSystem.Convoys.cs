using System;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    private void LoadConvoyAtSource(ref SupplyRouteSlot r)
    {
        int src = r.SourceSettlementId;
        float take = MathF.Min(r.CargoCapacity, GetStock(src, r.ResourceKind) * 0.5f);
        if (take < 10f && GetStock(src, r.ResourceKind) >= 10f) take = 10f;
        AddStock(src, r.ResourceKind, -take);
        r.CargoAmount = take;
    }

    private void DeliverConvoyAtDest(SimWorld world, ref SupplyRouteSlot r)
    {
        if (r.CargoAmount > 0f)
        {
            if (r.TargetTitanIdx >= 0 && r.TargetTitanIdx < Titans.TitanAndRailSystem.MaxTitans &&
                world.Titans.Titans[r.TargetTitanIdx].Active != 0)
            {
                ref var t = ref world.Titans.Titans[r.TargetTitanIdx];
                ref readonly var spec = ref Titans.TitanCatalogs.GetArchetype(t.Archetype);
                switch (r.ResourceKind)
                {
                    case ColonyResourceKind.Alloy:
                        t.StoredAlloy = MathF.Min(spec.AlloyCap, t.StoredAlloy + r.CargoAmount);
                        break;
                    case ColonyResourceKind.AetherFuel:
                        t.StoredFuel = MathF.Min(spec.FuelCap, t.StoredFuel + r.CargoAmount);
                        break;
                    default:
                        t.StoredRations = MathF.Min(spec.RationsCap, t.StoredRations + r.CargoAmount);
                        break;
                }
            }
            else
            {
                AddStock(r.DestSettlementId, r.ResourceKind, r.CargoAmount);
            }
            r.CargoAmount = 0f;
        }
        r.TripsCompleted++;
        TotalConvoyDeliveries++;
    }

    public bool DamageConvoy(int routeIdx, float damage, SimWorld? world = null)
    {
        if ((uint)routeIdx >= MaxSupplyRoutes || Routes[routeIdx].Active == 0 || Routes[routeIdx].ConvoyAlive == 0)
            return false;

        ref var r = ref Routes[routeIdx];
        r.ConvoyHp -= damage;
        if (r.ConvoyHp > 0f) return false;

        if (world != null && r.CargoAmount > 1f)
            world.Naval.SpawnSalvageCrate(r.ConvoyX, r.ConvoyY, (byte)r.ResourceKind, r.CargoAmount * 0.50f);

        r.ConvoyHp = 0f;
        r.ConvoyAlive = 0;
        r.CargoAmount = 0f;
        r.LossCountWindow++;
        if (r.LossWindowTimerSec <= 0f)
            r.LossWindowTimerSec = 180f;

        if (r.LossCountWindow >= 2)
        {
            r.Flags |= SupplyRouteFlags.Suspended;
            PushDispatch(PendingColonyDispatchKind.ConvoyThreatened, (short)r.DestSettlementId, r.ConvoyX, r.ConvoyY);
        }
        else if ((r.Flags & SupplyRouteFlags.AutoReplace) != 0)
        {
            r.RespawnTimerSec = 30f;
        }
        return true;
    }

    public void ResumeSupplyRoute(int routeIdx)
    {
        if ((uint)routeIdx >= MaxSupplyRoutes || Routes[routeIdx].Active == 0) return;
        ref var r = ref Routes[routeIdx];
        r.Flags &= ~SupplyRouteFlags.Suspended;
        r.LossCountWindow = 0;
        r.LossWindowTimerSec = 0f;
        if (r.ConvoyAlive == 0)
        {
            r.ConvoyAlive = 1;
            r.ConvoyHp = r.ConvoyMaxHp;
            r.Returning = 0;
            r.CurrentLeg = 0;
            r.TransferTimerSec = 0f;
            r.ConvoyX = Settlements.PosX[r.SourceSettlementId];
            r.ConvoyY = Settlements.PosY[r.SourceSettlementId];
            LoadConvoyAtSource(ref r);
        }
    }

    private void StepConvoys(SimWorld world, float dt)
    {
        for (int i = 0; i < RouteCount; i++)
        {
            ref var r = ref Routes[i];
            if (r.Active == 0) continue;

            if (r.LossWindowTimerSec > 0f)
            {
                r.LossWindowTimerSec -= dt;
                if (r.LossWindowTimerSec <= 0f) { r.LossWindowTimerSec = 0f; r.LossCountWindow = 0; }
            }

            if ((r.Flags & SupplyRouteFlags.Suspended) != 0) continue;

            if (r.ConvoyAlive == 0)
            {
                if ((r.Flags & SupplyRouteFlags.AutoReplace) != 0 && r.RespawnTimerSec > 0f)
                {
                    r.RespawnTimerSec -= dt;
                    if (r.RespawnTimerSec <= 0f)
                    {
                        r.ConvoyAlive = 1;
                        r.ConvoyHp = r.ConvoyMaxHp;
                        r.Returning = 0;
                        r.CurrentLeg = 0;
                        r.TransferTimerSec = 0f;
                        r.ConvoyX = Settlements.PosX[r.SourceSettlementId];
                        r.ConvoyY = Settlements.PosY[r.SourceSettlementId];
                        LoadConvoyAtSource(ref r);
                    }
                }
                continue;
            }

            if (r.TransferTimerSec > 0f)
            {
                r.TransferTimerSec = MathF.Max(0f, r.TransferTimerSec - dt);
                continue;
            }

            int src = r.SourceSettlementId;
            int dst = r.DestSettlementId;
            bool titanTarget = r.TargetTitanIdx >= 0 && r.TargetTitanIdx < Titans.TitanAndRailSystem.MaxTitans &&
                               world.Titans.Titans[r.TargetTitanIdx].Active != 0;
            if (!Settlements.Active[src] || (!titanTarget && !Settlements.Active[dst]))
            {
                r.Active = 0;
                continue;
            }

            float sx = Settlements.PosX[src], sy = Settlements.PosY[src];
            float dx = titanTarget ? world.Store.PosX[world.Titans.Titans[r.TargetTitanIdx].UnitSlot] : Settlements.PosX[dst];
            float dy = titanTarget ? world.Store.PosY[world.Titans.Titans[r.TargetTitanIdx].UnitSlot] : Settlements.PosY[dst];

            float speedPx = r.Mode switch
            {
                SupplyRouteMode.Rail => 136f, // 6.8 t/s
                SupplyRouteMode.MultiModalSea => r.CurrentLeg == 1 ? 52f : 64f, // 2.6 t/s Cargo Barge / 3.2 t/s Wagon
                SupplyRouteMode.SkySkiff => 88f, // 4.4 t/s
                _ => 64f
            };
            if (r.Mode == SupplyRouteMode.SkySkiff)
            {
                float heading = MathF.Atan2((r.Returning == 0 ? dy : sy) - r.ConvoyY, (r.Returning == 0 ? dx : sx) - r.ConvoyX);
                speedPx *= world.Naval.GetJetstreamSpeedMultiplier(r.ConvoyX, r.ConvoyY, heading, isTitanSky: false);
            }

            if ((r.Flags & SupplyRouteFlags.VirtualLod) != 0 && r.Mode != SupplyRouteMode.MultiModalSea)
            {
                float routeDist = MathF.Max(40f, MathF.Sqrt((dx - sx) * (dx - sx) + (dy - sy) * (dy - sy)));
                r.VirtualProgress01 += (speedPx * dt) / routeDist;
                if (r.VirtualProgress01 >= 1f)
                {
                    r.VirtualProgress01 -= 1f;
                    if (r.Returning == 0) { DeliverConvoyAtDest(world, ref r); r.Returning = 1; }
                    else { r.Returning = 0; LoadConvoyAtSource(ref r); }
                }
                float t = r.Returning == 0 ? r.VirtualProgress01 : (1f - r.VirtualProgress01);
                r.ConvoyX = sx + (dx - sx) * t;
                r.ConvoyY = sy + (dy - sy) * t;
                ComputeFacing5(r.Returning == 0 ? (dx - sx) : (sx - dx), r.Returning == 0 ? (dy - sy) : (sy - dy), out r.ConvoyDir5, out r.ConvoyFlipX);
                continue;
            }

            ResolveLegTarget(r, sx, sy, dx, dy, out float tx, out float ty);
            float vx = tx - r.ConvoyX, vy = ty - r.ConvoyY;
            float dist = MathF.Sqrt(vx * vx + vy * vy);
            float step = speedPx * dt;

            if (dist <= step + 8f)
            {
                r.ConvoyX = tx;
                r.ConvoyY = ty;
                AdvanceConvoyLeg(world, ref r);
            }
            else
            {
                float nx = vx / dist, ny = vy / dist;
                r.ConvoyX += nx * step;
                r.ConvoyY += ny * step;
                ComputeFacing5(nx, ny, out r.ConvoyDir5, out r.ConvoyFlipX);
            }
        }
    }

    private static void ResolveLegTarget(in SupplyRouteSlot r, float sx, float sy, float dx, float dy, out float tx, out float ty)
    {
        if (r.Mode != SupplyRouteMode.MultiModalSea)
        {
            tx = r.Returning == 0 ? dx : sx;
            ty = r.Returning == 0 ? dy : sy;
            return;
        }
        if (r.Returning == 0)
        {
            if (r.CurrentLeg == 0) { tx = r.PortAX; ty = r.PortAY; }
            else if (r.CurrentLeg == 1) { tx = r.PortBX; ty = r.PortBY; }
            else { tx = dx; ty = dy; }
        }
        else
        {
            if (r.CurrentLeg == 2) { tx = r.PortBX; ty = r.PortBY; }
            else if (r.CurrentLeg == 1) { tx = r.PortAX; ty = r.PortAY; }
            else { tx = sx; ty = sy; }
        }
    }

    private void AdvanceConvoyLeg(SimWorld world, ref SupplyRouteSlot r)
    {
        float transferSec = world.Empire.GetTeamPrimaryRace(r.OwnerTeam) == 0 ? 3.0f : 4.0f;
        if (r.Mode == SupplyRouteMode.MultiModalSea)
        {
            if (r.Returning == 0)
            {
                if (r.CurrentLeg < 2)
                {
                    r.CurrentLeg++;
                    r.TransferTimerSec = transferSec;
                }
                else
                {
                    DeliverConvoyAtDest(world, ref r);
                    r.Returning = 1;
                }
            }
            else
            {
                if (r.CurrentLeg > 0)
                {
                    r.CurrentLeg--;
                    r.TransferTimerSec = transferSec;
                }
                else
                {
                    r.Returning = 0;
                    LoadConvoyAtSource(ref r);
                }
            }
            return;
        }

        if (r.Returning == 0)
        {
            DeliverConvoyAtDest(world, ref r);
            if (r.Mode == SupplyRouteMode.SkySkiff) r.TransferTimerSec = 2.0f;
            r.Returning = 1;
        }
        else
        {
            r.Returning = 0;
            LoadConvoyAtSource(ref r);
        }
    }
}
