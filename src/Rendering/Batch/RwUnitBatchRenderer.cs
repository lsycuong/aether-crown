using System;
using Godot;
using AetherCrown.SimCore;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Rendering;

/// <summary>
/// High-throughput GPU MultiMesh batch renderer for up to 65,536 active units:
/// - Pass 1 (Z=-2..-1): Wrecks &amp; Shadows (mode=3 silhouette shadow)
/// - Pass 2 (Z=0..2): Factory back, producing bays, unit hulls (with submerged underwater tint/stealth)
/// - Pass 3 (Z=3..4): Independent multi-turrets (exact offset/recoil/idleSpin) &amp; Shield bubbles
/// - Overlay (Z=12): HP &amp; Shield bars, selection circles, move/attack order lines, and build/sandbox ghost preview.
/// </summary>
public partial class RwUnitBatchRenderer : Node2D
{
    private const int FloatsPerInstance = 16;
    private const int InitialBodyCapacity = 256;
    private const int InitialAuxCapacity = 64;
    private const int WreckCapacity = 256;
    private const int MaxTurretInstances = UnitStore.Capacity * 2;
    private const int ShieldCapacity = 8192;

    private QuadMesh _unitQuad = null!;
    private MultiMeshInstance2D _wreckMeshNode = null!;
    private MultiMesh _wreckMesh = null!;
    private float[] _wreckBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _shadowMeshNode = null!;
    private MultiMesh _shadowMesh = null!;
    private float[] _shadowBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _backMeshNode = null!;
    private MultiMesh _backMesh = null!;
    private float[] _backBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _producingMeshNode = null!;
    private MultiMesh _producingMesh = null!;
    private float[] _producingBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _doorMeshNode = null!;
    private MultiMesh _doorMesh = null!;
    private float[] _doorBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _hullMeshNode = null!;
    private MultiMesh _hullMesh = null!;
    private float[] _hullBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _turretMeshNode = null!;
    private MultiMesh _turretMesh = null!;
    private float[] _turretBuffer = Array.Empty<float>();

    private MultiMeshInstance2D _shieldMeshNode = null!;
    private MultiMesh _shieldMesh = null!;
    private float[] _shieldBuffer = Array.Empty<float>();

    private int _strideFloats = FloatsPerInstance;
    private DungeonPoiUnderlayNode _underlay = null!;
    private SelectionOverlayNode _overlay = null!;
    private byte _lastUnderlayArenaId;
    private int _lowUsageFrames;
    private SimWorld? _world;
    private RwMegaAtlas? _atlas;
    private RwCamera? _camera;
    private RwGameSettings? _settings;
    private ImageTexture? _factionPaletteLutTex;

    public bool IsDragSelecting { get; set; }
    public Vector2 DragStartWorld { get; set; }
    public Vector2 DragEndWorld { get; set; }

    public RwUnitDef? GhostUnitDef { get; set; }
    public Vector2 GhostWorldPos { get; set; }
    public int GhostTeamId { get; set; }
    public bool GhostValid { get; set; } = true;
    public bool FilterByFog { get; set; }
    public int ViewerAlliance { get; set; }
    public bool ShowDelegationOverlay { get; set; }
    public int SelectedWaygateIdx { get; set; } = -1;
    public int SelectedTerraStructIdx { get; set; } = -1;
    public float RenderAlpha { get; private set; } = 1f;
    public bool SkipRealmActors { get; set; }

    private long _lastSyncedTick = -1;
    private bool _lastSyncedFog;
    private int _lastSyncedAlliance = int.MinValue;
    private Vector2 _lastCamPos;
    private float _lastCamZoom = -1f;
    private bool _lastHadMovingOverlay;
    private bool _lastHadMovingUnit;
    private bool _lastHadAnyOverlay;

    public int BufferStrideFloats => _strideFloats;
    public int HullMeshCapacity => _hullMesh?.InstanceCount ?? 0;
    public int TurretMeshCapacity => _turretMesh?.InstanceCount ?? 0;

