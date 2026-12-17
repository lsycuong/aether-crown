using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AetherCrown.AI;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Net;

public static partial class AcSaveGame
{
    public static void LoadFromBytes(byte[] bytes, SimWorld world, RwUnitRegistry registry, RwTmxLoader mapLoader, AetherKingdomBrain? brain = null)
    {
        using var ms = new MemoryStream(bytes);
        using var gz = new GZipStream(ms, CompressionMode.Decompress);
        using var br = new BinaryReader(gz, Encoding.UTF8);

        byte[] hdr = br.ReadBytes(4);
        if (hdr.Length < 4 || hdr[0] != Magic[0] || hdr[1] != Magic[1] || hdr[2] != Magic[2] || hdr[3] != Magic[3])
            throw new InvalidDataException("Invalid .acsave magic header");

        int version = br.ReadInt32();
        if (version < 1 || version > FormatVersion)
            throw new InvalidDataException($"Unsupported .acsave version {version}");

        string mapPath = br.ReadString();
        long tick = br.ReadInt64();
        bool fogEnabled = br.ReadBoolean();

        bool hasV15Hdr = version >= 15;
        int v15Seed = hasV15Hdr ? br.ReadInt32() : world.MatchSeed;
        bool v15InstBuild = hasV15Hdr && br.ReadBoolean();
        bool v15Shared = hasV15Hdr && br.ReadBoolean();
        double v15IncomeMult = hasV15Hdr ? br.ReadDouble() : world.IncomeMultiplier;
        int v15WeatherOv = hasV15Hdr ? br.ReadInt32() : -1;
        if (hasV15Hdr)
            world.MatchSeed = v15Seed;

        bool isProc = mapPath.StartsWith("proc://", StringComparison.OrdinalIgnoreCase);
        string normMapPath = isProc ? mapPath : mapLoader.NormalizePath(mapPath);
        bool canReuseMap = world.CurrentMap != null &&
            !world.CurrentMap.HasRuntimeTerrainEdits &&
            string.Equals(world.CurrentMap.FilePath, normMapPath, StringComparison.OrdinalIgnoreCase);
        RwTmxMap map = canReuseMap
            ? world.CurrentMap!
            : (isProc ? LoadProceduralFromUri(mapPath, world.Actors.Catalog) : mapLoader.Load(mapPath));
        world.Initialize(map, registry, startingCredits: 0, fogEnabled: fogEnabled);
        world.SetTickNumber(tick);
        if (hasV15Hdr)
        {
            world.InstantBuildEnabled = v15InstBuild;
            world.SharedControl = v15Shared;
            world.IncomeMultiplier = v15IncomeMult;
            world.WeatherOverrideTypeId = v15WeatherOv;
        }

        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            TeamState ts = world.Economy.GetTeam(t);
            ts.Alliance = br.ReadInt32();
            ts.Credits = br.ReadDouble();
            ts.Defeated = br.ReadBoolean();
        }

        int count = br.ReadInt32();
        var spawnedHandles = new UnitHandle[count];
        var oldKeysToNewKeys = new Dictionary<ulong, ulong>(count);
        var deferredTargetIdx = new int[count];
        var deferredAttParentIdx = new int[count];
        var deferredAttackerIdx = new int[count];
        var deferredMeleeRingIdx = new int[count];
        var deferredBurnAttackerIdx = new int[count];
        var deferredFfGoalX = new short[count];
        var deferredFfGoalY = new short[count];
        Array.Fill(deferredTargetIdx, -1);
        Array.Fill(deferredAttParentIdx, -1);
        Array.Fill(deferredAttackerIdx, -1);
        Array.Fill(deferredMeleeRingIdx, -1);
        Array.Fill(deferredBurnAttackerIdx, -1);
        Array.Fill(deferredFfGoalX, (short)-1);
        Array.Fill(deferredFfGoalY, (short)-1);
        Span<int> oneSlot = stackalloc int[1];

