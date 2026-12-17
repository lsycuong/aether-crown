using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;

namespace AetherCrown.Rendering;

/// <summary>
/// Zero-allocation GPU MultiMesh batch renderer for Settlements (T1..T3),
/// 4-Season Farms, Civic Buildings, Living Resource Props, and Supply Convoys — strictly Y-Sorted by BottomY.
/// All character entities render through KPAH UnifiedYSortRenderer.
/// </summary>
public sealed partial class ColonyAndCitizenRenderer : Node2D
{
    private const int InitialYSortInstances = 512;
    private const int MaxYSortInstances = 12288;
    private const int Stride = 16;

    private struct YSortItem
    {
        public float X, Y, W, H, RotRad;
        public float R, G, B, A;
        public float U0, V0Packed, Du, Dv;
    }

    private MultiMesh _ySortMesh = null!;
    private MultiMeshInstance2D _ySortNode = null!;
    private float[] _ySortBuf = new float[InitialYSortInstances * Stride];
    private readonly YSortItem[] _items = new YSortItem[MaxYSortInstances];
    private readonly float[] _sortBottomY = new float[MaxYSortInstances];
    private readonly int[] _sortIndices = new int[MaxYSortInstances];

    private int _lowUsageFrames;
    private bool _hadRouteOverlayLastFrame;

    private Texture2D? _propTex;
    private ShaderMaterial? _ySortMat;

    private RouteLinesNode _routeNode = null!;
    private SimWorld? _world;
    private RwCamera? _camera;

    public bool ShowLogisticsLines { get; set; } = true;
    public int YSortMeshCapacity => _ySortMesh?.InstanceCount ?? 0;
    public bool FilterByFog { get; set; }
    public int ViewerAlliance { get; set; }
    public byte ViewArenaId { get; set; }
    public bool SkipRealmActors { get; set; }

    public override void _Ready()
    {
        ZIndex = 3;
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };
        Shader? shader = ResourceLoader.Load<Shader>("res://shaders/ac_colony_instanced.gdshader");

        (_ySortMesh, _ySortNode) = CreateLayer("ColonyYSortMultiMesh", quad, shader, InitialYSortInstances, zIndex: 0);
        _ySortMat = _ySortNode.Material as ShaderMaterial;

        AddChild(_ySortNode);

