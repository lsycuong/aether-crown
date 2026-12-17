using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Titans;

namespace AetherCrown.SimCore;

public sealed partial class SimWorld
{
    private void RunMovementChunkFast(
        int start,
        int end,
        int activeCount,
        long tickNumber,
        float dt,
        float worldW,
        float worldH,
        int tileW,
        int tileH,
        float invTileW,
        float invTileH,
        float gridInvCell,
        int gridW,
        int gridH,
        FlowFieldCache? flowCache,
        LocalAStar localAStar)
    {
        int[] active = Store.ActiveIndices;
        float[] prevX = Store.PrevPosX;
        float[] prevY = Store.PrevPosY;
        float[] posX = Store.PosX;
        float[] posY = Store.PosY;
        float[] velX = Store.VelX;
        float[] velY = Store.VelY;
        float[] heading = Store.Heading;
        float[] turnRate = Store.TurnRate;
        float[] maxSpeed = Store.MaxSpeed;
        float[] radius = Store.Radius;
        float[] targetX = Store.TargetX;
        float[] targetY = Store.TargetY;
        float[] stuckTimer = Store.StuckTimer;
        int[] flowIdArr = Store.FlowFieldId;
        MovementType[] moveTypes = Store.MoveType;
        UnitFlags[] flagsArr = Store.Flags;
        OrderType[] orders = Store.Order;
        float[] accelArr = Store.Accel;
        float[] decelArr = Store.Decel;
        float[] turnAccelArr = Store.TurnAccel;
        float[] turnVelArr = Store.TurnVel;
        float[] throttleArr = Store.CurrentThrottle;
        float[] slideDirRadArr = Store.MoveSlidingDirRad;
        float[] revPctArr = Store.ReverseSpeedPct;
        float[] softRadArr = Store.SoftCollisionRadius;
        bool hasSoftOverride = Store.HasSoftCollisionOverride;
        float maxUnitRad = Store.MaxUnitRadius > 0f ? Store.MaxUnitRadius : 16f;
        float rwDt = dt * 60f;

        SpatialHashGrid spatialGrid = SpatialGrid;
        int[] gridSorted = spatialGrid.SortedSlotsArray;
        int gridCellsPerPlane = spatialGrid.CellsPerPlane;
        int[] teamIds = Store.TeamId;
        int[] targetSlots = Store.TargetSlot;
        float[] detourTimerArr = Store.DetourTimer;
        float[] flankTimerArr = Store.FlankTimer;
        sbyte[] flankSideArr = Store.FlankSide;
        int lastFfId = -1; FlowField? lastFf = null;

        bool stasis = Dungeons.IsOverworldStasisActive;
        byte[] arenaIds = Store.ArenaId;
        ActorProfileData[] actorProfiles = Actors.UnitProfiles;

        for (int i = start; i < end; i++)
        {
            int s = active[i];
            if (actorProfiles[s].Enabled != 0)
                continue;
            byte unitArena = arenaIds[s];
            if (stasis && unitArena == 0)
                continue;
            UnitFlags flags = flagsArr[s];
            if ((flags & (UnitFlags.Building | UnitFlags.CarriedInTransport | UnitFlags.AttachedToParent)) != 0)
                continue;

            float px = prevX[s];
            float py = prevY[s];
            float rad = radius[s];
            MovementType moveType = moveTypes[s];
            bool isAir = (flags & UnitFlags.Air) != 0;
            bool isSliding = (flags & UnitFlags.MoveSlidingMode) != 0;
            bool ignoreBody = (flags & UnitFlags.MoveIgnoringBody) != 0;

            float spd = maxSpeed[s];
            byte defTier = (byte)(Store.BuffTierPacked[s] & 0xF);
            if (defTier > 0 || Store.VeterancyRank[s] >= 3)
            {
                float spdBonus = (defTier / 15f) * 0.22f + (Store.VeterancyRank[s] >= 3 ? 0.08f : 0f);
                spd *= 1f + MathF.Min(0.30f, spdBonus);
            }
            if ((Store.StatusMask[s] & (byte)UnitStatusFlags.Chill) != 0)
                spd *= 0.70f;
            if (isAir && !TitanAndRailSystem.IsTitanUnit(Store, s))
                spd *= Naval.GetJetstreamSpeedMultiplier(px, py, heading[s], isTitanSky: false);
            OrderType ord = orders[s];
            PathLayerGrid? gLayer = (unitArena == 0 && !isAir && moveType != MovementType.None)
                ? Pathing.GetLayer(moveType == MovementType.Air ? MovementType.Land : moveType)
                : null;
            int curTx = gLayer != null ? Math.Clamp((int)(px * invTileW), 0, gLayer.Width - 1) : 0;
            int curTy = gLayer != null ? Math.Clamp((int)(py * invTileH), 0, gLayer.Height - 1) : 0;
            if (!isAir && CurrentMap != null)
            {
                var curSeason = Ecology.Season.CurrentSeason;
                TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(CurrentMap.GetDynamicFlags(curTx, curTy));
                if (surf == TileSurfaceState.Crater && (Store.ArmorAndDmgClass[s] >> 4) == (byte)ArmorClass.Heavy)
                    spd *= 0.80f;
                else if (surf == TileSurfaceState.Flooded &&
                    (CurrentMap.HasRuntimeTerrainEdits || curSeason == AetherCrown.SimCore.Colony.SeasonKind.Summer) &&
                    (CurrentMap.TerrainGrid[curTy * CurrentMap.Width + curTx] & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) == 0)
                {
                    if (moveType == MovementType.Hover) spd *= 1.15f;
                    else if ((Store.ArmorAndDmgClass[s] >> 4) >= (byte)ArmorClass.Heavy) spd *= 0.50f;
                    else if (moveType == MovementType.Land) spd *= 0.70f;
                }
                else if (surf == TileSurfaceState.FissureHazard)
                    spd *= 0.35f;

                // 4-Season movement modifiers (CATALOG_SEASONS §1.2)
                if (curSeason == AetherCrown.SimCore.Colony.SeasonKind.Summer && moveType == MovementType.Water) spd *= 1.05f;
                else if (curSeason == AetherCrown.SimCore.Colony.SeasonKind.Winter)
                {
                    if ((Store.ArmorAndDmgClass[s] >> 4) >= (byte)ArmorClass.Heavy && moveType == MovementType.Land) spd *= 0.85f;
                    else if (moveType == MovementType.Land) spd *= 0.90f;
                    else if (moveType == MovementType.Hover) spd *= 1.10f;
                }
            }

            bool wantsMove;
            bool hasDrive = false;
            float steerX = 0f, steerY = 0f, driveDistSq = 0f;
            bool hasAimOverride = false;
            float aimOverrideAng = 0f;
            bool isBuildOrder = false;
            float arriveRadiusSq;

            if (ord == OrderType.Move)
            {
                wantsMove = true;
                float rArr = MathF.Max(22f, rad * 2.2f);
                arriveRadiusSq = rArr * rArr;
            }
            else if (ord == OrderType.None && targetSlots[s] < 0)
            {
                wantsMove = false;
                arriveRadiusSq = 0f;
            }
            else
            {
                wantsMove = ResolveNonMoveOrder(
                    s, ord, px, py, rad, isAir, moveType, tileW,
                    ref flags,
                    out isBuildOrder, out arriveRadiusSq,
                    out bool hasChase, out float chaseDx, out float chaseDy, out float chaseDistSq,
                    out hasAimOverride, out aimOverrideAng);
                if (hasChase)
                {
                    if (gLayer != null)
                    {
                        hasDrive = TryResolveChaseSteer(
                            s, px, py, dt, gLayer, curTx, curTy, activeCount, tickNumber, (flags & UnitFlags.Selected) != 0,
                            tileW, tileH, invTileW, invTileH, gridInvCell, gridW, gridH, spatialGrid,
                            localAStar, stuckTimer[s], chaseDx, chaseDy, chaseDistSq,
                            out steerX, out steerY);
                    }
                    else
                    {
                        float invD = 1f / MathF.Sqrt(chaseDistSq);
                        steerX = chaseDx * invD;
                        steerY = chaseDy * invD;
                        hasDrive = true;
                    }
                    if (hasDrive) driveDistSq = chaseDistSq;
                }
            }

            if (wantsMove)
            {
                float txWorld = targetX[s], tyWorld = targetY[s];
                float toTargetX = txWorld - px, toTargetY = tyWorld - py;
                float distSq = toTargetX * toTargetX + toTargetY * toTargetY;

                bool crowdedArrived = !isBuildOrder && (ord == OrderType.Move || ord == OrderType.AttackMove) &&
                                      distSq <= 95f * 95f && stuckTimer[s] >= 2.2f;
                if (distSq <= arriveRadiusSq || crowdedArrived)
                {
                    HandleArrivalTransition(s, ord, isBuildOrder, isAir, moveType, flags, txWorld, tyWorld);
                    wantsMove = false;
                    stuckTimer[s] = 0f;
                    detourTimerArr[s] = 0f;
                }
                else
                {
                    bool hasSteer = false;
                    if (gLayer != null)
                    {
                        hasSteer = ResolveGroundSteer(
                            s, px, py, dt, gLayer, curTx, curTy, txWorld, tyWorld, toTargetX, toTargetY, distSq,
                            activeCount, tickNumber, (flags & UnitFlags.Selected) != 0,
                            worldW, worldH, tileW, tileH, invTileW, invTileH,
                            gridInvCell, gridW, gridH, spatialGrid, stuckTimer[s],
                            flowCache, localAStar, flowIdArr, detourTimerArr, flankTimerArr, ref lastFfId, ref lastFf,
                            out steerX, out steerY);
                    }

                    if (!hasSteer)
                    {
                        float invD = 1f / MathF.Sqrt(distSq);
                        steerX = toTargetX * invD;
                        steerY = toTargetY * invD;
                    }

                    if (gLayer != null && gLayer.Clearance.Length > 0 && (steerX != 0f || steerY != 0f) && gLayer.Clearance[curTy * gLayer.Width + curTx] < 2)
                    {
                        ApplyBuildingWallClearanceBias(gLayer, curTx, curTy, px, py, tileW, tileH, rad, ref steerX, ref steerY);
                    }

                    if (steerX != 0f || steerY != 0f)
                    {
                        driveDistSq = distSq;
                        hasDrive = true;
                    }
                }
            }

            float desiredVx = 0f, desiredVy = 0f;
            float curT = throttleArr[s];
            float curVelX = isSliding ? velX[s] : 0f;
            float curVelY = isSliding ? velY[s] : 0f;
            bool activeInertia = MathF.Abs(curT) > 0.0005f || (isSliding && (curVelX * curVelX + curVelY * curVelY) > 0.25f);

            if (hasDrive || activeInertia || hasAimOverride)
            {
                float accelRaw = accelArr[s] * (1f / 3600f);
                if (accelRaw <= 0f) accelRaw = 0.06f;
                float maxTurn = turnRate[s];
                float targetThrottle = 0f;
                bool dirMatchesSteer = false;
                float moveAng = heading[s];

                if (hasDrive)
                {
                    ActorMotionSystem.NormalizeDirectionDelta(steerX, steerY, out steerX, out steerY);
                    float targetAng = MathF.Atan2(steerY, steerX);
                    float rawDiff = WrapAngleFast(targetAng - moveAng);
                    bool isReversing = false;
                    float revPct = 0f;

                    if (!ignoreBody && MathF.Abs(rawDiff) > 1.658f)
                    {
                        revPct = revPctArr[s];
                        if (revPct > 0.01f)
                        {
                            float maxRevDistSq = revPct > 0.95f ? 1e12f : (revPct > 0.70f ? 40000f : 10000f);
                            float revThresh = (flags & UnitFlags.Reversing) != 0 ? 1.65806279f : 1.74532925f;
                            if (driveDistSq < maxRevDistSq && MathF.Abs(rawDiff) > revThresh)
                            {
                                isReversing = true;
                                targetAng = WrapAngleFast(targetAng + MathF.PI);
                            }
                        }
                    }

                    if (isReversing != ((flags & UnitFlags.Reversing) != 0))
                        flagsArr[s] = isReversing ? (flags | UnitFlags.Reversing) : (flags & ~UnitFlags.Reversing);

                    float newHeading = StepHeadingWithAccel(moveAng, ref turnVelArr[s], targetAng, maxTurn, turnAccelArr[s], dt);
                    heading[s] = newHeading;
                    float postDiff = MathF.Abs(WrapAngleFast(targetAng - newHeading));

                    if (ignoreBody)
                    {
                        targetThrottle = 1.0f;
                        dirMatchesSteer = !isReversing;
                        moveAng = targetAng;
                    }
                    else
                    {
                        float maxAngleRad;
                        if ((flags & UnitFlags.HasCustomSlidingDir) != 0)
                            maxAngleRad = slideDirRadArr[s];
                        else if (postDiff <= 0.2967f && spd <= 300f)
                            maxAngleRad = 0.3491f;
                        else
                        {
                            float deg = driveDistSq > 3600f ? 89f : (driveDistSq > 361f ? 46f : 20f);
                            float turnDegPerTick = maxTurn * (180f / MathF.PI) / 60f;
                            if (turnDegPerTick < 1.4f)
                                deg = driveDistSq > 6400f ? deg * 0.5f : 17f;
                            if (spd > 300f && MathF.Abs(curT) < 0.01f)
                                deg = 1f;
                            if (turnDegPerTick < 1.1f)
                                deg *= 0.7f;
                            if (curT > 0.4f && driveDistSq > 16900f)
                                deg = 180f;
                            maxAngleRad = deg * (MathF.PI / 180f);
                        }

                        if (driveDistSq < 16f || postDiff <= maxAngleRad)
                        {
                            targetThrottle = isReversing ? -revPct : 1.0f;
                            if (!isReversing && ord == OrderType.Move && driveDistSq < 900f)
                                targetThrottle = driveDistSq < 225f ? 0.55f : 0.85f;
                        }

                        moveAng = newHeading;
                        dirMatchesSteer = !isReversing && postDiff < 0.002f;
                    }
                }
                else
                {
                    if ((flags & UnitFlags.Reversing) != 0)
                        flagsArr[s] = flags & ~UnitFlags.Reversing;
                    if (hasAimOverride)
                        moveAng = heading[s] = StepHeadingWithAccel(moveAng, ref turnVelArr[s], aimOverrideAng, maxTurn, turnAccelArr[s], dt);
                    else
                        turnVelArr[s] = 0f;
                }

                if (isSliding)
                {
                    float decelRaw = decelArr[s] * (1f / 3600f);
                    if (decelRaw <= 0f) decelRaw = 0.14f;
                    throttleArr[s] = targetThrottle;
                    float desVx = 0f, desVy = 0f, stepMag;
                    if (targetThrottle != 0f)
                    {
                        float driveSpd = spd * targetThrottle;
                        if (dirMatchesSteer) { desVx = steerX * driveSpd; desVy = steerY * driveSpd; }
                        else { desVx = MathF.Cos(moveAng) * driveSpd; desVy = MathF.Sin(moveAng) * driveSpd; }
                        stepMag = accelRaw * 1.41f * 3600f * dt;
                    }
                    else
                    {
                        stepMag = decelRaw * 1.41f * 3600f * dt;
                    }

                    float curSpdSq = curVelX * curVelX + curVelY * curVelY;
                    if (curSpdSq > spd * spd)
                    {
                        float drag = MathF.Max(0.1f, 1f - 0.05f * rwDt);
                        curVelX *= drag;
                        curVelY *= drag;
                    }

                    float dvx = desVx - curVelX, dvy = desVy - curVelY;
                    float dMagSq = dvx * dvx + dvy * dvy;
                    if (dMagSq <= stepMag * stepMag) { desiredVx = desVx; desiredVy = desVy; }
                    else
                    {
                        float inv = stepMag / MathF.Sqrt(dMagSq);
                        desiredVx = curVelX + dvx * inv;
                        desiredVy = curVelY + dvy * inv;
                    }
                }
                else
                {
                    if (curT < targetThrottle)
                        curT = MathF.Min(targetThrottle, curT + accelRaw * rwDt);
                    else if (curT > targetThrottle)
                    {
                        float decelRaw = decelArr[s] * (1f / 3600f);
                        if (decelRaw <= 0f) decelRaw = 0.14f;
                        curT = MathF.Max(targetThrottle, curT - decelRaw * rwDt);
                    }
                    throttleArr[s] = curT;

                    if (MathF.Abs(curT) > 0.0005f)
                    {
                        float driveSpd = spd * curT;
                        if (dirMatchesSteer) { desiredVx = steerX * driveSpd; desiredVy = steerY * driveSpd; }
                        else { desiredVx = MathF.Cos(moveAng) * driveSpd; desiredVy = MathF.Sin(moveAng) * driveSpd; }
                    }
                }
            }
            else
            {
                throttleArr[s] = 0f;
                turnVelArr[s] = 0f;
            }

            bool idleCrowd = false;
            int cellX = 0, cellY = 0, planeBase = 0;
            if (!hasDrive)
            {
                planeBase = (isAir ? SpatialHashGrid.PlaneAir : SpatialHashGrid.PlaneGround) * gridCellsPerPlane;
                cellX = Math.Clamp((int)(px * gridInvCell), 0, gridW - 1);
                cellY = Math.Clamp((int)(py * gridInvCell), 0, gridH - 1);
                int curCellIdx = planeBase + cellY * gridW + cellX;
                int curCellCount = spatialGrid.GetCellCountFast(curCellIdx);
                idleCrowd = ord == OrderType.None && targetSlots[s] < 0 && curCellCount >= (activeCount <= 1024 ? 2 : 4);
            }
            sbyte flankPref = hasDrive && flankTimerArr[s] > 0f ? flankSideArr[s] : (sbyte)0;

            ComputeUnitSeparation(
                s, px, py, rad, spd, isAir, hasDrive, moveType, idleCrowd, flankPref, targetSlots[s],
                steerX, steerY, stuckTimer[s],
                gridInvCell, gridW, gridH, gridCellsPerPlane, spatialGrid, gridSorted,
                prevX, prevY, velX, velY, radius, moveTypes, orders, teamIds,
                softRadArr, hasSoftOverride, maxUnitRad,
                out float sepX, out float sepY, out bool deepOverlap);

            long dispPhase = (Actors.Catalog != null ? ((int)px ^ (int)py) : s) + tickNumber;
            if (!hasDrive && (dispPhase & (activeCount > 4096 ? 7 : 1)) == 0)
            {
                ComputeIdleDispersal(
                    s, px, py, rad, isAir, moveType, ord, targetSlots[s],
                    cellX, cellY, gridW, gridH, planeBase, spatialGrid, ref sepX, ref sepY);
            }

            float totalVx = desiredVx + sepX;
            float totalVy = desiredVy + sepY;
            float spdLimit = hasDrive ? MathF.Max(spd * 1.15f, 40f) : (deepOverlap ? MathF.Max(spd * 2.4f, 160f) : MathF.Max(spd * 0.9f, 55f));
            float totalMagSq = totalVx * totalVx + totalVy * totalVy;
            if (totalMagSq > spdLimit * spdLimit)
            {
                float scale = spdLimit / MathF.Sqrt(totalMagSq);
                totalVx *= scale;
                totalVy *= scale;
            }

            float storedVx = isSliding ? desiredVx : totalVx;
            float storedVy = isSliding ? desiredVy : totalVy;

            if (totalMagSq < 0.0001f)
            {
                velX[s] = isSliding ? desiredVx : 0f;
                velY[s] = isSliding ? desiredVy : 0f;
                if (Store.StationaryTicks[s] < 300) Store.StationaryTicks[s]++;
                continue;
            }
            Store.StationaryTicks[s] = 0;

            IntegrateUnitMovementStep(
                s, unitArena, activeCount, px, py, rad, totalVx, totalVy, storedVx, storedVy,
                dt, worldW, worldH, tileW, tileH, invTileW, invTileH, curTx, curTy, gLayer,
                wantsMove, hasDrive, spd, steerX, steerY,
                posX, posY, velX, velY, stuckTimer, throttleArr);
        }
    }
}