        world.Pathing.BeginBulkBuildingUpdate();
        try
        {
            for (int i = 0; i < count; i++)
            {
                ushort typeId = br.ReadUInt16();
                int teamId = br.ReadInt32();
                float px = br.ReadSingle();
                float py = br.ReadSingle();
                float heading = br.ReadSingle();
                var move = (MovementType)br.ReadByte();
                var flags = (UnitFlags)br.ReadUInt32();
                var order = (OrderType)br.ReadByte();
                float tx = br.ReadSingle();
                float ty = br.ReadSingle();
                float hp = br.ReadSingle();
                float shield = br.ReadSingle();
                float energy = br.ReadSingle();
                int ammo = br.ReadInt32();
                float buildProg = br.ReadSingle();

                float turretHead = version >= 2 ? br.ReadSingle() : heading;
                float atkCd = version >= 2 ? br.ReadSingle() : 0f;
                ushort upgType = version >= 2 ? br.ReadUInt16() : (ushort)0;
                float upgProg = version >= 2 ? br.ReadSingle() : 0f;

                RwUnitDef? def = registry.GetUnitById(typeId);
                UnitHandle h = version >= 3
                    ? world.Economy.SpawnSlotForRestore(world, def, px, py, teamId, move, typeId)
                    : (def != null
                        ? world.Economy.SpawnFromDef(world, def, px, py, teamId, builtInstant: buildProg >= 1f)
                        : world.Store.Spawn(px, py, teamId, move, typeId: typeId));

                spawnedHandles[i] = h;

                if (version >= 3)
                {
                    uint oldGen = br.ReadUInt32();
                    float prevX = br.ReadSingle(), prevY = br.ReadSingle();
                    float vx = br.ReadSingle(), vy = br.ReadSingle();
                    float tgtHdg = br.ReadSingle();
                    float turnR = br.ReadSingle(), maxSpd = br.ReadSingle(), acc = br.ReadSingle(), dec = br.ReadSingle();
                    float turnAcc = br.ReadSingle(), turnVel = br.ReadSingle(), throttle = br.ReadSingle();
                    float slideDir = br.ReadSingle(), revPct = br.ReadSingle(), softRad = br.ReadSingle();
                    float rad = br.ReadSingle(), mass = br.ReadSingle(), height = br.ReadSingle();
                    float tgtDepth = br.ReadSingle(), diveSpd = br.ReadSingle();
                    float patX = br.ReadSingle(), patY = br.ReadSingle();
                    float wpX = br.ReadSingle(), wpY = br.ReadSingle();
                    int ffId = br.ReadInt32(), sqId = br.ReadInt32();
                    float stuck = br.ReadSingle();
                    float maxHp = br.ReadSingle(), maxSh = br.ReadSingle();
                    byte colMode = br.ReadByte();
                    int tgtIdx = br.ReadInt32();
                    int cargoIdx = br.ReadInt32();
                    int maxAmmo = br.ReadInt32();
                    float maxEn = br.ReadSingle(), incTimer = br.ReadSingle();
                    float sightR = br.ReadSingle(), atkR = br.ReadSingle(), timeAlive = br.ReadSingle();
                    uint customFlags = br.ReadUInt32();
                    int apIdx = br.ReadInt32();
                    float shHit = br.ReadSingle();
                    long lastDamTick = br.ReadInt64();
                    int lastAtkIdx = br.ReadInt32();
                    byte arenaId = version >= 9 ? br.ReadByte() : (byte)0;
                    ushort arenaSub = version >= 9 ? br.ReadUInt16() : (ushort)0;

                    if (h.IsValid)
                    {
                        int s = h.Index;
                        oldKeysToNewKeys[((ulong)oldGen << 32) | (uint)i] = ((ulong)h.Generation << 32) | (uint)s;
                        oldKeysToNewKeys[((ulong)oldGen << 32) | (uint)s] = ((ulong)h.Generation << 32) | (uint)s;

                        UnitStore st = world.Store;
                        st.PrevPosX[s] = prevX; st.PrevPosY[s] = prevY;
                        st.VelX[s] = vx; st.VelY[s] = vy;
                        st.TargetHeading[s] = tgtHdg;
                        st.TurnRate[s] = turnR; st.MaxSpeed[s] = maxSpd; st.Accel[s] = acc; st.Decel[s] = dec;
                        st.TurnAccel[s] = turnAcc; st.TurnVel[s] = turnVel; st.CurrentThrottle[s] = throttle;
                        st.MoveSlidingDirRad[s] = slideDir; st.ReverseSpeedPct[s] = revPct; st.SoftCollisionRadius[s] = softRad;
                        if (softRad > 0f) { st.HasSoftCollisionOverride = true; if (softRad > st.MaxUnitRadius) st.MaxUnitRadius = softRad; }
                        st.Radius[s] = rad; st.Mass[s] = mass; st.Height[s] = height;
                        if (rad > st.MaxUnitRadius) st.MaxUnitRadius = rad;
                        st.TargetDepthHeight[s] = tgtDepth; st.DiveSpeed[s] = diveSpd;
                        st.PatrolStartX[s] = patX; st.PatrolStartY[s] = patY;
                        st.WaypointX[s] = wpX; st.WaypointY[s] = wpY;
                        st.FlowFieldId[s] = ffId; st.SquadId[s] = sqId; st.StuckTimer[s] = stuck;
                        st.MaxHp[s] = maxHp; st.MaxShield[s] = maxSh; st.ColorMode[s] = colMode;
                        st.MaxAmmo[s] = maxAmmo; st.MaxEnergy[s] = maxEn; st.IncomeTimer[s] = incTimer;
                        st.SightRange[s] = sightR; st.AttackRange[s] = atkR; st.TimeAlive[s] = timeAlive;
                        st.CustomFlags[s] = customFlags;
                        st.ShieldHitTimer[s] = shHit; st.LastDamagedTick[s] = lastDamTick;
                        st.ArenaId[s] = arenaId; st.ArenaSubGridOffset[s] = arenaSub;
                        _ = cargoIdx;
                        deferredTargetIdx[i] = tgtIdx;
                        deferredAttParentIdx[i] = apIdx;
                        deferredAttackerIdx[i] = lastAtkIdx;
                        if (version >= 12)
                        {
                            st.CorpsId[s] = br.ReadUInt16();
                            st.SquadCaptainId[s] = br.ReadUInt16();
                            st.ControlLockFlags[s] = br.ReadUInt32();
                            st.VeterancyRank[s] = br.ReadByte();
                            st.VeterancyXp[s] = br.ReadUInt16();
                            st.ActiveBuffMask[s] = br.ReadUInt16();
                            st.BuffTierPacked[s] = br.ReadByte();
                            st.StatusMask[s] = br.ReadByte();
                            st.StatusBurnTicks[s] = br.ReadUInt16();
                            st.StatusChillTicks[s] = br.ReadUInt16();
                            st.StatusShockTicks[s] = br.ReadUInt16();
                            st.StatusCorrodeTicks[s] = br.ReadUInt16();
                            st.StatusStaggerTicks[s] = br.ReadUInt16();
                            st.StatusSanctifiedTicks[s] = br.ReadUInt16();
                            st.ShockIcdUntilTick[s] = br.ReadInt32();
                            st.StaggerIcdUntilTick[s] = br.ReadInt32();
                            st.AcidMeltdownUntilTick[s] = br.ReadInt32();
                            st.ArmorAndDmgClass[s] = br.ReadByte();
                            st.ShieldRegenDelayTicks[s] = br.ReadUInt16();
                            st.SkyPiercerStackCount[s] = br.ReadByte();
                            st.SkyPiercerStackTick[s] = br.ReadInt32();
                            st.GroundedSavedHeight[s] = br.ReadSingle();
                            st.GroundedActive[s] = br.ReadByte();
                            st.MeleeBlockedSec[s] = br.ReadSingle();
                            st.MeleeSlotX[s] = br.ReadSingle();
                            st.MeleeSlotY[s] = br.ReadSingle();
                            st.MeleeRingTier[s] = br.ReadByte();
                            deferredMeleeRingIdx[i] = br.ReadInt32();
                            st.ChargeCooldownSec[s] = br.ReadSingle();
                            st.OverheatStacks[s] = br.ReadByte();
                            st.StationaryTicks[s] = br.ReadUInt16();
                            st.TacticalTagMask[s] = br.ReadUInt16();
                            deferredBurnAttackerIdx[i] = br.ReadInt32();
                            st.RightOfWayPriority[s] = br.ReadByte();
                            st.LastAttackTime[s] = br.ReadSingle();
                            st.DetourX[s] = br.ReadSingle();
                            st.DetourY[s] = br.ReadSingle();
                            st.DetourTimer[s] = br.ReadSingle();
                            st.FlankSide[s] = br.ReadSByte();
                            st.FlankTimer[s] = br.ReadSingle();
                            deferredFfGoalX[i] = br.ReadInt16();
                            deferredFfGoalY[i] = br.ReadInt16();
                        }
                    }
                }

                if (h.IsValid)
                {
                    int s = h.Index;
                    world.Store.Heading[s] = heading;
                    world.Store.Flags[s] = flags | UnitFlags.Active;
                    world.Store.Order[s] = order;
                    world.Store.TargetX[s] = tx;
                    world.Store.TargetY[s] = ty;
                    world.Store.Hp[s] = hp;
                    world.Store.Shield[s] = shield;
                    world.Store.Energy[s] = energy;
                    world.Store.Ammo[s] = ammo;
                    world.Store.BuildProgress[s] = buildProg;
                    world.Store.TurretHeading[s] = turretHead;
                    world.Store.AttackCooldown[s] = atkCd;
                    world.Store.UpgradeTargetTypeId[s] = upgType;
                    world.Store.UpgradeProgress[s] = upgProg;

                    if (version < 3)
                    {
                        if (order == OrderType.Move) { oneSlot[0] = s; world.IssueMoveOrder(oneSlot, tx, ty); }
                        else if (order == OrderType.AttackMove) { oneSlot[0] = s; world.IssueAttackMoveOrder(oneSlot, tx, ty); }
                        else if (order == OrderType.Patrol) { oneSlot[0] = s; world.IssuePatrolOrder(oneSlot, tx, ty); }
                        else if (order == OrderType.HoldPosition) { oneSlot[0] = s; world.IssueHoldPositionOrder(oneSlot); }
                    }
                }
            }
        }
        finally
        {
            world.Pathing.EndBulkBuildingUpdate();
        }

