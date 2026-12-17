using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorMotionSystem
{
    public static void StepPetFollower(
        ref ActorMotionState m,
        in ActorProfileData actor,
        RealmMasterCatalog? catalog,
        float ownerX,
        float ownerY,
        float ownerSpeedPxPerSec,
        bool ownerMoving,
        float dt)
    {
        if (actor.PetIndex < 0)
        {
            m.PetInitialized = 0;
            m.PetMotionState = (byte)PetMotionState.Idle;
            m.PetBobOffsetY = 0f;
            return;
        }

        PetDef? pet = catalog?.GetPet(actor.PetIndex);
        int moveType = pet?.MoveType ?? 0;
        PetFollowBehavior? beh = catalog?.GetPetBehavior(moveType);

        float followRadius = beh?.FollowRadius ?? 48f;
        float maxDistX = beh?.MaxDistanceX ?? 70f;
        float maxDistY = beh?.MaxDistanceY ?? 70f;
        float baseSpeed = beh?.BaseSpeedPxPerSec ?? 90f;
        float bobAmp = beh?.BobAmplitudePx ?? 1.5f;
        float bobFreq = beh?.BobFrequencyHz ?? 3.5f;

        float sideOffset = moveType == 2 ? 12f : 22f;
        float anchorDx = 0f;
        float anchorDy = 0f;
        switch (m.Direction)
        {
            case (byte)CharacterDirection.Left:
                anchorDx = sideOffset;
                break;
            case (byte)CharacterDirection.Right:
                anchorDx = -sideOffset;
                break;
            case (byte)CharacterDirection.Up:
                anchorDx = moveType == 1 ? 0f : 14f;
                anchorDy = 18f;
                break;
            default:
                anchorDx = moveType == 1 ? 0f : -14f;
                anchorDy = -16f;
                break;
        }

        float anchorX = ownerX + anchorDx;
        float anchorY = ownerY + anchorDy;

        if (m.PetInitialized == 0)
        {
            m.PetX = anchorX;
            m.PetY = anchorY;
            m.PrevPetX = anchorX;
            m.PrevPetY = anchorY;
            m.PetDirection = m.Direction;
            m.PetMotionState = (byte)PetMotionState.Idle;
            m.PetInitialized = 1;
        }
        else
        {
            m.PrevPetX = m.PetX;
            m.PrevPetY = m.PetY;
        }

        m.PetSineTime += dt;
        m.PetBobOffsetY = (bobAmp > 0f && bobFreq > 0f)
            ? MathF.Sin(m.PetSineTime * MathF.Tau * bobFreq) * bobAmp
            : 0f;

        float absDxOwner = MathF.Abs(ownerX - m.PetX);
        float absDyOwner = MathF.Abs(ownerY - m.PetY);
        float distToOwner = MathF.Sqrt(absDxOwner * absDxOwner + absDyOwner * absDyOwner);
        bool outOfRange = distToOwner > followRadius || absDxOwner > maxDistX || absDyOwner > maxDistY;

        float adx = anchorX - m.PetX;
        float ady = anchorY - m.PetY;
        float distToAnchor = MathF.Sqrt(adx * adx + ady * ady);

        if (outOfRange || (ownerMoving && distToAnchor > 6f))
        {
            m.PetMotionState = distToOwner > maxDistX * 1.4f
                ? (byte)PetMotionState.Return
                : (byte)PetMotionState.Follow;
            float speed = MathF.Max(baseSpeed, ownerSpeedPxPerSec);
            if (outOfRange) speed *= 1.35f;
            float step = speed * dt;
            if (distToAnchor <= step || distToAnchor < 0.001f)
            {
                m.PetX = anchorX;
                m.PetY = anchorY;
                m.PetMotionState = (byte)PetMotionState.Idle;
                m.PetDirection = m.Direction;
            }
            else
            {
                float inv = step / distToAnchor;
                m.PetX += adx * inv;
                m.PetY += ady * inv;
                m.PetDirection = DirectionFromDelta(adx, ady, m.PetDirection);
            }
        }
        else
        {
            m.PetMotionState = (byte)PetMotionState.Idle;
            m.PetDirection = m.Direction;
        }

        m.PetAnimAccum += dt;
        while (m.PetAnimAccum >= PetAnimStepSec)
        {
            m.PetAnimAccum -= PetAnimStepSec;
            m.PetAnimTick++;
            m.PetFrameIndex = ResolvePetFrame(pet, beh, m.PetDirection, m.PetMotionState != (byte)PetMotionState.Idle, m.PetAnimTick);
        }
    }

    private static byte ResolvePetFrame(PetDef? pet, PetFollowBehavior? beh, byte dir, bool moving, ushort tick)
    {
        int d = dir < 4 ? dir : 0;
        if (pet?.EffectData is PetEffectData eff && eff.Animations is { Length: > 0 } effAnims)
        {
            // Exact PetFollower.cs:275-288: way: 0=Down/Side, 1=Up; action: 0=Stand -> +0, Walk -> +1
            int way = d == (int)CharacterDirection.Up ? 1 : 0;
            int actionOffset = moving ? 1 : 0;
            int animIdx = way * 4 + actionOffset;
            if ((uint)animIdx >= (uint)effAnims.Length || effAnims[animIdx] == null || effAnims[animIdx].Length == 0)
                animIdx = 0;

            int[]? seq = effAnims[animIdx];
            if (seq != null && seq.Length > 0)
            {
                int rawFrame = seq[tick % seq.Length];
                return (byte)Math.Clamp(rawFrame, 0, Math.Max(0, eff.Frames.Count - 1));
            }
        }

        int[][]? table = moving ? beh?.MoveFramesPerDir : beh?.StandFramesPerDir;
        if (table != null && d < table.Length && table[d] is { Length: > 0 } frames)
            return (byte)Math.Max(0, frames[tick % frames.Length]);

        int totalFrames = Math.Max(1, pet?.FrameCount ?? 4);
        return (byte)(tick % totalFrames);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool CanStandAt(PathLayerGrid layer, float x, float y, int tileW, int tileH, float halfW = CollisionHalfWidth, float halfH = CollisionHalfHeight)
    {
        float invW = 1f / tileW;
        float invH = 1f / tileH;
        int minTx = Math.Clamp((int)((x - halfW) * invW), 0, layer.Width - 1);
        int maxTx = Math.Clamp((int)((x + halfW) * invW), 0, layer.Width - 1);
        int minTy = Math.Clamp((int)((y - halfH) * invH), 0, layer.Height - 1);
        int maxTy = Math.Clamp((int)((y + halfH) * invH), 0, layer.Height - 1);
        for (int ty = minTy; ty <= maxTy; ty++)
        {
            for (int tx = minTx; tx <= maxTx; tx++)
            {
                if (!layer.IsPassable(tx, ty))
                    return false;
            }
        }
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TrySlideMove(
        PathLayerGrid layer,
        float x,
        float y,
        float dx,
        float dy,
        int tileW,
        int tileH,
        out float outX,
        out float outY,
        float halfW = CollisionHalfWidth,
        float halfH = CollisionHalfHeight)
    {
        outX = x;
        outY = y;
        bool moved = false;

        if (dx != 0f)
        {
            float tryX = x + dx;
            if (CanStandAt(layer, tryX, outY, tileW, tileH, halfW, halfH))
            {
                outX = tryX;
                moved = true;
            }
        }

        if (dy != 0f)
        {
            float tryY = y + dy;
            if (CanStandAt(layer, outX, tryY, tileW, tileH, halfW, halfH))
            {
                outY = tryY;
                moved = true;
            }
        }

        return moved;
    }

    internal static bool StepArenaUnit(
        SimWorld world, byte unitArena, float px, float py, float vx, float vy, float dt,
        out float outX, out float outY)
    {
        const int arenaTilePx = Dungeons.DungeonSystem.GridTilePx;
        const float invArenaTile = 1f / arenaTilePx;
        int aDim = world.Dungeons.Arenas[unitArena - 1].SubMapTiles * arenaTilePx;
        float nx = Math.Clamp(px + vx * dt, CollisionHalfWidth, MathF.Max(CollisionHalfWidth * 2f, aDim - CollisionHalfWidth));
        float ny = Math.Clamp(py + vy * dt, CollisionHalfHeight, MathF.Max(CollisionHalfHeight * 2f, aDim - CollisionHalfHeight));
        if (world.Dungeons.IsArenaPassable(unitArena, (int)(nx * invArenaTile), (int)(ny * invArenaTile))) { outX = nx; outY = ny; }
        else if (world.Dungeons.IsArenaPassable(unitArena, (int)(nx * invArenaTile), (int)(py * invArenaTile))) { outX = nx; outY = py; }
        else if (world.Dungeons.IsArenaPassable(unitArena, (int)(px * invArenaTile), (int)(ny * invArenaTile))) { outX = px; outY = ny; }
        else { outX = px; outY = py; }
        return outX != px || outY != py;
    }

    /// <summary>
    /// Steers ground units proactively around Colony buildings and dense solid props before impact,
    /// keeping diagonal vector length strictly normalized to 1.
    /// </summary>
    internal static void ApplyColonyAndPropSteeringBias(
        SimWorld world,
        int slot,
        PathLayerGrid? gLayer,
        float px,
        float py,
        float rad,
        float spd,
        float dt,
        ref float steerX,
        ref float steerY,
        sbyte[] flankSideArr,
        float[] flankTimerArr)
    {
        float lookDist = MathF.Max(22f, spd * dt + rad + 12f);
        float fx = px + steerX * lookDist;
        float fy = py + steerY * lookDist;
        ColonySimulationSystem col = world.Colony;
        int bc = col._colonyBlockingBoxCount;

        if (bc > 0 && fx >= col._blockMinX - rad - 8f && fx <= col._blockMaxX + rad + 8f &&
            fy >= col._blockMinY - rad - 8f && fy <= col._blockMaxY + rad + 8f)
        {
            for (int i = 0; i < bc; i++)
            {
                ref readonly var b = ref col._blockingBoxes[i];
                float ex = b.HalfW + rad + 2f;
                float ey = b.HalfH + rad + 2f;
                if (!SegmentIntersectsAabb(px, py, fx, fy, b.PosX - ex, b.PosY - ey, b.PosX + ex, b.PosY + ey))
                    continue;

                float side = flankTimerArr[slot] > 0f && flankSideArr[slot] != 0
                    ? flankSideArr[slot]
                    : (((b.PosX - px) * (-steerY) + (b.PosY - py) * steerX) >= 0f ? -1f : 1f);
                if (flankSideArr[slot] == 0) flankSideArr[slot] = (sbyte)side;
                if (flankTimerArr[slot] <= 0f) flankTimerArr[slot] = 0.75f;

                float normX = MathF.Abs(px - b.PosX) / ex;
                float normY = MathF.Abs(py - b.PosY) / ey;
                float tanX = normY >= normX ? side : 0f;
                float tanY = normY >= normX ? 0f : side;
                if (tanX * steerX + tanY * steerY < -0.2f)
                {
                    tanX = -steerY * side;
                    tanY = steerX * side;
                }
                steerX = steerX * 0.25f + tanX * 0.95f;
                steerY = steerY * 0.25f + tanY * 0.95f;
                NormalizeDirectionDelta(steerX, steerY, out steerX, out steerY);
                return;
            }
        }

        ApplyRealmPropSteering(world, slot, gLayer, px, py, rad, lookDist, fx, fy, ref steerX, ref steerY, flankSideArr, flankTimerArr);
    }

    internal static void ApplyUnitCitizenAvoidance(
        SimWorld world,
        int unitSlot,
        float px,
        float py,
        float spd,
        float steerX,
        float steerY,
        ref float sepX,
        ref float sepY)
    {
        ColonySimulationSystem col = world.Colony;
        int cCount = col.VisualCitizenCount;
        if (cCount <= 0 || world.Store.StuckTimer[unitSlot] > 0.12f) return;

        short[] head = world.ActorMotions.CitizenGridHead;
        short[] next = world.ActorMotions.CitizenGridNext;
        VisualCitizenSlot[] cits = col.Citizens;
        const float invCell = 1f / 64f;
        int baseCx = (int)MathF.Floor(px * invCell);
        int baseCy = (int)MathF.Floor(py * invCell);
        const float avoidR = 22f;
        const float avoidRSq = avoidR * avoidR;
        int checkedCount = 0;

        for (int oy = -1; oy <= 1 && checkedCount < 8; oy++)
        {
            int cy = baseCy + oy;
            for (int ox = -1; ox <= 1 && checkedCount < 8; ox++)
            {
                int cx = baseCx + ox;
                int bucket = ((cx * 73856093) ^ (cy * 19349663)) & (ActorMotionStore.CitizenGridBuckets - 1);
                for (short ci = head[bucket]; ci >= 0 && checkedCount < 8; ci = next[ci])
                {
                    if ((uint)ci >= (uint)cCount) continue;
                    ref readonly var cit = ref cits[ci];
                    if (cit.Alive == 0 || cit.State == CitizenState.TentHeart) continue;
                    checkedCount++;

                    float dx = px - cit.PosX;
                    float dy = py - cit.PosY;
                    float dSq = dx * dx + dy * dy;
                    if (dSq >= avoidRSq || dSq < 0.001f) continue;

                    float ahead = -(dx * steerX + dy * steerY);
                    if (dSq > 14f * 14f && ahead <= 0f) continue;

                    float d = MathF.Sqrt(dSq);
                    float w = (avoidR - d) / avoidR;
                    float side = (steerX * dy - steerY * dx) >= 0f ? 1f : -1f;
                    if (MathF.Abs(steerX * dy - steerY * dx) < 2f)
                        side = ((((int)px ^ ci) & 1) == 0) ? 1f : -1f;
                    sepX += (-steerY * side) * (w * spd * 0.28f);
                    sepY += (steerX * side) * (w * spd * 0.28f);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool SegmentIntersectsAabb(
        float x0, float y0, float x1, float y1,
        float minX, float minY, float maxX, float maxY)
    {
        float tMin = 0f, tMax = 1f;
        float dx = x1 - x0;
        float dy = y1 - y0;

        if (MathF.Abs(dx) < 1e-6f)
        {
            if (x0 < minX || x0 > maxX) return false;
        }
        else
        {
            float invDx = 1f / dx;
            float t1 = (minX - x0) * invDx;
            float t2 = (maxX - x0) * invDx;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        if (MathF.Abs(dy) < 1e-6f)
        {
            if (y0 < minY || y0 > maxY) return false;
        }
        else
        {
            float invDy = 1f / dy;
            float t1 = (minY - y0) * invDy;
            float t2 = (maxY - y0) * invDy;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            if (tMin > tMax) return false;
        }

        return true;
    }
}
