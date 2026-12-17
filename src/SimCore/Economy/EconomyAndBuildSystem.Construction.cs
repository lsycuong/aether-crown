using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public bool CanPlaceBuilding(SimWorld world, RwUnitDef buildingDef, ref float wx, ref float wy)
    {
        if (world.CurrentMap == null) return false;
        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);

        if (buildingDef.Core.ResourceRate > 0f)
        {
            // Extractor: snap to nearest unoccupied res_pool within 4 tiles
            if (!TryFindFreeResPool(world, tx, ty, 4, out int rx, out int ry))
                return false;

            tx = rx;
            ty = ry;
            wx = world.Pathing.TileToWorldCenterX(tx);
            wy = world.Pathing.TileToWorldCenterY(ty);
            return true;
        }

        MovementType placementLayer = buildingDef.Movement.MovementType == MovementType.Water
            ? MovementType.Water
            : MovementType.Building;
        PathLayerGrid layer = world.Pathing.GetLayer(placementLayer);

        int cMinX = Math.Min(buildingDef.Core.FootprintMinX, buildingDef.Core.ConstructionFootprintMinX);
        int cMinY = Math.Min(buildingDef.Core.FootprintMinY, buildingDef.Core.ConstructionFootprintMinY);
        int cMaxX = Math.Max(buildingDef.Core.FootprintMaxX, buildingDef.Core.ConstructionFootprintMaxX);
        int cMaxY = Math.Max(buildingDef.Core.FootprintMaxY, buildingDef.Core.ConstructionFootprintMaxY);

        for (int dy = cMinY; dy <= cMaxY; dy++)
        {
            for (int dx = cMinX; dx <= cMaxX; dx++)
            {
                if (!layer.IsPassable(tx + dx, ty + dy))
                    return false;
            }
        }

        float cx = world.Pathing.TileToWorldCenterX(tx);
        float cy = world.Pathing.TileToWorldCenterY(ty);

        bool isWall = buildingDef.Core.Name.StartsWith("wall", StringComparison.OrdinalIgnoreCase)
            || buildingDef.Core.Name.Contains("_wall", StringComparison.OrdinalIgnoreCase)
            || buildingDef.Core.IsPalisade
            || buildingDef.Core.IsSmartGate
            || buildingDef.Core.IsOilTrench;
        float pad = isWall ? 0f : 18f;
        UnitStore store = world.Store;
        for (int i = 0; i < store.ActiveCount; i++)
        {
            int s = store.ActiveIndices[i];
            if ((store.Flags[s] & UnitFlags.Building) == 0) continue;
            float dx = store.PosX[s] - cx;
            float dy = store.PosY[s] - cy;
            float minSep = isWall ? 18f : (MathF.Max(14f, buildingDef.Core.Radius) + store.Radius[s] + pad);
            if (dx * dx + dy * dy < minSep * minSep)
                return false;
        }

        wx = cx;
        wy = cy;
        return true;
    }

    public UnitHandle TryStartBuild(
        SimWorld world,
        UnitHandle builder,
        RwUnitDef buildingDef,
        float wx,
        float wy,
        bool appendQueue = false)
    {
        if (!world.Store.IsAlive(builder) || !buildingDef.Core.IsBuilding)
            return UnitHandle.Invalid;

        int teamId = world.Store.TeamId[builder.Index];
        TeamState team = GetTeam(teamId);
        if (!world.InstantBuildEnabled && TeamUnitCap > 0 && team.UnitCount >= TeamUnitCap)
            return UnitHandle.Invalid;
        if (team.Credits < buildingDef.Core.Price)
            return UnitHandle.Invalid;

        if (!CanPlaceBuilding(world, buildingDef, ref wx, ref wy))
            return UnitHandle.Invalid;

        team.Credits -= buildingDef.Core.Price;
        bool instant = world.InstantBuildEnabled;
        UnitHandle site = SpawnFromDef(world, buildingDef, wx, wy, teamId, builtInstant: instant);
        if (!site.IsValid)
        {
            team.Credits += buildingDef.Core.Price;
            return UnitHandle.Invalid;
        }

        if (!instant)
        {
            Span<int> bSlot = stackalloc int[1] { builder.Index };
            if (appendQueue)
                world.EnqueueWaypointOrder(bSlot, OrderType.Build, wx, wy, site.Index, site.Generation, buildingDef.RuntimeTypeId);
            else
                world.IssueAssistBuildOrRepairOrder(bSlot, site);
        }

        return site;
    }

    public bool TryStartUpgrade(SimWorld world, UnitHandle building, RwUnitDef targetDef, float upgradePrice)
    {
        if (!world.Store.IsAlive(building)) return false;
        int s = building.Index;
        if ((world.Store.Flags[s] & UnitFlags.UnderConstruction) != 0) return false;
        if (world.Store.UpgradeTargetTypeId[s] != 0) return false;

        TeamState team = GetTeam(world.Store.TeamId[s]);
        if (team.Credits < upgradePrice) return false;

        team.Credits -= upgradePrice;
        world.Store.UpgradeTargetTypeId[s] = targetDef.RuntimeTypeId;
        world.Store.UpgradeProgress[s] = 0f;
        return true;
    }

    public bool TryCancelBuilding(SimWorld world, RwUnitRegistry registry, UnitHandle building)
    {
        if (!world.Store.IsAlive(building)) return false;
        int s = building.Index;
        if ((world.Store.Flags[s] & UnitFlags.UnderConstruction) == 0) return false;

        RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[s]);
        if (def != null && def.Core.Price > 0)
        {
            float progress = Math.Clamp(world.Store.BuildProgress[s], 0f, 1f);
            double refund = Math.Round(def.Core.Price * 0.85 * (1.0 - progress));
            GetTeam(world.Store.TeamId[s]).Credits += Math.Max(0.0, refund);
        }

        OnUnitRemoved(world, building, def);
        world.Store.Despawn(building);
        return true;
    }

    private void ProcessBuilderOrder(SimWorld world, RwUnitRegistry registry, int builderSlot, RwUnitDef builderDef, float dt)
    {
        UnitStore store = world.Store;
        OrderType ord = store.Order[builderSlot];
        int ts = store.TargetSlot[builderSlot];

        if (ord == OrderType.Reclaim && ts < 0 && _reclaimTileTargets.ContainsKey(builderSlot))
        {
            ProcessTileReclaimOrder(world, builderSlot, builderDef, dt);
            return;
        }

        uint tgen = store.TargetGen[builderSlot];
        var targetHandle = new UnitHandle(ts, tgen);

        if (!store.IsAlive(targetHandle))
        {
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            world.TryPopNextQueuedOrder(builderSlot);
            return;
        }

        if (ord == OrderType.Build && (store.Flags[ts] & UnitFlags.UnderConstruction) == 0)
        {
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            world.TryPopNextQueuedOrder(builderSlot);
            return;
        }
        if (ord == OrderType.Repair && (store.Flags[ts] & UnitFlags.UnderConstruction) == 0 && store.Hp[ts] >= store.MaxHp[ts])
        {
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            world.TryPopNextQueuedOrder(builderSlot);
            return;
        }

        float dx = store.PosX[ts] - store.PosX[builderSlot];
        float dy = store.PosY[ts] - store.PosY[builderSlot];
        float range = MathF.Max(90f, builderDef.Core.NanoRange + store.Radius[ts]);

        if (dx * dx + dy * dy > range * range)
        {
            store.TargetX[builderSlot] = store.PosX[ts];
            store.TargetY[builderSlot] = store.PosY[ts];
            return;
        }

        RwUnitDef? targetDef = registry.GetUnitById(store.TypeId[ts]);

        if (ord == OrderType.Build)
        {
            if ((store.Flags[ts] & UnitFlags.UnderConstruction) == 0)
            {
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                return;
            }
            if (ApplyNanoWorkStep(world, registry, builderDef, ts, targetDef, dt, useRepairRate: false))
            {
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                world.TryPopNextQueuedOrder(builderSlot);
            }
        }
        else if (ord == OrderType.Repair)
        {
            bool targetIncomplete = (store.Flags[ts] & UnitFlags.UnderConstruction) != 0;
            if (!targetIncomplete && store.Hp[ts] >= store.MaxHp[ts])
            {
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                world.TryPopNextQueuedOrder(builderSlot);
                return;
            }
            if (ApplyNanoWorkStep(world, registry, builderDef, ts, targetDef, dt, useRepairRate: true) && targetIncomplete)
            {
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                world.TryPopNextQueuedOrder(builderSlot);
            }
        }
        else if (ord == OrderType.Reclaim)
        {
            float drain = 160f * builderDef.Core.NanoBuildSpeed * dt;
            float before = store.Hp[ts];
            store.Hp[ts] -= drain;

            if (targetDef != null && targetDef.Core.Price > 0)
            {
                float ratio = Math.Min(before, drain) / MathF.Max(1f, store.MaxHp[ts]);
                GetTeam(store.TeamId[builderSlot]).Credits += targetDef.Core.Price * 0.85f * ratio;
            }

            if (store.Hp[ts] <= 0f)
            {
                bool isTitan = targetDef != null && targetDef.Core.Name.StartsWith("titan_", StringComparison.OrdinalIgnoreCase);
                bool isSummoned = targetDef != null && targetDef.Core.Tags.Contains("summoned");
                world.WarForge.OnWreckReclaimed(world, store.TeamId[builderSlot], targetDef, store.TeamId[ts], isTitan, isSummoned);
                OnUnitRemoved(world, targetHandle, targetDef);
                store.Despawn(targetHandle);
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                world.TryPopNextQueuedOrder(builderSlot);
            }
        }
    }

    private bool ApplyNanoWorkStep(
        SimWorld world, RwUnitRegistry registry, RwUnitDef builderDef, int ts, RwUnitDef? targetDef, float dt, bool useRepairRate)
    {
        UnitStore store = world.Store;
        if ((store.Flags[ts] & UnitFlags.UnderConstruction) != 0)
        {
            float buildTime = targetDef != null ? Math.Max(2.0f, targetDef.Core.Price / 180f) : 4.0f;
            float speed = useRepairRate
                ? MathF.Max(0.2f, MathF.Max(builderDef.Core.NanoBuildSpeed, builderDef.Core.NanoRepairSpeed))
                : MathF.Max(0.2f, builderDef.Core.NanoBuildSpeed);
            float delta = world.InstantBuildEnabled ? 1.0f : (dt * speed) / buildTime;
            store.BuildProgress[ts] = MathF.Min(1f, store.BuildProgress[ts] + delta);
            store.Hp[ts] = MathF.Min(store.MaxHp[ts], store.MaxHp[ts] * MathF.Max(0.05f, store.BuildProgress[ts]));
            if (store.BuildProgress[ts] < 1f) return false;

            store.Flags[ts] &= ~UnitFlags.UnderConstruction;
            store.Hp[ts] = store.MaxHp[ts];
            store.Shield[ts] = store.MaxShield[ts];
            var rt = GetOrCreateRuntime(ts, world);
            if (!rt.CompleteAndActiveFired)
            {
                rt.CompleteAndActiveFired = true;
                DispatchEvent(world, registry, ts, ActionEventType.CompleteAndActive);
                world.Combat.RecentSounds.Add(new SoundEvent("forge_anvil_clang", store.PosX[ts], store.PosY[ts]));
                world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.SanctifiedPulse, store.PosX[ts], store.PosY[ts], store.PosX[ts], store.PosY[ts], MathF.Max(28f, store.Radius[ts] * 1.4f), store.TeamId[ts], 0.48f, 0xFFE888FFu));
            }
            return true;
        }

        store.Hp[ts] = MathF.Min(store.MaxHp[ts], store.Hp[ts] + 55f * builderDef.Core.NanoRepairSpeed * dt);
        return store.Hp[ts] >= store.MaxHp[ts];
    }

    private void ProcessIdleBuilderAutoWork(SimWorld world, RwUnitRegistry registry, int builderSlot, RwUnitDef builderDef, float dt)
    {
        UnitStore store = world.Store;
        if ((store.Flags[builderSlot] & (UnitFlags.Holding | UnitFlags.HasQueuedWaypoint)) != 0)
            return;

        float bx = store.PosX[builderSlot];
        float by = store.PosY[builderSlot];
        float nanoR = MathF.Max(60f, builderDef.Core.NanoRange);
        int myAlliance = GetTeam(store.TeamId[builderSlot]).Alliance;

        int ts = store.TargetSlot[builderSlot];
        if ((uint)ts < UnitStore.Capacity && store.Gen[ts] == store.TargetGen[builderSlot])
        {
            UnitFlags tf = store.Flags[ts];
            bool activeBld = (tf & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport | UnitFlags.Building)) == (UnitFlags.Active | UnitFlags.Building);
            bool needWork = activeBld && ((tf & UnitFlags.UnderConstruction) != 0 || (store.Hp[ts] < store.MaxHp[ts] - 0.5f && builderDef.Core.CanRepairBuildings));
            if (needWork && store.TeamId[ts] >= 0 && GetTeam(store.TeamId[ts]).Alliance == myAlliance)
            {
                float dx = store.PosX[ts] - bx, dy = store.PosY[ts] - by;
                if (dx * dx + dy * dy <= nanoR * nanoR)
                {
                    if (ApplyNanoWorkStep(world, registry, builderDef, ts, registry.GetUnitById(store.TypeId[ts]), dt, useRepairRate: true))
                        store.TargetSlot[builderSlot] = -1;
                    return;
                }
            }
            store.TargetSlot[builderSlot] = -1;
        }

        if (((world.TickNumber + builderSlot) % 12) != 0) return;

        Span<int> buf = stackalloc int[64];
        int bestSite = -1;
        float bestSiteDistSq = float.MaxValue;
        int bestRepair = -1;
        float bestRepairDistSq = float.MaxValue;

        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = world.SpatialGrid.QueryRadius(store, bx, by, nanoR, plane, buf);
            for (int i = 0; i < n; i++)
            {
                int c = buf[i];
                if (c == builderSlot || (uint)c >= UnitStore.Capacity) continue;
                UnitFlags cf = store.Flags[c];
                if ((cf & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport | UnitFlags.Building)) != (UnitFlags.Active | UnitFlags.Building)) continue;
                if (store.TeamId[c] < 0 || GetTeam(store.TeamId[c]).Alliance != myAlliance) continue;

                float dx = store.PosX[c] - bx, dy = store.PosY[c] - by;
                float dSq = dx * dx + dy * dy;
                if (dSq > nanoR * nanoR) continue;

                if ((cf & UnitFlags.UnderConstruction) != 0)
                {
                    if (dSq < bestSiteDistSq) { bestSiteDistSq = dSq; bestSite = c; }
                }
                else if (store.Hp[c] < store.MaxHp[c] - 0.5f && builderDef.Core.CanRepairBuildings)
                {
                    if (dSq < bestRepairDistSq) { bestRepairDistSq = dSq; bestRepair = c; }
                }
            }
        }

        int chosen = bestSite >= 0 ? bestSite : bestRepair;
        if (chosen >= 0)
        {
            store.TargetSlot[builderSlot] = chosen;
            store.TargetGen[builderSlot] = store.Gen[chosen];
        }
    }

    private void ProcessRepairBayPassiveScan(SimWorld world, RwUnitRegistry registry, int baySlot, RwUnitDef bayDef, float dt)
    {
        UnitStore store = world.Store;
        store.AttackCooldown[baySlot] -= dt;
        if (store.AttackCooldown[baySlot] > 0f) return;
        store.AttackCooldown[baySlot] = 0.35f;

        float bx = store.PosX[baySlot];
        float by = store.PosY[baySlot];
        float nanoR = MathF.Max(60f, bayDef.Core.NanoRange);
        float queryR = nanoR + 36f;
        int myAlliance = GetTeam(store.TeamId[baySlot]).Alliance;

        Span<int> buf = stackalloc int[64];
        int bestSlot = -1;
        float bestHp = float.MaxValue;

        for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
        {
            int n = world.SpatialGrid.QueryRadius(store, bx, by, queryR, plane, buf);
            for (int i = 0; i < n; i++)
            {
                int c = buf[i];
                if (c == baySlot || (uint)c >= UnitStore.Capacity) continue;
                UnitFlags cf = store.Flags[c];
                if ((cf & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) != UnitFlags.Active) continue;
                if (GetTeam(store.TeamId[c]).Alliance != myAlliance) continue;

                bool needHeal = store.Hp[c] < store.MaxHp[c] - 0.5f || (cf & UnitFlags.UnderConstruction) != 0;
                if (!needHeal || store.TeamId[c] < 0) continue;

                float dx = store.PosX[c] - bx;
                float dy = store.PosY[c] - by;
                float maxR = nanoR + store.Radius[c];
                if (dx * dx + dy * dy > maxR * maxR) continue;

                // Java s.callback prioritizes lowest current HP target within range
                if (store.Hp[c] < bestHp)
                {
                    bestHp = store.Hp[c];
                    bestSlot = c;
                }
            }
        }

        if (bestSlot >= 0)
        {
            store.Order[baySlot] = OrderType.Repair;
            store.TargetSlot[baySlot] = bestSlot;
            store.TargetGen[baySlot] = store.Gen[bestSlot];
        }
    }

    private bool TryFindFreeResPool(SimWorld world, int tx, int ty, int maxDistTiles, out int outX, out int outY)
    {
        outX = tx;
        outY = ty;
        if (world.CurrentMap == null) return false;

        int bestDistSq = maxDistTiles * maxDistTiles + 1;
        bool found = false;
        int mapW = world.CurrentMap.Width;

        foreach (var (rx, ry) in world.CurrentMap.ResourcePools)
        {
            int key = ry * mapW + rx;
            if (_occupiedResPools.Contains(key)) continue;

            int dx = rx - tx;
            int dy = ry - ty;
            int dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                outX = rx;
                outY = ry;
                found = true;
            }
        }

        return found;
    }

    internal void ApplyBuildingFootprint(SimWorld world, float wx, float wy, RwUnitDef def, bool blocked)
    {
        if (world.CurrentMap == null) return;
        int tx = world.Pathing.WorldToTileX(wx);
        int ty = world.Pathing.WorldToTileY(wy);

        if (def.Core.ResourceRate > 0f)
        {
            int key = ty * world.CurrentMap.Width + tx;
            if (blocked) _occupiedResPools.Add(key);
            else _occupiedResPools.Remove(key);
        }

        int fw = Math.Max(1, def.Core.FootprintMaxX - def.Core.FootprintMinX + 1);
        int fh = Math.Max(1, def.Core.FootprintMaxY - def.Core.FootprintMinY + 1);
        world.Pathing.SetBuildingFootprint(tx + def.Core.FootprintMinX, ty + def.Core.FootprintMinY, fw, fh, blocked);
    }
}
