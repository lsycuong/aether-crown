using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private const string PropAtlasPngPath = "assets/tilesets/aether_world/living_resources_atlas.png";
    private const int PropMeshCapacity = 16384;

    private MultiMeshInstance2D? _propMeshNode;
    private MultiMesh? _propMesh;
    private float[] _propBuffer = Array.Empty<float>();
    private int _propStride;
    private Texture2D? _propAtlasTex;
    private Shader? _propShader;

    public bool UnifiedPropYSortEnabled { get; set; }

    private int _lastPropVersion = -1;
    private int _lastPropFogVersion = -1;
    private long _lastPropClockStep = -1;
    private Vector2 _lastPropCamPos;
    private float _lastPropCamZoom = -1f;
    private readonly float[] _propSortY = new float[PropMeshCapacity];
    private readonly int[] _propSortIdx = new int[PropMeshCapacity];
    private float[] _propSortScratch = Array.Empty<float>();

    private void InitializePropLayer()
    {
        if (_propMeshNode != null) return;
        _propShader = ResourceLoader.Load<Shader>("res://shaders/rw_prop_instanced.gdshader");
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };
        _propMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            UseColors = true,
            UseCustomData = true,
            Mesh = quad,
            CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
            InstanceCount = PropMeshCapacity,
            VisibleInstanceCount = 0
        };
        _propStride = _propMesh.Buffer.Length / PropMeshCapacity;
        if (_propStride < 16) _propStride = 16;
        _propBuffer = new float[PropMeshCapacity * _propStride];

        _propMeshNode = new MultiMeshInstance2D
        {
            Name = "LivingResourcesProps",
            Multimesh = _propMesh,
            ZIndex = 2,
            TextureFilter = TextureFilterEnum.Nearest
        };
        if (_propShader != null)
            _propMeshNode.Material = new ShaderMaterial { Shader = _propShader };
        AddChild(_propMeshNode);
    }

    private void EnsurePropAtlasTexture(RwAssetVfs? vfs)
    {
        if (_propAtlasTex != null || vfs == null || !vfs.Exists(PropAtlasPngPath)) return;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(PropAtlasPngPath)) != Error.Ok) return;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);
        _propAtlasTex = ImageTexture.CreateFromImage(img);
        if (_propMeshNode != null)
            _propMeshNode.Texture = _propAtlasTex;
    }

    public void SyncProps(
        BuildingAndPropStore props,
        WorldClock clock,
        FogOfWarSystem? fog,
        int viewerAlliance,
        bool filterByFog)
    {
        if (CurrentMap != null && CurrentMap.IsContinentWorld)
        {
            if (_propMesh != null) _propMesh.VisibleInstanceCount = 0;
            _worldPropBatchRenderer?.SyncProps(CurrentMap, props, clock, fog, viewerAlliance, filterByFog, _camera);
            return;
        }

        if (_propMeshNode == null || _propMesh == null || _propAtlasTex == null) return;
        if (UnifiedPropYSortEnabled || props.ActiveCount == 0 || props.SectorsX <= 0)
        {
            _propMesh.VisibleInstanceCount = 0;
            return;
        }

        float camZoom = _camera?.Zoom.X ?? 1f;
        if (camZoom < 0.24f)
        {
            _propMesh.VisibleInstanceCount = 0;
            return;
        }

        Vector2 camPos = _camera?.Position ?? Vector2.Zero;
        long clockStep = (long)(clock.NormalizedTime * 200f);
        int fogVer = fog?.Version ?? 0;

        if (_lastPropVersion == props.Version &&
            _lastPropFogVersion == fogVer &&
            _lastPropClockStep == clockStep &&
            _lastPropCamPos == camPos &&
            _lastPropCamZoom == camZoom)
            return;

        _lastPropVersion = props.Version;
        _lastPropFogVersion = fogVer;
        _lastPropClockStep = clockStep;
        _lastPropCamPos = camPos;
        _lastPropCamZoom = camZoom;

        Rect2 view = _camera != null
            ? _camera.GetVisibleWorldRect().Grow(160f)
            : new Rect2(0, 0, 4096, 4096);

        int tw = CurrentMap?.TileWidth ?? OpenWorldGenerator.TilePx;
        int th = CurrentMap?.TileHeight ?? OpenWorldGenerator.TilePx;
        int secPxW = BuildingAndPropStore.SectorSize * tw;
        int secPxH = BuildingAndPropStore.SectorSize * th;

        int minSx = Math.Clamp((int)MathF.Floor(view.Position.X / secPxW), 0, props.SectorsX - 1);
        int maxSx = Math.Clamp((int)MathF.Floor(view.End.X / secPxW), 0, props.SectorsX - 1);
        int minSy = Math.Clamp((int)MathF.Floor(view.Position.Y / secPxH), 0, props.SectorsY - 1);
        int maxSy = Math.Clamp((int)MathF.Floor(view.End.Y / secPxH), 0, props.SectorsY - 1);

        bool checkFog = filterByFog && fog != null && fog.FogEnabled;
        int stride = _propStride;
        int count = 0;
        float night = clock.NightFactor;
        float baseR = clock.TintR, baseG = clock.TintG, baseB = clock.TintB;

        float minX = view.Position.X, maxX = view.End.X;
        float minY = view.Position.Y, maxY = view.End.Y;

        for (int sy = minSy; sy <= maxSy && count < PropMeshCapacity; sy++)
        {
            for (int sx = minSx; sx <= maxSx && count < PropMeshCapacity; sx++)
            {
                int sec = sy * props.SectorsX + sx;
                int start = props.SectorStart[sec];
                int end = props.SectorStart[sec + 1];
                for (int i = start; i < end && count < PropMeshCapacity; i++)
                {
                    int s = props.SectorPropSlots[i];
                    if (!props.IsActiveSlot(s)) continue;
                    float wx = props.WorldX[s];
                    float wy = props.WorldY[s];
                    if (wx < minX || wx > maxX || wy < minY || wy > maxY) continue;

                    if (checkFog && fog!.GetTileState(viewerAlliance, props.TileX[s], props.TileY[s]) == FogOfWarSystem.StateUnexplored)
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
                    int col = (int)vst;

                    float quadSize = kind switch
                    {
                        PropKind.AetherDeposit => 66f,
                        PropKind.Rock => 56f,
                        _ => 76f
                    };
                    if (vst == ResourceNodeState.Depleted) quadSize *= 0.72f;
                    else if (vst == ResourceNodeState.Regrowing) quadSize *= 0.65f;

                    float r = baseR, g = baseG, b = baseB;
                    if (kind == PropKind.AetherDeposit && vst != ResourceNodeState.Depleted)
                    {
                        r = Math.Min(1.2f, baseR + night * 0.45f);
                        g = Math.Min(1.25f, baseG + night * 0.65f);
                        b = Math.Min(1.35f, baseB + night * 0.80f);
                    }
                    else if (kind == PropKind.MushroomTree && vst != ResourceNodeState.Depleted)
                    {
                        r = Math.Min(1.1f, baseR + night * 0.35f);
                        g = Math.Min(1.15f, baseG + night * 0.45f);
                        b = Math.Min(1.25f, baseB + night * 0.55f);
                    }

                    float sway = ((kind == PropKind.Tree || kind == PropKind.MushroomTree) &&
                                  (vst == ResourceNodeState.Full || vst == ResourceNodeState.Half))
                        ? 1.0f : 0.0f;

                    int off = count * stride;
                    float drawY = wy - quadSize * 0.25f;
                    _propSortY[count] = (vst == ResourceNodeState.Depleted || vst == ResourceNodeState.Regrowing) ? (wy - 16f) : (wy + 8f);
                    _propSortIdx[count] = count;
                    _propBuffer[off + 0] = quadSize; _propBuffer[off + 1] = 0f; _propBuffer[off + 2] = 0f; _propBuffer[off + 3] = wx;
                    _propBuffer[off + 4] = 0f; _propBuffer[off + 5] = quadSize; _propBuffer[off + 6] = 0f; _propBuffer[off + 7] = drawY;
                    _propBuffer[off + 8] = r;
                    _propBuffer[off + 9] = g;
                    _propBuffer[off + 10] = b;
                    _propBuffer[off + 11] = sway;
                    _propBuffer[off + 12] = col * 0.25f;
                    _propBuffer[off + 13] = row * 0.25f;
                    _propBuffer[off + 14] = 0.25f;
                    _propBuffer[off + 15] = 0.25f;
                    count++;
                }
            }
        }

        if (count > 1)
        {
            if (_propSortScratch.Length < count * stride)
                _propSortScratch = new float[PropMeshCapacity * stride];
            Array.Sort(_propSortY, _propSortIdx, 0, count);
            for (int i = 0; i < count; i++)
                Array.Copy(_propBuffer, _propSortIdx[i] * stride, _propSortScratch, i * stride, stride);
            Array.Copy(_propSortScratch, 0, _propBuffer, 0, count * stride);
        }

        _propMesh.VisibleInstanceCount = count;
        if (count > 0)
            RenderingServer.MultimeshSetBuffer(_propMesh.GetRid(), _propBuffer);
    }
}
