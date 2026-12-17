using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Titans;

namespace AetherCrown.SimCore.Actors;

public static partial class ActorMotionSystem
{
    public const int ParallelChunkSize = 512;

    private static readonly Action<ActorMotionStore, int> s_dispatchChunkDelegate = DispatchActorUnitChunk;

    /// <summary>
    /// Standalone 0-alloc parallel entry point (snapshots unit positions, rebuilds spatial hash grid,
    /// steps all units with <see cref="ActorProfileData.IsEnabled"/>, and drains flow requests).
    /// </summary>
    public static void StepUnits(SimWorld world, float dt)
    {
        if (world.CurrentMap == null || dt <= 0f) return;
        if (world.Store.ActiveCount == 0) return;

        world.Store.SnapshotPositions();
        world.SpatialGrid.Build(world.Store);
        StepUnitsPostSnapshot(world, dt, useFlowCache: false);
    }

    internal static void StepUnitsPostSnapshot(SimWorld world, float dt, bool useFlowCache = true)
    {
        if (world.CurrentMap == null || dt <= 0f) return;
        int activeCount = world.Store.ActiveCount;
        if (activeCount == 0) return;

        float worldW = world.CurrentMap.WorldWidth;
        float worldH = world.CurrentMap.WorldHeight;
        int tileW = world.CurrentMap.TileWidth;
        int tileH = world.CurrentMap.TileHeight;
        float invTileW = 1f / tileW;
        float invTileH = 1f / tileH;
        float gridInvCell = 1f / SpatialHashGrid.CellSize;
        int gridW = world.SpatialGrid.GridWidth;
        int gridH = world.SpatialGrid.GridHeight;

        FlowFieldCache? flowCache = useFlowCache ? world.Pathing.FlowCache : null;
        LocalAStar localAStar = world.Pathing.LocalAStar;
        long tickNumber = world.TickNumber;

        int numChunks = (activeCount + ParallelChunkSize - 1) / ParallelChunkSize;
        if (numChunks <= 1)
        {
            RunActorUnitChunk(
                world, 0, activeCount, activeCount, tickNumber, dt,
                worldW, worldH, tileW, tileH, invTileW, invTileH,
                gridInvCell, gridW, gridH, flowCache, localAStar);
            return;
        }

        ActorMotionStore store = world.ActorMotions;
        store.SnapshotParallelReadState(world.Store);
        store.StepWorld = world;
        store.StepActiveCount = activeCount;
        store.StepTickNumber = tickNumber;
        store.StepDt = dt;
        store.StepWorldW = worldW;
        store.StepWorldH = worldH;
        store.StepTileW = tileW;
        store.StepTileH = tileH;
        store.StepInvTileW = invTileW;
        store.StepInvTileH = invTileH;
        store.StepGridInvCell = gridInvCell;
        store.StepGridW = gridW;
        store.StepGridH = gridH;
        store.StepFlowCache = flowCache;
        store.StepLocalAStar = localAStar;
        ZeroAllocChunkPool.Dispatch(numChunks, store, s_dispatchChunkDelegate);
    }

    private static void DispatchActorUnitChunk(ActorMotionStore motionStore, int chunkIdx)
    {
        SimWorld? world = motionStore.StepWorld;
        if (world == null) return;
        int start = chunkIdx * ParallelChunkSize;
        int end = Math.Min(motionStore.StepActiveCount, start + ParallelChunkSize);
        RunActorUnitChunk(
            world, start, end, motionStore.StepActiveCount,
            motionStore.StepTickNumber, motionStore.StepDt,
            motionStore.StepWorldW, motionStore.StepWorldH,
            motionStore.StepTileW, motionStore.StepTileH,
            motionStore.StepInvTileW, motionStore.StepInvTileH,
            motionStore.StepGridInvCell, motionStore.StepGridW, motionStore.StepGridH,
            motionStore.StepFlowCache, motionStore.StepLocalAStar!);
    }