        if (version >= 3)
        {
            for (int i = 0; i < count; i++)
            {
                if (!spawnedHandles[i].IsValid) continue;
                int s = spawnedHandles[i].Index;
                int tIdx = deferredTargetIdx[i];
                if ((uint)tIdx < (uint)count && spawnedHandles[tIdx].IsValid)
                {
                    world.Store.TargetSlot[s] = spawnedHandles[tIdx].Index;
                    world.Store.TargetGen[s] = spawnedHandles[tIdx].Generation;
                }
                int apIdx = deferredAttParentIdx[i];
                if ((uint)apIdx < (uint)count && spawnedHandles[apIdx].IsValid)
                {
                    world.Store.AttachedParentSlot[s] = spawnedHandles[apIdx].Index;
                    world.Store.AttachedParentGen[s] = spawnedHandles[apIdx].Generation;
                }
                int laIdx = deferredAttackerIdx[i];
                world.Store.LastAttackerSlot[s] = ((uint)laIdx < (uint)count && spawnedHandles[laIdx].IsValid)
                    ? spawnedHandles[laIdx].Index : -1;
                int mrIdx = deferredMeleeRingIdx[i];
                world.Store.MeleeRingTargetSlot[s] = ((uint)mrIdx < (uint)count && spawnedHandles[mrIdx].IsValid)
                    ? spawnedHandles[mrIdx].Index : -1;
                int sbIdx = deferredBurnAttackerIdx[i];
                world.Store.StatusLastBurnAttacker[s] = ((uint)sbIdx < (uint)count && spawnedHandles[sbIdx].IsValid)
                    ? spawnedHandles[sbIdx].Index : -1;

                if (version < 12)
                    RestoreLegacyFlowField(world, s, count);
            }
        }

