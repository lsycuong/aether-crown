using System;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    internal const float CitizenCollisionRadius = 8.5f;

    private static void GetRtsBuildingHalfExtents(SimWorld world, int slot, float bodyRad, out float ex, out float ey)
    {
        float bRad = MathF.Max(10f, world.Store.Radius[slot]);
        float scale = bRad >= 15f ? 1.42f : 1.05f;
        ex = bRad * scale + bodyRad;
        ey = bRad * scale * 0.86f + bodyRad;
    }

    internal static void ClampPointOutsideObstacles(SimWorld world, SettlementStore settlements, ref float x, ref float y, float bodyRad)
    {
        if (world.CurrentMap != null)
        {
            x = Math.Clamp(x, 16f, world.CurrentMap.WorldWidth - 16f);
            y = Math.Clamp(y, 16f, world.CurrentMap.WorldHeight - 16f);
        }

        for (int i = 0; i < settlements.BuildingCount; i++)
        {
            ref readonly var b = ref settlements.Buildings[i];
            if (b.Active == 0 || !SettlementStore.IsBlockingBuildingKind(b.Kind)) continue;
            SettlementTier tier = (uint)b.SettlementId < SettlementStore.MaxSettlements
                ? settlements.Tier[b.SettlementId]
                : SettlementTier.HamletT1;
            SettlementStore.GetBuildingFootprint(b.Kind, tier, out float hw, out float hh, out _);
            float ex = hw + bodyRad + 1.0f;
            float ey = hh + bodyRad + 1.0f;
            float dx = x - b.PosX;
            float dy = y - b.PosY;
            if (MathF.Abs(dx) < ex && MathF.Abs(dy) < ey)
            {
                float penX = ex - MathF.Abs(dx);
                float penY = ey - MathF.Abs(dy);
                if (penX < penY) x = b.PosX + (dx >= 0f ? ex : -ex);
                else y = b.PosY + (dy >= 0f ? ey : -ey);
            }
        }

        ClampPointOutsideUnitsAndProps(world, ref x, ref y, bodyRad);
    }

    private void RebuildBlockingColonyBoxCache()
    {
        int cnt = 0;
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        Array.Clear(_blockBloom);
        int bCount = Settlements.BuildingCount;
        for (int i = 0; i < bCount; i++)
        {
            ref readonly var b = ref Settlements.Buildings[i];
            if (b.Active == 0 || !SettlementStore.IsBlockingBuildingKind(b.Kind)) continue;
            SettlementTier tier = (uint)b.SettlementId < SettlementStore.MaxSettlements
                ? Settlements.Tier[b.SettlementId]
                : SettlementTier.HamletT1;
            SettlementStore.GetBuildingFootprint(b.Kind, tier, out float hw, out float hh, out _);
            StampBlockingBox(ref cnt, b.PosX, b.PosY, hw, hh, ref minX, ref maxX, ref minY, ref maxY);
        }
        _colonyBlockingBoxCount = cnt;

        SimWorld? world = _boundWorld;
        int rtsTotal = world != null ? world.Store.ActiveBuildingCount : 0;
        if (rtsTotal > 0 && world != null)
        {
            if (rtsTotal != _cachedRtsBuildingTotal || (_stepTick & 7) == 0)
            {
                _cachedRtsBuildingTotal = rtsTotal;
                int rc = 0, found = 0, active = world.Store.ActiveCount;
                int[] indices = world.Store.ActiveIndices;
                for (int i = 0; i < active; i++)
                {
                    int us = indices[i];
                    if ((world.Store.Flags[us] & (UnitFlags.Building | UnitFlags.Dead)) != UnitFlags.Building) continue;
                    GetRtsBuildingHalfExtents(world, us, 0f, out float ex, out float ey);
                    if (rc < MaxRtsCachedBoxes)
                        _rtsBoxes[rc++] = new BlockingColonyBox { PosX = world.Store.PosX[us], PosY = world.Store.PosY[us], HalfW = ex, HalfH = ey };
                    if (++found >= rtsTotal) break;
                }
                _rtsBoxCount = rc;
                _hasUncachedRtsBuildings = rtsTotal > MaxRtsCachedBoxes;
            }
            for (int i = 0; i < _rtsBoxCount; i++)
            {
                ref readonly var rb = ref _rtsBoxes[i];
                StampBlockingBox(ref cnt, rb.PosX, rb.PosY, rb.HalfW, rb.HalfH, ref minX, ref maxX, ref minY, ref maxY);
            }
        }
        else { _cachedRtsBuildingTotal = 0; _rtsBoxCount = 0; _hasUncachedRtsBuildings = false; }

        _blockingBoxCount = cnt; _blockMinX = minX; _blockMaxX = maxX; _blockMinY = minY; _blockMaxY = maxY;
    }

    private void StampBlockingBox(ref int cnt, float px, float py, float hw, float hh, ref float minX, ref float maxX, ref float minY, ref float maxY)
    {
        _blockingBoxes[cnt++] = new BlockingColonyBox { PosX = px, PosY = py, HalfW = hw, HalfH = hh };
        float bx0 = px - hw, bx1 = px + hw, by0 = py - hh, by1 = py + hh;
        if (bx0 < minX) minX = bx0; if (bx1 > maxX) maxX = bx1; if (by0 < minY) minY = by0; if (by1 > maxY) maxY = by1;
        int cx0 = (int)MathF.Floor((bx0 - 32f) * (1f / 64f)), cx1 = (int)MathF.Floor((bx1 + 32f) * (1f / 64f));
        int cy0 = (int)MathF.Floor((by0 - 32f) * (1f / 64f)), cy1 = (int)MathF.Floor((by1 + 32f) * (1f / 64f));
        for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                int bit = ((cx * 73856093) ^ (cy * 19349663)) & 1023;
                _blockBloom[bit >> 6] |= 1UL << (bit & 63);
            }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool HasBlockBloomNearPoint(float x, float y)
    {
        int cx = (int)MathF.Floor(x * (1f / 64f));
        int cy = (int)MathF.Floor(y * (1f / 64f));
        int bit = ((cx * 73856093) ^ (cy * 19349663)) & 1023;
        return (_blockBloom[bit >> 6] & (1UL << (bit & 63))) != 0;
    }

    private bool IsCitizenPointBlockedFast(SimWorld world, float x, float y, float bodyRad)
    {
        // 1. Cheapest O(1) 4-corner terrain passability check [x ± 8f, y ± 6f]
        if (world.CurrentMap != null && ActorMotionSystem.IsTerrainBoxBlockedForCitizen(world.CurrentMap, x, y))
            return true;

        int bc = _blockingBoxCount;
        if (bc > 0 && x >= _blockMinX - bodyRad && x <= _blockMaxX + bodyRad &&
            y >= _blockMinY - bodyRad && y <= _blockMaxY + bodyRad && HasBlockBloomNearPoint(x, y))
        {
            for (int i = 0; i < bc; i++)
            {
                ref readonly var b = ref _blockingBoxes[i];
                if (MathF.Abs(x - b.PosX) < b.HalfW + bodyRad && MathF.Abs(y - b.PosY) < b.HalfH + bodyRad)
                    return true;
            }
        }

        if (_hasUncachedRtsBuildings && world.Store.ActiveBuildingCount > 0 && world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells)
        {
            Span<int> hits = stackalloc int[16];
            int n = world.SpatialGrid.QueryRadius(world.Store, x, y, 76f, SpatialHashGrid.PlaneGround, hits);
            for (int i = 0; i < n; i++)
            {
                int us = hits[i];
                if ((world.Store.Flags[us] & UnitFlags.Building) == 0 || (world.Store.Flags[us] & UnitFlags.Dead) != 0)
                    continue;
                GetRtsBuildingHalfExtents(world, us, bodyRad, out float ex, out float ey);
                if (MathF.Abs(x - world.Store.PosX[us]) < ex && MathF.Abs(y - world.Store.PosY[us]) < ey)
                    return true;
            }
        }

        BuildingAndPropStore props = world.Props;
        if (props.ActiveCount > 0 && props.SectorsX > 0 && world.CurrentMap != null)
        {
            int tw = world.CurrentMap.TileWidth;
            int th = world.CurrentMap.TileHeight;
            int tx = (int)(x / tw);
            int ty = (int)(y / th);
            if (props.HasAnyPropNearTile(tx, ty))
            {
                int sx = Math.Clamp(tx / BuildingAndPropStore.SectorSize, 0, props.SectorsX - 1);
                int sy = Math.Clamp(ty / BuildingAndPropStore.SectorSize, 0, props.SectorsY - 1);
                int sec = sy * props.SectorsX + sx;
                int start = props.SectorStart[sec];
                int end = props.SectorStart[sec + 1];
                int[] secSlots = props.SectorPropSlots;
                float[] pWx = props.WorldX;
                float[] pWy = props.WorldY;
                float maxCheck = 22f + bodyRad;
                for (int k = start; k < end; k++)
                {
                    int slot = secSlots[k];
                    float dx = x - pWx[slot];
                    if (dx > maxCheck || dx < -maxCheck) continue;
                    float dy = y - pWy[slot];
                    if (dy > maxCheck || dy < -maxCheck) continue;
                    if (!props.IsPropSolidForUnit(slot)) continue;
                    float pr = BuildingAndPropStore.GetPropBlockRadius(props.Kind[slot]) + bodyRad;
                    if (dx * dx + dy * dy < pr * pr)
                        return true;
                }
            }
        }

        return false;
    }

    private void ClampPointOutsideObstaclesFast(SimWorld world, ref float x, ref float y, float bodyRad)
    {
        if (world.CurrentMap != null)
        {
            x = Math.Clamp(x, 16f, world.CurrentMap.WorldWidth - 16f);
            y = Math.Clamp(y, 16f, world.CurrentMap.WorldHeight - 16f);
        }

        int bc = _blockingBoxCount;
        float pad = bodyRad + 1.0f;
        if (bc > 0 && x >= _blockMinX - pad && x <= _blockMaxX + pad && y >= _blockMinY - pad && y <= _blockMaxY + pad && HasBlockBloomNearPoint(x, y))
        {
            for (int i = 0; i < bc; i++)
            {
                ref readonly var b = ref _blockingBoxes[i];
                float ex = b.HalfW + pad;
                float ey = b.HalfH + pad;
                float dx = x - b.PosX;
                float dy = y - b.PosY;
                if (MathF.Abs(dx) < ex && MathF.Abs(dy) < ey)
                {
                    float penX = ex - MathF.Abs(dx);
                    float penY = ey - MathF.Abs(dy);
                    if (penX < penY) x = b.PosX + (dx >= 0f ? ex : -ex);
                    else y = b.PosY + (dy >= 0f ? ey : -ey);
                }
            }
        }

        ClampPointOutsideUnitsAndProps(world, ref x, ref y, bodyRad, checkRtsGrid: _hasUncachedRtsBuildings);
    }

    private static void ClampPointOutsideUnitsAndProps(SimWorld world, ref float x, ref float y, float bodyRad, bool checkRtsGrid = true)
    {
        float pad = bodyRad + 1.0f;
        if (checkRtsGrid && world.Store.ActiveBuildingCount > 0 && world.SpatialGrid.GridWidth > 0 && world.SpatialGrid.HasCells)
        {
            Span<int> hits = stackalloc int[16];
            int n = world.SpatialGrid.QueryRadius(world.Store, x, y, 76f, SpatialHashGrid.PlaneGround, hits);
            for (int i = 0; i < n; i++)
            {
                int us = hits[i];
                if ((world.Store.Flags[us] & UnitFlags.Building) == 0 || (world.Store.Flags[us] & UnitFlags.Dead) != 0)
                    continue;
                GetRtsBuildingHalfExtents(world, us, pad, out float ex, out float ey);
                float bx = world.Store.PosX[us];
                float by = world.Store.PosY[us];
                float dx = x - bx;
                float dy = y - by;
                if (MathF.Abs(dx) < ex && MathF.Abs(dy) < ey)
                {
                    float penX = ex - MathF.Abs(dx);
                    float penY = ey - MathF.Abs(dy);
                    if (penX < penY) x = bx + (dx >= 0f ? ex : -ex);
                    else y = by + (dy >= 0f ? ey : -ey);
                }
            }
        }

        BuildingAndPropStore props = world.Props;
        if (props.ActiveCount > 0 && props.SectorsX > 0 && world.CurrentMap != null)
        {
            int tw = world.CurrentMap.TileWidth;
            int th = world.CurrentMap.TileHeight;
            int tx = (int)(x / tw);
            int ty = (int)(y / th);
            if (props.HasAnyPropNearTile(tx, ty))
            {
                int sx = Math.Clamp(tx / BuildingAndPropStore.SectorSize, 0, props.SectorsX - 1);
                int sy = Math.Clamp(ty / BuildingAndPropStore.SectorSize, 0, props.SectorsY - 1);
                int sec = sy * props.SectorsX + sx;
                int start = props.SectorStart[sec];
                int end = props.SectorStart[sec + 1];
                int[] secSlots = props.SectorPropSlots;
                float[] pWx = props.WorldX;
                float[] pWy = props.WorldY;
                float maxCheck = 23f + bodyRad;
                for (int k = start; k < end; k++)
                {
                    int slot = secSlots[k];
                    float dx = x - pWx[slot];
                    if (dx > maxCheck || dx < -maxCheck) continue;
                    float dy = y - pWy[slot];
                    if (dy > maxCheck || dy < -maxCheck) continue;
                    if (!props.IsPropSolidForUnit(slot)) continue;
                    float pr = BuildingAndPropStore.GetPropBlockRadius(props.Kind[slot]) + pad;
                    float dSq = dx * dx + dy * dy;
                    if (dSq < pr * pr)
                    {
                        if (dSq > 0.001f)
                        {
                            float inv = pr / MathF.Sqrt(dSq);
                            x = pWx[slot] + dx * inv;
                            y = pWy[slot] + dy * inv;
                        }
                        else y = pWy[slot] + pr;
                    }
                }
            }
        }
    }

    private bool MoveTowards(SimWorld world, int citizenIdx, ref VisualCitizenSlot u, float tx, float ty, float dt)
    {
        ref ActorMotionState m = ref Motions.CitizenMotions[citizenIdx];
        if (m.AnimState is (byte)CharacterAnimState.Attack or (byte)CharacterAnimState.Dead)
            return false;

        float dx = tx - u.PosX;
        float dy = ty - u.PosY;
        float dist2 = dx * dx + dy * dy;
        float speed = ActorMotionSystem.ResolveCitizenMoveSpeedFast(_actorStore?.Catalog, in u.Profile, MathF.Abs(dx), MathF.Abs(dy));
        float step = speed * dt;
        if (dist2 <= step * step + 4f)
        {
            ClampPointOutsideObstaclesFast(world, ref tx, ref ty, CitizenCollisionRadius);
            u.PosX = tx;
            u.PosY = ty;
            Motions.ClearCitizenPathState(citizenIdx);
            m.Direction = ActorMotionSystem.DirectionFromDelta(dx, dy, m.Direction);
            ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
            return true;
        }

        ResolveCitizenNavigationDirection(
            world, citizenIdx, in u, tx, ty, dx, dy, dist2, step, dt,
            out float nx, out float ny);
        float stepDx = nx * step;
        float stepDy = ny * step;
        m.Direction = ActorMotionSystem.DirectionFromDelta(stepDx, stepDy, m.Direction);

        float candX = u.PosX + stepDx;
        float candY = u.PosY + stepDy;
        if (!IsCitizenPointBlockedFast(world, candX, candY, CitizenCollisionRadius))
        {
            u.PosX = candX;
            u.PosY = candY;
            Motions.CitizenStuckTimer[citizenIdx] = MathF.Max(0f, Motions.CitizenStuckTimer[citizenIdx] - dt * 2f);
            ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
            return false;
        }

        // Only eject from inside a solid doorway if current position itself is blocked
        if (IsCitizenPointBlockedFast(world, u.PosX, u.PosY, CitizenCollisionRadius))
        {
            ClampPointOutsideObstaclesFast(world, ref u.PosX, ref u.PosY, CitizenCollisionRadius);
            return false;
        }

        if (u.TargetBuildingIdx >= 0 && dist2 <= 28f * 28f && IsCitizenPointBlockedFast(world, tx, ty, CitizenCollisionRadius))
        {
            float cx = tx, cy = ty;
            ClampPointOutsideObstaclesFast(world, ref cx, ref cy, CitizenCollisionRadius);
            float cdx = cx - u.PosX, cdy = cy - u.PosY;
            if (cdx * cdx + cdy * cdy <= step * step + 4f)
            {
                u.PosX = cx;
                u.PosY = cy;
                Motions.ClearCitizenPathState(citizenIdx);
                m.Direction = ActorMotionSystem.DirectionFromDelta(cdx, cdy, m.Direction);
                ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
                return true;
            }
        }

        // 1:1 independent X-then-Y CollisionGrid slide across terrain, blocking buildings, and props
        float slideX = u.PosX;
        float slideY = u.PosY;
        if (MathF.Abs(stepDx) > 0.001f && !IsCitizenPointBlockedFast(world, u.PosX + stepDx, slideY, CitizenCollisionRadius))
            slideX = u.PosX + stepDx;
        if (MathF.Abs(stepDy) > 0.001f && !IsCitizenPointBlockedFast(world, slideX, u.PosY + stepDy, CitizenCollisionRadius))
            slideY = u.PosY + stepDy;
        if (slideX != u.PosX || slideY != u.PosY)
        {
            float movedSq = (slideX - u.PosX) * (slideX - u.PosX) + (slideY - u.PosY) * (slideY - u.PosY);
            u.PosX = slideX;
            u.PosY = slideY;
            Motions.CitizenStuckTimer[citizenIdx] = movedSq < step * step * 0.16f
                ? Motions.CitizenStuckTimer[citizenIdx] + dt
                : MathF.Max(0f, Motions.CitizenStuckTimer[citizenIdx] - dt);
            ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
            return false;
        }

        if (dist2 <= 28f * 28f)
        {
            float cx = tx, cy = ty;
            ClampPointOutsideObstaclesFast(world, ref cx, ref cy, CitizenCollisionRadius);
            float cdx = cx - u.PosX, cdy = cy - u.PosY;
            if (cdx * cdx + cdy * cdy <= step * step + 4f)
            {
                u.PosX = cx;
                u.PosY = cy;
                Motions.ClearCitizenPathState(citizenIdx);
                m.Direction = ActorMotionSystem.DirectionFromDelta(cdx, cdy, m.Direction);
                ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
                return true;
            }
        }

        if (TryFindPerimeterTangentForBuildingFast(u.PosX, u.PosY, candX, candY, tx, ty, CitizenCollisionRadius, out float tanX, out float tanY))
        {
            float txCand = u.PosX + tanX * step;
            float tyCand = u.PosY + tanY * step;
            if (!IsCitizenPointBlockedFast(world, txCand, tyCand, CitizenCollisionRadius))
            {
                u.PosX = txCand;
                u.PosY = tyCand;
                Motions.CitizenStuckTimer[citizenIdx] += dt * 0.35f;
                m.Direction = ActorMotionSystem.DirectionFromDelta(tanX, tanY, m.Direction);
                ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
                return false;
            }
        }

        float sideSign = Motions.CitizenFlankSide[citizenIdx] != 0
            ? Motions.CitizenFlankSide[citizenIdx]
            : ((citizenIdx & 1) == 0 ? 1f : -1f);
        ReadOnlySpan<float> cosA = stackalloc float[6] { 0.81915f, 0.81915f, 0.34202f, 0.34202f, 0.08716f, 0.08716f };
        ReadOnlySpan<float> sinA = stackalloc float[6] { 0.57358f * sideSign, -0.57358f * sideSign, 0.93969f * sideSign, -0.93969f * sideSign, 0.99619f * sideSign, -0.99619f * sideSign };

        for (int a = 0; a < 6; a++)
        {
            float sx = nx * cosA[a] - ny * sinA[a];
            float sy = nx * sinA[a] + ny * cosA[a];
            float fx = u.PosX + sx * step;
            float fy = u.PosY + sy * step;
            if (!IsCitizenPointBlockedFast(world, fx, fy, CitizenCollisionRadius))
            {
                u.PosX = fx;
                u.PosY = fy;
                Motions.CitizenStuckTimer[citizenIdx] += dt * 0.45f;
                m.Direction = ActorMotionSystem.DirectionFromDelta(sx, sy, m.Direction);
                ActorMotionSystem.SyncLegacyCitizenFacing(m.Direction, m.CharFrame, ref u);
                return false;
            }
        }

        Motions.CitizenStuckTimer[citizenIdx] += dt;
        if (Motions.CitizenStuckTimer[citizenIdx] > 0.45f)
        {
            Motions.CitizenFlankSide[citizenIdx] = (sbyte)-sideSign;
            Motions.CitizenDetourTimer[citizenIdx] = 0f;
        }
        return false;
    }

    private bool TryFindPerimeterTangentForBuildingFast(
        float curX, float curY, float nextX, float nextY, float tgtX, float tgtY, float bodyRad,
        out float dirX, out float dirY)
    {
        int bc = _blockingBoxCount;
        if (bc > 0 && nextX >= _blockMinX - bodyRad && nextX <= _blockMaxX + bodyRad &&
            nextY >= _blockMinY - bodyRad && nextY <= _blockMaxY + bodyRad && HasBlockBloomNearPoint(nextX, nextY))
        {
            for (int i = 0; i < bc; i++)
            {
                ref readonly var b = ref _blockingBoxes[i];
                float ex = b.HalfW + bodyRad + 1.0f;
                float ey = b.HalfH + bodyRad + 1.0f;
                if (MathF.Abs(nextX - b.PosX) >= b.HalfW + bodyRad || MathF.Abs(nextY - b.PosY) >= b.HalfH + bodyRad)
                    continue;

                float normX = MathF.Abs(curX - b.PosX) / ex;
                float normY = MathF.Abs(curY - b.PosY) / ey;
                if (normY >= normX)
                {
                    float leftX = b.PosX - ex;
                    float rightX = b.PosX + ex;
                    float costLeft = MathF.Abs(curX - leftX) + MathF.Sqrt((tgtX - leftX) * (tgtX - leftX) + (tgtY - curY) * (tgtY - curY));
                    float costRight = MathF.Abs(rightX - curX) + MathF.Sqrt((tgtX - rightX) * (tgtX - rightX) + (tgtY - curY) * (tgtY - curY));
                    dirX = costLeft <= costRight ? -1f : 1f;
                    dirY = 0f;
                }
                else
                {
                    float topY = b.PosY - ey;
                    float botY = b.PosY + ey;
                    float costTop = MathF.Abs(curY - topY) + MathF.Sqrt((tgtX - curX) * (tgtX - curX) + (tgtY - topY) * (tgtY - topY));
                    float costBot = MathF.Abs(botY - curY) + MathF.Sqrt((tgtX - curX) * (tgtX - curX) + (tgtY - botY) * (tgtY - botY));
                    dirX = 0f;
                    dirY = costTop <= costBot ? -1f : 1f;
                }
                return true;
            }
        }
        dirX = 0f;
        dirY = 0f;
        return false;
    }
}