    private static void RunActorUnitChunk(
        SimWorld world, int start, int end, int activeCount, long tickNumber, float dt,
        float worldW, float worldH, int tileW, int tileH, float invTileW, float invTileH,
        float gridInvCell, int gridW, int gridH, FlowFieldCache? flowCache, LocalAStar localAStar)
    {
        UnitStore store = world.Store;
        ActorMotionStore motionStore = world.ActorMotions;
        ActorProfileData[] profiles = world.Actors.UnitProfiles;
        ActorMotionState[] motions = motionStore.UnitMotions;
        bool useSnapSep = activeCount > ParallelChunkSize;
        float[] sepVelX = useSnapSep ? motionStore.StepPrevVelX : store.VelX;
        float[] sepVelY = useSnapSep ? motionStore.StepPrevVelY : store.VelY;
        OrderType[] sepOrders = useSnapSep ? motionStore.StepPrevOrders : store.Order;
        RealmMasterCatalog? catalog = world.Actors.Catalog;

        int[] active = store.ActiveIndices;
        float[] prevX = store.PrevPosX;
        float[] prevY = store.PrevPosY;
        float[] posX = store.PosX;
        float[] posY = store.PosY;
        float[] velX = store.VelX;
        float[] velY = store.VelY;
        float[] heading = store.Heading;
        float[] maxSpeed = store.MaxSpeed;
        float[] radius = store.Radius;
        float[] targetX = store.TargetX;
        float[] targetY = store.TargetY;
        float[] stuckTimer = store.StuckTimer;
        int[] flowIdArr = store.FlowFieldId;
        MovementType[] moveTypes = store.MoveType;
        UnitFlags[] flagsArr = store.Flags;
        OrderType[] orders = store.Order;
        float[] throttleArr = store.CurrentThrottle;
        float[] turnVelArr = store.TurnVel;
        float[] softRadArr = store.SoftCollisionRadius;
        bool hasSoftOverride = store.HasSoftCollisionOverride;
        float maxUnitRad = store.MaxUnitRadius > 0f ? store.MaxUnitRadius : 16f;

        SpatialHashGrid spatialGrid = world.SpatialGrid;
        int[] gridSorted = spatialGrid.SortedSlotsArray;
        int gridCellsPerPlane = spatialGrid.CellsPerPlane;
        int[] teamIds = store.TeamId;
        int[] targetSlots = store.TargetSlot;
        float[] detourTimerArr = store.DetourTimer;
        float[] flankTimerArr = store.FlankTimer;
        sbyte[] flankSideArr = store.FlankSide;
        byte[] arenaIds = store.ArenaId;
        bool stasis = world.Dungeons.IsOverworldStasisActive;
        RwTmxMap map = world.CurrentMap!;
        SeasonKind curSeason = world.Ecology.Season.CurrentSeason;

        int lastFfId = -1;
        FlowField? lastFf = null;

        for (int i = start; i < end; i++)
        {
            int s = active[i];
            if (profiles[s].Enabled == 0)
                continue;

            byte unitArena = arenaIds[s];
            if (stasis && unitArena == 0)
                continue;

            UnitFlags flags = flagsArr[s];
            if ((flags & (UnitFlags.Building | UnitFlags.CarriedInTransport | UnitFlags.AttachedToParent)) != 0)
                continue;

            ref ActorProfileData actor = ref profiles[s];
            ref ActorMotionState m = ref motions[s];

            if ((flags & UnitFlags.Dead) != 0)
            {
                Die(ref m);
                velX[s] = 0f;
                velY[s] = 0f;
                continue;
            }

            StepJumpAndHitFlash(ref m, dt);

            float px = prevX[s];
            float py = prevY[s];
            float rad = radius[s];
            MovementType moveType = moveTypes[s];
            bool isAir = (flags & UnitFlags.Air) != 0;
            bool cannotMove = (flags & UnitFlags.CannotMove) != 0 || maxSpeed[s] <= 0.05f || world.IsActorCrowdControlled(s);
            OrderType ord = orders[s];
            bool attackLocked = m.AnimState == (byte)CharacterAnimState.Attack && ord != OrderType.Move && ord != OrderType.LoadCargo;
            PathLayerGrid? gLayer = (unitArena == 0 && !isAir && moveType != MovementType.None)
                ? world.Pathing.GetLayer(moveType == MovementType.Air ? MovementType.Land : moveType)
                : null;
            int curTx = gLayer != null ? Math.Clamp((int)(px * invTileW), 0, gLayer.Width - 1) : 0;
            int curTy = gLayer != null ? Math.Clamp((int)(py * invTileH), 0, gLayer.Height - 1) : 0;

            bool wantsMove = false;
            bool hasDrive = false;
            float steerX = 0f, steerY = 0f;
            float targetDeltaX = 0f, targetDeltaY = 0f;
            bool hasAimOverride = false;
            float aimOverrideAng = 0f;
            bool isBuildOrder = false;
            float arriveRadiusSq = 0f;

            if (!cannotMove)
            {
                if (ord == OrderType.Move)
                {
                    wantsMove = true;
                    float rArr = MathF.Max(16f, rad * 1.8f);
                    arriveRadiusSq = rArr * rArr;
                }
                else if (ord != OrderType.None || targetSlots[s] >= 0)
                {
                    wantsMove = world.ResolveNonMoveOrder(
                        s, ord, px, py, rad, isAir, moveType, tileW,
                        ref flags,
                        out isBuildOrder, out arriveRadiusSq,
                        out bool hasChase, out float chaseDx, out float chaseDy, out float chaseDistSq,
                        out hasAimOverride, out aimOverrideAng);
                    if (hasChase)
                    {
                        targetDeltaX = chaseDx;
                        targetDeltaY = chaseDy;
                        if (gLayer != null)
                        {
                            hasDrive = world.TryResolveChaseSteer(
                                s, px, py, dt, gLayer, curTx, curTy, activeCount, tickNumber, (flags & UnitFlags.Selected) != 0,
                                tileW, tileH, invTileW, invTileH, gridInvCell, gridW, gridH, spatialGrid,
                                localAStar, stuckTimer[s], chaseDx, chaseDy, chaseDistSq,
                                out steerX, out steerY);
                        }
                        else if (chaseDistSq > 0.0001f)
                        {
                            float invD = 1f / MathF.Sqrt(chaseDistSq);
                            steerX = chaseDx * invD;
                            steerY = chaseDy * invD;
                            hasDrive = true;
                        }
                    }
                }

                if (wantsMove)
                {
                    float txWorld = targetX[s];
                    float tyWorld = targetY[s];
                    float toTargetX = txWorld - px;
                    float toTargetY = tyWorld - py;
                    float distSq = toTargetX * toTargetX + toTargetY * toTargetY;

                    bool goalBlocked = catalog != null && !isBuildOrder &&
                                       (ord == OrderType.Move || ord == OrderType.AttackMove) &&
                                       distSq <= 48f * 48f && stuckTimer[s] >= 0.30f &&
                                       IsPointBlockedBySolidObstacle(world, gLayer, txWorld, tyWorld, rad);
                    bool crowdedArrived = goalBlocked || (!isBuildOrder && (ord == OrderType.Move || ord == OrderType.AttackMove) &&
                                          distSq <= 95f * 95f && stuckTimer[s] >= 2.2f);
                    if (distSq <= arriveRadiusSq || crowdedArrived)
                    {
                        world.HandleArrivalTransition(s, ord, isBuildOrder, isAir, moveType, flags, txWorld, tyWorld);
                        stuckTimer[s] = 0f;
                        detourTimerArr[s] = 0f;
                    }
                    else
                    {
                        targetDeltaX = toTargetX;
                        targetDeltaY = toTargetY;
                        bool hasSteer = false;
                        if (gLayer != null)
                        {
                            hasSteer = world.ResolveGroundSteer(
                                s, px, py, dt, gLayer, curTx, curTy, txWorld, tyWorld, toTargetX, toTargetY, distSq,
                                activeCount, tickNumber, (flags & UnitFlags.Selected) != 0,
                                worldW, worldH, tileW, tileH, invTileW, invTileH,
                                gridInvCell, gridW, gridH, spatialGrid, stuckTimer[s],
                                flowCache, localAStar, flowIdArr, detourTimerArr, flankTimerArr, ref lastFfId, ref lastFf,
                                out steerX, out steerY);
                        }

                        if (!hasSteer && distSq > 0.0001f)
                        {
                            float invD = 1f / MathF.Sqrt(distSq);
                            steerX = toTargetX * invD;
                            steerY = toTargetY * invD;
                        }

                        if (gLayer != null && gLayer.Clearance.Length > 0 && (steerX != 0f || steerY != 0f) &&
                            gLayer.Clearance[curTy * gLayer.Width + curTx] < 2)
                        {
                            SimWorld.ApplyBuildingWallClearanceBias(gLayer, curTx, curTy, px, py, tileW, tileH, rad, ref steerX, ref steerY);
                        }

                        if (steerX != 0f || steerY != 0f)
                            hasDrive = true;
                    }
                }
            }

            if ((flags & UnitFlags.Reversing) != 0)
                flagsArr[s] = flags & ~UnitFlags.Reversing;

            float spd = ResolveActorMoveSpeedPxPerSec(
                catalog, in actor, MathF.Abs(targetDeltaX), MathF.Abs(targetDeltaY), out bool isMountedFlying);

            if ((store.StatusMask[s] & (byte)UnitStatusFlags.Chill) != 0)
                spd *= 0.70f;
            if (isAir && !TitanAndRailSystem.IsTitanUnit(store, s))
                spd *= world.Naval.GetJetstreamSpeedMultiplier(px, py, heading[s], isTitanSky: false);

            // Flying mounts ignore shallow water / flooded / crater slowdowns
            if (!isAir && !isMountedFlying)
            {
                TileSurfaceState surf = TileDynamicFlagsHelper.GetSurfaceState(map.GetDynamicFlags(curTx, curTy));
                if (surf == TileSurfaceState.Crater && (store.ArmorAndDmgClass[s] >> 4) == (byte)ArmorClass.Heavy)
                    spd *= 0.80f;
                else if (surf == TileSurfaceState.Flooded)
                    spd *= 0.70f;
                else if (surf == TileSurfaceState.FissureHazard)
                    spd *= 0.35f;

                if (curSeason == SeasonKind.Winter && moveType == MovementType.Land)
                    spd *= 0.90f;
            }

            if (attackLocked || cannotMove)
                hasDrive = false;
            else if (hasDrive)
            {
                NormalizeDirectionDelta(steerX, steerY, out steerX, out steerY);
                bool isTitan = TitanAndRailSystem.IsTitanUnit(store, s);
                if (!isAir && !isTitan && unitArena == 0 && activeCount <= 1024)
                    ApplyColonyAndPropSteeringBias(world, s, gLayer, px, py, rad, spd, dt, ref steerX, ref steerY, flankSideArr, flankTimerArr);
            }

            // Instant 4-way directional snap (zero tank turn-rate delay)
            if (hasDrive)
            {
                m.Direction = DirectionFromDelta(steerX, steerY, m.Direction);
                heading[s] = MathF.Atan2(steerY, steerX);
            }
            else if (hasAimOverride)
            {
                float ax = MathF.Cos(aimOverrideAng);
                float ay = MathF.Sin(aimOverrideAng);
                m.Direction = DirectionFromDelta(ax, ay, m.Direction);
                heading[s] = aimOverrideAng;
            }
            turnVelArr[s] = 0f;
            throttleArr[s] = hasDrive ? 1f : 0f;

            float desiredVx = hasDrive ? steerX * spd : 0f;
            float desiredVy = hasDrive ? steerY * spd : 0f;

            float sepX = 0f, sepY = 0f;
            bool deepOverlap = false;
            if (!cannotMove)
            {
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
                world.ComputeUnitSeparation(
                    s, px, py, rad, spd, isAir, hasDrive, moveType, idleCrowd, flankPref, targetSlots[s],
                    steerX, steerY, stuckTimer[s],
                    gridInvCell, gridW, gridH, gridCellsPerPlane, spatialGrid, gridSorted,
                    prevX, prevY, sepVelX, sepVelY, radius, moveTypes, sepOrders, teamIds,
                    softRadArr, hasSoftOverride, maxUnitRad,
                    out sepX, out sepY, out deepOverlap);

                if (hasDrive && !isAir && unitArena == 0 && activeCount <= 1024 && !TitanAndRailSystem.IsTitanUnit(store, s))
                    ApplyUnitCitizenAvoidance(world, s, px, py, spd, steerX, steerY, ref sepX, ref sepY);

                if (!hasDrive && (((catalog != null ? ((int)px ^ (int)py) : s) + tickNumber) & (activeCount > 4096 ? 7 : 1)) == 0)
                {
                    world.ComputeIdleDispersal(
                        s, px, py, rad, isAir, moveType, ord, targetSlots[s],
                        cellX, cellY, gridW, gridH, planeBase, spatialGrid, ref sepX, ref sepY);
                }
            }

            float totalVx = desiredVx + sepX;
            float totalVy = desiredVy + sepY;
            float spdLimit = hasDrive
                ? (deepOverlap ? MathF.Max(spd * 1.05f, 40f) : spd)
                : (deepOverlap ? MathF.Max(spd * 2.4f, 160f) : MathF.Max(spd * 0.9f, 55f));
            float totalMagSq = totalVx * totalVx + totalVy * totalVy;
            if (totalMagSq > spdLimit * spdLimit)
            {
                float scale = spdLimit / MathF.Sqrt(totalMagSq);
                totalVx *= scale;
                totalVy *= scale;
            }

            bool movedThisTick = false;
            if (totalMagSq < 0.0001f || cannotMove || attackLocked)
            {
                velX[s] = 0f;
                velY[s] = 0f;
                if (store.StationaryTicks[s] < 300) store.StationaryTicks[s]++;
            }
            else
            {
                store.StationaryTicks[s] = 0;

                if (unitArena > 0)
                {
                    bool arenaMoved = StepArenaUnit(world, unitArena, px, py, totalVx, totalVy, dt, out float ax, out float ay);
                    posX[s] = ax; posY[s] = ay;
                    velX[s] = totalVx; velY[s] = totalVy;
                    stuckTimer[s] = 0f;
                    movedThisTick = hasDrive && arenaMoved;
                }
                else
                {
                    float nextX = Math.Clamp(px + totalVx * dt, CollisionHalfWidth, worldW - CollisionHalfWidth);
                    float nextY = Math.Clamp(py + totalVy * dt, CollisionHalfHeight, worldH - CollisionHalfHeight);

                    if (gLayer == null)
                    {
                        posX[s] = nextX; posY[s] = nextY;
                        velX[s] = totalVx; velY[s] = totalVy;
                        stuckTimer[s] = 0f;
                        movedThisTick = hasDrive;
                    }
                    else
                    {
                        float preAvoidX = nextX, preAvoidY = nextY;
                        if (!TitanAndRailSystem.IsTitanUnit(store, s) &&
                            (world.Colony.Settlements.BuildingCount > 0 || (activeCount <= 1024 && world.Props.ActiveCount > 0)))
                            world.ResolveColonyAndPropAvoidance(activeCount, px, py, rad, worldW, worldH, tileW, tileH, ref nextX, ref nextY);
                        bool hitAvoid = nextX != preAvoidX || nextY != preAvoidY;

                        float moveDx = nextX - px;
                        float moveDy = nextY - py;
                        bool slidOk = TrySlideMove(gLayer, px, py, moveDx, moveDy, tileW, tileH, out float slideX, out float slideY);
                        if (!slidOk && hasDrive)
                            slidOk = TryCornerClipNudgeSlide(gLayer, px, py, moveDx, moveDy, tileW, tileH, ref slideX, ref slideY);
                        if (slidOk)
                        {
                            slideX = Math.Clamp(slideX, CollisionHalfWidth, worldW - CollisionHalfWidth);
                            slideY = Math.Clamp(slideY, CollisionHalfHeight, worldH - CollisionHalfHeight);
                            posX[s] = slideX;
                            posY[s] = slideY;
                            velX[s] = totalVx;
                            velY[s] = totalVy;
                            movedThisTick = hasDrive && (slideX != px || slideY != py);
                            if (wantsMove || hasDrive)
                            {
                                float stepDx = slideX - px, stepDy = slideY - py;
                                float movedSq = stepDx * stepDx + stepDy * stepDy;
                                float expectedMin = spd * dt * 0.15f;
                                float fwd = stepDx * steerX + stepDy * steerY;
                                stuckTimer[s] = (movedSq < expectedMin * expectedMin || (hitAvoid && fwd < expectedMin * 0.5f))
                                    ? stuckTimer[s] + dt
                                    : MathF.Max(0f, stuckTimer[s] - dt * 1.5f);
                            }
                        }
                        else if (hasDrive && SimWorld.TryCornerEscapeSlide(
                            gLayer, curTx, curTy, px, py, MathF.Max(spd * dt * 0.75f, 1.5f),
                            steerX, steerY, CollisionHalfWidth, worldW, worldH, tileW, tileH, invTileW, invTileH,
                            out float escX, out float escY, out float escVx, out float escVy, checkFootprint: true))
                        {
                            posX[s] = escX;
                            posY[s] = escY;
                            velX[s] = escVx;
                            velY[s] = escVy;
                            stuckTimer[s] += dt * 0.5f;
                            movedThisTick = true;
                        }
                        else
                        {
                            int ntx = Math.Clamp((int)(nextX * invTileW), 0, gLayer.Width - 1);
                            int nty = Math.Clamp((int)(nextY * invTileH), 0, gLayer.Height - 1);
                            if (gLayer.IsPassable(ntx, nty) && !CanStandAt(gLayer, px, py, tileW, tileH))
                            {
                                // Allow unit spawned slightly overlapping a wall edge to step cleanly onto passable ground
                                posX[s] = nextX; posY[s] = nextY;
                                velX[s] = totalVx; velY[s] = totalVy;
                                movedThisTick = hasDrive;
                            }
                            else
                            {
                                posX[s] = px; posY[s] = py;
                                velX[s] = 0f; velY[s] = 0f;
                                if (wantsMove || hasDrive) stuckTimer[s] += dt;
                            }
                        }
                    }
                }
            }

            bool isMovingAnim = hasDrive && !attackLocked && movedThisTick;
            AdvanceAnimationAndMount(ref m, in actor, catalog, isMovingAnim, dt);
            StepPetFollower(ref m, in actor, catalog, posX[s], posY[s], spd, isMovingAnim, dt);
        }
    }
}