        _routeNode = new RouteLinesNode(this) { Name = "ConvoyRouteLines", ZIndex = -1 };
        AddChild(_routeNode);
    }

    private static (MultiMesh Mesh, MultiMeshInstance2D Node) CreateLayer(
        string name, QuadMesh quad, Shader? shader, int capacity, int zIndex)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = capacity,
            VisibleInstanceCount = 0
        };
        var node = new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            ZIndex = zIndex,
            TextureFilter = TextureFilterEnum.Nearest
        };
        if (shader != null)
            node.Material = new ShaderMaterial { Shader = shader };
        return (mesh, node);
    }

    public void LoadAssets(RwAssetVfs vfs, bool loadLegacyPropAtlas = true)
    {
        _ySortNode.Texture = LoadPngTexture(vfs, "assets/settlements/settlement_atlas.png");
        _propTex = loadLegacyPropAtlas ? LoadPngTexture(vfs, "assets/tilesets/aether_world/living_resources_atlas.png") : null;

        if (_ySortMat != null)
        {
            if (_propTex != null) _ySortMat.SetShaderParameter("u_prop_tex", _propTex);
        }
        LoadModularRigTextures(vfs);
    }

    private static Texture2D? LoadPngTexture(RwAssetVfs vfs, string path)
    {
        if (!vfs.Exists(path)) return null;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(path)) != Error.Ok) return null;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(img);
    }

    public void BindCamera(RwCamera camera) => _camera = camera;
    public void BindWorld(SimWorld world) => _world = world;

    public void SyncFromSim(float renderAlpha = 1f, float renderDelta = 1f / 60f)
    {
        if (_world == null) return;
        if (ViewArenaId > 0)
        {
            _ySortMesh.VisibleInstanceCount = 0;
            _routeNode.Visible = false;
            return;
        }
        _routeNode.Visible = ShowLogisticsLines;
        _rigTracker.AdvanceClock(renderDelta);
        ColonySimulationSystem col = _world.Colony;
        Rect2 view = _camera != null ? _camera.GetVisibleWorldRect().Grow(240f) : new Rect2(-100000, -100000, 200000, 200000);
        float camZoom = _camera?.Zoom.X ?? 1f;
        float tr = _world.Clock.TintR, tg = _world.Clock.TintG, tb = _world.Clock.TintB;
        float night = _world.Clock.NightFactor;

        int itemCount = 0;

        void PushItem(float bottomY, float x, float y, float w, float h, float r, float g, float b, float a, float u0, float v0Packed, float du, float dv)
        {
            if (itemCount >= MaxYSortInstances) return;
            _sortBottomY[itemCount] = bottomY;
            _sortIndices[itemCount] = itemCount;
            _items[itemCount++] = new YSortItem
            {
                X = x, Y = y, W = w, H = h, RotRad = 0f,
                R = r, G = g, B = b, A = a,
                U0 = u0, V0Packed = v0Packed, Du = du, Dv = dv
            };
        }

        // 1. Living Resource Props (atlasId = 2) when zoomed >= 0.24x (legacy procedural maps only; ContinentWorld uses table_item.json)
        BuildingAndPropStore props = _world.Props;
        if (_propTex != null && _world.CurrentMap != null && !_world.CurrentMap.IsContinentWorld && camZoom >= 0.24f && props.ActiveCount > 0 && props.SectorsX > 0)
        {
            int tw = _world.CurrentMap.TileWidth;
            int th = _world.CurrentMap.TileHeight;
            int secPxW = BuildingAndPropStore.SectorSize * tw;
            int secPxH = BuildingAndPropStore.SectorSize * th;
            int minSx = Math.Clamp((int)MathF.Floor(view.Position.X / secPxW), 0, props.SectorsX - 1);
            int maxSx = Math.Clamp((int)MathF.Floor(view.End.X / secPxW), 0, props.SectorsX - 1);
            int minSy = Math.Clamp((int)MathF.Floor(view.Position.Y / secPxH), 0, props.SectorsY - 1);
            int maxSy = Math.Clamp((int)MathF.Floor(view.End.Y / secPxH), 0, props.SectorsY - 1);
            bool checkFog = FilterByFog && _world.Fog.FogEnabled;
            float minX = view.Position.X, maxX = view.End.X;
            float minY = view.Position.Y, maxY = view.End.Y;

            for (int sy = minSy; sy <= maxSy && itemCount < MaxYSortInstances; sy++)
            {
                for (int sx = minSx; sx <= maxSx && itemCount < MaxYSortInstances; sx++)
                {
                    int sec = sy * props.SectorsX + sx;
                    int start = props.SectorStart[sec];
                    int end = props.SectorStart[sec + 1];
                    for (int i = start; i < end && itemCount < MaxYSortInstances; i++)
                    {
                        int s = props.SectorPropSlots[i];
                        if (!props.IsActiveSlot(s)) continue;
                        float wx = props.WorldX[s];
                        float wy = props.WorldY[s];
                        if (wx < minX || wx > maxX || wy < minY || wy > maxY) continue;
                        if (checkFog && _world.Fog.GetTileState(ViewerAlliance, props.TileX[s], props.TileY[s]) == FogOfWarSystem.StateUnexplored)
                            continue;

                        PropKind kind = props.Kind[s];
                        ResourceNodeState vst = props.VisualState[s];
                        int row = kind switch
                        {
                            PropKind.Tree => 0,
                            PropKind.MushroomTree => 1,
                            PropKind.Rock => 2,
                            PropKind.AetherDeposit => 3,
                            _ => 2
                        };
                        int pCol = (int)vst;
                        float quadSize = kind switch
                        {
                            PropKind.AetherDeposit => 66f,
                            PropKind.Rock => 56f,
                            _ => 76f
                        };
                        if (vst == ResourceNodeState.Depleted) quadSize *= 0.72f;
                        else if (vst == ResourceNodeState.Regrowing) quadSize *= 0.65f;

                        float r = tr, g = tg, b = tb;
                        if (kind == PropKind.AetherDeposit && vst != ResourceNodeState.Depleted)
                        {
                            r = Math.Min(1.2f, tr + night * 0.45f);
                            g = Math.Min(1.25f, tg + night * 0.65f);
                            b = Math.Min(1.35f, tb + night * 0.80f);
                        }
                        else if (kind == PropKind.MushroomTree && vst != ResourceNodeState.Depleted)
                        {
                            r = Math.Min(1.1f, tr + night * 0.35f);
                            g = Math.Min(1.15f, tg + night * 0.45f);
                            b = Math.Min(1.25f, tb + night * 0.55f);
                        }

                        float sway = ((kind == PropKind.Tree || kind == PropKind.MushroomTree) &&
                                      (vst == ResourceNodeState.Full || vst == ResourceNodeState.Half))
                            ? 1.0f : 0.0f;

                        float bottomY = (vst == ResourceNodeState.Depleted || vst == ResourceNodeState.Regrowing)
                            ? (wy - 16f)
                            : (wy + 12f);
                        PushItem(bottomY, wx, wy - quadSize * 0.28f, quadSize, quadSize,
                            r, g, b, sway, pCol * 0.25f, 4.0f + row * 0.25f, 0.25f, 0.25f);
                    }
                }
            }
        }

        // 2. Colony Buildings + Flower Bushes + Heart VFX (atlasId = 0)
        SettlementStore ss = col.Settlements;
        int season = (int)col.CurrentSeason;
        for (int i = 0; i < ss.BuildingCount && itemCount < MaxYSortInstances; i++)
        {
            ref readonly var b = ref ss.Buildings[i];
            if (b.Active == 0) continue;
            if (!view.HasPoint(new Vector2(b.PosX, b.PosY))) continue;

            float atlasOffsetV = 0f;
            int ac, ar;
            float sizePx;
            if (b.Kind == ColonyBuildingKind.SettlementHall && _mainHallsTex != null)
            {
                atlasOffsetV = 22.0f; // atlas_id 11 (main_halls_atlas.png 4x4 @ 128x128)
                byte hallLv = (uint)b.SettlementId < SettlementStore.MaxSettlements
                    ? Math.Clamp(ss.MainHallLevel[b.SettlementId], (byte)1, SettlementStore.MaxMainHallLevel)
                    : (byte)1;
                int idx = hallLv - 1;
                ac = idx & 3;
                ar = idx >> 2;
                sizePx = 128f + idx * 4.0f;
            }
            else if (b.Kind == ColonyBuildingKind.WardBanner && _mainHallsTex != null)
            {
                atlasOffsetV = 22.0f; // atlas_id 11 (WardTowerT1=(2,2), T2=(3,2), T3=(0,3))
                byte wLv = Math.Clamp(b.Level == 0 ? (byte)1 : b.Level, (byte)1, SettlementStore.MaxWardBannerLevel);
                if (wLv >= 8) { ac = 0; ar = 3; }
                else if (wLv >= 4) { ac = 3; ar = 2; }
                else { ac = 2; ar = 2; }
                sizePx = 104f + (wLv - 1) * 2.5f;
            }
            else if ((int)b.Kind >= (int)ColonyBuildingKind.Hatchery && b.Kind != ColonyBuildingKind.WardBanner && _empireBuildingsTex != null)
            {
                atlasOffsetV = 20.0f; // atlas_id 10 (empire_buildings_atlas.png 4x4)
                int idx = (int)b.Kind - (int)ColonyBuildingKind.Hatchery;
                ac = idx & 3;
                ar = idx >> 2;
                sizePx = b.Kind == ColonyBuildingKind.GrandSanctum ? 152f : (b.Kind == ColonyBuildingKind.Wayshrine ? 96f : 126f);
            }
            else
            {
                (ac, ar, sizePx) = b.Kind switch
                {
                    ColonyBuildingKind.SettlementHall => ss.Tier[b.SettlementId] switch
                    {
                        SettlementTier.CitadelT3 => (2, 0, 190f),
                        SettlementTier.MarketTownT2 => (1, 0, 162f),
                        _ => (0, 0, 136f)
                    },
                    ColonyBuildingKind.Farm4Season => (Math.Clamp(season, 0, 3), 1, 112f),
                    ColonyBuildingKind.Tent => b.HeartTimerSec > 0f ? (1, 2, 100f) : (0, 2, 100f),
                    ColonyBuildingKind.Kitchen => (2, 2, 118f),
                    ColonyBuildingKind.DanceFloor => (3, 2, 124f),
                    ColonyBuildingKind.HospitalSanctum => (0, 3, 128f),
                    ColonyBuildingKind.Cemetery => (1, 3, 120f),
                    ColonyBuildingKind.FlowerBush => b.IsDepleted == 0 ? (2, 3, 48f) : (3, 3, 44f),
                    _ => (0, 0, 106f)
                };
            }

            float r = tr, g = tg, bl = tb;
            if (b.Kind == ColonyBuildingKind.DanceFloor && ss.FestivalTimerSec[b.SettlementId] > 0f)
            {
                r = Math.Min(1.25f, tr + 0.35f);
                g = Math.Min(1.15f, tg + 0.25f);
            }
            else if (b.Kind is ColonyBuildingKind.GrandSanctum or ColonyBuildingKind.Wayshrine)
            {
                float breath = 0.96f + 0.14f * MathF.Sin(_rigTracker.ClockSec * 2.4f + i * 0.7f);
                r = Math.Min(1.28f, tr * breath);
                g = Math.Min(1.28f, tg * (breath + 0.06f));
                bl = Math.Min(1.32f, tb * (breath + 0.12f));
            }

            float bottomY;
            if (b.Kind == ColonyBuildingKind.Farm4Season)
            {
                bottomY = -1_000_000f + b.PosY;
            }
            else if (b.Kind == ColonyBuildingKind.FlowerBush)
            {
                bottomY = b.PosY + 4f;
            }
            else
            {
                SettlementStore.GetBuildingFootprint(b.Kind, ss.Tier[b.SettlementId], out _, out float hh, out _);
                bottomY = b.PosY + hh * 0.75f;
            }

            PushItem(bottomY, b.PosX, b.PosY - sizePx * 0.22f, sizePx, sizePx,
                r, g, bl, 1f, ac * 0.25f, atlasOffsetV + ar * 0.25f, 0.25f, 0.25f);

            if (_hasModularPartTextures)
                EmitColonyBuildingDynamicLayers(i, in b, ss, bottomY, sizePx, renderDelta, tr, tg, tb, ref itemCount);
        }

        // 3. Materialized Supply Convoys (Modular Bone Rig when available, fallback static atlasId = 0)
        for (int i = 0; i < col.RouteCount && itemCount < MaxYSortInstances; i++)
        {
            ref readonly var rt = ref col.Routes[i];
            if (rt.Active == 0 || rt.ConvoyAlive == 0) continue;
            if (!view.HasPoint(new Vector2(rt.ConvoyX, rt.ConvoyY))) continue;

            if (_hasModularPartTextures)
            {
                EmitModularConvoy(i, in rt, renderDelta, tr, tg, tb, ref itemCount);
            }
            else
            {
                float du = rt.ConvoyFlipX != 0 ? -0.25f : 0.25f;
                PushItem(rt.ConvoyY + 4f, rt.ConvoyX, rt.ConvoyY - 12f, 52f, 52f,
                    tr, tg, tb, 1f, 3f * 0.25f, 0f, du, 0.25f);
            }
        }

        // Legacy Chibi Citizens, Citizen Bubbles & Chibi Commanders removed: all characters render exclusively through KPAH UnifiedYSortRenderer.

        // 4. Sort all visible items strictly by BottomY (0-alloc Array.Sort<float, int>)
        if (itemCount > 1)
            Array.Sort(_sortBottomY, _sortIndices, 0, itemCount);

        GrowMeshBufferIfNeeded(_ySortMesh, ref _ySortBuf, itemCount, MaxYSortInstances);
        for (int i = 0; i < itemCount; i++)
        {
            ref readonly YSortItem it = ref _items[_sortIndices[i]];
            WriteQuad(_ySortBuf, i, it.X, it.Y, it.W, it.H, it.R, it.G, it.B, it.A, it.U0, it.V0Packed, it.Du, it.Dv, it.RotRad);
        }

        _lowUsageFrames++;
        FlushColonyMesh(_ySortMesh, ref _ySortBuf, itemCount, InitialYSortInstances, MaxYSortInstances);

        bool hasRouteOverlay = ss.SettlementCount > 0 || SelectedCitizenIdx >= 0 || SelectedColonyBuildingIdx >= 0 || GhostColonyKind >= 0 || (ObjectiveStep > 0 && ObjectiveTargetWorldPos.X > 0f) || (ShowLogisticsLines && col.RouteCount > 0);
        if (hasRouteOverlay || _hadRouteOverlayLastFrame)
            _routeNode.QueueRedraw();
        _hadRouteOverlayLastFrame = hasRouteOverlay;
    }

    private static void GrowMeshBufferIfNeeded(MultiMesh mesh, ref float[] buf, int requiredCount, int maxCap)
    {
        if (requiredCount <= mesh.InstanceCount && buf.Length >= requiredCount * Stride) return;
        int nextCap = Math.Max(1, mesh.InstanceCount);
        while (nextCap < requiredCount && nextCap < maxCap) nextCap = Math.Min(maxCap, nextCap * 2);
        if (buf.Length < nextCap * Stride)
            Array.Resize(ref buf, nextCap * Stride);
        if (mesh.InstanceCount < nextCap)
            mesh.InstanceCount = nextCap;
    }

    private void FlushColonyMesh(MultiMesh mesh, ref float[] buf, int visibleCount, int minCap, int maxCap)
    {
        GrowMeshBufferIfNeeded(mesh, ref buf, visibleCount, maxCap);
        if (mesh.InstanceCount > minCap && visibleCount <= (mesh.InstanceCount >> 2) && (_lowUsageFrames % 90) == 89)
        {
            int nextCap = minCap;
            while (nextCap < visibleCount) nextCap *= 2;
            if (nextCap < mesh.InstanceCount)
            {
                var shrunk = new float[nextCap * Stride];
                if (visibleCount > 0) Array.Copy(buf, shrunk, visibleCount * Stride);
                buf = shrunk;
                mesh.InstanceCount = nextCap;
            }
        }
        mesh.VisibleInstanceCount = visibleCount;
        if (visibleCount > 0)
            RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buf);
    }

    private static void WriteQuad(
        float[] buf, int index,
        float x, float y, float w, float h,
        float r, float g, float b, float a,
        float u0, float v0, float du, float dv,
        float rotRad = 0f)
    {
        int off = index * Stride;
        if (rotRad == 0f)
        {
            buf[off + 0] = w;  buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = x;
            buf[off + 4] = 0f; buf[off + 5] = h;  buf[off + 6] = 0f; buf[off + 7] = y;
        }
        else
        {
            float c = MathF.Cos(rotRad), s = MathF.Sin(rotRad);
            buf[off + 0] = c * w; buf[off + 1] = -s * h; buf[off + 2] = 0f; buf[off + 3] = x;
            buf[off + 4] = s * w; buf[off + 5] =  c * h; buf[off + 6] = 0f; buf[off + 7] = y;
        }
        buf[off + 8] = r;  buf[off + 9] = g;  buf[off + 10] = b; buf[off + 11] = a;
        buf[off + 12] = u0; buf[off + 13] = v0; buf[off + 14] = du; buf[off + 15] = dv;
    }
}
