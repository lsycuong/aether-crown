using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

public partial class RwUnitBatchRenderer
{
    private const int MaxSyncWorkers = 12;
    private readonly int[] _syncCandSlots = new int[UnitStore.Capacity];
    private readonly SyncWorkerState[] _syncWorkers = CreateSyncWorkers();
    private SyncFrameContext _activeSyncCtx;
    private int _activeSyncSlice;
    private int _activeSyncCandCount;
    private Action<int>? _syncWorkerDispatch;

    private void DispatchParallelSyncWorker(int wIdx)
    {
        int s = wIdx * _activeSyncSlice;
        int e = Math.Min(_activeSyncCandCount, s + _activeSyncSlice);
        RunParallelSyncWorker(wIdx, s, e, in _activeSyncCtx);
    }

    private static SyncWorkerState[] CreateSyncWorkers()
    {
        var arr = new SyncWorkerState[MaxSyncWorkers];
        for (int i = 0; i < MaxSyncWorkers; i++)
            arr[i] = new SyncWorkerState();
        return arr;
    }

    private sealed class SyncWorkerState
    {
        public float[] Hull = Array.Empty<float>();
        public float[] Shadow = Array.Empty<float>();
        public float[] Back = Array.Empty<float>();
        public float[] Prod = Array.Empty<float>();
        public float[] Door = Array.Empty<float>();
        public float[] Turret = Array.Empty<float>();
        public float[] Shield = Array.Empty<float>();
        public float[] Icon = Array.Empty<float>();
        public float[] Bar = Array.Empty<float>();
        public float[] LimbUnder = Array.Empty<float>();
        public float[] Over = Array.Empty<float>();
        public readonly RigPartDrawCmd[] PartsScratch = new RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];

        public int[] PrevRigSlots = new int[256];
        public byte[] PrevRigArch = new byte[256];
        public float[] PrevRigX = new float[256];
        public float[] PrevRigY = new float[256];
        public float[] PrevRigSize = new float[256];
        public int[] PrevRigHull = new int[256];
        public byte[] PrevRigTeam = new byte[256];
        public int PrevRigN;

        public int HullN, ShadowN, BackN, ProdN, DoorN, TurretN, ShieldN, IconN, BarN, LimbUnderN, OverN;
        public readonly List<int> KinSlots = new(64);
        public readonly List<int> RigSlots = new(16);
        public readonly List<int> SelectedSlots = new(64);
        public readonly List<int> CargoSlots = new(16);
        public bool AnyMoving, AnyOverlayMoving;

        public void Reset()
        {
            HullN = ShadowN = BackN = ProdN = DoorN = TurretN = ShieldN = IconN = BarN = LimbUnderN = OverN = PrevRigN = 0;
            KinSlots.Clear();
            RigSlots.Clear();
            SelectedSlots.Clear();
            CargoSlots.Clear();
            AnyMoving = false;
            AnyOverlayMoving = false;
        }

        public void AddPrevRig(int slot, byte arch, float ux, float uy, float baseSize, int hullCell, byte team)
        {
            int idx = PrevRigN;
            if (idx >= PrevRigSlots.Length)
            {
                if (PrevRigSlots.Length >= 2048) return;
                int next = Math.Min(2048, PrevRigSlots.Length * 2);
                Array.Resize(ref PrevRigSlots, next);
                Array.Resize(ref PrevRigArch, next);
                Array.Resize(ref PrevRigX, next);
                Array.Resize(ref PrevRigY, next);
                Array.Resize(ref PrevRigSize, next);
                Array.Resize(ref PrevRigHull, next);
                Array.Resize(ref PrevRigTeam, next);
            }
            PrevRigSlots[idx] = slot;
            PrevRigArch[idx] = arch;
            PrevRigX[idx] = ux;
            PrevRigY[idx] = uy;
            PrevRigSize[idx] = baseSize;
            PrevRigHull[idx] = hullCell;
            PrevRigTeam[idx] = team;
            PrevRigN = idx + 1;
        }

