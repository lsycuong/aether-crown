using System;
using System.Runtime.CompilerServices;
using AetherCrown.Map;
using AetherCrown.Pathing;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private const uint LandDomainMask = (1u << (int)MovementType.Land) | (1u << (int)MovementType.Hover) | (1u << (int)MovementType.OverCliff) | (1u << (int)MovementType.OverCliffWater) | (1u << (int)MovementType.Building) | (1u << (int)MovementType.None);
    private const uint WaterDomainMask = (1u << (int)MovementType.Water) | (1u << (int)MovementType.Hover) | (1u << (int)MovementType.OverCliffWater) | (1u << (int)MovementType.None);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetDomainMask(MovementType moveType) => moveType switch
    {
        MovementType.Land or MovementType.OverCliff => LandDomainMask,
        MovementType.Water => WaterDomainMask,
        MovementType.Hover or MovementType.OverCliffWater or MovementType.None => LandDomainMask | WaterDomainMask,
        _ => 0u
    };

    internal bool ResolveNonMoveOrder(
        int s, OrderType ord, float px, float py, float rad, bool isAir, MovementType moveType, int tileW,
        ref UnitFlags flags, out bool isBuildOrder, out float arriveRadiusSq,
        out bool hasChase, out float chaseDx, out float chaseDy, out float chaseDistSq,
        out bool hasAimOverride, out float aimOverrideAng)
    {
        hasChase = false;
        chaseDx = 0f;
        chaseDy = 0f;
        chaseDistSq = 0f;
        hasAimOverride = false;
        aimOverrideAng = 0f;

        if (ord == OrderType.Stop)
        {
            isBuildOrder = false;
            arriveRadiusSq = 0f;
            Store.Order[s] = OrderType.None;
            Store.TargetSlot[s] = -1;
            return false;
        }

        isBuildOrder = ord == OrderType.Build || ord == OrderType.Repair || ord == OrderType.Reclaim;
        bool wantsMove = ord == OrderType.AttackMove || ord == OrderType.Patrol || ord == OrderType.LoadCargo || isBuildOrder;

        float[] prevX = Store.PrevPosX;
        float[] prevY = Store.PrevPosY;
        float atkR = Store.AttackRange[s];
        int ts = Store.TargetSlot[s];
        bool hasLiveTarget = ts >= 0 && (uint)ts < UnitStore.Capacity &&
            (Store.Flags[ts] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.CarriedInTransport)) == UnitFlags.Active &&
            Store.Gen[ts] == Store.TargetGen[s];
        bool hasLiveEnemyTarget = hasLiveTarget && Store.TeamId[ts] != Store.TeamId[s];

        float arriveR = ord == OrderType.AttackTarget
            ? (atkR > 0f ? atkR * 0.90f : MathF.Max(26f, rad * 2.2f))
            : (ord == OrderType.LoadCargo
                ? MathF.Max(26f, rad + (hasLiveTarget ? Store.Radius[ts] : rad) + 20f)
                : (isBuildOrder
                    ? (hasLiveTarget ? MathF.Max(95f, Store.Radius[ts] + rad + 65f) : 95f)
                    : MathF.Max(22f, rad * 2.2f)));
        arriveRadiusSq = arriveR * arriveR;

        if (ord == OrderType.HoldPosition)
        {
            wantsMove = false;
            if (hasLiveEnemyTarget && atkR > 0f)
            {
                float edx = prevX[ts] - px;
                float edy = prevY[ts] - py;
                if (edx * edx + edy * edy <= atkR * atkR)
                {
                    hasAimOverride = true;
                    aimOverrideAng = MathF.Atan2(edy, edx);
                }
            }
        }
        else if (ord == OrderType.AttackTarget)
        {
            if (!hasLiveEnemyTarget)
            {
                Store.Order[s] = OrderType.None;
                Store.TargetSlot[s] = -1;
                wantsMove = false;
            }
            else
            {
                float etx = prevX[ts], ety = prevY[ts];
                bool useRing = Store.MeleeRingTargetSlot[s] == ts && Store.MeleeRingTier[s] != 255;
                float destX = useRing ? Store.MeleeSlotX[s] : etx;
                float destY = useRing ? Store.MeleeSlotY[s] : ety;
                float edx = etx - px, edy = ety - py;
                float dSq = edx * edx + edy * edy;
                float rPad = MathF.Max(0f, Store.Radius[ts] - 10f);
                bool wasMoving = (Store.VelX[s] * Store.VelX[s] + Store.VelY[s] * Store.VelY[s]) > 4f;
                float chaseFactor = wasMoving ? 0.78f : 0.94f;
                float engageR = atkR > 0f ? (atkR * chaseFactor + rPad) : MathF.Max(26f, rad + Store.Radius[ts] + 6f);
                bool atOuterWait = useRing && Store.MeleeRingTier[s] > 0 &&
                    ((destX - px) * (destX - px) + (destY - py) * (destY - py) <= 14f * 14f);
                if (dSq <= engageR * engageR || atOuterWait)
                {
                    wantsMove = false;
                    hasAimOverride = true;
                    aimOverrideAng = MathF.Atan2(edy, edx);
                }
                else
                {
                    wantsMove = true;
                    Store.TargetX[s] = destX;
                    Store.TargetY[s] = destY;
                    if (!isAir && moveType != MovementType.None)
                    {
                        float wdx = destX - Store.WaypointX[s], wdy = destY - Store.WaypointY[s];
                        if (Store.FlowFieldId[s] < 0 || wdx * wdx + wdy * wdy > tileW * tileW * 6.25f)
                        {
                            Store.WaypointX[s] = destX;
                            Store.WaypointY[s] = destY;
                            _pendingFlowReqs.Enqueue(s);
                        }
                    }
                }
            }
        }
        else if (ord == OrderType.LoadCargo)
        {
            if (!hasLiveTarget || Store.TeamId[ts] != Store.TeamId[s])
            {
                Store.Order[s] = OrderType.None;
                Store.TargetSlot[s] = -1;
                wantsMove = false;
            }
            else
            {
                float ttx = prevX[ts], tty = prevY[ts];
                float ldx = ttx - px, ldy = tty - py;
                float dSq = ldx * ldx + ldy * ldy;
                float boardR = MathF.Max(26f, rad + Store.Radius[ts] + 22f);
                if (dSq <= boardR * boardR)
                {
                    wantsMove = false;
                }
                else
                {
                    wantsMove = true;
                    Store.TargetX[s] = ttx;
                    Store.TargetY[s] = tty;
                    if (!isAir && moveType != MovementType.None)
                    {
                        float wdx = ttx - Store.WaypointX[s], wdy = tty - Store.WaypointY[s];
                        if (Store.FlowFieldId[s] < 0 || wdx * wdx + wdy * wdy > tileW * tileW * 6.25f)
                        {
                            Store.WaypointX[s] = ttx;
                            Store.WaypointY[s] = tty;
                            _pendingFlowReqs.Enqueue(s);
                        }
                    }
                }
            }
        }
        else if (ord == OrderType.Guard)
        {
            if (hasLiveTarget && Store.TeamId[ts] == Store.TeamId[s])
            {
                float gtx = prevX[ts], gty = prevY[ts];
                float gdx = gtx - px, gdy = gty - py;
                float dSq = gdx * gdx + gdy * gdy;
                float guardLeash = MathF.Max(85f, rad + Store.Radius[ts] + 55f);
                if (dSq <= guardLeash * guardLeash)
                {
                    wantsMove = false;
                }
                else
                {
                    wantsMove = true;
                    Store.TargetX[s] = gtx;
                    Store.TargetY[s] = gty;
                    if (!isAir && moveType != MovementType.None)
                    {
                        float wdx = gtx - Store.WaypointX[s], wdy = gty - Store.WaypointY[s];
                        if (Store.FlowFieldId[s] < 0 || wdx * wdx + wdy * wdy > tileW * tileW * 6.25f)
                        {
                            Store.WaypointX[s] = gtx;
                            Store.WaypointY[s] = gty;
                            _pendingFlowReqs.Enqueue(s);
                        }
                    }
                }
            }
            else
            {
                float gdx = Store.TargetX[s] - px, gdy = Store.TargetY[s] - py;
                wantsMove = gdx * gdx + gdy * gdy > 90f * 90f;
            }
        }
        else if ((ord == OrderType.AttackMove || ord == OrderType.Patrol) && hasLiveEnemyTarget && atkR > 0f)
        {
            float edx = prevX[ts] - px, edy = prevY[ts] - py;
            float rPad = MathF.Max(0f, Store.Radius[ts] - 10f);
            float engageR = atkR * 0.85f + rPad;
            float dSq = edx * edx + edy * edy;
            if (dSq <= engageR * engageR)
            {
                wantsMove = false;
                hasAimOverride = true;
                aimOverrideAng = MathF.Atan2(edy, edx);
            }
            else if (Store.MeleeRingTargetSlot[s] == ts && Store.MeleeRingTier[s] != 255)
            {
                float mdx = Store.MeleeSlotX[s] - px, mdy = Store.MeleeSlotY[s] - py;
                float mSq = mdx * mdx + mdy * mdy;
                if (mSq > 10f * 10f)
                {
                    wantsMove = false;
                    hasChase = true;
                    chaseDx = mdx;
                    chaseDy = mdy;
                    chaseDistSq = mSq;
                }
            }
        }
        else if (ord == OrderType.None && hasLiveEnemyTarget && atkR > 0f)
        {
            bool manualHold = (Store.ControlLockFlags[s] & (uint)Command.ControlLockFlags.ManualLock) != 0;
            float edx = prevX[ts] - px, edy = prevY[ts] - py;
            float dSq = edx * edx + edy * edy;
            float rPad = MathF.Max(0f, Store.Radius[ts] - 10f);
            float stopR = atkR * 0.96f + rPad;
            bool useRing = !manualHold && Store.MeleeRingTargetSlot[s] == ts && Store.MeleeRingTier[s] != 255;
            if (useRing)
            {
                float mdx = Store.MeleeSlotX[s] - px, mdy = Store.MeleeSlotY[s] - py;
                float mSq = mdx * mdx + mdy * mdy;
                if (dSq > stopR * stopR && mSq > 12f * 12f && dSq < 340f * 340f)
                {
                    hasChase = true;
                    chaseDx = mdx;
                    chaseDy = mdy;
                    chaseDistSq = mSq;
                }
                else
                {
                    hasAimOverride = true;
                    aimOverrideAng = MathF.Atan2(edy, edx);
                }
            }
            else if (!manualHold && dSq > stopR * stopR && dSq < 340f * 340f)
            {
                hasChase = true;
                chaseDx = edx;
                chaseDy = edy;
                chaseDistSq = dSq;
            }
            else if (dSq <= stopR * stopR)
            {
                hasAimOverride = true;
                aimOverrideAng = MathF.Atan2(edy, edx);
            }
        }

        return wantsMove;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ComputeUnitSeparation(
        int s, float px, float py, float rad, float spd, bool isAir, bool hasDrive, MovementType moveType,
        bool idleCrowd, sbyte flankPref, int myTarget, float steerX, float steerY, float stuckSec,
        float gridInvCell, int gridW, int gridH, int gridCellsPerPlane, SpatialHashGrid spatialGrid,
        int[] gridSorted, float[] prevX, float[] prevY, float[] velX, float[] velY,
        float[] radius, MovementType[] moveTypes, OrderType[] orders, int[] teamIds,
        float[] softRadArr, bool hasSoftOverride, float maxUnitRad,
        out float sepX, out float sepY, out bool deepOverlap)
    {
        const float GoldenAngle = 2.39996323f;
        Span<int> candCx = stackalloc int[4];
        Span<int> candCy = stackalloc int[4];

        int plane = isAir ? SpatialHashGrid.PlaneAir : SpatialHashGrid.PlaneGround;
        int cellX = Math.Clamp((int)(px * gridInvCell), 0, gridW - 1);
        int cellY = Math.Clamp((int)(py * gridInvCell), 0, gridH - 1);
        int planeBase = plane * gridCellsPerPlane;

        float mySoft = hasSoftOverride ? softRadArr[s] : 0f;
        float myEffRad = mySoft > rad ? mySoft : rad;

        sepX = 0f;
        sepY = 0f;
        deepOverlap = false;

        float localX = px - cellX * SpatialHashGrid.CellSize;
        float localY = py - cellY * SpatialHashGrid.CellSize;
        float lookPad = hasDrive ? 22f : (idleCrowd ? 8f : 0f);
        float maxPairReach = myEffRad + maxUnitRad + lookPad;
        float quickRejectSq = maxPairReach * maxPairReach;
        float reach = MathF.Min(SpatialHashGrid.CellSize * 0.49f, maxPairReach);
        int edgeX = localX < reach ? (cellX > 0 ? cellX - 1 : -1)
            : (localX > SpatialHashGrid.CellSize - reach && cellX + 1 < gridW ? cellX + 1 : -1);
        int edgeY = localY < reach ? (cellY > 0 ? cellY - 1 : -1)
            : (localY > SpatialHashGrid.CellSize - reach && cellY + 1 < gridH ? cellY + 1 : -1);

        candCx[0] = cellX; candCy[0] = cellY;
        int nCells = 1;
        if (edgeX >= 0) { candCx[nCells] = edgeX; candCy[nCells] = cellY; nCells++; }
        if (edgeY >= 0) { candCx[nCells] = cellX; candCy[nCells] = edgeY; nCells++; }
        if (edgeX >= 0 && edgeY >= 0) { candCx[nCells] = edgeX; candCy[nCells] = edgeY; nCells++; }

        int totalBudget = hasDrive ? 20 : 44;
        int totalChecked = 0;
        uint myDomainMask = isAir ? 0u : GetDomainMask(moveType);
        int myTeam = teamIds[s];
        bool iAmStuck = stuckSec > 1.5f;
        float tangPeak = 0f;
        float tangCrossBias = 0f;
        int sameDirBlocker = 0;
        bool hitSolidBuilding = false;
        bool realmPassThrough = Actors.Catalog != null && Actors.UnitProfiles[s].Enabled != 0;

        for (int ci = 0; ci < nCells && totalChecked < totalBudget; ci++)
        {
            int cellsLeft = nCells - ci;
            int cellQuota = hasDrive
                ? Math.Max(4, (totalBudget - totalChecked + cellsLeft - 1) / cellsLeft)
                : (totalBudget - totalChecked);

            int cellIdx = planeBase + candCy[ci] * gridW + candCx[ci];
            spatialGrid.GetCellRangeFast(cellIdx, out int rangeStart, out int rangeEnd);
            int limit = rangeStart + cellQuota < rangeEnd ? rangeStart + cellQuota : rangeEnd;

            for (int k = rangeStart; k < limit; k++)
            {
                int other = gridSorted[k];
                if (other == s) continue;

                totalChecked++;
                float dx = px - prevX[other];
                float dy = py - prevY[other];
                float dSq = dx * dx + dy * dy;
                if (dSq >= quickRejectSq) continue;

                MovementType otherMove = moveTypes[other];
                bool otherIsBld = otherMove == MovementType.Building;
                if (otherIsBld && other == myTarget) continue;

                float otherSoft = hasSoftOverride ? softRadArr[other] : 0f;
                if (!isAir && (myDomainMask & (1u << (int)otherMove)) == 0 && mySoft <= 0f && otherSoft <= 0f)
                    continue;

                float otherEffRad = otherSoft > radius[other] ? otherSoft : radius[other];
                if (otherIsBld && radius[other] >= 15f)
                {
                    float visBldRad = radius[other] * 1.42f;
                    if (visBldRad > otherEffRad) otherEffRad = visBldRad;
                }
                float minDist = myEffRad + otherEffRad;
                float minDistSq = minDist * minDist;
                float avoidDist = minDist + lookPad;
                bool sameTeam = teamIds[other] == myTeam;
                bool useCamOval = !isAir && !otherIsBld && rad <= 16f && radius[other] <= 16f && (idleCrowd || !sameTeam);
                float ovalRx = useCamOval ? MathF.Max(minDist, 22f) : minDist;
                float ovalRy = useCamOval ? MathF.Max(minDist * 0.90f, 17f) : minDist;
                float maxRejectR = ovalRx + lookPad;
                if (dSq >= maxRejectR * maxRejectR) continue;

                if (dSq > 0.0001f)
                {
                    float ovalE2 = useCamOval ? ((dx * dx) / (ovalRx * ovalRx) + (dy * dy) / (ovalRy * ovalRy)) : (dSq / minDistSq);
                    bool insideCore = ovalE2 < 1f;
                    if (!insideCore && !idleCrowd)
                    {
                        if (!hasDrive || dSq >= avoidDist * avoidDist) continue;
                        float negDot = -(dx * steerX + dy * steerY);
                        if (negDot <= 0f || negDot * negDot <= 0.0025f * dSq) continue;
                    }

                    float d = MathF.Sqrt(dSq);
                    float nx = dx / d, ny = dy / d;
                    float ovx = otherIsBld ? 0f : velX[other];
                    float ovy = otherIsBld ? 0f : velY[other];
                    bool otherMoving = !otherIsBld && orders[other] != OrderType.None && (ovx * ovx + ovy * ovy) > 9f;

                    if (insideCore)
                    {
                        float ratio = useCamOval ? Math.Clamp(1f - MathF.Sqrt(ovalE2), 0.04f, 1f) : ((minDist - d) / minDist);
                        bool hardCore = otherIsBld || !hasDrive || !realmPassThrough;
                        if (otherIsBld) hitSolidBuilding = true;
                        if (hardCore && ratio > 0.35f) deepOverlap = true;
                        float strength = otherIsBld
                            ? 290f
                            : (!hasDrive || !realmPassThrough
                                ? (ratio > 0.35f ? 260f : 120f)
                                : (stuckSec > 0.12f || otherMoving ? 0f : ratio * 22f));
                        float pushWeight = 1f;
                        byte myRoW = Store.RightOfWayPriority[s], otherRoW = Store.RightOfWayPriority[other];
                        if (!otherIsBld && myRoW != otherRoW)
                            pushWeight = myRoW > otherRoW ? 0f : 3.2f;
                        else if (!otherIsBld && sameTeam)
                            pushWeight = (hasDrive && !otherMoving) ? (iAmStuck ? 0.25f : 0.45f) : ((!hasDrive && otherMoving) ? 2.4f : 1f);
                        sepX += nx * ratio * strength * pushWeight;
                        sepY += ny * ratio * strength * pushWeight;

                        // Camera-angle horizontal stagger so idle soldiers don't line up straight behind each other
                        if (useCamOval && idleCrowd && MathF.Abs(dx) < 5.0f)
                        {
                            float staggerDir = ((s ^ other) & 1) == 0 ? 1f : -1f;
                            sepX += staggerDir * ratio * 48f;
                        }

                        if (!hasDrive && !otherIsBld && sameTeam && otherMoving)
                        {
                            float oSpd = MathF.Sqrt(ovx * ovx + ovy * ovy);
                            float ux = ovx / oSpd, uy = ovy / oSpd;
                            float lat = ux * ny - uy * nx;
                            float latSign = lat >= 0f ? 1f : -1f;
                            sepX += (-uy * latSign) * ratio * 110f;
                            sepY += (ux * latSign) * ratio * 110f;
                        }
                    }
                    else if (idleCrowd && !otherIsBld && dSq < avoidDist * avoidDist)
                    {
                        float softRatio = (avoidDist - d) / MathF.Max(1f, lookPad);
                        sepX += nx * softRatio * 24f;
                        sepY += ny * softRatio * 24f;
                    }

                    if (hasDrive)
                    {
                        float pdx = (px + steerX * 14f) - (prevX[other] + ovx * 0.20f);
                        float pdy = (py + steerY * 14f) - (prevY[other] + ovy * 0.20f);
                        float predSq = pdx * pdx + pdy * pdy;
                        float ahead = -nx * steerX - ny * steerY;
                        if ((otherIsBld || !realmPassThrough || stuckSec <= 0.12f) && (ahead > 0.02f || (!otherIsBld && predSq < minDistSq * 1.15f)))
                        {
                            float dEff = predSq < dSq ? MathF.Sqrt(MathF.Max(0.01f, predSq)) : d;
                            float latRatio = dEff < minDist ? 1.0f : Math.Clamp((avoidDist - dEff) / Math.Max(1f, lookPad), 0f, 1f) * 0.72f;
                            float w = latRatio * Math.Max(0.35f, ahead) * (otherIsBld ? 1.35f : 1f);
                            if (w > tangPeak) tangPeak = w;
                            float cross = steerX * (-ny) - steerY * (-nx);
                            tangCrossBias += cross * w;
                            if (otherMoving && (ovx * steerX + ovy * steerY) > 0f)
                            {
                                int cmp = Actors.Catalog != null
                                    ? (prevX[s] != prevX[other] ? prevX[s].CompareTo(prevX[other]) : prevY[s].CompareTo(prevY[other]))
                                    : (s < other ? -1 : 1);
                                sameDirBlocker += (cmp < 0 ? 1 : -1);
                            }
                        }
                    }
                }
                else if (dSq < minDistSq)
                {
                    if (otherIsBld) hitSolidBuilding = true;
                    if (!hasDrive || otherIsBld || !realmPassThrough)
                    {
                        deepOverlap = true;
                        int spokeSeed = Actors.Catalog != null
                            ? (teamIds[s] * 31 + Actors.UnitProfiles[s].ClassId * 7 + Actors.UnitProfiles[s].Level * 3)
                            : s;
                        float spoke = spokeSeed * GoldenAngle;
                        sepX += MathF.Cos(spoke) * 24f;
                        sepY += MathF.Sin(spoke) * 24f;
                    }
                }
            }
        }

        if (hasDrive && tangPeak > 0.01f)
        {
            float side = flankPref != 0
                ? flankPref
                : (MathF.Abs(tangCrossBias) > 0.12f ? (tangCrossBias > 0f ? -1f : 1f) : (sameDirBlocker < 0 ? -1f : 1f));
            float tang = Math.Min(1.25f, tangPeak) * MathF.Max(spd * 0.95f, 45f);
            sepX += (-steerY * side) * tang;
            sepY += (steerX * side) * tang;
        }

        if (hasDrive && !deepOverlap)
        {
            float backDot = sepX * steerX + sepY * steerY;
            float maxBrake = (hitSolidBuilding || !realmPassThrough) ? spd * 0.45f : 0f;
            if (backDot < -maxBrake)
            {
                float trim = -maxBrake - backDot;
                sepX += steerX * trim;
                sepY += steerY * trim;
            }
        }
    }
}