        if (version >= 2)
            ImportQueuesAndCargo(br, world, registry, spawnedHandles, count, version);

        if (version >= 3)
        {
            world.MatchSeed = br.ReadInt32(); world.SharedControl = br.ReadBoolean(); world.InstantBuildEnabled = br.ReadBoolean();
            world.Fog.ImportState(br, oldKeysToNewKeys);
            world.Economy.ImportTeamAndCustomState(br, world, registry, spawnedHandles);
            world.Combat.ImportState(br, world.Store, spawnedHandles);
            world.Triggers.ImportState(br);
            bool hasBrain = br.ReadBoolean();
            if (hasBrain) { if (brain != null) brain.ImportState(br, spawnedHandles); else new AetherKingdomBrain().ImportState(br, spawnedHandles); }
            if (version >= 4) world.Ecology.ImportState(br, world.Store, spawnedHandles);
            if (version >= 5) world.Empire.ImportState(br, spawnedHandles);
            if (version >= 6) { world.ImportQueuedOrders(br, spawnedHandles); world.Director.ImportState(br); }
            if (version >= 7) world.Colony.ImportState(br, world);
            if (version >= 8 && version < 12)
            {
                var savedTide = (SimCore.Naval.TidalPhase)br.ReadByte();
                _ = br.ReadInt32(); _ = br.ReadInt32();
                world.Naval.ForceSetTidalPhaseForTest(world, savedTide);
            }
            if (version >= 12)
            {
                world.Naval.ImportState(br, world, spawnedHandles);
                world.Titans.ImportState(br, spawnedHandles);
            }
            if (version >= 9)
            {
                world.Dungeons.ImportState(br, spawnedHandles);
                world.Waygates.ImportState(br);
            }
            if (version >= 10)
            {
                world.Governance.ImportState(br);
                world.Terraforming.ImportState(br, world);
            }
            if (version >= 11)
            {
                world.WarForge.ImportState(br, world);
                world.Mercenaries.ImportState(br);
                world.Trade.ImportState(br);
            }
            if (version >= 12)
            {
                world.Academy.ImportState(br, spawnedHandles);
                world.Progression.ImportState(br);
                world.Commanders.ImportState(br, spawnedHandles);
                world.Clock.ImportState(br);
                world.Gauntlet.ImportState(br);
                world.Props.ImportRuntimeDelta(br, world);
                world.ImportRecentSingleTargets(br, spawnedHandles);
                RestoreFlowFieldsV12(br, world, spawnedHandles, count, deferredFfGoalX, deferredFfGoalY);
            }
            if (version >= 13)
                ImportActorProfilesAndMotions(br, world, spawnedHandles, version);

            var spawnedMonsterSlots = new List<int>(256);
            var spawnedNpcSlots = new List<int>(64);
            if (version >= 14)
                world.WorldEcology.ImportStateInternal(br, world, spawnedMonsterSlots, spawnedNpcSlots);
            if (version >= 15)
                ImportRealmWorldV15(br, world, spawnedHandles, spawnedMonsterSlots, spawnedNpcSlots, version);
            if (version >= 18)
                world.Colony.ImportV18LevelsAndWards(br);
        }
        world.Store.RecomputeActiveBuildingCount();
        world.SpatialGrid.Build(world.Store);
    }

    private static void RestoreLegacyFlowField(SimWorld world, int s, int count)
    {
        MovementType move = world.Store.MoveType[s];
        OrderType ord = world.Store.Order[s];
        bool activeMoveOrd = ord != OrderType.None && ord != OrderType.HoldPosition && ord != OrderType.Stop;
        if (activeMoveOrd && world.Store.FlowFieldId[s] > 0 && move != MovementType.Air && move != MovementType.None && world.Pathing.FlowCache != null)
        {
            Pathing.PathLayerGrid lyr = world.Pathing.GetLayer(move);
            Pathing.PathingWorld.EnsureRegionsUpToDate(lyr);
            int curTx = world.Pathing.WorldToTileX(world.Store.PosX[s]);
            int curTy = world.Pathing.WorldToTileY(world.Store.PosY[s]);
            int gtx = world.Pathing.WorldToTileX(world.Store.TargetX[s]);
            int gty = world.Pathing.WorldToTileY(world.Store.TargetY[s]);
            int unitReg = lyr.GetRegion(curTx, curTy);
            if (count > 64)
            {
                if (!SimWorld.TryQuantizeFlowGoal(lyr, unitReg, curTx, curTy, gtx, gty, out int qx, out int qy))
                {
                    world.Store.FlowFieldId[s] = -1;
                    return;
                }
                gtx = qx;
                gty = qy;
            }
            world.Store.FlowFieldId[s] = world.Pathing.FlowCache.RequestOrGet(move, gtx, gty, waitIfPending: true).Id;
        }
        else if (!activeMoveOrd)
        {
            world.Store.FlowFieldId[s] = -1;
        }
    }

    private static void ImportQueuesAndCargo(BinaryReader br, SimWorld world, RwUnitRegistry registry, UnitHandle[] spawnedHandles, int count, int version)
    {
        int qCount = br.ReadInt32();
        for (int q = 0; q < qCount; q++)
        {
            int facIdx = br.ReadInt32();
            var fqs = new FactoryQueueState
            {
                InfiniteQueue = br.ReadBoolean(),
                HasRally = br.ReadBoolean(),
                RallyX = br.ReadSingle(),
                RallyY = br.ReadSingle(),
                DoorOpenProgress = version >= 3 ? br.ReadSingle() : 0f,
                DoorHoldTimer = version >= 3 ? br.ReadSingle() : 0f
            };
            int itemCount = br.ReadInt32();
            for (int k = 0; k < itemCount; k++)
            {
                fqs.Items.Add(new FactoryQueueState.QueueEntry
                {
                    TypeId = br.ReadUInt16(),
                    ProgressSeconds = br.ReadSingle(),
                    TotalSeconds = br.ReadSingle()
                });
            }
            if ((uint)facIdx < (uint)count && spawnedHandles[facIdx].IsValid)
                world.Economy.RestoreQueue(spawnedHandles[facIdx].Index, fqs);
        }

        int cargoCount = br.ReadInt32();
        for (int c = 0; c < cargoCount; c++)
        {
            int trIdx = br.ReadInt32(), pCount = br.ReadInt32();
            for (int p = 0; p < pCount; p++)
            {
                int passIdx = br.ReadInt32();
                if ((uint)trIdx < (uint)count && (uint)passIdx < (uint)count &&
                    spawnedHandles[trIdx].IsValid && spawnedHandles[passIdx].IsValid)
                {
                    if (version >= 3) world.Economy.RestoreTransportCargo(spawnedHandles[trIdx].Index, spawnedHandles[passIdx]);
                    else world.Economy.TryLoadIntoTransport(world, registry, spawnedHandles[passIdx], spawnedHandles[trIdx]);
                }
            }
        }
    }

    private static void RestoreFlowFieldsV12(BinaryReader br, SimWorld world, UnitHandle[] spawnedHandles, int count, short[] deferredFfGoalX, short[] deferredFfGoalY)
    {
        bool detSync = br.ReadBoolean();
        if (world.Pathing.FlowCache == null) return;
        world.Pathing.FlowCache.DeterministicSync = detSync;
        world.Pathing.FlowCache.Clear();
        for (int i = 0; i < count; i++)
        {
            if (!spawnedHandles[i].IsValid) continue;
            int s = spawnedHandles[i].Index;
            MovementType move = world.Store.MoveType[s];
            OrderType ord = world.Store.Order[s];
            bool activeMoveOrd = ord != OrderType.None && ord != OrderType.HoldPosition && ord != OrderType.Stop;
            if (activeMoveOrd && world.Store.FlowFieldId[s] > 0 && move != MovementType.Air && move != MovementType.None)
            {
                int gtx = deferredFfGoalX[i] >= 0 ? deferredFfGoalX[i] : world.Pathing.WorldToTileX(world.Store.TargetX[s]);
                int gty = deferredFfGoalY[i] >= 0 ? deferredFfGoalY[i] : world.Pathing.WorldToTileY(world.Store.TargetY[s]);
                world.Store.FlowFieldId[s] = world.Pathing.FlowCache.RequestOrGet(move, gtx, gty, waitIfPending: true).Id;
            }
            else if (!activeMoveOrd)
            {
                world.Store.FlowFieldId[s] = -1;
            }
        }
    }
}
