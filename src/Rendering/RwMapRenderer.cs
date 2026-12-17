using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

/// <summary>
/// Chunked GPU map renderer for Aether Crown .tmx maps.
/// Splits arbitrary maps (up to 700x700+ = 14000x14000 px) into 32x32 tile ImageTextures
/// to stay well within GPU max texture limits while keeping draw calls minimal.
/// Also provides a toggleable 1px-per-tile passability + res_pool/spawn debug overlay.
/// </summary>
public partial class RwMapRenderer : Node2D
{
    public const int ChunkTiles = 64;
    public const int MaxLoadedChunks = 48;

    private sealed class TilesetBitmap
    {
        public int Width;
        public int Height;
        public byte[] Rgba = Array.Empty<byte>();
        public ImageTexture? GpuTexture;
    }

    private readonly record struct AnimatedTileInstance(
        float WorldCenterX,
        float WorldCenterY,
        float QuadW,
        float QuadH,
        int BaseLocalId,
        bool FlipH,
        bool FlipV,
        bool FlipD,
        float Opacity);

    private sealed class AnimatedTilesetBatch
    {
        public int TilesetIndex;
        public MultiMesh Mesh = null!;
        public float[] Buffer = Array.Empty<float>();
        public int Stride;
        public List<AnimatedTileInstance> Instances = new();
        public int[] LastFrameIds = Array.Empty<int>();
    }

    private sealed class BakedChunkRef
    {
        public int Cx;
        public int Cy;
        public int StartTileX;
        public int StartTileY;
        public int ChunkPxW;
        public int ChunkPxH;
        public Sprite2D Sprite = null!;
        public ImageTexture Texture = null!;
        public ImageTexture? MaskTexture;
        public ShaderMaterial? Material;
        public long LastUsedFrame;
    }

    private readonly Dictionary<string, TilesetBitmap> _bitmapCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AnimatedTilesetBatch> _animBatches = new();
    private readonly Dictionary<(int Cx, int Cy), BakedChunkRef> _bakedChunks = new();
    private readonly List<(int Cx, int Cy)> _pendingChunks = new();
    private readonly HashSet<(int Cx, int Cy)> _pendingChunkSet = new();
    private readonly List<(int Cx, int Cy)> _frameChunkBatch = new(16);
    private readonly List<BakedChunkRef> _evictScratch = new(32);
    private readonly Queue<byte[]> _chunkPixelPool = new(8);
    private readonly Queue<byte[]> _chunkMaskPool = new(8);
    private long _streamFrameCounter;
    private int _pendingCursor;
    private bool _passabilityDirty;
    private RwCamera? _camera;
    private Shader? _waterLavaShader;
    private Shader? _tileAnimShader;
    private QuadMesh? _tileQuad;
    private Texture2D? _waterLayer1Tex;
    private Texture2D? _waterLayer2Tex;
    private bool _hasFancyWaterTextures;
    private bool _fancyWaterChecked;
    private double _animElapsedMs;
    private Node2D _chunksRoot = null!;
    private Node2D _animTilesRoot = null!;
    private Sprite2D _passabilitySprite = null!;
    private Node2D _markersOverlay = null!;
    private TilesetBitmap?[] _currentTilesetBitmaps = Array.Empty<TilesetBitmap?>();
    private List<RwMapLayer> _currentVisualLayers = new();
    private Dictionary<RwTileset, int> _currentTsIndexMap = new();

    public RwTmxMap? CurrentMap { get; private set; }
    public int LoadedChunkCount => _bakedChunks.Count;
    public int PendingChunkCount => _pendingChunkSet.Count;
    public void BindCamera(RwCamera camera) => _camera = camera;

    public bool ShowPassabilityOverlay
    {
        get => _passabilitySprite != null && _passabilitySprite.Visible;
        set
        {
            if (_passabilitySprite != null)
            {
                if (value && _passabilityDirty && CurrentMap != null)
                {
                    BuildPassabilityTexture(CurrentMap);
                    _passabilityDirty = false;
                }
                _passabilitySprite.Visible = value;
            }
        }
    }

    public bool ShowSpawnAndResMarkers
    {
        get => _markersOverlay != null && _markersOverlay.Visible;
        set
        {
            if (_markersOverlay != null)
            {
                _markersOverlay.Visible = value;
                _markersOverlay.QueueRedraw();
            }
        }
    }

    public override void _Ready()
    {
        _chunksRoot = new Node2D { Name = "TileChunks" };
        AddChild(_chunksRoot);

        _animTilesRoot = new Node2D { Name = "AnimatedTilesRoot" };
        AddChild(_animTilesRoot);

        _passabilitySprite = new Sprite2D
        {
            Name = "PassabilityOverlay",
            Centered = false,
            Visible = false,
            ZIndex = 10,
            TextureFilter = TextureFilterEnum.Nearest
        };
        AddChild(_passabilitySprite);

        _markersOverlay = new MarkersOverlayNode(this)
        {
            Name = "MarkersOverlay",
            Visible = false,
            ZIndex = 11
        };
        AddChild(_markersOverlay);

        InitializePropLayer();
        InitializeContinentWorldLayers();
        InitializeFogLayer();
    }

