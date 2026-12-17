using System;
using System.Collections.Generic;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public bool HasAnyTransportCargo => _transportCargo.Count > 0;

    public bool TryLoadIntoTransport(SimWorld world, RwUnitRegistry registry, UnitHandle passenger, UnitHandle transport)
    {
        if (!world.Store.IsAlive(passenger) || !world.Store.IsAlive(transport)) return false;
        int ps = passenger.Index;
        int ts = transport.Index;
        if (world.Store.TeamId[ps] != world.Store.TeamId[ts]) return false;

        RwUnitDef? tDef = registry.GetUnitById(world.Store.TypeId[ts]);
        RwUnitDef? pDef = registry.GetUnitById(world.Store.TypeId[ps]);
        if (tDef == null || pDef == null || tDef.Core.MaxTransportingUnits <= 0) return false;

        if (!_transportCargo.TryGetValue(ts, out var cargo))
        {
            cargo = new List<UnitHandle>(4);
            _transportCargo[ts] = cargo;
        }

        int usedSlots = 0;
        foreach (UnitHandle ch in cargo)
        {
            if (world.Store.IsAlive(ch))
            {
                RwUnitDef? cd = registry.GetUnitById(world.Store.TypeId[ch.Index]);
                usedSlots += cd?.Core.TransportSlotsNeeded ?? 1;
            }
        }

        int needed = Math.Max(1, pDef.Core.TransportSlotsNeeded);
        if (usedSlots + needed > tDef.Core.MaxTransportingUnits)
            return false;

        cargo.Add(passenger);
        world.Store.CargoParentSlot[ps] = ts;
        world.Store.Flags[ps] |= UnitFlags.CarriedInTransport;
        world.Store.Order[ps] = OrderType.None;
        world.Store.PosX[ps] = world.Store.PosX[ts];
        world.Store.PosY[ps] = world.Store.PosY[ts];

        DispatchEvent(world, registry, ts, ActionEventType.TransportingNewUnit);
        DispatchEvent(world, registry, ps, ActionEventType.EnteredTransport);
        return true;
    }

    public bool HasCargo(UnitHandle transport)
        => transport.IsValid && _transportCargo.TryGetValue(transport.Index, out var cargo) && cargo.Count > 0;

    public int UnloadAllCargo(SimWorld world, RwUnitRegistry registry, UnitHandle transport, float dropX, float dropY)
    {
        if (!world.Store.IsAlive(transport)) return 0;
        if (!_transportCargo.TryGetValue(transport.Index, out var cargo) || cargo.Count == 0)
            return 0;

        int unloaded = 0;
        int baseTx = world.Pathing.WorldToTileX(dropX);
        int baseTy = world.Pathing.WorldToTileY(dropY);
        Span<int> one = stackalloc int[1];

        foreach (UnitHandle ch in cargo)
        {
            if (!world.Store.IsAlive(ch)) continue;
            int cs = ch.Index;
            PathLayerGrid layer = world.Pathing.GetLayer(world.Store.MoveType[cs]);

            if (PathingWorld.TryFindNearestPassableTile(layer, baseTx, baseTy, 12, out int ux, out int uy))
            {
                world.Store.Flags[cs] &= ~UnitFlags.CarriedInTransport;
                world.Store.CargoParentSlot[cs] = -1;
                float uwx = world.Pathing.TileToWorldCenterX(ux);
                float uwy = world.Pathing.TileToWorldCenterY(uy);
                world.Store.PosX[cs] = uwx;
                world.Store.PosY[cs] = uwy;
                world.Store.PrevPosX[cs] = uwx;
                world.Store.PrevPosY[cs] = uwy;
                unloaded++;
                DispatchEvent(world, registry, cs, ActionEventType.LeftTransport);

                // Push unloaded passenger slightly outward from transport rear (matching Java d/i unload dispersion)
                float side = (unloaded % 2 == 0) ? 18f : -18f;
                float stepOut = 28f + ((unloaded - 1) / 2) * 16f;
                float ang = world.Store.Heading[transport.Index] + MathF.PI;
                float destX = uwx + MathF.Cos(ang) * stepOut + MathF.Cos(ang + MathF.PI * 0.5f) * side;
                float destY = uwy + MathF.Sin(ang) * stepOut + MathF.Sin(ang + MathF.PI * 0.5f) * side;
                one[0] = cs;
                world.IssueMoveOrder(one, destX, destY);
            }
        }

        if (unloaded > 0)
            DispatchEvent(world, registry, transport.Index, ActionEventType.TransportUnloadedOrRemovedUnit);

        if (unloaded == cargo.Count) cargo.Clear();
        else cargo.RemoveAll(c => (world.Store.Flags[c.Index] & UnitFlags.CarriedInTransport) == 0);

        return unloaded;
    }

    public bool OrderTransportUnloadAt(SimWorld world, UnitHandle transport, float dropX, float dropY)
    {
        if (!world.Store.IsAlive(transport) || GetCargoCount(transport.Index) <= 0)
            return false;
        int ts = transport.Index;
        _pendingTargetedUnload[ts] = (dropX, dropY);
        Span<int> single = stackalloc int[1];
        single[0] = ts;
        world.IssueMoveOrder(single, dropX, dropY);
        return true;
    }

    public bool HasPendingTargetedUnload(int transportSlot) => _pendingTargetedUnload.ContainsKey(transportSlot);

    public int GetCargoCount(int transportSlot)
        => _transportCargo.TryGetValue(transportSlot, out var cargo) ? cargo.Count : 0;

    public bool TryGetTransportCargoSummary(int transportSlot, RwUnitRegistry registry, out int usedSlots, out int maxSlots, out int unitCount)
    {
        usedSlots = 0;
        maxSlots = 0;
        unitCount = 0;
        if (_boundRegistry == null && registry == null) return false;
        RwUnitRegistry reg = registry ?? _boundRegistry!;
        if (transportSlot < 0 || (uint)transportSlot >= UnitStore.Capacity) return false;
        RwUnitDef? tDef = reg.GetUnitById(_boundWorldTypeIdOrFallback(transportSlot));
        if (tDef == null || tDef.Core.MaxTransportingUnits <= 0) return false;
        maxSlots = tDef.Core.MaxTransportingUnits;
        if (_transportCargo.TryGetValue(transportSlot, out var cargo))
        {
            unitCount = cargo.Count;
            for (int i = 0; i < cargo.Count; i++)
            {
                RwUnitDef? cd = reg.GetUnitById(cargo[i].Index < UnitStore.Capacity ? _lastKnownTypeId(cargo[i].Index) : (ushort)0);
                usedSlots += cd?.Core.TransportSlotsNeeded ?? 1;
            }
        }
        return true;
    }

    public IReadOnlyDictionary<int, List<UnitHandle>> GetAllTransportCargo() => _transportCargo;

    public void RestoreTransportCargo(int transportSlot, UnitHandle passenger)
    {
        if (!_transportCargo.TryGetValue(transportSlot, out var cargo))
        {
            cargo = new List<UnitHandle>(4);
            _transportCargo[transportSlot] = cargo;
        }
        cargo.Add(passenger);
    }

    private ushort _boundWorldTypeIdOrFallback(int slot) => _cachedStoreTypes != null ? _cachedStoreTypes[slot] : (ushort)0;
    private ushort _lastKnownTypeId(int slot) => _cachedStoreTypes != null ? _cachedStoreTypes[slot] : (ushort)0;

    private void StepTargetedUnload(SimWorld world, RwUnitRegistry registry, int s, OrderType ord)
    {
        if (!_pendingTargetedUnload.TryGetValue(s, out var dropPt))
            return;

        UnitStore store = world.Store;
        if (ord == OrderType.Stop || ord == OrderType.HoldPosition || GetCargoCount(s) == 0)
        {
            _pendingTargetedUnload.Remove(s);
            return;
        }

        float udx = dropPt.X - store.PosX[s];
        float udy = dropPt.Y - store.PosY[s];
        float arriveR = MathF.Max(28f, store.Radius[s] + 24f);
        if (udx * udx + udy * udy <= arriveR * arriveR || ord == OrderType.None)
        {
            _pendingTargetedUnload.Remove(s);
            store.Order[s] = OrderType.None;
            UnloadAllCargo(world, registry, new UnitHandle(s, store.Gen[s]), store.PosX[s], store.PosY[s]);
        }
    }

    private void ProcessLoadCargoOrder(SimWorld world, RwUnitRegistry registry, int passengerSlot)
    {
        UnitStore store = world.Store;
        int ts = store.TargetSlot[passengerSlot];
        uint tgen = store.TargetGen[passengerSlot];
        var transportHandle = new UnitHandle(ts, tgen);

        if (!store.IsAlive(transportHandle))
        {
            store.Order[passengerSlot] = OrderType.None;
            store.TargetSlot[passengerSlot] = -1;
            return;
        }

        float dx = store.PosX[ts] - store.PosX[passengerSlot];
        float dy = store.PosY[ts] - store.PosY[passengerSlot];
        float boardRange = MathF.Max(28f, store.Radius[passengerSlot] + store.Radius[ts] + 24f);
        if (dx * dx + dy * dy > boardRange * boardRange)
            return;

        var passengerHandle = new UnitHandle(passengerSlot, store.Gen[passengerSlot]);
        if (!TryLoadIntoTransport(world, registry, passengerHandle, transportHandle))
        {
            // Transport is full or incompatible; abort boarding order instead of idling forever
            store.Order[passengerSlot] = OrderType.None;
            store.TargetSlot[passengerSlot] = -1;
        }
    }
}
