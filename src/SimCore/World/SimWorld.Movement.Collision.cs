using System;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private void IntegrateUnitMovementStep(
        int s,
        byte unitArena,
        int activeCount,
        float px,
        float py,
        float rad,
        float totalVx,
        float totalVy,
        float storedVx,
        float storedVy,
        float dt,
        float worldW,
        float worldH,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        int curTx,
        int curTy,
        PathLayerGrid? gLayer,
        bool wantsMove,
        bool hasDrive,
        float spd,
        float steerX,
        float steerY,
        float[] posX,
        float[] posY,
        float[] velX,
        float[] velY,
        float[] stuckTimer,
        float[] throttleArr)
    {
        if (unitArena > 0)
        {
            const int arenaTilePx = SimCore.Dungeons.DungeonSystem.GridTilePx;
            const float invArenaTile = 1f / arenaTilePx;
            int aDim = Dungeons.Arenas[unitArena - 1].SubMapTiles * arenaTilePx;
            float aNextX = Math.Clamp(px + totalVx * dt, rad, MathF.Max(rad * 2f, aDim - rad));
            float aNextY = Math.Clamp(py + totalVy * dt, rad, MathF.Max(rad * 2f, aDim - rad));
            int aTx = (int)(aNextX * invArenaTile);
            int aTy = (int)(aNextY * invArenaTile);
            if (Dungeons.IsArenaPassable(unitArena, aTx, aTy))
            {
                posX[s] = aNextX; posY[s] = aNextY;
            }
            else if (Dungeons.IsArenaPassable(unitArena, aTx, (int)(py * invArenaTile)))
            {
                posX[s] = aNextX; posY[s] = py;
            }
            else if (Dungeons.IsArenaPassable(unitArena, (int)(px * invArenaTile), aTy))
            {
                posX[s] = px; posY[s] = aNextY;
            }
            else
            {
                posX[s] = px; posY[s] = py;
            }
            velX[s] = storedVx; velY[s] = storedVy;
            stuckTimer[s] = 0f;
            return;
        }

        float nextX = Math.Clamp(px + totalVx * dt, rad, worldW - rad);
        float nextY = Math.Clamp(py + totalVy * dt, rad, worldH - rad);

        if (gLayer == null)
        {
            posX[s] = nextX; posY[s] = nextY;
            velX[s] = storedVx; velY[s] = storedVy;
            stuckTimer[s] = 0f;
            return;
        }

        if (Colony.Settlements.BuildingCount > 0 || (activeCount <= 1024 && Props.ActiveCount > 0))
        {
            ResolveColonyAndPropAvoidance(activeCount, px, py, rad, worldW, worldH, tileW, tileH, ref nextX, ref nextY);
        }

        int nextTx = Math.Clamp((int)(nextX * invTileW), 0, gLayer.Width - 1);
        int nextTy = Math.Clamp((int)(nextY * invTileH), 0, gLayer.Height - 1);
        if ((curTx == nextTx && curTy == nextTy) || gLayer.IsPassable(nextTx, nextTy))
        {
            posX[s] = nextX; posY[s] = nextY;
            velX[s] = storedVx; velY[s] = storedVy;
            if (wantsMove || hasDrive)
            {
                float movedSq = (nextX - px) * (nextX - px) + (nextY - py) * (nextY - py);
                float expectedMin = spd * dt * 0.15f;
                stuckTimer[s] = (movedSq < expectedMin * expectedMin && MathF.Abs(throttleArr[s]) > 0.35f)
                    ? stuckTimer[s] + dt
                    : MathF.Max(0f, stuckTimer[s] - dt * 1.5f);
            }
        }
        else if (ResolveTileSlideJava(
            gLayer, px, py, nextX, nextY, tileW, tileH, invTileW, invTileH,
            out float resolvedX, out float resolvedY, out bool hitWall))
        {
            resolvedX = Math.Clamp(resolvedX, rad, worldW - rad);
            resolvedY = Math.Clamp(resolvedY, rad, worldH - rad);
            posX[s] = resolvedX; posY[s] = resolvedY;
            velX[s] = storedVx; velY[s] = storedVy;
            if (wantsMove || hasDrive)
                stuckTimer[s] += hitWall ? dt * 0.5f : -MathF.Min(stuckTimer[s], dt * 1.5f);
        }
        else
        {
            bool movedAny = false;
            if (hasDrive && TryCornerEscapeSlide(
                gLayer, curTx, curTy, px, py, MathF.Max(spd * dt * 0.75f, 1.5f),
                steerX, steerY, rad, worldW, worldH, tileW, tileH, invTileW, invTileH,
                out float escX, out float escY, out float escVx, out float escVy))
            {
                posX[s] = escX; posY[s] = escY;
                velX[s] = escVx; velY[s] = escVy;
                movedAny = true;
            }
            else
            {
                posX[s] = px; posY[s] = py;
                velX[s] = 0f; velY[s] = 0f;
            }

            if (wantsMove || hasDrive)
                stuckTimer[s] += movedAny ? dt * 0.5f : dt;
        }
    }
}