    public override void _Process(double delta)
    {
        if (CurrentMap == null)
            return;

        _streamFrameCounter++;
        if (CurrentMap.IsContinentWorld)
        {
            PumpContinentChunkStreaming();
            _worldWaterRenderer?.StepAnimation(delta, _camera, _lastTintR, _lastTintG, _lastTintB, MathF.Max(0f, _lastNightFactor), MathF.Max(0f, _lastEclipseFactor));
            _worldPropBatchRenderer?.StepEffectsAnimation(delta, _camera, _lastTintR, _lastTintG, _lastTintB, MathF.Max(0f, _lastNightFactor), MathF.Max(0f, _lastEclipseFactor));
        }
        else if (CurrentMap.IsProcedural)
            PumpProceduralChunkStreaming();
        else if (_pendingChunkSet.Count > 0)
            PumpPendingChunks();

        if (_animBatches.Count == 0)
            return;

        long perfTs = RwFrameProfiler.BeginScope();
        try
        {
            _animElapsedMs += delta * 1000.0;

            for (int b = 0; b < _animBatches.Count; b++)
            {
                AnimatedTilesetBatch batch = _animBatches[b];
                RwTileset ts = CurrentMap.Tilesets[batch.TilesetIndex];
                TilesetBitmap? bmp = _currentTilesetBitmaps[batch.TilesetIndex];
                if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) continue;

                float invW = 1f / bmp.Width;
                float invH = 1f / bmp.Height;
                float du = ts.TileWidth * invW;
                float dv = ts.TileHeight * invH;
                int stride = batch.Stride;
                bool dirty = false;

                for (int i = 0; i < batch.Instances.Count; i++)
                {
                    AnimatedTileInstance inst = batch.Instances[i];
                    int newFrame = ts.ResolveAnimatedLocalId(inst.BaseLocalId, _animElapsedMs);
                    if (newFrame == batch.LastFrameIds[i]) continue;

                    batch.LastFrameIds[i] = newFrame;
                    ts.GetSourceRect(newFrame, out int srcX, out int srcY);
                    int off = i * stride;
                    if (stride >= 16)
                    {
                        batch.Buffer[off + 12] = srcX * invW;
                        batch.Buffer[off + 13] = srcY * invH;
                        batch.Buffer[off + 14] = du;
                        batch.Buffer[off + 15] = dv;
                    }
                    dirty = true;
                }

                if (dirty)
                    RenderingServer.MultimeshSetBuffer(batch.Mesh.GetRid(), batch.Buffer);
            }
        }
        finally
        {
            RwFrameProfiler.EndScope(PerfScope.MapAnim, perfTs);
        }
    }

    public void RefreshClearedTile(int mapX, int mapY)
    {
        if (CurrentMap == null || CurrentMap.IsContinentWorld) return;
        int cx = mapX / ChunkTiles;
        int cy = mapY / ChunkTiles;
        if (!_bakedChunks.TryGetValue((cx, cy), out BakedChunkRef? chunk)) return;

        int tileW = CurrentMap.TileWidth;
        int tileH = CurrentMap.TileHeight;
        using Godot.Image? gpuImg = chunk.Texture.GetImage();
        if (gpuImg == null) return;
        if (gpuImg.GetFormat() != Godot.Image.Format.Rgba8) gpuImg.Convert(Godot.Image.Format.Rgba8);
        byte[] pixels = gpuImg.GetData();
        RedrawTileCell(pixels, chunk.ChunkPxW, mapX, mapY, mapX - chunk.StartTileX, mapY - chunk.StartTileY, tileW, tileH);

        using var img = Godot.Image.CreateFromData(chunk.ChunkPxW, chunk.ChunkPxH, false, Godot.Image.Format.Rgba8, pixels);
        chunk.Texture.Update(img);
    }

    private void RedrawTileCell(
        byte[] chunkPixels,
        int chunkPxW,
        int mapX,
        int mapY,
        int localTx,
        int localTy,
        int tileW,
        int tileH)
    {
        if (CurrentMap == null) return;

        RwTileBlitter.ClearRect(chunkPixels, chunkPxW, localTx * tileW, localTy * tileH, tileW, tileH);
        foreach (RwMapLayer layer in _currentVisualLayers)
        {
            if (mapX >= layer.Width || mapY >= layer.Height) continue;
            uint rawGid = layer.Gids[mapY * layer.Width + mapX];
            if ((rawGid & RwTmxMap.GidMask) == 0) continue;

            RwTileset? ts = CurrentMap.ResolveGid(rawGid, out int localId);
            if (ts == null) continue;
            if (ts.TryGetTileMetadata(localId, out TileMetadata? meta) &&
                (meta.Flags & (TileTerrainFlags.ShowFog | TileTerrainFlags.UnitSpawn)) != 0)
                continue;

            TilesetBitmap? bmp = _currentTilesetBitmaps[_currentTsIndexMap[ts]];
            if (bmp == null) continue;

            int activeId = ts.ResolveAnimatedLocalId(localId, _animElapsedMs);
            ts.GetSourceRect(activeId, out int srcX, out int srcY);
            float effOpacity = layer.Name.Equals("Ground", StringComparison.OrdinalIgnoreCase) ? 1.0f : layer.Opacity;
            RwTileBlitter.BlitTileRgba(
                bmp.Rgba, bmp.Width, bmp.Height,
                srcX, srcY, ts.TileWidth, ts.TileHeight,
                chunkPixels, chunkPxW,
                localTx * tileW + Mathf.RoundToInt(layer.OffsetX),
                localTy * tileH + (tileH - ts.TileHeight) + Mathf.RoundToInt(layer.OffsetY),
                (rawGid & RwTmxMap.FlipHorizontalFlag) != 0,
                (rawGid & RwTmxMap.FlipVerticalFlag) != 0,
                (rawGid & RwTmxMap.FlipDiagonalFlag) != 0,
                effOpacity);
        }
    }

    private void BuildPassabilityTexture(RwTmxMap map)
    {
        int step = Math.Max(1, Math.Max(map.Width, map.Height) / 1024);
        int w = (map.Width + step - 1) / step;
        int h = (map.Height + step - 1) / step;
        byte[] pixels = new byte[w * h * 4];

        for (int py = 0; py < h; py++)
        {
            int ty = Math.Min(map.Height - 1, py * step);
            int rowOff = ty * map.Width;
            for (int px = 0; px < w; px++)
            {
                int tx = Math.Min(map.Width - 1, px * step);
                int i = rowOff + tx;
                TileTerrainFlags f = map.TerrainGrid[i];
                byte mask = map.PassabilityGrid[i];

                byte r = 40, g = 180, b = 70, a = 95;
                if ((f & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff)) != 0)
                { r = 220; g = 45; b = 45; a = 145; }
                else if ((f & TileTerrainFlags.CliffSoft) != 0)
                { r = 240; g = 155; b = 35; a = 140; }
                else if ((f & TileTerrainFlags.Lava) != 0)
                { r = 200; g = 40; b = 220; a = 150; }
                else if ((f & TileTerrainFlags.DeepWater) != 0)
                { r = 25; g = 75; b = 200; a = 135; }
                else if ((f & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater)) != 0)
                { r = 65; g = 155; b = 245; a = 120; }
                else if ((mask & (1 << (int)MovementType.Land)) == 0)
                { r = 180; g = 60; b = 60; a = 135; }

                if ((f & TileTerrainFlags.ResPool) != 0)
                { r = 255; g = 235; b = 40; a = 210; }

                int p = (py * w + px) * 4;
                pixels[p] = r; pixels[p + 1] = g; pixels[p + 2] = b; pixels[p + 3] = a;
            }
        }

        using var img = Godot.Image.CreateFromData(w, h, false, Godot.Image.Format.Rgba8, pixels);
        _passabilitySprite.Texture = ImageTexture.CreateFromImage(img);
        _passabilitySprite.Scale = new Vector2(map.TileWidth * step, map.TileHeight * step);
    }

    private sealed partial class MarkersOverlayNode : Node2D
    {
        private readonly RwMapRenderer _owner;
        public MarkersOverlayNode(RwMapRenderer owner) => _owner = owner;

        public override void _Draw()
        {
            RwTmxMap? map = _owner.CurrentMap;
            if (map == null) return;

            float tw = map.TileWidth;
            float th = map.TileHeight;

            foreach (var (rx, ry) in map.ResourcePools)
            {
                var center = new Vector2((rx + 0.5f) * tw, (ry + 0.5f) * th);
                DrawArc(center, tw * 0.7f, 0, Mathf.Tau, 16, new Color(1f, 0.9f, 0.1f, 0.9f), 2.5f);
            }

            foreach (UnitSpawnPoint sp in map.UnitSpawns)
            {
                var center = new Vector2((sp.TileX + 0.5f) * tw, (sp.TileY + 0.5f) * th);
                Color col = sp.TeamId >= 0
                    ? Color.FromHsv((sp.TeamId * 0.17f) % 1.0f, 0.85f, 0.95f)
                    : Colors.White;
                DrawCircle(center, tw * 0.55f, col);
            }
        }
    }
}
