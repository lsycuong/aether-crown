using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

/// <summary>
/// GPU MultiMesh projectile renderer (using real RW projectile sprite sheets) + batched explosions,
/// shockwaves, scorch decals, animated jagged lightning (20-segment jittered O[20]), textured beams,
/// muzzle flashes, missile smoke trails, and water wakes with Fog-of-War filtering.
/// </summary>
public partial class RwVfxRenderer : Node2D
{
    private const int FloatsPerInstance = 16;
    private const int InitialProjCapacity = 256;

    private MultiMeshInstance2D _projMeshNode = null!;
    private MultiMesh _projMesh = null!;
    private float[] _projBuffer = Array.Empty<float>();
    private int _stride = FloatsPerInstance;
    private int _projLowFrames;
    private bool _hadDrawContentLastFrame;

    private sealed class ActiveVisualFx
    {
        public VfxEvent Event;
        public float Remaining;
        public readonly float[] LightningJitter = new float[20];
        public float JitterRefreshTimer;
    }

    private readonly List<ActiveVisualFx> _activeFx = new(768);
    private readonly Stack<ActiveVisualFx> _fxPool = new(768);
    private readonly Random _rng = new(1337);
    private int _consumedVfxCount;
    private float _wakeTimer;
    private SimWorld? _world;
    private RwAssetVfs? _vfs;
    private RwUnitRegistry? _registry;
    private RwMegaAtlas? _atlas;
    private RwCamera? _camera;
    private RwGameSettings? _settings;

    public bool FilterByFog { get; set; }
    public int ViewerAlliance { get; set; }
    public float RenderAlpha { get; set; } = 1f;

    public void BindCamera(RwCamera camera) => _camera = camera;
    public void BindAtlas(RwMegaAtlas atlas) => _atlas = atlas;
    public void BindSettings(RwGameSettings settings) => _settings = settings;

    private ActiveVisualFx AcquireVisualFx(in VfxEvent ev, float remaining)
    {
        ActiveVisualFx fx = _fxPool.Count > 0 ? _fxPool.Pop() : new ActiveVisualFx();
        fx.Event = ev;
        fx.Remaining = remaining;
        fx.JitterRefreshTimer = 0f;
        return fx;
    }

