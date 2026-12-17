using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public bool TryEnqueueProduction(SimWorld world, UnitHandle factory, RwUnitDef productDef)
    {
        if (!world.Store.IsAlive(factory)) return false;
        int fs = factory.Index;
        if ((world.Store.Flags[fs] & UnitFlags.UnderConstruction) != 0) return false;

        int teamId = world.Store.TeamId[fs];
        TeamState team = GetTeam(teamId);
        if (!world.InstantBuildEnabled && TeamUnitCap > 0 && team.UnitCount >= TeamUnitCap) return false;
        if (team.Credits < productDef.Core.Price) return false;

        if (!_queues.TryGetValue(fs, out var q))
        {
            q = new FactoryQueueState();
            _queues[fs] = q;
            _hasQueueSlot[fs] = true;
        }
        if (q.Items.Count >= 12) return false;

        team.Credits -= productDef.Core.Price;
        float buildSec = Math.Clamp(1.0f / Math.Max(0.0001f, productDef.Core.BuildSpeed * 60f), 1.5f, 60f);
        q.Items.Add(new FactoryQueueState.QueueEntry
        {
            TypeId = productDef.RuntimeTypeId,
            ProgressSeconds = 0f,
            TotalSeconds = buildSec
        });
        return true;
    }

    public void SetFactoryRally(UnitHandle factory, float wx, float wy)
    {
        if (!_queues.TryGetValue(factory.Index, out var q))
        {
            q = new FactoryQueueState();
            _queues[factory.Index] = q;
            _hasQueueSlot[factory.Index] = true;
        }
        q.HasRally = true;
        q.RallyX = wx;
        q.RallyY = wy;
    }

    public bool TryGetFactoryRally(int factorySlot, out float rallyX, out float rallyY)
    {
        rallyX = 0f;
        rallyY = 0f;
        if (_queues.TryGetValue(factorySlot, out var q) && q.HasRally)
        {
            rallyX = q.RallyX;
            rallyY = q.RallyY;
            return true;
        }
        return false;
    }

    public int GetQueueCount(int factorySlot)
    {
        int cnt = _queues.TryGetValue(factorySlot, out var q) ? q.Items.Count : 0;
        cnt += GetActionQueueCount(factorySlot);
        return cnt;
    }

    public int GetQueuedCountForType(int factorySlot, ushort typeId)
    {
        if (!_queues.TryGetValue(factorySlot, out var q)) return 0;
        int n = 0;
        for (int i = 0; i < q.Items.Count; i++)
            if (q.Items[i].TypeId == typeId) n++;
        return n;
    }

    public bool TryGetHeadQueueItem(int factorySlot, out ushort typeId, out float progressRatio)
    {
        typeId = 0;
        progressRatio = 0f;
        if (!_queues.TryGetValue(factorySlot, out var q) || q.Items.Count == 0) return false;
        var head = q.Items[0];
        typeId = head.TypeId;
        progressRatio = Math.Clamp(head.ProgressSeconds / MathF.Max(0.01f, head.TotalSeconds), 0f, 1f);
        return true;
    }

    public float GetFactoryDoorOpenProgress(int factorySlot)
        => _queues.TryGetValue(factorySlot, out var q) ? q.DoorOpenProgress : 0f;

    public IReadOnlyDictionary<int, FactoryQueueState> GetAllQueues() => _queues;

    public void RestoreQueue(int factorySlot, FactoryQueueState state)
    {
        _queues[factorySlot] = state;
        _hasQueueSlot[factorySlot] = true;
    }

    public bool TryCancelQueueItem(SimWorld world, RwUnitRegistry registry, UnitHandle factory, int queueIndex = 0)
    {
        if (!world.Store.IsAlive(factory)) return false;
        int fs = factory.Index;
        if (!_queues.TryGetValue(fs, out var q) || q.Items.Count == 0) return false;
        if ((uint)queueIndex >= (uint)q.Items.Count) queueIndex = q.Items.Count - 1;

        var entry = q.Items[queueIndex];
        q.Items.RemoveAt(queueIndex);
        RwUnitDef? prodDef = registry.GetUnitById(entry.TypeId);
        if (prodDef != null && prodDef.Core.Price > 0)
            GetTeam(world.Store.TeamId[fs]).Credits += prodDef.Core.Price;
        return true;
    }

    public bool TryCancelLastQueueItemByType(SimWorld world, RwUnitRegistry registry, UnitHandle factory, ushort typeId)
    {
        if (!world.Store.IsAlive(factory)) return false;
        int fs = factory.Index;
        if (!_queues.TryGetValue(fs, out var q) || q.Items.Count == 0) return false;
        for (int i = q.Items.Count - 1; i >= 0; i--)
        {
            if (q.Items[i].TypeId == typeId)
                return TryCancelQueueItem(world, registry, factory, i);
        }
        return false;
    }

    public bool IsInfiniteQueue(int factorySlot)
        => _queues.TryGetValue(factorySlot, out var q) && q.InfiniteQueue;

    public bool ToggleInfiniteQueue(UnitHandle factory, SimWorld world)
    {
        if (!world.Store.IsAlive(factory)) return false;
        if (!_queues.TryGetValue(factory.Index, out var q))
        {
            q = new FactoryQueueState();
            _queues[factory.Index] = q;
            _hasQueueSlot[factory.Index] = true;
        }
        q.InfiniteQueue = !q.InfiniteQueue;
        return q.InfiniteQueue;
    }

    private void StepFactoryQueue(SimWorld world, RwUnitRegistry registry, int s, RwUnitDef def, float dt, Span<int> singleSlot)
    {
        if (!_queues.TryGetValue(s, out var queue))
            return;

        if (queue.DoorHoldTimer > 0f)
            queue.DoorHoldTimer = MathF.Max(0f, queue.DoorHoldTimer - dt);

        if (queue.Items.Count == 0)
        {
            if (queue.DoorHoldTimer <= 0f && queue.DoorOpenProgress > 0f)
                queue.DoorOpenProgress = MathF.Max(0f, queue.DoorOpenProgress - dt * 0.65f);
            return;
        }

        UnitStore store = world.Store;
        var head = queue.Items[0];
        float titanProdMult = Titans.TitanAndRailSystem.IsTitanUnit(store, s)
            ? world.Titans.GetProductionSpeedMultiplier(s)
            : 1f;
        head.ProgressSeconds += world.InstantBuildEnabled
            ? head.TotalSeconds
            : dt * MathF.Max(0.2f, def.Core.NanoFactorySpeed) * titanProdMult;
        float headRatio = Math.Clamp(head.ProgressSeconds / MathF.Max(0.01f, head.TotalSeconds), 0f, 1f);
        bool wantsDoorOpen = headRatio >= 0.78f || queue.DoorHoldTimer > 0f;
        queue.DoorOpenProgress = wantsDoorOpen
            ? MathF.Min(1f, queue.DoorOpenProgress + dt * 1.4f)
            : MathF.Max(0f, queue.DoorOpenProgress - dt * 0.65f);

        if (head.ProgressSeconds >= head.TotalSeconds)
        {
            queue.DoorOpenProgress = 1f;
            queue.DoorHoldTimer = 1.6f;
            RwUnitDef? prodDef = registry.GetUnitById(head.TypeId);
            if (prodDef != null)
            {
                PathLayerGrid pLayer = world.Pathing.GetLayer(prodDef.Movement.MovementType);
                int fx = world.Pathing.WorldToTileX(store.PosX[s]);
                int fy = world.Pathing.WorldToTileY(store.PosY[s]);
                float bayWorldY = store.PosY[s] + 5f;
                int bayTx = fx;
                int bayTy = world.Pathing.WorldToTileY(bayWorldY);
                bool hasSpawnTile = prodDef.Movement.MovementType == MovementType.Air ||
                                    pLayer.IsPassable(bayTx, bayTy);
                int sx = bayTx;
                int sy = bayTy;
                if (!hasSpawnTile)
                    hasSpawnTile = PathingWorld.TryFindNearestPassableTile(pLayer, fx, fy + 2, 10, out sx, out sy);

                if (hasSpawnTile)
                {
                    float px = prodDef.Movement.MovementType == MovementType.Air || pLayer.IsPassable(bayTx, bayTy)
                        ? store.PosX[s]
                        : world.Pathing.TileToWorldCenterX(sx);
                    float py = prodDef.Movement.MovementType == MovementType.Air || pLayer.IsPassable(bayTx, bayTy)
                        ? bayWorldY
                        : world.Pathing.TileToWorldCenterY(sy);
                    UnitHandle child = SpawnFromDef(world, prodDef, px, py, store.TeamId[s], builtInstant: true);
                    if (child.IsValid)
                    {
                        // Exit bay facing south (+PI/2) per Java k.a(unitType, exitOffset)
                        store.Heading[child.Index] = MathF.PI * 0.5f;
                        store.TurretHeading[child.Index] = MathF.PI * 0.5f;
                        if (!prodDef.Core.IsBuilding)
                        {
                            singleSlot[0] = child.Index;
                            float exitDist = queue.HasRally ? (store.Radius[s] * 2.0f) : (store.Radius[s] * 3.0f);
                            float spreadX = (((s + world.TickNumber) % 3) - 1) * 8f;
                            float clearX = store.PosX[s] + spreadX;
                            float clearY = store.PosY[s] + exitDist;
                            int ctx = world.Pathing.WorldToTileX(clearX);
                            int cty = world.Pathing.WorldToTileY(clearY);
                            if (prodDef.Movement.MovementType != MovementType.Air &&
                                !pLayer.IsPassable(ctx, cty) &&
                                PathingWorld.TryFindNearestPassableTile(pLayer, ctx, cty, 5, out int ex, out int ey))
                            {
                                clearX = world.Pathing.TileToWorldCenterX(ex);
                                clearY = world.Pathing.TileToWorldCenterY(ey);
                            }

                            world.IssueMoveOrder(singleSlot, clearX, clearY);
                            if (queue.HasRally)
                            {
                                store.Flags[child.Index] |= UnitFlags.HasQueuedWaypoint;
                                store.WaypointX[child.Index] = queue.RallyX;
                                store.WaypointY[child.Index] = queue.RallyY;
                            }
                        }
                    }
                }
            }

            queue.Items.RemoveAt(0);
            DispatchEvent(world, registry, s, ActionEventType.QueuedUnitFinished);
            if (queue.InfiniteQueue && prodDef != null)
            {
                TryEnqueueProduction(world, new UnitHandle(s, store.Gen[s]), prodDef);
            }
        }
        else
        {
            queue.Items[0] = head;
        }
    }

    private void StepBuildingUpgrade(SimWorld world, RwUnitRegistry registry, int s, ref RwUnitDef def, float dt)
    {
        UnitStore store = world.Store;
        RwUnitDef? nextDef = registry.GetUnitById(store.UpgradeTargetTypeId[s]);
        if (nextDef != null)
        {
            float totalUpgradeSec = Math.Max(3f, (nextDef.Core.Price - def.Core.Price) / 220f);
            store.UpgradeProgress[s] += world.InstantBuildEnabled ? 1.0f : dt / totalUpgradeSec;
            if (store.UpgradeProgress[s] >= 1.0f)
            {
                ConvertUnitTo(world, registry, s, nextDef, resetTagsToDefault: false, fireCompleteEvent: true);
                store.Shield[s] = nextDef.Core.MaxShield;
                store.UpgradeTargetTypeId[s] = 0;
                store.UpgradeProgress[s] = 0f;
                def = nextDef;
            }
        }
    }
}
