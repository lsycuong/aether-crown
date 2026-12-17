using System;
using System.Threading.Tasks;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private readonly int[] _syncTeamAlliances = new int[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _syncTeamR = new float[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _syncTeamG = new float[EconomyAndBuildSystem.MaxTeams];
    private readonly float[] _syncTeamB = new float[EconomyAndBuildSystem.MaxTeams];
    public byte ViewArenaId { get; set; }
    private const int MaxHullYSort = 4096;
    private readonly float[] _hullSortY = new float[MaxHullYSort];
    private readonly int[] _hullSortIdx = new int[MaxHullYSort];
    private float[] _hullSortTmp = Array.Empty<float>();

    private unsafe struct HullStride16 { public fixed float V[16]; }

    private unsafe void SortHullsByBottomY(int hullCount, int stride)
    {
        if (_hullSortTmp.Length < hullCount * stride)
            _hullSortTmp = new float[MaxHullYSort * stride];
        for (int i = 0; i < hullCount; i++)
        {
            int off = i * stride;
            float dy = _hullBuffer[off + 4], dh = _hullBuffer[off + 5];
            float halfH = dy == 0f ? MathF.Abs(dh) * 0.5f : MathF.Sqrt(dy * dy + dh * dh) * 0.5f;
            _hullSortY[i] = _hullBuffer[off + 7] + halfH;
            _hullSortIdx[i] = i;
        }
        Array.Sort(_hullSortY, _hullSortIdx, 0, hullCount);
        if (stride == 16)
        {
            fixed (float* pSrc = _hullBuffer, pDst = _hullSortTmp)
            {
                HullStride16* src16 = (HullStride16*)pSrc;
                HullStride16* dst16 = (HullStride16*)pDst;
                for (int i = 0; i < hullCount; i++)
                    dst16[i] = src16[_hullSortIdx[i]];
            }
        }
        else
        {
            for (int i = 0; i < hullCount; i++)
                Buffer.BlockCopy(_hullBuffer, _hullSortIdx[i] * stride * sizeof(float), _hullSortTmp, i * stride * sizeof(float), stride * sizeof(float));
        }
        Buffer.BlockCopy(_hullSortTmp, 0, _hullBuffer, 0, hullCount * stride * sizeof(float));
    }

    public void SyncFromSim(bool updateGpuBuffer = true, float renderAlpha = 1f, float renderDelta = 1f / 60f)
    {
        if (_world == null) return;
        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            SyncFromSimCore(updateGpuBuffer, renderAlpha, renderDelta);
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.MeshSync, perfTs);
        }
    }

    private void SyncFromSimCore(bool updateGpuBuffer, float renderAlpha, float renderDelta)
    {
        if (_world == null) return;

        RenderAlpha = Math.Clamp(renderAlpha, 0f, 1f);
        UnitStore store = _world.Store;
        int activeCount = store.ActiveCount;

        if (!updateGpuBuffer || activeCount == 0)
        {
            _shadowMesh.VisibleInstanceCount = activeCount;
            _backMesh.VisibleInstanceCount = 0;
            _producingMesh.VisibleInstanceCount = 0;
            _doorMesh.VisibleInstanceCount = 0;
            _hullMesh.VisibleInstanceCount = activeCount;
            _turretMesh.VisibleInstanceCount = 0;
            _shieldMesh.VisibleInstanceCount = 0;
            ClearKinematicsMeshes();
        if (IsDragSelecting || GhostUnitDef != null || _lastHadAnyOverlay || _overlay.HasActivePings || _overlay.HasActiveOrderPulses)
            _overlay.QueueRedraw();
        _lastHadAnyOverlay = IsDragSelecting || GhostUnitDef != null || _overlay.HasActiveOrderPulses;
            _lastHadMovingUnit = false;
            return;
        }

        long simTick = _world.TickNumber;
        Vector2 camPos = _camera?.Position ?? Vector2.Zero;
        float camZoom = _camera?.Zoom.X ?? 1f;
        bool sameTickAndView = simTick == _lastSyncedTick &&
            ViewArenaId == _lastUnderlayArenaId &&
            ViewArenaId == 0 &&
            FilterByFog == _lastSyncedFog &&
            ViewerAlliance == _lastSyncedAlliance &&
            camPos == _lastCamPos &&
            camZoom == _lastCamZoom;

        if (sameTickAndView && !_lastHadMovingUnit && _prevRigCount == 0)
        {
            if (IsDragSelecting || GhostUnitDef != null || _world.Triggers.RecentPings.Count > 0 || _overlay.HasActivePings || _overlay.HasActiveOrderPulses)
                _overlay.QueueRedraw();
            return;
        }

        _lastUnderlayArenaId = ViewArenaId;
        _underlay.QueueRedraw();
        if (_terraOverlay != null)
        {
            _terraOverlay.SyncAnimatedSkeletons(_world, renderDelta);
            if (!sameTickAndView || _world.Terraforming.StructureCount > 0 || HasActiveTerraCataclysm(_world))
                _terraOverlay.QueueRedraw();
        }

        _lastSyncedTick = simTick;
        _lastSyncedFog = FilterByFog;
        _lastSyncedAlliance = ViewerAlliance;
        _lastCamPos = camPos;
        _lastCamZoom = camZoom;

        int[] active = store.ActiveIndices;
        UnitFlags[] flags = store.Flags;

        int[] teamAlliances = _syncTeamAlliances;
        float[] teamR = _syncTeamR;
        float[] teamG = _syncTeamG;
        float[] teamB = _syncTeamB;
        for (int t = 0; t < EconomyAndBuildSystem.MaxTeams; t++)
        {
            teamAlliances[t] = _world.Economy.GetTeam(t).Alliance;
            RwColorRgb tc = RwTeamColors.GetColor(t);
            teamR[t] = tc.R / 255f;
            teamG[t] = tc.G / 255f;
            teamB[t] = tc.B / 255f;
        }

        int stride = _strideFloats;
        int hullCount = 0, backCount = 0, prodCount = 0, doorCount = 0, shadowCount = 0, turretCount = 0, shieldCount = 0;
        int underCount = 0, limbUnderCount = 0, overCount = 0, topDecalCount = 0, iconCount = 0, barCount = 0;
        int doorCapacity = WreckCapacity * 4;
        bool fogCheck = FilterByFog && _world.Fog.FogEnabled && _world.CurrentMap != null;
        bool showStrategicIcons = (_settings?.ShowUnitIcons ?? true) && camZoom < 0.35f;
        float strategicZoomMult = Math.Clamp(0.45f / MathF.Max(0.12f, camZoom), 1.0f, 3.0f);
        bool showHpSetting = _settings?.ShowHp ?? true;
        bool showWaypointsSetting = _settings?.ShowUnitWaypoints ?? true;

        Rect2 rawView = _camera != null
            ? _camera.GetVisibleWorldRect()
            : new Rect2(-1000000f, -1000000f, 2000000f, 2000000f);
        Rect2 viewRect = _camera != null ? rawView.Grow(420f) : rawView;
        Rect2 barRect = _camera != null ? rawView.Grow(80f) : rawView;
        float viewMinX = viewRect.Position.X, viewMaxX = viewRect.End.X;
        float viewMinY = viewRect.Position.Y, viewMaxY = viewRect.End.Y;
        float barMinX = barRect.Position.X, barMaxX = barRect.End.X;
        float barMinY = barRect.Position.Y, barMaxY = barRect.End.Y;

        SpatialHashGrid grid = _world.SpatialGrid;
        int minCx = grid.WorldToCellX(viewMinX), maxCx = grid.WorldToCellX(viewMaxX);
        int minCy = grid.WorldToCellY(viewMinY), maxCy = grid.WorldToCellY(viewMaxY);
        int viewCells = (maxCx - minCx + 1) * (maxCy - minCy + 1);
        int totalCells = Math.Max(1, grid.GridWidth * grid.GridHeight);
        bool useSpatialCull = activeCount > 512 && _camera != null && viewCells < Math.Min(totalCells * 0.42f, activeCount * 2.5f);

        int[] candArray;
        int candCount;
        if (useSpatialCull)
        {
            candArray = _syncCandSlots;
            candCount = 0;
            int[] sortedSlots = grid.SortedSlotsArray;
            int cellsPerPlane = grid.CellsPerPlane;
            int gw = grid.GridWidth;
            for (int plane = SpatialHashGrid.PlaneGround; plane <= SpatialHashGrid.PlaneAir; plane++)
            {
                int planeBase = plane * cellsPerPlane;
                for (int cy = minCy; cy <= maxCy; cy++)
                {
                    int rowBase = planeBase + cy * gw;
                    for (int cx = minCx; cx <= maxCx; cx++)
                    {
                        grid.GetCellRangeFast(rowBase + cx, out int sIdx, out int eIdx);
                        int spanLen = eIdx - sIdx;
                        if (spanLen > 0)
                        {
                            if (spanLen == 1) candArray[candCount++] = sortedSlots[sIdx];
                            else { Array.Copy(sortedSlots, sIdx, candArray, candCount, spanLen); candCount += spanLen; }
                        }
                    }
                }
            }
            var attached = _world.Economy.ActiveAttachedSlots;
            for (int a = 0; a < attached.Count; a++)
            {
                int aslot = attached[a];
                if ((flags[aslot] & (UnitFlags.Active | UnitFlags.AttachedToParent)) == (UnitFlags.Active | UnitFlags.AttachedToParent))
                    candArray[candCount++] = aslot;
            }
        }
        else
        {
            candArray = active;
            candCount = activeCount;
        }

        bool farZoomLod = camZoom < 0.28f || (candCount > 3500 && camZoom < 0.50f);
        bool farBarLod = camZoom < 0.26f || candCount > 3000;

        float alphaInterp = RenderAlpha;
        bool anyMovingUnit = false;
        bool anyOverlayMoving = false;
        bool hasAnyCargo = _world.Economy.HasAnyTransportCargo;
        _selectedDrawSlots.Clear();
        _cargoDrawSlots.Clear();

        BeginModularRigFrame(store, renderDelta);
        if (candCount > 0)
        {
            byte[]? fogGrid = (fogCheck && !_world.Fog.IsSparseMode) ? _world.Fog.GetOrCreateAllianceGrid(ViewerAlliance) : null;
            int fogW = _world.Fog.Width;
            int fogH = _world.Fog.Height;
            int tw = _world.CurrentMap?.TileWidth ?? AetherCrown.Map.OpenWorldGenerator.TilePx;
            int th = _world.CurrentMap?.TileHeight ?? AetherCrown.Map.OpenWorldGenerator.TilePx;
            var ctx = new SyncFrameContext(
                store, _world, candArray, candCount, stride, doorCapacity,
                fogCheck, fogGrid, fogW, fogH, 1f / tw, 1f / th,
                showStrategicIcons, strategicZoomMult, farZoomLod, farBarLod,
                showHpSetting, showWaypointsSetting, _settings?.ShowHpChanges ?? false,
                viewMinX, viewMaxX, viewMinY, viewMaxY,
                barMinX, barMaxX, barMinY, barMaxY,
                alphaInterp, hasAnyCargo, camZoom);

            if (candCount <= 384)
            {
                RunParallelSyncWorker(0, 0, candCount, in ctx);
                StitchParallelWorkers(
                    1, in ctx,
                    ref hullCount, ref shadowCount, ref backCount, ref prodCount, ref doorCount,
                    ref turretCount, ref shieldCount, ref iconCount, ref barCount,
                    ref underCount, ref limbUnderCount, ref overCount, ref topDecalCount,
                    ref anyMovingUnit, ref anyOverlayMoving);
            }
            else
            {
                int workerCount = Math.Clamp(System.Environment.ProcessorCount, 2, MaxSyncWorkers);
                _activeSyncCtx = ctx;
                _activeSyncCandCount = candCount;
                _activeSyncSlice = (candCount + workerCount - 1) / workerCount;
                _syncWorkerDispatch ??= DispatchParallelSyncWorker;
                Parallel.For(0, workerCount, _syncWorkerDispatch);
                StitchParallelWorkers(
                    workerCount, in ctx,
                    ref hullCount, ref shadowCount, ref backCount, ref prodCount, ref doorCount,
                    ref turretCount, ref shieldCount, ref iconCount, ref barCount,
                    ref underCount, ref limbUnderCount, ref overCount, ref topDecalCount,
                    ref anyMovingUnit, ref anyOverlayMoving);
            }
        }

        if (!farZoomLod)
            WriteDeathGhostRigInstances(stride, ref hullCount, ref shadowCount, ref limbUnderCount, ref overCount);

        if (fogCheck && _world.Fog.TryGetExploredBuildings(ViewerAlliance, out var expBuildings) && expBuildings != null)
        {
            foreach (ExploredBuildingSnapshot snap in expBuildings)
            {
                if (hullCount >= UnitStore.Capacity) break;
                if (snap.PosX < viewMinX || snap.PosX > viewMaxX || snap.PosY < viewMinY || snap.PosY > viewMaxY)
                    continue;
                int tx = _world.Pathing.WorldToTileX(snap.PosX);
                int ty = _world.Pathing.WorldToTileY(snap.PosY);
                if (_world.Fog.GetTileState(ViewerAlliance, tx, ty) != FogOfWarSystem.StateExplored)
                    continue;

                ref readonly UnitVisualSpec spec = ref (_atlas != null ? ref _atlas.GetVisualSpecRef(snap.TypeId) : ref UnitVisualSpec.Default);
                RwColorRgb col = RwTeamColors.GetColor(snap.TeamId);
                float alpha = (snap.UnderConstruction ? 0.58f : 1.0f) * 0.55f;
                EnsureMeshCapacity(_hullMesh, ref _hullBuffer, hullCount, UnitStore.Capacity);
                WriteInstance(
                    _hullBuffer, hullCount++, stride,
                    spec.HullQuadSize, 0f,
                    snap.PosX, snap.PosY,
                    col.R / 255f, col.G / 255f, col.B / 255f,
                    alpha, snap.ColorMode, spec.HullCell, 0f);
            }
        }

        _lowUsageFrames++;
        if (hullCount > 1 && hullCount <= MaxHullYSort)
            SortHullsByBottomY(hullCount, stride);
        FlushMeshBuffer(_shadowMesh, ref _shadowBuffer, shadowCount, InitialBodyCapacity);
        FlushMeshBuffer(_backMesh, ref _backBuffer, backCount, InitialAuxCapacity);
        FlushMeshBuffer(_producingMesh, ref _producingBuffer, prodCount, InitialAuxCapacity);
        FlushMeshBuffer(_doorMesh, ref _doorBuffer, doorCount, InitialAuxCapacity);
        FlushMeshBuffer(_hullMesh, ref _hullBuffer, hullCount, InitialBodyCapacity);
        FlushMeshBuffer(_turretMesh, ref _turretBuffer, turretCount, InitialBodyCapacity);
        FlushMeshBuffer(_shieldMesh, ref _shieldBuffer, shieldCount, InitialAuxCapacity);
        FlushMeshBuffer(_overlayBarMesh, ref _overlayBarBuffer, barCount, InitialAuxCapacity);
        FlushKinematicsMeshes(underCount, limbUnderCount, overCount, topDecalCount, iconCount);

        SyncWrecks(stride, viewMinX, viewMaxX, viewMinY, viewMaxY);

        _lastHadMovingUnit = anyMovingUnit;
        _lastHadMovingOverlay = anyOverlayMoving;
        bool hasSession14Overlay = false;
        for (int ti = 0; ti < SimCore.Trade.TradeAndMarketSystem.MaxTradeRoutes; ti++)
            if (_world.Trade.TradeRoutes[ti].Active != 0) { hasSession14Overlay = true; break; }
        if (!hasSession14Overlay)
        {
            for (int ni = 0; ni < SimCore.Mercenaries.MercenaryAndNemesisSystem.MaxNemeses; ni++)
            {
                var nst = _world.Mercenaries.Nemeses[ni].State;
                if (nst == SimCore.Mercenaries.NemesisLifecycleState.Active || nst == SimCore.Mercenaries.NemesisLifecycleState.KneelingDuel)
                { hasSession14Overlay = true; break; }
            }
        }
        bool hasCanvasOverlay = IsDragSelecting || GhostUnitDef != null || _selectedDrawSlots.Count > 0 || _cargoDrawSlots.Count > 0 ||
            _world.Triggers.RecentPings.Count > 0 || _overlay.HasActivePings || _overlay.HasActiveOrderPulses || hasSession14Overlay;
        if (IsDragSelecting || GhostUnitDef != null || _world.Triggers.RecentPings.Count > 0 || _overlay.HasActivePings || _overlay.HasActiveOrderPulses ||
            (hasCanvasOverlay && (!sameTickAndView || anyOverlayMoving || hasSession14Overlay)) ||
            (!hasCanvasOverlay && _lastHadAnyOverlay))
        {
            _overlay.QueueRedraw();
        }
        _lastHadAnyOverlay = hasCanvasOverlay;
    }

    private static void WriteInstance(
        float[] buf, int idx, int stride, float cosScaled, float sinScaled, float x, float y,
        float r, float g, float b, float a, float mode, int encodedSlot, float flash, bool flipX = false)
    {
        int off = idx * stride;
        buf[off + 0] = cosScaled; buf[off + 1] = -sinScaled; buf[off + 2] = 0f; buf[off + 3] = x;
        buf[off + 4] = sinScaled; buf[off + 5] = cosScaled;  buf[off + 6] = 0f; buf[off + 7] = y;
        if (stride >= 12) { buf[off + 8] = r; buf[off + 9] = g; buf[off + 10] = b; buf[off + 11] = a; }
        if (stride >= 16)
        {
            buf[off + 12] = mode;
            buf[off + 13] = RwMegaAtlasPacker.DecodeLocalCell(encodedSlot);
            buf[off + 14] = RwMegaAtlasPacker.EncodeShaderPageParam(encodedSlot) + (flipX ? 2048f : 0f);
            buf[off + 15] = flash;
        }
    }

    private void SyncWrecks(int stride, float viewMinX, float viewMaxX, float viewMinY, float viewMaxY)
    {
        if (_world == null || _atlas == null) { _wreckMesh.VisibleInstanceCount = 0; return; }

        var wrecks = _world.Combat.Wrecks;
        long nowTick = _world.TickNumber;
        bool fogCheck = FilterByFog && _world.Fog.FogEnabled && _world.CurrentMap != null;
        int count = 0;
        for (int i = wrecks.Count - 1; i >= 0 && count < WreckCapacity; i--)
        {
            WreckEvent w = wrecks[i];
            if (w.X < viewMinX || w.X > viewMaxX || w.Y < viewMinY || w.Y > viewMaxY) continue;
            long age = nowTick - w.CreatedTick;
            if (age > 600) continue;

            float fogMult = 1.0f;
            if (fogCheck)
            {
                int wtx = _world.Pathing.WorldToTileX(w.X);
                int wty = _world.Pathing.WorldToTileY(w.Y);
                byte st = _world.Fog.GetTileState(ViewerAlliance, wtx, wty);
                if (st == FogOfWarSystem.StateUnexplored) continue;
                if (st == FogOfWarSystem.StateExplored) fogMult = 0.55f;
            }

            UnitVisualSpec spec = _atlas.GetVisualSpec(w.TypeId);
            if (spec.WreakCell <= 0 || spec.WreakQuadSize <= 0f) continue;

            float rot = w.IsBuilding ? 0f : (w.Heading + MathF.PI * 0.5f);
            float alpha = (age > 480 ? Math.Clamp(1f - (age - 480) / 120f, 0f, 1f) : 0.92f) * fogMult;
            EnsureMeshCapacity(_wreckMesh, ref _wreckBuffer, count, WreckCapacity);
            WriteInstance(_wreckBuffer, count++, stride, MathF.Cos(rot) * spec.WreakQuadSize, MathF.Sin(rot) * spec.WreakQuadSize, w.X, w.Y, 0.8f, 0.8f, 0.8f, alpha, 0f, spec.WreakCell, 0f);
        }

        _wreckMesh.VisibleInstanceCount = count;
        if (count > 0) RenderingServer.MultimeshSetBuffer(_wreckMesh.GetRid(), _wreckBuffer);
    }
}