    public override void _Ready()
    {
        ZIndex = 7;

        Shader shader = ResourceLoader.Load<Shader>("res://shaders/rw_unit_instanced.gdshader");
        _projMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new Vector2(1f, 1f) },
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = InitialProjCapacity,
            VisibleInstanceCount = 0
        };

        int actualLen = _projMesh.Buffer.Length;
        if (actualLen > 0 && actualLen % InitialProjCapacity == 0)
            _stride = actualLen / InitialProjCapacity;
        _projBuffer = new float[InitialProjCapacity * _stride];

        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("use_instance_color", true);
        mat.SetShaderParameter("use_mega_atlas", _projAtlasTex != null);
        mat.SetShaderParameter("atlas_grid_cols", (float)ProjAtlasGrid);

        _projMeshNode = new MultiMeshInstance2D
        {
            Name = "ProjectilesMultiMesh",
            Multimesh = _projMesh,
            Texture = _projAtlasTex,
            Material = mat,
            TextureFilter = TextureFilterEnum.Nearest
        };
        AddChild(_projMeshNode);
        InitTelegraphPass();
        InitScorchPass(shader);
        InitDisplacementPass();
        InitRealmCombatBatches();
    }

    public void BindWorld(SimWorld world)
    {
        _world = world;
        _consumedVfxCount = 0;
        _consumedCustomFxCount = 0;
        for (int i = 0; i < _activeFx.Count; i++)
            _fxPool.Push(_activeFx[i]);
        _activeFx.Clear();
        ClearCustomParticles();
        ResetScorchCache();
        ClearDisplacementWaves();
    }

    public override void _Process(double delta)
    {
        if (_world == null) return;
        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            ProcessVfxCore(delta);
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.Vfx, perfTs);
        }
    }

    private void ProcessVfxCore(double delta)
    {
        if (_world == null) return;

        ProjectileStore ps = _world.Combat.Projectiles;
        int pCount = ps.ActiveCount;
        int visibleProj = 0;
        bool fogCheck = FilterByFog && _world.Fog.FogEnabled && _world.CurrentMap != null;
        Rect2 viewRect = _camera != null
            ? _camera.GetVisibleWorldRect().Grow(320f)
            : new Rect2(-1000000f, -1000000f, 2000000f, 2000000f);
        float vMinX = viewRect.Position.X, vMaxX = viewRect.End.X;
        float vMinY = viewRect.Position.Y, vMaxY = viewRect.End.Y;

        if (pCount > 0)
        {
            Span<int> teamAlliances = stackalloc int[EconomyAndBuildSystem.MaxTeams];
            if (fogCheck) _world.Economy.FillTeamAlliances(teamAlliances);

            const float fixedStep = 1f / 30f;
            float backDt = (1f - Math.Clamp(RenderAlpha, 0f, 1f)) * fixedStep;
            int stride = _stride;
            for (int i = 0; i < pCount; i++)
            {
                int slot = ps.ActiveIndices[i];
                if (ps.Invisible[slot]) continue;
                float pxPos = ps.X[slot], pyPos = ps.Y[slot];
                if (backDt > 0.0001f && ps.Life[slot] > fixedStep)
                {
                    pxPos -= ps.Vx[slot] * backDt;
                    pyPos -= ps.Vy[slot] * backDt;
                }
                if (pxPos < vMinX || pxPos > vMaxX || pyPos < vMinY || pyPos > vMaxY) continue;
                if (fogCheck)
                {
                    int pTeam = ps.TeamId[slot];
                    int pAlly = (uint)pTeam < EconomyAndBuildSystem.MaxTeams ? teamAlliances[pTeam] : _world.Economy.GetTeam(pTeam).Alliance;
                    if (pAlly != ViewerAlliance)
                    {
                        int ptx = _world.Pathing.WorldToTileX(pxPos);
                        int pty = _world.Pathing.WorldToTileY(pyPos);
                        if (_world.Fog.GetTileState(ViewerAlliance, ptx, pty) != FogOfWarSystem.StateVisible)
                            continue;
                    }
                }

                float ang = MathF.Atan2(ps.Vy[slot], ps.Vx[slot]) + MathF.PI * 0.5f;
                float cell = ResolveProjectileAtlasCell(ps, slot, out float quadPx);
                float sc = quadPx * ps.DrawSize[slot];
                float cos = MathF.Cos(ang) * sc;
                float sin = MathF.Sin(ang) * sc;

                uint rgba = ps.ColorRgba[slot];
                float cr = ((rgba >> 24) & 0xFF) / 255f;
                float cg = ((rgba >> 16) & 0xFF) / 255f;
                float cb = ((rgba >> 8) & 0xFF) / 255f;
                float ca = (rgba & 0xFF) / 255f;
                if (ps.HitsUnderwater[slot] && ps.Kind[slot] == ProjectileKind.Torpedo) ca *= 0.72f;

                if (visibleProj >= _projMesh.InstanceCount)
                {
                    int nextCap = Math.Min(ProjectileStore.Capacity, Math.Max(InitialProjCapacity, _projMesh.InstanceCount * 2));
                    if (_projBuffer.Length < nextCap * stride)
                        Array.Resize(ref _projBuffer, nextCap * stride);
                    _projMesh.InstanceCount = nextCap;
                }

                int off = visibleProj * stride;
                _projBuffer[off + 0] = cos; _projBuffer[off + 1] = -sin; _projBuffer[off + 2] = 0f; _projBuffer[off + 3] = pxPos;
                _projBuffer[off + 4] = sin; _projBuffer[off + 5] = cos;  _projBuffer[off + 6] = 0f; _projBuffer[off + 7] = pyPos;
                if (stride >= 12) { _projBuffer[off + 8] = cr; _projBuffer[off + 9] = cg; _projBuffer[off + 10] = cb; _projBuffer[off + 11] = ca; }
                if (stride >= 16) { _projBuffer[off + 12] = 4f; _projBuffer[off + 13] = cell; _projBuffer[off + 14] = 0f; _projBuffer[off + 15] = 0f; }
                visibleProj++;
            }
            _projMesh.VisibleInstanceCount = visibleProj;
            if (visibleProj > 0)
            {
                if (_projMesh.InstanceCount > InitialProjCapacity && visibleProj <= (_projMesh.InstanceCount >> 2) && (++_projLowFrames % 90) == 0)
                {
                    int nextCap = InitialProjCapacity;
                    while (nextCap < visibleProj) nextCap *= 2;
                    if (nextCap < _projMesh.InstanceCount)
                    {
                        var shrunk = new float[nextCap * stride];
                        Array.Copy(_projBuffer, shrunk, visibleProj * stride);
                        _projBuffer = shrunk;
                        _projMesh.InstanceCount = nextCap;
                    }
                }
                RenderingServer.MultimeshSetBuffer(_projMesh.GetRid(), _projBuffer);
            }
        }
        else _projMesh.VisibleInstanceCount = 0;

        var srcVfx = _world.Combat.RecentVfx;
        if (srcVfx.Count < _consumedVfxCount) _consumedVfxCount = 0;
        bool heavyBattleBudget = pCount > 1500 || _activeFx.Count >= 384;
        while (_consumedVfxCount < srcVfx.Count)
        {
            var ev = srcVfx[_consumedVfxCount++];
            if (ev.Kind == VfxKind.ShockwaveDisplacement)
            {
                SpawnDisplacementWave(ev);
                continue;
            }
            if (_activeFx.Count >= 768) continue;
            if (heavyBattleBudget && ev.Kind is VfxKind.SmokeTrail or VfxKind.WaterWake or VfxKind.MuzzleFlash)
            {
                if (_activeFx.Count >= 384 || (_consumedVfxCount & 3) != 0)
                    continue;
            }
            if (ev.Kind is VfxKind.MuzzleFlash or VfxKind.SmokeTrail or VfxKind.WaterWake or VfxKind.WaterSplash)
            {
                if (ev.X1 < vMinX || ev.X1 > vMaxX || ev.Y1 < vMinY || ev.Y1 > vMaxY)
                    continue;
            }
            ActiveVisualFx fx = AcquireVisualFx(in ev, ev.DurationSec);
            if (ev.Kind == VfxKind.Lightning) RegenerateLightningJitter(fx);
            _activeFx.Add(fx);
        }

        float fdt = (float)delta;
        StepDisplacementWaves(fdt);
        _wakeTimer += fdt;
        if (_wakeTimer >= 0.14f)
        {
            _wakeTimer = 0f;
            EmitWaterWakes();
        }

        for (int i = _activeFx.Count - 1; i >= 0; i--)
        {
            ActiveVisualFx fx = _activeFx[i];
            fx.Remaining -= fdt;
            if (fx.Remaining <= 0f)
            {
                _fxPool.Push(fx);
                int last = _activeFx.Count - 1;
                if (i != last) _activeFx[i] = _activeFx[last];
                _activeFx.RemoveAt(last);
                continue;
            }
            if (fx.Event.Kind == VfxKind.Lightning)
            {
                fx.JitterRefreshTimer += fdt;
                if (fx.JitterRefreshTimer >= 0.067f) { fx.JitterRefreshTimer = 0f; RegenerateLightningJitter(fx); }
            }
        }
        StepCustomParticles(fdt);
        SyncScorchMesh();
        UpdateTelegraphDecals();
        ProcessRealmCombatBatches(vMinX, vMaxX, vMinY, vMaxY, out bool hasRealmCanvasDraw);

        bool hasDraw = _activeFx.Count > 0 || _customParticles.Count > 0 || HasActiveBuilderBeams() || hasRealmCanvasDraw;
        if (hasDraw || _hadDrawContentLastFrame)
            QueueRedraw();
        _hadDrawContentLastFrame = hasDraw;
    }

    private bool HasActiveBuilderBeams()
        => _world != null && _world.Economy.ActiveBuilderBeamSlots.Count > 0;

    public override void _Draw()
    {
        if (_world == null) return;
        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            DrawVfxCore();
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.Vfx, perfTs);
        }
    }

    private void DrawVfxCore()
    {
        if (_world == null) return;

        Rect2 vfxView = _camera != null
            ? _camera.GetVisibleWorldRect().Grow(340f)
            : new Rect2(-1000000f, -1000000f, 2000000f, 2000000f);
        float vxMin = vfxView.Position.X, vxMax = vfxView.End.X;
        float vyMin = vfxView.Position.Y, vyMax = vfxView.End.Y;

        // 1. Nano repair/build/reclaim beams (tracked sparse builder list)
        UnitStore store = _world.Store;
        var beamSlots = _world.Economy.ActiveBuilderBeamSlots;
        if (beamSlots.Count > 0)
        {
            float pulse = 0.65f + 0.35f * MathF.Sin((float)Time.GetTicksMsec() * 0.02f);
            for (int i = 0; i < beamSlots.Count; i++)
            {
                int s = beamSlots[i];
                if ((store.Flags[s] & UnitFlags.Active) == 0) continue;
                OrderType ord = store.Order[s];
                if (ord is not (OrderType.Build or OrderType.Repair or OrderType.Reclaim)) continue;
                float bx = store.PosX[s], by = store.PosY[s];
                if (bx < vxMin || bx > vxMax || by < vyMin || by > vyMax) continue;
                if (_world.Economy.GetTeam(store.TeamId[s]).Alliance != ViewerAlliance &&
                    !IsFogTileVisible(bx, by))
                    continue;
                int ts = store.TargetSlot[s];
                Vector2 pTo;
                float maxBeamDist;
                if (ts >= 0 && store.IsAlive(new UnitHandle(ts, store.TargetGen[s])))
                {
                    pTo = new Vector2(store.PosX[ts], store.PosY[ts]);
                    maxBeamDist = 260f + store.Radius[ts];
                }
                else if (ord == OrderType.Reclaim && _world.Economy.TryGetBuilderReclaimTileWorldPos(_world, s, out float rtx, out float rty))
                {
                    pTo = new Vector2(rtx, rty);
                    maxBeamDist = 260f;
                }
                else continue;

                float dx = pTo.X - bx, dy = pTo.Y - by;
                if (dx * dx + dy * dy > maxBeamDist * maxBeamDist) continue;

                bool isBay = (store.Flags[s] & UnitFlags.Building) != 0;
                Vector2 pFrom = isBay && ord == OrderType.Repair ? new(bx, by - 33f) : new(bx, by);
                DrawLine(pFrom, pTo, ord == OrderType.Reclaim ? new Color(1f, 0.38f, 0.12f, 0.35f * pulse) : new Color(0.22f, 1f, 0.45f, 0.35f * pulse), 4.5f);
                DrawLine(pFrom, pTo, ord == OrderType.Reclaim ? new Color(1f, 0.72f, 0.28f, 0.92f) : new Color(0.55f, 1f, 0.72f, 0.92f), 1.6f);
                DrawCircle(pTo, 4.5f * pulse, ord == OrderType.Reclaim ? new Color(1f, 0.72f, 0.28f, 0.92f) : new Color(0.55f, 1f, 0.72f, 0.92f));
            }
        }

        // 2. Custom INI [effect_*] drawUnderUnits pass
        DrawCustomParticles(drawUnderUnitsPass: true);

        // 3. Active VFX queue (zero-alloc indexed loop + view cull)
        for (int i = 0; i < _activeFx.Count; i++)
        {
            ActiveVisualFx fx = _activeFx[i];
            VfxEvent e = fx.Event;
            bool inView = (e.X1 >= vxMin && e.X1 <= vxMax && e.Y1 >= vyMin && e.Y1 <= vyMax) ||
                          (e.X2 >= vxMin && e.X2 <= vxMax && e.Y2 >= vyMin && e.Y2 <= vyMax);
            if (!inView) continue;
            if (!IsFogTileVisible(e.X1, e.Y1) && !IsFogTileVisible(e.X2, e.Y2)) continue;
            float tNorm = 1f - Math.Clamp(fx.Remaining / MathF.Max(0.01f, e.DurationSec), 0f, 1f);
            float alpha = Math.Clamp(1f - tNorm, 0f, 1f);
            Vector2 p1 = new(e.X1, e.Y1), p2 = new(e.X2, e.Y2);
            Color tint = UnpackRgba(e.ColorRgba, alpha);

            switch (e.Kind)
            {
                case VfxKind.Beam:
                    DrawTexturedBeam(e, p1, p2, tint, alpha);
                    break;
                case VfxKind.Lightning:
                    DrawAnimatedLightning(fx, p1, p2, tint, alpha, tNorm);
                    break;
                case VfxKind.LaserIntercept:
                    DrawLine(p1, p2, new Color(0.25f, 1f, 0.9f, alpha * 0.45f), 5f);
                    DrawLine(p1, p2, new Color(0.75f, 1f, 1f, alpha), 1.8f);
                    break;
                case VfxKind.AntiNukeIntercept:
                    DrawLine(p1, p2, new Color(0.4f, 0.95f, 1f, alpha), 4.5f);
                    if (_shockwaveTex != null) DrawCenteredTex(_shockwaveTex, p2, 56f * (0.4f + tNorm), new Color(0.7f, 0.95f, 1f, alpha));
                    else DrawArc(p2, 24f * (0.2f + tNorm), 0, Mathf.Tau, 16, new Color(0.7f, 0.95f, 1f, alpha), 2.5f);
                    break;
                case VfxKind.MuzzleFlash:
                    if (_flameFrames.Count > 0)
                    {
                        Texture2D fTex = _flameFrames[Math.Clamp((int)(tNorm * _flameFrames.Count), 0, _flameFrames.Count - 1)];
                        float mAng = (p2 - p1).LengthSquared() > 0.01f ? (p2 - p1).Angle() : 0f;
                        float sz = e.Radius * 2.1f;
                        DrawSetTransform(p1, mAng + MathF.PI * 0.5f, Vector2.One);
                        DrawTextureRect(fTex, new Rect2(-sz * 0.5f, -sz * 0.85f, sz, sz), false, new Color(1f, 1f, 1f, alpha));
                        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
                    }
                    break;
                case VfxKind.SmokeTrail:
                    var smk = _smokeBlackFrames.Count > 0 ? _smokeBlackFrames : _smokeWhiteFrames;
                    if (smk.Count > 0) DrawCenteredTex(smk[Math.Clamp((int)(tNorm * smk.Count), 0, smk.Count - 1)], p1, e.Radius * (1.6f + tNorm * 1.4f), new Color(1f, 1f, 1f, alpha * 0.55f));
                    break;
                case VfxKind.WaterWake or VfxKind.WaterSplash or VfxKind.SubDiveRipple:
                    if (_rippleTex != null) DrawCenteredTex(_rippleTex, p1, e.Radius * (1.0f + tNorm * 1.2f), new Color(0.85f, 0.95f, 1f, alpha * 0.65f));
                    else DrawArc(p1, e.Radius * (0.6f + tNorm), 0, Mathf.Tau, 16, new Color(0.7f, 0.92f, 1f, alpha * 0.65f), 2f);
                    break;
                case VfxKind.ShieldHit:
                    if (_shockwaveTex != null) DrawCenteredTex(_shockwaveTex, p1, e.Radius * 2.1f, new Color(0.35f, 0.85f, 1f, alpha * 0.7f));
                    else DrawArc(p1, e.Radius * (0.9f + tNorm * 0.2f), 0, Mathf.Tau, 20, new Color(0.35f, 0.85f, 1f, alpha), 2.5f);
                    break;
                case VfxKind.Explosion:
                    if (_fireBurstTex != null) DrawCenteredTex(_fireBurstTex, p1, MathF.Max(28f, e.Radius * 1.45f), new Color(1f, 1f, 1f, MathF.Min(1f, alpha * 1.2f)));
                    else
                    {
                        var frames = e.Radius >= 24f ? _explodeLargeFrames : _explodeFrames;
                        if (frames.Count > 0) DrawCenteredTex(frames[Math.Clamp((int)(tNorm * frames.Count), 0, frames.Count - 1)], p1, MathF.Max(30f, e.Radius * 1.75f), new Color(1f, 1f, 1f, MathF.Min(1f, alpha * 1.3f)));
                        else DrawCircle(p1, e.Radius * (0.4f + tNorm * 0.6f), new Color(1f, 0.55f, 0.12f, alpha * 0.75f));
                    }
                    break;
                case VfxKind.MeleeSlash:
                    if (_meleeSlashTex != null)
                    {
                        float sAng = (p2 - p1).LengthSquared() > 0.01f ? (p2 - p1).Angle() : 0f;
                        float sSz = MathF.Max(26f, e.Radius * 1.6f);
                        DrawSetTransform(p1.Lerp(p2, 0.45f), sAng, Vector2.One);
                        DrawTextureRect(_meleeSlashTex, new Rect2(-sSz * 0.5f, -sSz * 0.5f, sSz, sSz), false, new Color(1f, 0.96f, 0.88f, alpha));
                        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
                    }
                    break;
                case VfxKind.FireBurst:
                    if (_fireBurstTex != null) DrawCenteredTex(_fireBurstTex, p1, MathF.Max(32f, e.Radius * (1.1f + tNorm * 0.5f)), new Color(1f, 0.92f, 0.85f, alpha));
                    break;
                case VfxKind.FrostShatter:
                    if (_frostShatterTex != null) DrawCenteredTex(_frostShatterTex, p1, MathF.Max(32f, e.Radius * (1.0f + tNorm * 0.5f)), new Color(0.85f, 0.96f, 1f, alpha));
                    break;
                case VfxKind.AetherOverload:
                    if (_aetherOverloadTex != null) DrawCenteredTex(_aetherOverloadTex, p1, MathF.Max(36f, e.Radius * (1.0f + tNorm * 0.6f)), new Color(0.85f, 0.92f, 1f, alpha));
                    break;
                case VfxKind.AcidSplash:
                    if (_acidSplashTex != null) DrawCenteredTex(_acidSplashTex, p1, MathF.Max(28f, e.Radius * (1.0f + tNorm * 0.4f)), new Color(0.85f, 1f, 0.85f, alpha));
                    break;
                case VfxKind.SanctifiedPulse:
                    if (_rippleTex != null) DrawCenteredTex(_rippleTex, p1, MathF.Max(32f, e.Radius * (1.1f + tNorm * 0.8f)), new Color(1f, 0.88f, 0.45f, alpha));
                    break;
                case VfxKind.TelegraphRing:
                    if (_telegraphRingTex != null) DrawCenteredTex(_telegraphRingTex, p1, MathF.Max(40f, e.Radius * 2f), new Color(1f, 0.65f, 0.35f, alpha * 0.85f));
                    break;
                case VfxKind.NukeExplosion:
                    if (_explodeLargeFrames.Count > 0) DrawCenteredTex(_explodeLargeFrames[Math.Clamp((int)(tNorm * _explodeLargeFrames.Count), 0, _explodeLargeFrames.Count - 1)], p1, MathF.Max(160f, e.Radius * 1.45f), new Color(1f, 0.92f, 0.75f, MathF.Min(1f, alpha * 1.4f)));
                    if (_shockwaveLargeTex != null) DrawCenteredTex(_shockwaveLargeTex, p1, e.Radius * (0.5f + tNorm * 2.1f), new Color(1f, 0.8f, 0.55f, alpha * 0.75f));
                    else DrawArc(p1, e.Radius * (0.2f + tNorm), 0, Mathf.Tau, 32, new Color(1f, 0.45f, 0.1f, alpha), 5f);
                    break;
            }
        }
        // 4. Custom INI [effect_*] foreground pass & Realm jagged beams / floating popups
        DrawCustomParticles(drawUnderUnitsPass: false);
        DrawRealmBeamsAndPopups(vxMin, vxMax, vyMin, vyMax);
    }
}