    public override void _Ready()
    {
        ZIndex = 4;

        _unitQuad = new QuadMesh { Size = new Vector2(1f, 1f) };
        Shader shader = ResourceLoader.Load<Shader>("res://shaders/rw_unit_instanced.gdshader");
        Texture2D fallbackTex = BuildPlaceholderChassisTexture();

        _hullMesh = CreateMultiMesh(_unitQuad, InitialBodyCapacity);
        int initialLen = _hullMesh.Buffer.Length;
        if (initialLen > 0 && initialLen % InitialBodyCapacity == 0)
            _strideFloats = initialLen / InitialBodyCapacity;

        _shadowBuffer = AcquireBucketBuffer(InitialBodyCapacity);
        _backBuffer = AcquireBucketBuffer(InitialAuxCapacity);
        _producingBuffer = AcquireBucketBuffer(InitialAuxCapacity);
        _doorBuffer = AcquireBucketBuffer(InitialAuxCapacity);
        _hullBuffer = AcquireBucketBuffer(InitialBodyCapacity);
        _turretBuffer = AcquireBucketBuffer(InitialBodyCapacity);
        _shieldBuffer = AcquireBucketBuffer(InitialAuxCapacity);
        _wreckBuffer = AcquireBucketBuffer(InitialAuxCapacity);

        _shadowMesh = CreateMultiMesh(_unitQuad, InitialBodyCapacity);
        _backMesh = CreateMultiMesh(_unitQuad, InitialAuxCapacity);
        _producingMesh = CreateMultiMesh(_unitQuad, InitialAuxCapacity);
        _doorMesh = CreateMultiMesh(_unitQuad, InitialAuxCapacity);
        _turretMesh = CreateMultiMesh(_unitQuad, InitialBodyCapacity);
        _shieldMesh = CreateMultiMesh(_unitQuad, InitialAuxCapacity);
        _wreckMesh = CreateMultiMesh(_unitQuad, InitialAuxCapacity);

        _underlay = new DungeonPoiUnderlayNode(this) { Name = "DungeonPoiUnderlay", ZIndex = -4 };
        AddChild(_underlay);

        _terraOverlay = new TerraformingOverlayNode(this) { Name = "TerraformingOverlay", ZIndex = -3 };
        AddChild(_terraOverlay);

        _wreckMeshNode = CreateMeshNode("WrecksMultiMesh", _wreckMesh, shader, fallbackTex, zIndex: -2);
        _shadowMeshNode = CreateMeshNode("ShadowsMultiMesh", _shadowMesh, shader, fallbackTex, zIndex: -1);
        _backMeshNode = CreateMeshNode("BackMultiMesh", _backMesh, shader, fallbackTex, zIndex: 0);
        _producingMeshNode = CreateMeshNode("ProducingBayMultiMesh", _producingMesh, shader, fallbackTex, zIndex: 1);
        _doorMeshNode = CreateMeshNode("FactoryDoorMultiMesh", _doorMesh, shader, fallbackTex, zIndex: 2);
        _hullMeshNode = CreateMeshNode("UnitsMultiMesh", _hullMesh, shader, fallbackTex, zIndex: 3);
        _turretMeshNode = CreateMeshNode("TurretsMultiMesh", _turretMesh, shader, fallbackTex, zIndex: 4);
        _shieldMeshNode = CreateMeshNode("ShieldsMultiMesh", _shieldMesh, shader, fallbackTex, zIndex: 5);

        AddChild(_wreckMeshNode);
        AddChild(_shadowMeshNode);
        AddChild(_backMeshNode);
        AddChild(_producingMeshNode);
        AddChild(_doorMeshNode);
        AddChild(_hullMeshNode);
        AddChild(_turretMeshNode);
        AddChild(_shieldMeshNode);

        InitializeKinematicsLayers(_unitQuad, shader, fallbackTex);
        InitializeOverlayBarsLayer(_unitQuad);

        _overlay = new SelectionOverlayNode(this) { Name = "SelectionOverlay", ZIndex = 12 };
        AddChild(_overlay);
    }

    private float[] AcquireBucketBuffer(int capacity)
        => new float[capacity * _strideFloats];

    private void EnsureMeshCapacity(MultiMesh mesh, ref float[] buffer, int neededIndex, int maxCapacity)
    {
        if (neededIndex < mesh.InstanceCount && (neededIndex + 1) * _strideFloats <= buffer.Length)
            return;
        int cur = Math.Max(InitialAuxCapacity, mesh.InstanceCount);
        int target = Math.Min(maxCapacity, neededIndex + 1);
        if (target > 4096)
        {
            const int bucketStep = 2048;
            cur = Math.Min(maxCapacity, ((target + bucketStep - 1) / bucketStep) * bucketStep);
        }
        else
        {
            while (cur < target) cur *= 2;
            if (cur > maxCapacity) cur = maxCapacity;
        }
        int neededFloats = cur * _strideFloats;
        if (buffer.Length < neededFloats)
            Array.Resize(ref buffer, neededFloats);
        if (mesh.InstanceCount != cur)
            mesh.InstanceCount = cur;
    }

