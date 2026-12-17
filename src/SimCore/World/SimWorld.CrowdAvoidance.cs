using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private const float Cos45 = 0.70710678f;
    private const float Sin45 = 0.70710678f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetSpatialCellCount(int planeBase, int gridW, int gridH, SpatialHashGrid spatialGrid, float wx, float wy, float gridInvCell)
    {
        int cx = Math.Clamp((int)(wx * gridInvCell), 0, gridW - 1);
        int cy = Math.Clamp((int)(wy * gridInvCell), 0, gridH - 1);
        return spatialGrid.GetCellCountFast(planeBase + cy * gridW + cx);
    }

    private bool TryContinueCachedDetour(
        int s,
        float px,
        float py,
        float dt,
        PathLayerGrid layer,
        int curTx,
        int curTy,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        float stuck,
        float gridInvCell,
        int gridW,
        int gridH,
        int planeBase,
        SpatialHashGrid spatialGrid,
        out float steerX,
        out float steerY)
    {
        float timer = Store.DetourTimer[s];
        if (timer <= 0f)
        {
            steerX = 0f;
            steerY = 0f;
            return false;
        }

        timer -= dt;
        float dx = Store.DetourX[s] - px;
        float dy = Store.DetourY[s] - py;
        float dSq = dx * dx + dy * dy;
        if (timer <= 0f || dSq <= 24f * 24f)
        {
            Store.DetourTimer[s] = 0f;
            steerX = 0f;
            steerY = 0f;
            return false;
        }

        int dtx = Math.Clamp((int)(Store.DetourX[s] * invTileW), 0, layer.Width - 1);
        int dty = Math.Clamp((int)(Store.DetourY[s] * invTileH), 0, layer.Height - 1);
        if (!layer.IsPassable(dtx, dty))
        {
            Store.DetourTimer[s] = 0f;
            steerX = 0f;
            steerY = 0f;
            return false;
        }

        int stepDx = dx > 4f ? 1 : (dx < -4f ? -1 : 0);
        int stepDy = dy > 4f ? 1 : (dy < -4f ? -1 : 0);
        bool stepClear = (stepDx == 0 && stepDy == 0) ||
            (layer.IsPassable(curTx + stepDx, curTy + stepDy) &&
             (stepDx == 0 || stepDy == 0 || (layer.IsPassable(curTx + stepDx, curTy) && layer.IsPassable(curTx, curTy + stepDy))));

        if (!stepClear)
        {
            Store.DetourTimer[s] = 0f;
            steerX = 0f;
            steerY = 0f;
            return false;
        }

        if (stuck > 0.55f)
        {
            int aheadCrowd = GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, Store.DetourX[s], Store.DetourY[s], gridInvCell);
            if (aheadCrowd >= 6)
            {
                Store.DetourTimer[s] = 0f;
                steerX = 0f;
                steerY = 0f;
                return false;
            }
        }

        Store.DetourTimer[s] = timer;
        float invD = 1f / MathF.Sqrt(dSq);
        steerX = dx * invD;
        steerY = dy * invD;
        return true;
    }

    private bool TryPickCrowdFlankDetour(
        int s,
        float px,
        float py,
        float baseX,
        float baseY,
        float goalDistSq,
        PathLayerGrid layer,
        int curTx,
        int curTy,
        float worldW,
        float worldH,
        float invTileW,
        float invTileH,
        float stuck,
        float gridInvCell,
        int gridW,
        int gridH,
        int planeBase,
        SpatialHashGrid spatialGrid,
        int activeCount,
        long tickNumber,
        out float outX,
        out float outY,
        bool forwardConeOnly = false)
    {
        outX = baseX;
        outY = baseY;

        if (goalDistSq <= 54f * 54f || (baseX == 0f && baseY == 0f))
            return false;

        if (activeCount > 4096 && stuck < 0.65f)
            return false;

        int probeMask = activeCount > 4096 ? 15 : (stuck >= 0.45f ? 3 : 7);
        long flankPhase = (Actors.Catalog != null ? (long)(curTx * 31 + curTy * 17 + Store.TeamId[s]) : s) + tickNumber;
        if ((flankPhase & probeMask) != 0)
            return false;

        int aheadCount = GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, px + baseX * 56f, py + baseY * 56f, gridInvCell);
        int curCount = GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, px, py, gridInvCell);
        if (stuck < 1.2f && aheadCount < 4 && (stuck < 0.25f || (aheadCount < 2 && curCount < 4)))
            return false;

        int farAheadCount = GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, px + baseX * 112f, py + baseY * 112f, gridInvCell);
        int unitRegion = layer.GetRegion(curTx, curTy);
        byte curClr = layer.Clearance[curTy * layer.Width + curTx];
        float straightScore = 3.2f - aheadCount * 1.85f - farAheadCount * 0.95f + curClr * 0.45f;

        // Fan vectors: ±45°, ±90°, ±135°, and 180° (only when deeply stuck and not on a valid FlowField)
        ReadOnlySpan<float> cosAngles = stackalloc float[7] { Cos45, Cos45, 0f, 0f, -Cos45, -Cos45, -1f };
        ReadOnlySpan<float> sinAngles = stackalloc float[7] { Sin45, -Sin45, 1f, -1f, Sin45, -Sin45, 0f };
        ReadOnlySpan<sbyte> sides = stackalloc sbyte[7] { 1, -1, 1, -1, 1, -1, 0 };

        int candCount = forwardConeOnly ? 2 : (stuck >= 0.65f ? 7 : (stuck >= 0.30f ? 6 : 4));
        float flankTimer = Store.FlankTimer[s];
        sbyte prevSide = Store.FlankSide[s];
        sbyte tiePref = ((Actors.Catalog != null ? (curTx ^ curTy) : s) & 1) == 0 ? (sbyte)1 : (sbyte)-1;

        float bestScore = -1e9f;
        float bestDx = 0f, bestDy = 0f, bestDist = 76f, bestAlign = 0f;
        sbyte bestSide = 0;

        for (int k = 0; k < candCount; k++)
        {
            float c = cosAngles[k];
            float sn = sinAngles[k];
            float dx = baseX * c - baseY * sn;
            float dy = baseX * sn + baseY * c;

            float p2x = Math.Clamp(px + dx * 72f, 4f, worldW - 4f);
            float p2y = Math.Clamp(py + dy * 72f, 4f, worldH - 4f);
            int c1 = GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, p2x, p2y, gridInvCell);
            if (c1 >= aheadCount && stuck < 0.45f) continue;

            float p1x = Math.Clamp(px + dx * 32f, 4f, worldW - 4f);
            float p1y = Math.Clamp(py + dy * 32f, 4f, worldH - 4f);
            int t1x = Math.Clamp((int)(p1x * invTileW), 0, layer.Width - 1);
            int t1y = Math.Clamp((int)(p1y * invTileH), 0, layer.Height - 1);
            if (!layer.IsPassable(t1x, t1y)) continue;

            int t2x = Math.Clamp((int)(p2x * invTileW), 0, layer.Width - 1);
            int t2y = Math.Clamp((int)(p2y * invTileH), 0, layer.Height - 1);
            if (!layer.IsPassable(t2x, t2y)) continue;
            if (unitRegion > 0 && layer.GetRegion(t2x, t2y) != unitRegion) continue;
            if (!FlowField.IsDirectRayClear(layer, curTx, curTy, t2x, t2y, 6)) continue;

            float candDist = 74f;
            float p3x = Math.Clamp(px + dx * 116f, 4f, worldW - 4f);
            float p3y = Math.Clamp(py + dy * 116f, 4f, worldH - 4f);
            int t3x = Math.Clamp((int)(p3x * invTileW), 0, layer.Width - 1);
            int t3y = Math.Clamp((int)(p3y * invTileH), 0, layer.Height - 1);
            bool farClear = layer.IsPassable(t3x, t3y) &&
                            (unitRegion <= 0 || layer.GetRegion(t3x, t3y) == unitRegion) &&
                            FlowField.IsDirectRayClear(layer, t2x, t2y, t3x, t3y, 4);
            if (farClear) candDist = 112f;

            int c2 = farClear
                ? GetSpatialCellCount(planeBase, gridW, gridH, spatialGrid, p3x, p3y, gridInvCell)
                : c1 + 2;
            byte clr = layer.Clearance[t2y * layer.Width + t2x];

            sbyte side = sides[k];
            if (side == 0) side = prevSide != 0 ? prevSide : tiePref;

            float score = c * 3.2f - c1 * 1.85f - c2 * 0.95f + clr * 0.45f + (farClear ? 1.1f : 0f);
            if (flankTimer > 0f && prevSide == side)
                score += 2.6f;
            if (side == tiePref)
                score += 0.05f;

            if (score > bestScore)
            {
                bestScore = score;
                bestDx = dx;
                bestDy = dy;
                bestDist = candDist;
                bestAlign = c;
                bestSide = side;
            }
        }

        float minImprove = stuck > 0.35f ? 0.55f : 1.75f;
        if (bestScore > straightScore + minImprove)
        {
            Store.DetourX[s] = Math.Clamp(px + bestDx * bestDist, 8f, worldW - 8f);
            Store.DetourY[s] = Math.Clamp(py + bestDy * bestDist, 8f, worldH - 8f);
            Store.DetourTimer[s] = bestAlign < 0f ? 0.95f : 0.65f;
            Store.FlankSide[s] = bestSide;
            Store.FlankTimer[s] = 1.6f;
            outX = bestDx;
            outY = bestDy;
            return true;
        }

        return false;
    }

    internal static void ApplyBuildingWallClearanceBias(
        PathLayerGrid layer,
        int curTx,
        int curTy,
        float px,
        float py,
        int tileW,
        int tileH,
        float rad,
        ref float steerX,
        ref float steerY)
    {
        int w = layer.Width;
        if (layer.Clearance[curTy * w + curTx] >= 2)
            return;

        float repX = 0f;
        float repY = 0f;
        float reach = tileW * 0.65f + MathF.Min(rad, tileW * 0.9f) * 0.45f;

        for (int oy = -1; oy <= 1; oy++)
        {
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oy == 0) continue;
                int nx = curTx + ox;
                int ny = curTy + oy;
                if (layer.IsPassable(nx, ny)) continue;

                float bx = (nx + 0.5f) * tileW;
                float by = (ny + 0.5f) * tileH;
                float dx = px - bx;
                float dy = py - by;
                float dSq = dx * dx + dy * dy;
                if (dSq > reach * reach || dSq < 0.001f) continue;

                float d = MathF.Sqrt(dSq);
                float weight = (reach - d) / reach;
                if (ox != 0 && oy != 0) weight *= 0.65f;
                repX += (dx / d) * weight;
                repY += (dy / d) * weight;
            }
        }

        if (repX == 0f && repY == 0f)
            return;

        // Only deflect sideways/away from wall; avoid stalling head-on if unit is intentionally hugging an opening
        float bxVec = steerX + repX * 0.62f;
        float byVec = steerY + repY * 0.62f;
        float magSq = bxVec * bxVec + byVec * byVec;
        if (magSq > 0.04f)
        {
            float inv = 1f / MathF.Sqrt(magSq);
            steerX = bxVec * inv;
            steerY = byVec * inv;
        }
    }

    internal void ResolveColonyAndPropAvoidance(
        int activeCount,
        float px,
        float py,
        float rad,
        float worldW,
        float worldH,
        int tileW,
        int tileH,
        ref float nextX,
        ref float nextY)
    {
        var ss = Colony.Settlements;
        for (int i = 0; i < ss.BuildingCount; i++)
        {
            ref readonly var b = ref ss.Buildings[i];
            if (b.Active == 0 || !SettlementStore.IsBlockingBuildingKind(b.Kind)) continue;
            SettlementTier tier = (uint)b.SettlementId < SettlementStore.MaxSettlements
                ? ss.Tier[b.SettlementId]
                : SettlementTier.HamletT1;
            SettlementStore.GetBuildingFootprint(b.Kind, tier, out float hw, out float hh, out _);
            float ex = hw + rad;
            float eyTop = hh + rad + 5f;
            float eyBot = hh + rad;
            float dx = nextX - b.PosX;
            float dy = nextY - b.PosY;
            bool inY = dy >= 0f ? dy < eyBot : -dy < eyTop;
            if (MathF.Abs(dx) < ex && inY)
            {
                float penX = ex - MathF.Abs(dx);
                float penY = dy >= 0f ? (eyBot - dy) : (eyTop + dy);
                if (penX < penY)
                    nextX = b.PosX + (dx >= 0f ? ex : -ex);
                else
                    nextY = b.PosY + (dy >= 0f ? eyBot : -eyTop);
            }
        }

        if (activeCount <= 2048 && Props.ActiveCount > 0 && Props.SectorsX > 0)
        {
            int minTx = (int)((nextX - 36f) / tileW);
            int maxTx = (int)((nextX + 36f) / tileW);
            int minTy = (int)((nextY - 36f) / tileH);
            int maxTy = (int)((nextY + 36f) / tileH);
            Props.GetSectorBounds(minTx, minTy, maxTx, maxTy, out int sx0, out int sx1, out int sy0, out int sy1);
            for (int sy = sy0; sy <= sy1; sy++)
            {
                for (int sx = sx0; sx <= sx1; sx++)
                {
                    int sec = sy * Props.SectorsX + sx;
                    int start = Props.SectorStart[sec];
                    int end = Props.SectorStart[sec + 1];
                    for (int k = start; k < end; k++)
                    {
                        int slot = Props.SectorPropSlots[k];
                        if (!Props.IsPropSolidForUnit(slot)) continue;
                        float minR = BuildingAndPropStore.GetPropBlockRadius(Props.Kind[slot]) + rad * 0.72f;
                        float dx = nextX - Props.WorldX[slot];
                        float dy = nextY - Props.WorldY[slot];
                        float dSq = dx * dx + dy * dy;
                        if (dSq < minR * minR)
                        {
                            if (dSq > 0.001f)
                            {
                                float inv = minR / MathF.Sqrt(dSq);
                                nextX = Props.WorldX[slot] + dx * inv;
                                nextY = Props.WorldY[slot] + dy * inv;
                            }
                            else nextY = Props.WorldY[slot] + minR;
                        }
                    }
                }
            }
        }

        nextX = Math.Clamp(nextX, rad, worldW - rad);
        nextY = Math.Clamp(nextY, rad, worldH - rad);
        _ = px;
        _ = py;
    }

    internal void ComputeIdleDispersal(
        int s,
        float px,
        float py,
        float rad,
        bool isAir,
        MovementType moveType,
        OrderType ord,
        int targetSlot,
        int cellX,
        int cellY,
        int gridW,
        int gridH,
        int planeBase,
        SpatialHashGrid spatialGrid,
        ref float sepX,
        ref float sepY)
    {
        if (ord == OrderType.HoldPosition || ord == OrderType.Build || ord == OrderType.Repair || ord == OrderType.Reclaim)
            return;

        int curCount = spatialGrid.GetCellCountFast(planeBase + cellY * gridW + cellX);
        bool isCombatIdle = (ord == OrderType.AttackMove || ord == OrderType.AttackTarget) && targetSlot >= 0;
        int minCrowd = isCombatIdle ? 5 : 4;
        if (curCount < minCrowd || (ord == OrderType.None && targetSlot >= 0))
            return;

        PathLayerGrid? layer = (!isAir && moveType != MovementType.None) ? Pathing.GetLayer(moveType) : null;
        int curReg = 0;
        float invTw = 0f, invTh = 0f;
        if (layer != null && CurrentMap != null)
        {
            invTw = 1f / CurrentMap.TileWidth;
            invTh = 1f / CurrentMap.TileHeight;
            int curTx = Math.Clamp((int)(px * invTw), 0, layer.Width - 1);
            int curTy = Math.Clamp((int)(py * invTh), 0, layer.Height - 1);
            curReg = layer.GetRegion(curTx, curTy);
        }

        int bestCellCount = curCount;
        float bestDx = 0f, bestDy = 0f;
        int idleSeed = Actors.Catalog != null ? (((int)px ^ (int)py) & 0x7FFF) : s;
        int tiePref = (idleSeed & 1) == 0 ? 1 : -1;

        for (int oy = -1; oy <= 1; oy++)
        {
            int ncy = cellY + oy;
            if ((uint)ncy >= (uint)gridH) continue;
            for (int ox = -1; ox <= 1; ox++)
            {
                if (ox == 0 && oy == 0) continue;
                int ncx = cellX + ox;
                if ((uint)ncx >= (uint)gridW) continue;

                int cIdx = planeBase + ncy * gridW + ncx;
                int nCount = spatialGrid.GetCellCountFast(cIdx);
                if (nCount >= bestCellCount) continue;

                float wx = (ncx + 0.5f) * SpatialHashGrid.CellSize;
                float wy = (ncy + 0.5f) * SpatialHashGrid.CellSize;
                if (layer != null)
                {
                    int ntx = Math.Clamp((int)(wx * invTw), 0, layer.Width - 1);
                    int nty = Math.Clamp((int)(wy * invTh), 0, layer.Height - 1);
                    if (!layer.IsPassable(ntx, nty)) continue;
                    if (curReg > 0 && layer.GetRegion(ntx, nty) != curReg) continue;
                }

                float dx = wx - px;
                float dy = wy - py;
                float mag = MathF.Sqrt(dx * dx + dy * dy);
                if (mag < 1f) continue;

                bestCellCount = nCount;
                bestDx = dx / mag;
                bestDy = dy / mag;
            }
        }

        if (bestCellCount <= curCount - 2 || (curCount >= 5 && bestCellCount < curCount))
        {
            float strength = isCombatIdle
                ? Math.Clamp((curCount - bestCellCount) * 4.5f, 10f, 22f)
                : Math.Clamp((curCount - bestCellCount) * 9.0f + rad * 0.45f, 22f, 48f);
            sepX += bestDx * strength;
            sepY += bestDy * strength;
        }
        else if (curCount >= 5)
        {
            // Even if all immediate neighbors are equally packed, push slightly outward with deterministic bias
            float angle = ((idleSeed % 8) * (MathF.Tau / 8f)) + tiePref * 0.2f;
            sepX += MathF.Cos(angle) * 22f;
            sepY += MathF.Sin(angle) * 22f;
        }
    }
}
