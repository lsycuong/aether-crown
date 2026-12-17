using System;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private void StitchParallelWorkers(
        int workerCount, in SyncFrameContext ctx,
        ref int hullCount, ref int shadowCount, ref int backCount, ref int prodCount, ref int doorCount,
        ref int turretCount, ref int shieldCount, ref int iconCount, ref int barCount,
        ref int underCount, ref int limbUnderCount, ref int overCount, ref int topDecalCount,
        ref bool anyMovingUnit, ref bool anyOverlayMoving)
    {
        int stride = ctx.Stride;
        int totalHull = 0, totalShadow = 0, totalBack = 0, totalProd = 0, totalDoor = 0;
        int totalTurret = 0, totalShield = 0, totalIcon = 0, totalBar = 0, totalLimbUnder = 0, totalOver = 0;

        for (int wi = 0; wi < workerCount; wi++)
        {
            SyncWorkerState w = _syncWorkers[wi];
            totalHull += w.HullN; totalShadow += w.ShadowN; totalBack += w.BackN;
            totalProd += w.ProdN; totalDoor += w.DoorN; totalTurret += w.TurretN;
            totalShield += w.ShieldN; totalIcon += w.IconN; totalBar += w.BarN;
            totalLimbUnder += w.LimbUnderN; totalOver += w.OverN;
            if (w.AnyMoving) anyMovingUnit = true;
            if (w.AnyOverlayMoving) anyOverlayMoving = true;
            for (int k = 0; k < w.SelectedSlots.Count; k++) _selectedDrawSlots.Add(w.SelectedSlots[k]);
            for (int k = 0; k < w.CargoSlots.Count; k++) _cargoDrawSlots.Add(w.CargoSlots[k]);
            int copyPrev = Math.Min(w.PrevRigN, _prevRigSlots.Length - _prevRigCount);
            if (copyPrev > 0)
            {
                Array.Copy(w.PrevRigSlots, 0, _prevRigSlots, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigArch, 0, _prevRigArch, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigX, 0, _prevRigX, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigY, 0, _prevRigY, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigSize, 0, _prevRigSize, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigHull, 0, _prevRigHull, _prevRigCount, copyPrev);
                Array.Copy(w.PrevRigTeam, 0, _prevRigTeam, _prevRigCount, copyPrev);
                _prevRigCount += copyPrev;
            }
        }

        totalHull = Math.Min(totalHull, UnitStore.Capacity);
        totalShadow = Math.Min(totalShadow, UnitStore.Capacity);
        totalBack = Math.Min(totalBack, UnitStore.Capacity);
        totalProd = Math.Min(totalProd, UnitStore.Capacity);
        totalDoor = Math.Min(totalDoor, ctx.DoorCap);
        totalTurret = Math.Min(totalTurret, MaxTurretInstances);
        totalShield = Math.Min(totalShield, ShieldCapacity);
        totalIcon = Math.Min(totalIcon, StrategicIconCapacity);
        totalBar = Math.Min(totalBar, OverlayBarCapacity);
        totalLimbUnder = Math.Min(totalLimbUnder, KinematicsCapacity);
        totalOver = Math.Min(totalOver, KinematicsCapacity);

        if (totalHull > 0) EnsureMeshCapacity(_hullMesh, ref _hullBuffer, totalHull - 1, UnitStore.Capacity);
        if (totalShadow > 0) EnsureMeshCapacity(_shadowMesh, ref _shadowBuffer, totalShadow - 1, UnitStore.Capacity);
        if (totalBack > 0) EnsureMeshCapacity(_backMesh, ref _backBuffer, totalBack - 1, UnitStore.Capacity);
        if (totalProd > 0) EnsureMeshCapacity(_producingMesh, ref _producingBuffer, totalProd - 1, UnitStore.Capacity);
        if (totalDoor > 0) EnsureMeshCapacity(_doorMesh, ref _doorBuffer, totalDoor - 1, ctx.DoorCap);
        if (totalTurret > 0) EnsureMeshCapacity(_turretMesh, ref _turretBuffer, totalTurret - 1, MaxTurretInstances);
        if (totalShield > 0) EnsureMeshCapacity(_shieldMesh, ref _shieldBuffer, totalShield - 1, ShieldCapacity);
        if (totalIcon > 0) EnsureMeshCapacity(_iconMesh, ref _iconBuffer, totalIcon - 1, StrategicIconCapacity);
        if (totalBar > 0) EnsureMeshCapacity(_overlayBarMesh, ref _overlayBarBuffer, totalBar - 1, OverlayBarCapacity);
        if (totalLimbUnder > 0) EnsureMeshCapacity(_limbUnderMesh, ref _limbUnderBuffer, totalLimbUnder - 1, KinematicsCapacity);
        if (totalOver > 0) EnsureMeshCapacity(_overMesh, ref _overBuffer, totalOver - 1, KinematicsCapacity);

        for (int wi = 0; wi < workerCount; wi++)
        {
            SyncWorkerState w = _syncWorkers[wi];
            CopySlice(w.Hull, w.HullN, _hullBuffer, ref hullCount, UnitStore.Capacity, stride);
            CopySlice(w.Shadow, w.ShadowN, _shadowBuffer, ref shadowCount, UnitStore.Capacity, stride);
            CopySlice(w.Back, w.BackN, _backBuffer, ref backCount, UnitStore.Capacity, stride);
            CopySlice(w.Prod, w.ProdN, _producingBuffer, ref prodCount, UnitStore.Capacity, stride);
            CopySlice(w.Door, w.DoorN, _doorBuffer, ref doorCount, ctx.DoorCap, stride);
            CopySlice(w.Turret, w.TurretN, _turretBuffer, ref turretCount, MaxTurretInstances, stride);
            CopySlice(w.Shield, w.ShieldN, _shieldBuffer, ref shieldCount, ShieldCapacity, stride);
            CopySlice(w.Icon, w.IconN, _iconBuffer, ref iconCount, StrategicIconCapacity, stride);
            CopySlice(w.Bar, w.BarN, _overlayBarBuffer, ref barCount, OverlayBarCapacity, stride);
            CopySlice(w.LimbUnder, w.LimbUnderN, _limbUnderBuffer, ref limbUnderCount, KinematicsCapacity, stride);
            CopySlice(w.Over, w.OverN, _overBuffer, ref overCount, KinematicsCapacity, stride);
        }

        if (!ctx.FarZoomLod)
        {
            UnitStore store = ctx.Store;
            SimWorld world = ctx.World;
            float alphaInterp = ctx.AlphaInterp;
            for (int wi = 0; wi < workerCount; wi++)
            {
                var kSlots = _syncWorkers[wi].KinSlots;
                for (int k = 0; k < kSlots.Count; k++)
                {
                    int s = kSlots[k];
                    ref readonly UnitVisualSpec spec = ref _atlas!.GetVisualSpecRef(store.TypeId[s]);
                    if (spec.Kinematics == null) continue;
                    UnitKinematicsSpec kin = spec.Kinematics;
                    UnitKinematicsRuntime? kinRt = world.Kinematics.GetState(s);
                    float x0 = store.PrevPosX[s], x1 = store.PosX[s], y0 = store.PrevPosY[s], y1 = store.PosY[s];
                    float ux = x0 != x1 ? x0 + (x1 - x0) * alphaInterp : x1;
                    float uy = y0 != y1 ? y0 + (y1 - y0) * alphaInterp : y1;
                    float rawAng = kin.LockBodyRotationWithMainTurret ? store.TurretHeading[s] : store.Heading[s];
                    float hullRot = spec.IsBuilding ? 0f : (rawAng + MathF.PI * 0.5f);
                    int team = store.TeamId[s];
                    bool isEnemy = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamAlliances[team] != ViewerAlliance : world.Economy.GetTeam(team).Alliance != ViewerAlliance;
                    float r = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamR[team] : 1f;
                    float g = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamG[team] : 1f;
                    float b = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamB[team] : 1f;
                    UnitFlags uf = store.Flags[s];
                    bool submerged = (uf & UnitFlags.Submerged) != 0 || store.Height[s] <= -1.0f;
                    if (submerged) { r *= 0.45f; g *= 0.65f; b *= 0.95f; }
                    bool underConst = (uf & UnitFlags.UnderConstruction) != 0;
                    float alpha = underConst ? 0.58f : (submerged ? 0.55f : 1.0f);
                    float shX = spec.ShadowOffsetX + (spec.IsAir ? 10f : 2f);
                    float shY = spec.ShadowOffsetY + (spec.IsAir ? 14f : 3f);
                    WriteUnitKinematicsInstances(
                        store, s, spec, kin, kinRt, ux, uy, rawAng, hullRot, r, g, b, alpha, 1f,
                        underConst, false, (uf & UnitFlags.Selected) != 0, isEnemy, ctx.CamZoom, shX, shY, stride,
                        ref shadowCount, ref underCount, ref limbUnderCount, ref overCount, ref topDecalCount);
                }
            }

            int rigTotal = 0;
            for (int wi = 0; wi < workerCount; wi++)
            {
                var rSlots = _syncWorkers[wi].RigSlots;
                for (int ri = 0; ri < rSlots.Count && rigTotal < _rigSortSlots.Length; ri++)
                {
                    int s = rSlots[ri];
                    float y0 = store.PrevPosY[s], y1 = store.PosY[s];
                    _rigSortY[rigTotal] = y0 != y1 ? y0 + (y1 - y0) * alphaInterp : y1;
                    _rigSortSlots[rigTotal++] = s;
                }
            }
            if (rigTotal > 1)
                Array.Sort(_rigSortY, _rigSortSlots, 0, rigTotal);

            for (int ri = 0; ri < rigTotal; ri++)
            {
                int s = _rigSortSlots[ri];
                ref readonly UnitVisualSpec spec = ref _atlas!.GetVisualSpecRef(store.TypeId[s]);
                float x0 = store.PrevPosX[s], x1 = store.PosX[s], y0 = store.PrevPosY[s], y1 = store.PosY[s];
                float ux = x0 != x1 ? x0 + (x1 - x0) * alphaInterp : x1;
                float uy = y0 != y1 ? y0 + (y1 - y0) * alphaInterp : y1;
                int team = store.TeamId[s];
                float r = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamR[team] : 1f;
                float g = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamG[team] : 1f;
                float b = (uint)team < EconomyAndBuildSystem.MaxTeams ? _syncTeamB[team] : 1f;
                UnitFlags uf = store.Flags[s];
                bool submerged = (uf & UnitFlags.Submerged) != 0 || store.Height[s] <= -1.0f;
                if (submerged) { r *= 0.45f; g *= 0.65f; b *= 0.95f; }
                bool underConst = (uf & UnitFlags.UnderConstruction) != 0;
                float alpha = underConst ? 0.58f : (submerged ? 0.55f : 1.0f);
                float renderMode = store.ColorMode[s] == 5 ? (5f + (team & 31) * 16f) : store.ColorMode[s];

                WriteUnitModularRigInstances(
                    store, s, in spec, ux, uy, r, g, b, alpha, renderMode,
                    underConst, (uf & UnitFlags.Selected) != 0, stride,
                    ref hullCount, ref shadowCount, ref limbUnderCount, ref overCount);
            }
        }
    }

    private static void CopySlice(float[] src, int srcCount, float[] dst, ref int dstOffset, int maxCap, int stride)
    {
        if (srcCount <= 0) return;
        int avail = Math.Min(srcCount, maxCap - dstOffset);
        if (avail <= 0) return;
        Buffer.BlockCopy(src, 0, dst, dstOffset * stride * sizeof(float), avail * stride * sizeof(float));
        dstOffset += avail;
    }
}
