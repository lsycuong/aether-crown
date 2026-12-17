using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    public static bool FindBuildSpot(
        SimWorld world,
        WWUnitCatalog catalog,
        WWIntel intel,
        AetherKingdomBrain.TeamState state,
        AetherKingdomBrain.BaseZone zone,
        RwUnitDef building,
        int teamId,
        out float outX,
        out float outY)
    {
        outX = 0f;
        outY = 0f;
        if (world.CurrentMap == null) return false;

        if (building.Core.ResourceRate > 0f)
        {
            if (intel.FindFreePoolInBase(world, zone, state, out outX, out outY))
            {
                if (intel.GetEnemyTurretDensityAt(world, teamId, outX, outY) <= 0.10f &&
                    !HasEnemyTurretInRange(world, teamId, outX, outY))
                    return true;
            }
            for (int i = 0; i < intel.PoolCount; i++)
            {
                float px = intel.PoolX[i];
                float py = intel.PoolY[i];
                if (zone.Contains(px, py) &&
                    intel.GetEnemyTurretDensityAt(world, teamId, px, py) <= 0.10f &&
                    !HasEnemyTurretInRange(world, teamId, px, py) &&
                    world.Economy.CanPlaceBuilding(world, building, ref px, ref py))
                {
                    outX = px;
                    outY = py;
                    return true;
                }
            }
            return false;
        }

        WWUnitProfile? prof = catalog.Get(building.RuntimeTypeId);
        float enemyAngleRad = state.NextFloat(0f, MathF.PI * 2f);
        bool hasEnemyDir = false;
        float bestD2 = float.MaxValue;
        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(teamId, tid)) continue;
            float dx = ts.CenterX - zone.X;
            float dy = ts.CenterY - zone.Y;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                enemyAngleRad = MathF.Atan2(dy, dx);
                hasEnemyDir = true;
            }
        }

        float maxRadius = zone.Radius;
        bool isSeaBuilding = building.Movement.MovementType == MovementType.Water;
        MovementType moveType = isSeaBuilding ? MovementType.Water : MovementType.Land;
        if (isSeaBuilding) maxRadius = MathF.Max(zone.Radius, 650f);

        PathLayerGrid regionLayer = world.Pathing.GetLayer(moveType);
        PathingWorld.EnsureRegionsUpToDate(regionLayer);

        bool isDefense = prof != null && prof.Role is WWRole.TURRET_GROUND or WWRole.TURRET_AA or WWRole.DEFENSE_LASER;
        bool isFactory = prof != null && prof.Role is WWRole.FACTORY_LAND or WWRole.FACTORY_AIR or WWRole.FACTORY_MECH or WWRole.FACTORY_EXP;
        bool isBackline = prof != null && prof.Role is WWRole.ECON_FABRICATOR or WWRole.SUPER_NUKE or WWRole.SUPER_ANTINUKE;
        bool isFab = prof != null && prof.Role == WWRole.ECON_FABRICATOR;

        float minClearanceSq = isFactory ? (90f * 90f)
            : (isFab ? (38f * 38f) : (isDefense ? (48f * 48f) : (56f * 56f)));

        Span<float> localPoolX = stackalloc float[16];
        Span<float> localPoolY = stackalloc float[16];
        int localPoolCount = 0;
        if (intel.PoolCount > 0)
        {
            float localMaxD2 = (maxRadius + 140f) * (maxRadius + 140f);
            for (int pIdx = 0; pIdx < intel.PoolCount && localPoolCount < 16; pIdx++)
            {
                if (intel.PoolOwnerTeam[pIdx] != -1) continue;
                float dx = intel.PoolX[pIdx] - zone.X;
                float dy = intel.PoolY[pIdx] - zone.Y;
                if (dx * dx + dy * dy <= localMaxD2)
                {
                    localPoolX[localPoolCount] = intel.PoolX[pIdx];
                    localPoolY[localPoolCount] = intel.PoolY[pIdx];
                    localPoolCount++;
                }
            }
        }

        const int attempts = 36;
        const float degToRad = MathF.PI / 180f;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            float angle;
            float dist;
            if (!isSeaBuilding && attempt >= 20)
            {
                // Fallback tighter ring near base center (flat plateau) if outer throws hit cliffs/water
                angle = state.NextFloat(0f, MathF.PI * 2f);
                dist = state.NextFloat(56f, MathF.Min(maxRadius * 0.50f, 300f));
            }
            else if (isDefense && hasEnemyDir && attempt < 16)
            {
                angle = enemyAngleRad + state.NextFloat(-65f, 65f) * degToRad;
                dist = state.NextFloat(maxRadius * 0.42f, maxRadius * 0.92f);
            }
            else if (isFab && hasEnemyDir && attempt < 18)
            {
                angle = enemyAngleRad + MathF.PI + state.NextFloat(-105f, 105f) * degToRad;
                dist = state.NextFloat(maxRadius * 0.22f, maxRadius * 1.02f);
            }
            else if (isBackline && hasEnemyDir && attempt < 18)
            {
                angle = enemyAngleRad + MathF.PI + state.NextFloat(-65f, 65f) * degToRad;
                dist = state.NextFloat(maxRadius * 0.15f, maxRadius * 0.85f);
            }
            else
            {
                angle = state.NextFloat(0f, MathF.PI * 2f);
                dist = state.NextFloat(maxRadius * 0.12f, maxRadius * 0.95f);
            }

            if (isSeaBuilding && attempt >= 8)
            {
                maxRadius += 90f;
                dist = state.NextFloat(maxRadius * 0.35f, maxRadius);
            }

            float tx = zone.X + MathF.Cos(angle) * dist;
            float ty = zone.Y + MathF.Sin(angle) * dist;
            int gx = world.Pathing.WorldToTileX(tx);
            int gy = world.Pathing.WorldToTileY(ty);
            if (!world.CurrentMap.InBounds(gx, gy)) continue;

            int regId = regionLayer.GetRegion(gx, gy);
            int regArea = (regId > 0 && regionLayer.RegionSizes.TryGetValue(regId, out int sz)) ? sz : 0;
            if (regArea != 0 && regArea <= 5) continue;

            if (intel.GetEnemyTurretDensityAt(world, teamId, tx, ty) > 0.10f ||
                HasEnemyTurretInRange(world, teamId, tx, ty))
                continue;

            float snappedX = tx;
            float snappedY = ty;
            if (!world.Economy.CanPlaceBuilding(world, building, ref snappedX, ref snappedY))
                continue;
            if (HasEnemyTurretInRange(world, teamId, snappedX, snappedY))
                continue;
            if (!isSeaBuilding &&
                !WWMapBridge.CanReachSafe(world.Pathing, zone.X, zone.Y, snappedX, snappedY, MovementType.Hover, snapRadius: 6))
                continue;

            if (attempt < attempts - 4)
            {
                bool tooClose = false;
                for (int j = 0; j < zone.BuildingsInBase.Count; j++)
                {
                    UnitHandle existing = zone.BuildingsInBase[j];
                    if (!world.Store.IsAlive(existing)) continue;
                    float dx = world.Store.PosX[existing.Index] - snappedX;
                    float dy = world.Store.PosY[existing.Index] - snappedY;
                    if (dx * dx + dy * dy < minClearanceSq) { tooClose = true; break; }
                }
                if (!tooClose && localPoolCount > 0)
                {
                    const float poolClearSq = 46f * 46f;
                    for (int pIdx = 0; pIdx < localPoolCount; pIdx++)
                    {
                        float dx = localPoolX[pIdx] - snappedX;
                        float dy = localPoolY[pIdx] - snappedY;
                        if (dx * dx + dy * dy < poolClearSq) { tooClose = true; break; }
                    }
                }
                if (tooClose) continue;
            }

            outX = snappedX;
            outY = snappedY;
            return true;
        }
        return false;
    }

    private static bool IssueBuildOrder(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        AetherKingdomBrain.BaseZone baseZone,
        RwUnitDef building)
    {
        baseZone.LastBuildTypeId = building.RuntimeTypeId;
        if (team.Credits < building.Core.Price) return false;

        if (!FindBuildSpot(world, catalog, intel, state, baseZone, building, own.TeamId, out float spotX, out float spotY))
            return false;

        UnitHandle builder = FindBestBuilderForBuilding(world, registry, catalog, baseZone, building, spotX, spotY);
        if (!builder.IsValid) return false;

        if (building.Movement.MovementType == MovementType.Water)
        {
            PathLayerGrid water = world.Pathing.GetLayer(MovementType.Water);
            PathingWorld.EnsureRegionsUpToDate(water);
            int reg = water.GetRegion(world.Pathing.WorldToTileX(spotX), world.Pathing.WorldToTileY(spotY));
            int area = (reg > 0 && water.RegionSizes.TryGetValue(reg, out int sz)) ? sz : 0;
            if (area < 300) return false;
        }

        return world.Economy.TryStartBuild(world, builder, building, spotX, spotY).IsValid;
    }

    private static UnitHandle FindBestBuilderForBuilding(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherKingdomBrain.BaseZone baseZone,
        RwUnitDef building,
        float spotX,
        float spotY)
    {
        UnitHandle best = UnitHandle.Invalid;
        float bestD2 = float.MaxValue;
        UnitStore store = world.Store;

        for (int i = 0; i < baseZone.BuildersInBase.Count; i++)
        {
            UnitHandle bh = baseZone.BuildersInBase[i];
            if (!store.IsAlive(bh)) continue;
            OrderType ord = store.Order[bh.Index];
            if (ord != OrderType.None && ord != OrderType.HoldPosition && ord != OrderType.Reclaim)
                continue;
            RwUnitDef? bDef = registry.GetUnitById(store.TypeId[bh.Index]);
            if (bDef == null || !WWUnitBridge.CanBuilderBuild(bDef, building, registry, catalog))
                continue;
            if (!WWMapBridge.CanReachSafe(world.Pathing, store.PosX[bh.Index], store.PosY[bh.Index], spotX, spotY, store.MoveType[bh.Index], snapRadius: 6))
                continue;

            float dx = spotX - store.PosX[bh.Index];
            float dy = spotY - store.PosY[bh.Index];
            float d2 = dx * dx + dy * dy;
            if (ord == OrderType.None || ord == OrderType.HoldPosition)
                d2 *= 0.45f;

            if (d2 < bestD2) { bestD2 = d2; best = bh; }
        }
        return best;
    }
}