        public static void EnsureCap(ref float[] buf, int neededIdx, int stride)
        {
            int req = (neededIdx + 1) * stride;
            if (buf.Length >= req) return;
            int cap = Math.Max(256 * stride, buf.Length * 2);
            while (cap < req) cap *= 2;
            Array.Resize(ref buf, cap);
        }
    }

    private readonly struct SyncFrameContext
    {
        public readonly UnitStore Store;
        public readonly SimWorld World;
        public readonly int[] CandArray;
        public readonly int CandCount;
        public readonly int Stride;
        public readonly int DoorCap;
        public readonly bool FogCheck;
        public readonly byte[]? FogGrid;
        public readonly int FogW;
        public readonly int FogH;
        public readonly float InvTw;
        public readonly float InvTh;
        public readonly bool ShowStrategicIcons;
        public readonly float StrategicZoomMult;
        public readonly bool FarZoomLod;
        public readonly bool FarBarLod;
        public readonly bool ShowHpSetting;
        public readonly bool ShowWaypointsSetting;
        public readonly bool ShowHpChanges;
        public readonly float ViewMinX, ViewMaxX, ViewMinY, ViewMaxY;
        public readonly float BarMinX, BarMaxX, BarMinY, BarMaxY;
        public readonly float AlphaInterp;
        public readonly bool HasAnyCargo;
        public readonly float CamZoom;

        public SyncFrameContext(
            UnitStore store, SimWorld world, int[] candArray, int candCount, int stride, int doorCap,
            bool fogCheck, byte[]? fogGrid, int fogW, int fogH, float invTw, float invTh,
            bool showStrategicIcons, float strategicZoomMult, bool farZoomLod, bool farBarLod,
            bool showHpSetting, bool showWaypointsSetting, bool showHpChanges,
            float vMinX, float vMaxX, float vMinY, float vMaxY,
            float bMinX, float bMaxX, float bMinY, float bMaxY,
            float alphaInterp, bool hasAnyCargo, float camZoom)
        {
            Store = store; World = world; CandArray = candArray; CandCount = candCount; Stride = stride; DoorCap = doorCap;
            FogCheck = fogCheck; FogGrid = fogGrid; FogW = fogW; FogH = fogH; InvTw = invTw; InvTh = invTh;
            ShowStrategicIcons = showStrategicIcons; StrategicZoomMult = strategicZoomMult; FarZoomLod = farZoomLod; FarBarLod = farBarLod;
            ShowHpSetting = showHpSetting; ShowWaypointsSetting = showWaypointsSetting; ShowHpChanges = showHpChanges;
            ViewMinX = vMinX; ViewMaxX = vMaxX; ViewMinY = vMinY; ViewMaxY = vMaxY;
            BarMinX = bMinX; BarMaxX = bMaxX; BarMinY = bMinY; BarMaxY = bMaxY;
            AlphaInterp = alphaInterp; HasAnyCargo = hasAnyCargo; CamZoom = camZoom;
        }
    }

    private void RunParallelSyncWorker(int workerIdx, int start, int end, in SyncFrameContext ctx)
    {
        SyncWorkerState w = _syncWorkers[workerIdx];
        w.Reset();

        UnitStore store = ctx.Store;
        SimWorld world = ctx.World;
        int[] cand = ctx.CandArray;
        int stride = ctx.Stride;
        float alphaInterp = ctx.AlphaInterp;

        float[] px = store.PosX, py = store.PosY, prevX = store.PrevPosX, prevY = store.PrevPosY;
        float[] vx = store.VelX, vy = store.VelY;
        float[] heading = store.Heading, turretHeading = store.TurretHeading, timeAlive = store.TimeAlive;
        ushort[] typeIds = store.TypeId;
        int[] teams = store.TeamId;
        byte[] colorModes = store.ColorMode;
        UnitFlags[] flags = store.Flags;

        int[] teamAlliances = _syncTeamAlliances;
        float[] teamR = _syncTeamR, teamG = _syncTeamG, teamB = _syncTeamB;

        byte viewArena = ViewArenaId;
        byte[] arenaIds = store.ArenaId;

        for (int i = start; i < end; i++)
        {
            int s = cand[i];
            if (arenaIds[s] != viewArena) continue;
            UnitFlags uf = flags[s];
            if ((uf & UnitFlags.CarriedInTransport) != 0) continue;

            float x1 = px[s], y1 = py[s];
            float x0 = prevX[s], y0 = prevY[s];
            bool moved = x0 != x1 || y0 != y1;
            float ux = moved ? x0 + (x1 - x0) * alphaInterp : x1;
            float uy = moved ? y0 + (y1 - y0) * alphaInterp : y1;
            if (ux < ctx.ViewMinX || ux > ctx.ViewMaxX || uy < ctx.ViewMinY || uy > ctx.ViewMaxY) continue;

            if (moved) w.AnyMoving = true;

            ref readonly UnitVisualSpec spec = ref (_atlas != null ? ref _atlas.GetVisualSpecRef(typeIds[s]) : ref UnitVisualSpec.Default);

            bool submerged = (uf & UnitFlags.Submerged) != 0 || store.Height[s] <= -1.0f;
            int team = teams[s];
            bool isEnemy = (uint)team < EconomyAndBuildSystem.MaxTeams
                ? teamAlliances[team] != ViewerAlliance
                : world.Economy.GetTeam(team).Alliance != ViewerAlliance;

            if (ctx.FogCheck && isEnemy)
            {
                if (submerged && !CombatSystem.IsSubmergedVisibleToAlliance(world, s, ViewerAlliance))
                    continue;
                int ftx = Math.Clamp((int)(ux * ctx.InvTw), 0, ctx.FogW - 1);
                int fty = Math.Clamp((int)(uy * ctx.InvTh), 0, ctx.FogH - 1);
                byte fogSt = ctx.FogGrid != null ? ctx.FogGrid[fty * ctx.FogW + ftx] : world.Fog.GetTileState(ViewerAlliance, ftx, fty);
                if (fogSt != FogOfWarSystem.StateVisible)
                    continue;
            }

            UnitKinematicsSpec? kin = !ctx.FarZoomLod ? spec.Kinematics : null;
            UnitKinematicsRuntime? kinRt = kin != null ? world.Kinematics.GetState(s) : null;
            float rawAng = (kin != null && kin.LockBodyRotationWithMainTurret) ? turretHeading[s] : heading[s];
            float hullRot = spec.IsBuilding ? 0f : (rawAng + MathF.PI * 0.5f);

            float baseR, baseG, baseB;
            if ((uint)team < EconomyAndBuildSystem.MaxTeams) { baseR = teamR[team]; baseG = teamG[team]; baseB = teamB[team]; }
            else { RwColorRgb col = RwTeamColors.GetColor(team); baseR = col.R / 255f; baseG = col.G / 255f; baseB = col.B / 255f; }
            float r = baseR, g = baseG, b = baseB;
            if (submerged) { r *= 0.45f; g *= 0.65f; b *= 0.95f; }
            bool underConst = (uf & UnitFlags.UnderConstruction) != 0;
            float alpha = underConst ? 0.58f : (submerged ? 0.55f : 1.0f);
            bool selected = (uf & UnitFlags.Selected) != 0;

            bool drawSelRing = selected && !(SkipRealmActors && world.Actors.UnitProfiles[s].Enabled != 0);
            if (ux >= ctx.BarMinX && ux <= ctx.BarMaxX && uy >= ctx.BarMinY && uy <= ctx.BarMaxY)
            {
                float ringR = MathF.Max(store.Radius[s], spec.VisualHalfExtent * 0.85f) + 3f;
                EmitWorkerOverlayBar(w, store, world, s, ux, uy, ringR, selected, drawSelRing, underConst, ctx.ShowHpSetting, spec.ShowHealthBar, ctx.FarBarLod, ctx.ShowHpChanges, ctx.CamZoom, stride);
                if (selected && ctx.ShowWaypointsSetting)
                {
                    OrderType ord = store.Order[s];
                    if (ord is OrderType.Move or OrderType.AttackMove or OrderType.AttackTarget or OrderType.Patrol or OrderType.Guard or OrderType.LoadCargo or OrderType.Build or OrderType.Repair or OrderType.Reclaim ||
                        (spec.IsBuilding && world.Economy.TryGetFactoryRally(s, out _, out _)))
                    {
                        w.SelectedSlots.Add(s);
                        if (moved || ord == OrderType.AttackTarget) w.AnyOverlayMoving = true;
                    }
                }
                if (!underConst && ((ctx.HasAnyCargo && world.Economy.GetCargoCount(s) > 0) || (selected && spec.CanCarryCargo)))
                {
                    w.CargoSlots.Add(s);
                    if (moved) w.AnyOverlayMoving = true;
                }
            }

            if (SkipRealmActors && world.Actors.UnitProfiles[s].Enabled != 0)
            {
                if (ctx.ShowStrategicIcons && _atlas != null &&
                    (ctx.CandCount <= 4500 || spec.IsBuilding || spec.IsAir || (uf & UnitFlags.Experimental) != 0) &&
                    world.Registry?.GetUnitById(typeIds[s]) is { } realmIconDef)
                {
                    var iconSpec = _atlas.GetStrategicIconSpec(realmIconDef);
                    if (iconSpec.Cell > 0)
                    {
                        SyncWorkerState.EnsureCap(ref w.Icon, w.IconN, stride);
                        WriteInstance(w.Icon, w.IconN++, stride, iconSpec.QuadSize * ctx.StrategicZoomMult, 0f, ux, uy, r, g, b, 0.95f, 4f, iconSpec.Cell, 0f);
                    }
                }
                continue;
            }

            bool isCommander = (store.CustomFlags[s] & UnitStore.CustomFlagCommander) != 0;
            if (isCommander)
            {
                if (ux >= ctx.BarMinX && ux <= ctx.BarMaxX && uy >= ctx.BarMinY && uy <= ctx.BarMaxY)
                {
                    float ringR = MathF.Max(store.Radius[s], 16f) + 3f;
                    EmitWorkerOverlayBar(w, store, world, s, ux, uy, ringR, selected, false, underConst, ctx.ShowHpSetting, true, ctx.FarBarLod, ctx.ShowHpChanges, ctx.CamZoom, stride);
                    if (selected && ctx.ShowWaypointsSetting)
                    {
                        OrderType ord = store.Order[s];
                        if (ord is OrderType.Move or OrderType.AttackMove or OrderType.Patrol or OrderType.Guard or OrderType.AttackTarget)
                        {
                            w.SelectedSlots.Add(s);
                            if (moved || ord == OrderType.AttackTarget) w.AnyOverlayMoving = true;
                        }
                    }
                }
                continue;
            }

            int hullCell = spec.HullCell;
            float hullSize = spec.HullQuadSize;
            bool flipX = false;
            float renderMode = colorModes[s] == 5 ? (5f + (team & 31) * 16f) : colorModes[s];
            if (spec.IsDirectional8)
            {
                hullRot = 0f;
                float speedSq = vx[s] * vx[s] + vy[s] * vy[s];
                float fdx, fdy;
                if (speedSq > 9f)
                {
                    fdx = vx[s];
                    fdy = vy[s];
                }
                else if (store.TargetSlot[s] >= 0 && (uint)store.TargetSlot[s] < UnitStore.Capacity &&
                         (flags[store.TargetSlot[s]] & UnitFlags.Active) != 0)
                {
                    fdx = px[store.TargetSlot[s]] - ux;
                    fdy = py[store.TargetSlot[s]] - uy;
                }
                else
                {
                    fdx = MathF.Cos(rawAng);
                    fdy = MathF.Sin(rawAng);
                }
                SimCore.Colony.ColonySimulationSystem.ComputeFacing5(fdx, fdy, out byte dir5, out byte fx);
                flipX = fx != 0;
                int cols = Math.Max(1, (int)spec.DirActionCols);
                float sinceAtk = timeAlive[s] - store.LastAttackTime[s];
                int actionCol = (sinceAtk >= 0f && sinceAtk < 0.34f && cols >= 4)
                    ? 3
                    : (speedSq > 9f && cols >= 3 ? (1 + (((int)(timeAlive[s] * 7f)) & 1)) : 0);
                if (!underConst)
                    hullCell += dir5 * cols + Math.Min(actionCol, cols - 1);
            }
            else if (spec.HullFrameCount > 1 || kinRt != null || kin?.GraphicsAnim != null)
            {
                float speedSq = vx[s] * vx[s] + vy[s] * vy[s];
                var animEval = SpriteAnimationEval.Evaluate(
                    kin?.GraphicsAnim, timeAlive[s], store.LastAttackTime[s], speedSq, spec.IsBuilding,
                    spec.HullFrameCount, kinRt?.BodyFrameOverride ?? -1f, kinRt?.BodyScale ?? 1f);
                hullCell += underConst ? 0 : animEval.FrameIndex;
                hullSize *= animEval.Scale;
            }
            float rotCos = MathF.Cos(hullRot), rotSin = MathF.Sin(hullRot);
            float hCos = rotCos * hullSize, hSin = rotSin * hullSize;

            // Subtle StatusMask visual indicator on unit tint
            byte stMask = store.StatusMask[s];
            if (stMask != 0 && colorModes[s] == 5)
            {
                // Preserve clean FactionPaletteLUT colors; only shift slightly for readable status feedback
                if ((stMask & (byte)UnitStatusFlags.Burn) != 0) { r = MathF.Min(1.3f, r * 1.25f); g *= 0.80f; b *= 0.65f; }
                else if ((stMask & (byte)UnitStatusFlags.Chill) != 0) { r *= 0.72f; g = MathF.Min(1.2f, g * 1.05f); b = MathF.Min(1.35f, b * 1.28f); }
                else if ((stMask & (byte)UnitStatusFlags.Shock) != 0) { r *= 0.78f; g = MathF.Min(1.25f, g * 1.12f); b = MathF.Min(1.4f, b * 1.35f); }
                else if ((stMask & (byte)UnitStatusFlags.Corrode) != 0) { r *= 0.78f; g = MathF.Min(1.25f, g * 1.18f); b *= 0.72f; }
                else if ((stMask & (byte)UnitStatusFlags.Sanctified) != 0) { r = MathF.Min(1.2f, r * 1.15f); g = MathF.Min(1.2f, g * 1.12f); b *= 0.90f; }
            }

            bool useModularRig = spec.HasModularRig && !ctx.FarZoomLod && _atlas?.HasModularRigParts == true;
            if (useModularRig)
            {
                EvaluateModularRigToWorker(w, store, s, in spec, ux, uy, r, g, b, alpha, renderMode, underConst, selected, stride);
            }
            else
            {
                SyncWorkerState.EnsureCap(ref w.Hull, w.HullN, stride);
                WriteInstance(w.Hull, w.HullN++, stride, hCos, hSin, ux, uy, r, g, b, alpha, renderMode, hullCell, selected ? 0.14f : 0f, flipX);
            }
            if (kin != null) w.KinSlots.Add(s);

            if (ctx.ShowStrategicIcons && _atlas != null &&
                (ctx.CandCount <= 4500 || spec.IsBuilding || spec.IsAir || (uf & UnitFlags.Experimental) != 0) &&
                world.Registry?.GetUnitById(typeIds[s]) is { } iconDef)
            {
                var iconSpec = _atlas.GetStrategicIconSpec(iconDef);
                if (iconSpec.Cell > 0)
                {
                    SyncWorkerState.EnsureCap(ref w.Icon, w.IconN, stride);
                    WriteInstance(w.Icon, w.IconN++, stride, iconSpec.QuadSize * ctx.StrategicZoomMult, 0f, ux, uy, r, g, b, 0.95f, 4f, iconSpec.Cell, 0f);
                }
            }

            if (!ctx.FarZoomLod && spec.HasBack)
            {
                SyncWorkerState.EnsureCap(ref w.Back, w.BackN, stride);
                WriteInstance(w.Back, w.BackN++, stride, spec.BackQuadSize, 0f, ux, uy, 1f, 1f, 1f, alpha, 0f, spec.BackCell, 0f);

                float doorOpen = spec.IsBuilding && !underConst ? world.Economy.GetFactoryDoorOpenProgress(s) : 0f;
                if (spec.IsBuilding && !underConst && world.Economy.TryGetHeadQueueItem(s, out ushort prodTypeId, out float prodProg))
                {
                    ref readonly UnitVisualSpec pSpec = ref (_atlas != null ? ref _atlas.GetVisualSpecRef(prodTypeId) : ref UnitVisualSpec.Default);
                    if (pSpec.HullQuadSize > 0f)
                    {
                        float pScale = pSpec.HullQuadSize * MathF.Min(0.88f, 0.50f + 0.38f * prodProg);
                        float slideY = uy + spec.ProducingBayOffsetY - 4f + doorOpen * 10f;
                        SyncWorkerState.EnsureCap(ref w.Prod, w.ProdN, stride);
                        WriteInstance(w.Prod, w.ProdN++, stride, pScale, 0f, ux, slideY, baseR, baseG, baseB, 0.45f + 0.52f * prodProg, colorModes[s], pSpec.HullCell, 0f);
                    }
                }
                if (spec.HasDoor)
                {
                    float doorY = uy + Mathf.Lerp(spec.DoorClosedOffsetY, spec.DoorOpenOffsetY, doorOpen);
                    SyncWorkerState.EnsureCap(ref w.Door, w.DoorN, stride);
                    WriteInstance(w.Door, w.DoorN++, stride, spec.DoorQuadSize, 0f, ux + spec.DoorOffsetX, doorY, r, g, b, alpha, colorModes[s], spec.DoorCell, 0f);
                }
            }

            if (!ctx.FarZoomLod && !underConst && !submerged && !useModularRig)
            {
                float shOffX = spec.ShadowOffsetX + (spec.IsAir ? 10f : 2f);
                float shOffY = spec.ShadowOffsetY + (spec.IsAir ? 14f : (spec.IsDirectional8 ? 6f : 3f));
                SyncWorkerState.EnsureCap(ref w.Shadow, w.ShadowN, stride);
                WriteInstance(w.Shadow, w.ShadowN++, stride, hCos, hSin, ux + shOffX, uy + shOffY, 0f, 0f, 0f, spec.IsAir ? 0.28f : 0.36f, 3f, hullCell, 0f, flipX);
            }

            if (!ctx.FarZoomLod || (uf & UnitFlags.Experimental) != 0 || spec.IsBuilding)
            {
                if (spec.MultiTurrets != null && world.Registry?.GetUnitById(typeIds[s]) is { } unitDef)
                {
                    for (int t = 0; t < spec.MultiTurrets.Length; t++)
                    {
                        TurretVisualSpec mt = spec.MultiTurrets[t];
                        if (mt.Cell <= 0 || mt.QuadSize <= 0f) continue;
                        float tAng = world.Combat.ComputeTurretWorldMount(store, unitDef, s, t, out float mx, out float my);
                        if (moved) { mx += ux - x1; my += uy - y1; }
                        if (mt.DrawOffsetX != 0f || mt.DrawOffsetY != 0f)
                        {
                            float c = MathF.Cos(tAng), sn = MathF.Sin(tAng);
                            mx += c * mt.DrawOffsetY - sn * mt.DrawOffsetX;
                            my += sn * mt.DrawOffsetY + c * mt.DrawOffsetX;
                        }
                        float turRot = tAng + MathF.PI * 0.5f;
                        SyncWorkerState.EnsureCap(ref w.Turret, w.TurretN, stride);
                        WriteInstance(w.Turret, w.TurretN++, stride, MathF.Cos(turRot) * mt.QuadSize, MathF.Sin(turRot) * mt.QuadSize, mx, my, r, g, b, alpha, colorModes[s], mt.Cell, 0f);
                    }
                }
                else if (spec.HasTurret)
                {
                    // hullRot = rawAng + PI/2 => cos(rawAng) = sin(hullRot), sin(rawAng) = -cos(hullRot)
                    float mx = ux + rotSin * spec.TurretOffsetY + rotCos * spec.TurretOffsetX;
                    float my = uy - rotCos * spec.TurretOffsetY + rotSin * spec.TurretOffsetX;
                    float turRot = turretHeading[s] + MathF.PI * 0.5f;
                    SyncWorkerState.EnsureCap(ref w.Turret, w.TurretN, stride);
                    WriteInstance(w.Turret, w.TurretN++, stride, MathF.Cos(turRot) * spec.TurretQuadSize, MathF.Sin(turRot) * spec.TurretQuadSize, mx, my, r, g, b, alpha, colorModes[s], spec.TurretCell, 0f);
                }
            }

            if (spec.HasShield && !underConst && store.Shield[s] > 0.5f)
            {
                float hitPulse = Math.Clamp(store.ShieldHitTimer[s] * 4f, 0f, 1f);
                float shRot = hullRot + MathF.Sin(timeAlive[s] * 2.5f + s) * 0.08f;
                float shSize = spec.ShieldQuadSize * (1.0f + hitPulse * 0.08f);
                float shAlpha = 0.26f + 0.52f * hitPulse;
                SyncWorkerState.EnsureCap(ref w.Shield, w.ShieldN, stride);
                WriteInstance(w.Shield, w.ShieldN++, stride, MathF.Cos(shRot) * shSize, MathF.Sin(shRot) * shSize, ux, uy, 0.55f + 0.45f * hitPulse, 0.85f, 1.0f, shAlpha, 4f, spec.ShieldCell, hitPulse * 0.5f);
            }
        }
    }
}