    private void FlushMeshBuffer(MultiMesh mesh, ref float[] buffer, int visibleCount, int minCapacity)
    {
        mesh.VisibleInstanceCount = visibleCount;
        if (visibleCount <= 0)
        {
            if (mesh.InstanceCount > minCapacity && (_lowUsageFrames % 90) == 89)
            {
                mesh.InstanceCount = minCapacity;
                buffer = new float[minCapacity * _strideFloats];
            }
            return;
        }
        if (mesh.InstanceCount > minCapacity && visibleCount <= (mesh.InstanceCount >> 2) && (_lowUsageFrames % 90) == 89)
        {
            int nextCap = minCapacity;
            while (nextCap < visibleCount) nextCap *= 2;
            if (nextCap < mesh.InstanceCount)
            {
                var shrunk = new float[nextCap * _strideFloats];
                Array.Copy(buffer, shrunk, visibleCount * _strideFloats);
                buffer = shrunk;
                mesh.InstanceCount = nextCap;
            }
        }
        RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buffer);
    }

    private static MultiMesh CreateMultiMesh(QuadMesh quad, int capacity) => new()
    {
        TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
        UseColors = true,
        UseCustomData = true,
        Mesh = quad,
        CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
        InstanceCount = capacity,
        VisibleInstanceCount = 0
    };

    private static MultiMeshInstance2D CreateMeshNode(string name, MultiMesh mesh, Shader shader, Texture2D tex, int zIndex)
    {
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("use_instance_color", true);
        return new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            Texture = tex,
            Material = mat,
            TextureFilter = TextureFilterEnum.Nearest,
            ZIndex = zIndex
        };
    }

    public void BindCamera(RwCamera camera) => _camera = camera;

    public void BindSettings(RwGameSettings settings) => _settings = settings;

    public void BindAtlas(RwMegaAtlas atlas)
    {
        _atlas = atlas;
        if (atlas.AtlasTexture == null && atlas.AtlasTextureArray == null) return;

        _factionPaletteLutTex ??= BuildFactionPaletteLutTexture();
        bool useArray = atlas.AtlasTextureArray != null;
        foreach (MultiMeshInstance2D? node in new[] { _wreckMeshNode, _shadowMeshNode, _backMeshNode, _producingMeshNode, _doorMeshNode, _hullMeshNode, _turretMeshNode, _shieldMeshNode })
        {
            if (node == null) continue;
            if (atlas.AtlasTexture != null)
                node.Texture = atlas.AtlasTexture;
            if (node.Material is ShaderMaterial sm)
            {
                sm.SetShaderParameter("use_mega_atlas", true);
                sm.SetShaderParameter("use_mega_atlas_array", useArray);
                if (useArray)
                    sm.SetShaderParameter("mega_atlas_array", atlas.AtlasTextureArray!);
                sm.SetShaderParameter("atlas_grid_cols", (float)RwMegaAtlas.GridCols);
                if (_factionPaletteLutTex != null)
                {
                    sm.SetShaderParameter("faction_palette_lut", _factionPaletteLutTex);
                    sm.SetShaderParameter("use_faction_lut", true);
                }
            }
        }
        BindKinematicsAtlas(atlas, useArray);
    }

    private static ImageTexture BuildFactionPaletteLutTexture()
    {
        const int w = 4, h = EconomyAndBuildSystem.MaxTeams;
        byte[] px = new byte[w * h * 4];
        for (int t = 0; t < h; t++)
        {
            RwColorRgb tc = RwTeamColors.GetColor(t);
            int row = t * w * 4;
            // Col 0: Primary cloak/banner color
            px[row + 0] = tc.R; px[row + 1] = tc.G; px[row + 2] = tc.B; px[row + 3] = 255;
            // Col 1: Gold/Trim highlight blended with TeamColor
            px[row + 4] = (byte)Math.Min(255, (tc.R + 225) / 2);
            px[row + 5] = (byte)Math.Min(255, (tc.G + 185) / 2);
            px[row + 6] = (byte)Math.Min(255, (tc.B + 85) / 2);
            px[row + 7] = 255;
            // Col 2: Solarian Ivory-Steel base accent
            px[row + 8] = 234; px[row + 9] = 230; px[row + 10] = 223; px[row + 11] = 255;
            // Col 3: Aether Emissive glow
            px[row + 12] = 75; px[row + 13] = 215; px[row + 14] = 255; px[row + 15] = 255;
        }
        using var img = Godot.Image.CreateFromData(w, h, false, Godot.Image.Format.Rgba8, px);
        return ImageTexture.CreateFromImage(img);
    }

    public void TriggerOrderPulse(Vector2 worldPos, byte kind)
        => _overlay?.AddOrderPulse(worldPos.X, worldPos.Y, kind);

    public void BindWorld(SimWorld world)
    {
        _world = world;
        _lastSyncedTick = -1;
        _lastHadMovingUnit = false;
        _lastHadAnyOverlay = false;
        SyncFromSim(updateGpuBuffer: true);
    }

    private static ImageTexture BuildPlaceholderChassisTexture()
    {
        const int size = 24;
        byte[] px = new byte[size * size * 4];
        for (int y = 4; y <= 19; y++)
            for (int x = 4; x <= 19; x++)
            {
                int p = (y * size + x) * 4;
                px[p] = 25; px[p + 1] = 225; px[p + 2] = 25; px[p + 3] = 255;
            }
        return ImageTexture.CreateFromImage(Godot.Image.CreateFromData(size, size, false, Godot.Image.Format.Rgba8, px));
    }
}
