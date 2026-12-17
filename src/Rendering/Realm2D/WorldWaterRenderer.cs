using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// 0-alloc GPU <see cref="MultiMeshInstance2D"/> renderer for 14-tick animated water tiles
/// (<c>tilewater*.png</c>) and 2-frame animated waterfalls (<c>tilethac*.png</c>),
/// indexed by 64x64 sectors for O(visible sectors) frame cost.
/// </summary>
public sealed partial class WorldWaterRenderer : Node2D
{
    private const int InitialWaterCapacity = 2048;
    private const int MaxWaterCapacity = 32768;
    private const int InitialWaterfallCapacity = 256;
    private const int MaxWaterfallCapacity = 4096;
    private const int Stride = 16;

    private readonly struct SheetSlot
    {
        public readonly int OffsetX;
        public readonly int OffsetY;
        public readonly int Width;
        public readonly int Height;
        public readonly bool Valid;

        public SheetSlot(int ox, int oy, int w, int h)
        {
            OffsetX = ox;
            OffsetY = oy;
            Width = w;
            Height = h;
            Valid = w >= 24 && h >= 24;
        }
    }

    private readonly WorldWaterSectorIndex _waterIndex = new();
    private readonly WorldWaterfallSectorIndex _waterfallIndex = new();
    private readonly SheetSlot[] _waterSlots = new SheetSlot[32];
    private readonly Dictionary<string, SheetSlot> _waterfallSlots = new(StringComparer.OrdinalIgnoreCase);

    private ImageTexture? _waterSheetTex;
    private ImageTexture? _waterfallSheetTex;
    private int _waterTexW = 1, _waterTexH = 1;
    private int _waterfallTexW = 1, _waterfallTexH = 1;

    private MultiMesh _waterMesh = null!;
    private MultiMeshInstance2D _waterNode = null!;
    private ShaderMaterial? _waterMat;
    private float[] _waterBuf = new float[InitialWaterCapacity * Stride];

    private MultiMesh _waterfallMesh = null!;
    private MultiMeshInstance2D _waterfallNode = null!;
    private ShaderMaterial? _waterfallMat;
    private float[] _waterfallBuf = new float[InitialWaterfallCapacity * Stride];

    private RwTmxMap? _map;
    private Shader? _realmShader;
    private double _tickAccum;
    private int _animTick;
    private int _lastRenderedWaterTick = -1;
    private int _lastRenderedWaterfallTick = -1;
    private Vector2 _lastCamPos = new(float.NaN, float.NaN);
    private float _lastCamZoom = -1f;

    public int CurrentAnimTick => _animTick;
    public int VisibleWaterInstanceCount => _waterMesh?.VisibleInstanceCount ?? 0;
    public int VisibleWaterfallInstanceCount => _waterfallMesh?.VisibleInstanceCount ?? 0;
    public int IndexedWaterTileCount => _waterIndex.TotalWaterTiles;
    public int IndexedWaterfallCount => _waterfallIndex.TotalCount;

    public override void _Ready()
    {
        _realmShader = ResourceLoader.Load<Shader>("res://shaders/realm_sprite_instanced.gdshader");
        var quad = new QuadMesh { Size = new Vector2(1f, 1f) };

        (_waterMesh, _waterNode, _waterMat) = CreateBatch("WorldWaterMultiMesh", quad, _realmShader, InitialWaterCapacity, zIndex: 0);
        (_waterfallMesh, _waterfallNode, _waterfallMat) = CreateBatch("WorldWaterfallMultiMesh", quad, _realmShader, InitialWaterfallCapacity, zIndex: 1);

        AddChild(_waterNode);
        AddChild(_waterfallNode);
    }

    private static (MultiMesh Mesh, MultiMeshInstance2D Node, ShaderMaterial? Mat) CreateBatch(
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
        ShaderMaterial? mat = shader != null ? new ShaderMaterial { Shader = shader } : null;
        if (mat != null)
            mat.SetShaderParameter("use_atlas_array", false);

        var node = new MultiMeshInstance2D
        {
            Name = name,
            Multimesh = mesh,
            ZIndex = zIndex,
            TextureFilter = TextureFilterEnum.Nearest,
            Material = mat
        };
        return (mesh, node, mat);
    }

    public void BindAssets(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        BuildCombinedWaterTexture(vfs, catalog);
        BuildCombinedWaterfallTexture(vfs, catalog);
    }

    public void BindMap(RwTmxMap? map, RealmMasterCatalog? catalog)
    {
        _map = map;
        _animTick = 0;
        _tickAccum = 0.0;
        _lastRenderedWaterTick = -1;
        _lastRenderedWaterfallTick = -1;
        _lastCamZoom = -1f;

        if (map == null || !map.IsContinentWorld || catalog == null)
        {
            if (_waterMesh != null) _waterMesh.VisibleInstanceCount = 0;
            if (_waterfallMesh != null) _waterfallMesh.VisibleInstanceCount = 0;
            return;
        }

        _waterIndex.Build(map, catalog, (tsId, waterIdx) =>
        {
            if (tsId >= _waterSlots.Length) return false;
            SheetSlot s = _waterSlots[tsId];
            if (!s.Valid) return false;
            int sx = (waterIdx / 10) * WorldWaterAnimation.DefaultTileSize;
            int sy = (waterIdx % 10) * WorldWaterAnimation.DefaultTileSize;
            return sx + WorldWaterAnimation.DefaultTileSize <= s.Width &&
                   sy + WorldWaterAnimation.DefaultTileSize <= s.Height;
        });
        _waterfallIndex.Build(map.WorldWaterfalls, map.Width, map.Height);
    }

    public void ClearMap()
    {
        _map = null;
        if (_waterMesh != null) _waterMesh.VisibleInstanceCount = 0;
        if (_waterfallMesh != null) _waterfallMesh.VisibleInstanceCount = 0;
    }

    public void StepAnimation(
        double delta,
        RwCamera? camera,
        float tintR,
        float tintG,
        float tintB,
        float nightFactor,
        float eclipseFactor)
    {
        if (_map == null || !_map.IsContinentWorld || _waterMesh == null || _waterfallMesh == null)
            return;

        float zoom = camera?.Zoom.X ?? 1f;
        if (zoom < 0.28f)
        {
            _waterMesh.VisibleInstanceCount = 0;
            _waterfallMesh.VisibleInstanceCount = 0;
            return;
        }

        const double step = 1.0 / WorldWaterAnimation.AnimationFps; // 15 FPS exact cadence
        _tickAccum += delta;
        if (_tickAccum >= step)
        {
            int adv = (int)(_tickAccum / step);
            _tickAccum -= adv * step;
            _animTick += adv;
        }

        var tintVec = new Vector3(tintR, tintG, tintB);
        if (_waterMat != null)
        {
            _waterMat.SetShaderParameter("day_night_tint", tintVec);
            _waterMat.SetShaderParameter("night_factor", nightFactor);
            _waterMat.SetShaderParameter("blood_eclipse", eclipseFactor);
        }
        if (_waterfallMat != null)
        {
            _waterfallMat.SetShaderParameter("day_night_tint", tintVec);
            _waterfallMat.SetShaderParameter("night_factor", nightFactor);
            _waterfallMat.SetShaderParameter("blood_eclipse", eclipseFactor);
        }

        Vector2 camPos = camera?.Position ?? Vector2.Zero;
        bool camMoved = camPos != _lastCamPos || MathF.Abs(zoom - _lastCamZoom) > 0.001f;
        int waterPhase = _animTick % WorldWaterAnimation.WaterAnimationCycleTicks;
        int wfFrame = WorldWaterAnimation.ComputeWaterfallFrame(_animTick);

        if (!camMoved && waterPhase == _lastRenderedWaterTick && wfFrame == _lastRenderedWaterfallTick)
            return;

        Rect2 view = camera != null
            ? camera.GetVisibleWorldRect().Grow(96f)
            : new Rect2(0f, 0f, _map.WorldWidth, _map.WorldHeight);

        if (camMoved || waterPhase != _lastRenderedWaterTick)
        {
            UpdateVisibleWaterInstances(_map, view, waterPhase);
            _lastRenderedWaterTick = waterPhase;
        }

        if (camMoved || wfFrame != _lastRenderedWaterfallTick)
        {
            UpdateVisibleWaterfallInstances(_map, view, wfFrame);
            _lastRenderedWaterfallTick = wfFrame;
        }

        _lastCamPos = camPos;
        _lastCamZoom = zoom;
    }

    private void UpdateVisibleWaterInstances(RwTmxMap map, Rect2 view, int phase)
    {
        if (_waterSheetTex == null || _waterIndex.TotalWaterTiles == 0)
        {
            _waterMesh.VisibleInstanceCount = 0;
            return;
        }

        int tw = map.TileWidth > 0 ? map.TileWidth : WorldWaterAnimation.DefaultTileSize;
        int th = map.TileHeight > 0 ? map.TileHeight : WorldWaterAnimation.DefaultTileSize;
        int secPxW = _waterIndex.SectorSize * tw;
        int secPxH = _waterIndex.SectorSize * th;

        int minSx = Math.Clamp((int)MathF.Floor(view.Position.X / secPxW), 0, _waterIndex.SectorsX - 1);
        int maxSx = Math.Clamp((int)MathF.Floor(view.End.X / secPxW), 0, _waterIndex.SectorsX - 1);
        int minSy = Math.Clamp((int)MathF.Floor(view.Position.Y / secPxH), 0, _waterIndex.SectorsY - 1);
        int maxSy = Math.Clamp((int)MathF.Floor(view.End.Y / secPxH), 0, _waterIndex.SectorsY - 1);

        int minTx = (int)MathF.Floor(view.Position.X / tw) - 1;
        int maxTx = (int)MathF.Ceiling(view.End.X / tw) + 1;
        int minTy = (int)MathF.Floor(view.Position.Y / th) - 1;
        int maxTy = (int)MathF.Ceiling(view.End.Y / th) + 1;

        float invW = 1f / _waterTexW;
        float invH = 1f / _waterTexH;
        float du = tw * invW;
        float dv = th * invH;
        float halfTw = tw * 0.5f;
        float halfTh = th * 0.5f;

        bool drawEven = phase < WorldWaterAnimation.WaterAnimationHalfCycle;
        bool drawOdd = phase > WorldWaterAnimation.WaterAnimationHalfCycle;
        if (!drawEven && !drawOdd)
        {
            _waterMesh.VisibleInstanceCount = 0;
            return;
        }

        int count = 0;
        for (int sy = minSy; sy <= maxSy && count < MaxWaterCapacity; sy++)
        {
            for (int sx = minSx; sx <= maxSx && count < MaxWaterCapacity; sx++)
            {
                ReadOnlySpan<WorldWaterTileCell> cells = _waterIndex.GetSectorCells(sx, sy);
                for (int i = 0; i < cells.Length && count < MaxWaterCapacity; i++)
                {
                    WorldWaterTileCell c = cells[i];
                    bool isOdd = (c.TileX & 1) != 0;
                    if ((isOdd && !drawOdd) || (!isOdd && !drawEven)) continue;
                    if (c.TileX < minTx || c.TileX > maxTx || c.TileY < minTy || c.TileY > maxTy) continue;

                    SheetSlot slot = _waterSlots[c.TilesetId];
                    if (!slot.Valid) continue;

                    int srcX = slot.OffsetX + (c.WaterIdx / 10) * tw;
                    int srcY = slot.OffsetY + (c.WaterIdx % 10) * th;
                    float cx = c.TileX * tw + halfTw;
                    float cy = c.TileY * th + halfTh;

                    GrowBufferIfNeeded(_waterMesh, ref _waterBuf, count + 1, MaxWaterCapacity);
                    WriteQuad(_waterBuf, count++, cx, cy, tw, th, srcX * invW, srcY * invH, du, dv);
                }
            }
        }

        _waterMesh.VisibleInstanceCount = count;
        if (count > 0)
            RenderingServer.MultimeshSetBuffer(_waterMesh.GetRid(), _waterBuf);
    }

    private void UpdateVisibleWaterfallInstances(RwTmxMap map, Rect2 view, int frame)
    {
        if (_waterfallSheetTex == null || _waterfallIndex.TotalCount == 0)
        {
            _waterfallMesh.VisibleInstanceCount = 0;
            return;
        }

        int tw = map.TileWidth > 0 ? map.TileWidth : WorldWaterAnimation.DefaultTileSize;
        int th = map.TileHeight > 0 ? map.TileHeight : WorldWaterAnimation.DefaultTileSize;
        int secPxW = _waterfallIndex.SectorSize * tw;
        int secPxH = _waterfallIndex.SectorSize * th;

        int minSx = Math.Clamp((int)MathF.Floor(view.Position.X / secPxW), 0, _waterfallIndex.SectorsX - 1);
        int maxSx = Math.Clamp((int)MathF.Floor(view.End.X / secPxW), 0, _waterfallIndex.SectorsX - 1);
        int minSy = Math.Clamp((int)MathF.Floor(view.Position.Y / secPxH), 0, _waterfallIndex.SectorsY - 1);
        int maxSy = Math.Clamp((int)MathF.Floor(view.End.Y / secPxH), 0, _waterfallIndex.SectorsY - 1);

        float minX = view.Position.X - 48f;
        float maxX = view.End.X + 48f;
        float minY = view.Position.Y - 64f;
        float maxY = view.End.Y + 64f;
        float invW = 1f / _waterfallTexW;
        float invH = 1f / _waterfallTexH;

        List<WorldWaterfallPlacement> all = map.WorldWaterfalls;
        int count = 0;

        for (int sy = minSy; sy <= maxSy && count < MaxWaterfallCapacity; sy++)
        {
            for (int sx = minSx; sx <= maxSx && count < MaxWaterfallCapacity; sx++)
            {
                ReadOnlySpan<int> indices = _waterfallIndex.GetSectorIndices(sx, sy);
                for (int i = 0; i < indices.Length && count < MaxWaterfallCapacity; i++)
                {
                    WorldWaterfallPlacement wf = all[indices[i]];
                    if (wf.WorldX < minX || wf.WorldX > maxX || wf.WorldY < minY || wf.WorldY > maxY)
                        continue;

                    if (!_waterfallSlots.TryGetValue(wf.SpriteFile, out SheetSlot slot) || !slot.Valid)
                        continue;

                    float frameH = slot.Height * 0.5f;
                    float srcY = slot.OffsetY + frame * frameH;
                    float cx = wf.WorldX + slot.Width * 0.5f;
                    float cy = wf.WorldY + frameH * 0.5f;

                    GrowBufferIfNeeded(_waterfallMesh, ref _waterfallBuf, count + 1, MaxWaterfallCapacity);
                    WriteQuad(_waterfallBuf, count++, cx, cy, slot.Width, frameH,
                        slot.OffsetX * invW, srcY * invH, slot.Width * invW, frameH * invH);
                }
            }
        }

        _waterfallMesh.VisibleInstanceCount = count;
        if (count > 0)
            RenderingServer.MultimeshSetBuffer(_waterfallMesh.GetRid(), _waterfallBuf);
    }

    private void BuildCombinedWaterTexture(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        Array.Clear(_waterSlots);
        var loaded = new List<(int TsId, byte[] Rgba, int W, int H)>(16);
        int sumW = 0, maxH = 0;

        for (int i = 0; i < catalog.AllTilesets.Length; i++)
        {
            TileInfo ti = catalog.AllTilesets[i];
            if ((uint)ti.TilesetId >= _waterSlots.Length || string.IsNullOrEmpty(ti.WaterTilesetFile))
                continue;
            string vfsPath = RealmVfsBridge.ResolveWorldPath($"maps/tiles/{ti.WaterTilesetFile}");
            if (!vfs.Exists(vfsPath)) continue;

            using var img = new Godot.Image();
            if (img.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok) continue;
            if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);

            int w = img.GetWidth();
            int h = img.GetHeight();
            if (w < WorldWaterAnimation.DefaultTileSize || h < WorldWaterAnimation.DefaultTileSize) continue;

            loaded.Add((ti.TilesetId, img.GetData(), w, h));
            sumW += w;
            if (h > maxH) maxH = h;
        }

        _waterSheetTex?.Dispose();
        _waterSheetTex = null;
        if (loaded.Count == 0) return;

        _waterTexW = NextPow2(sumW);
        _waterTexH = NextPow2(maxH);
        byte[] atlasRgba = new byte[_waterTexW * _waterTexH * 4];
        int cursorX = 0;

        for (int i = 0; i < loaded.Count; i++)
        {
            var item = loaded[i];
            BlitRgba(item.Rgba, item.W, item.H, atlasRgba, _waterTexW, cursorX, 0);
            _waterSlots[item.TsId] = new SheetSlot(cursorX, 0, item.W, item.H);
            cursorX += item.W;
        }

        using var outImg = Godot.Image.CreateFromData(_waterTexW, _waterTexH, false, Godot.Image.Format.Rgba8, atlasRgba);
        _waterSheetTex = ImageTexture.CreateFromImage(outImg);
        if (_waterNode != null) _waterNode.Texture = _waterSheetTex;
        _waterMat?.SetShaderParameter("atlas_page_size", (float)Math.Max(_waterTexW, _waterTexH));
    }

    private void BuildCombinedWaterfallTexture(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        _waterfallSlots.Clear();
        var loaded = new List<(string FileName, byte[] Rgba, int W, int H)>(12);
        int sumW = 0, maxH = 0;

        foreach (string vfsPath in vfs.EnumerateFiles(RealmVfsBridge.WorldPrefix + "/maps/tiles", ".png"))
        {
            int slash = vfsPath.LastIndexOf('/');
            string fileName = slash >= 0 ? vfsPath[(slash + 1)..] : vfsPath;
            if (!fileName.StartsWith("tilethac", StringComparison.OrdinalIgnoreCase))
                continue;
            if (_waterfallSlots.ContainsKey(fileName)) continue;

            using var img = new Godot.Image();
            if (img.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok) continue;
            if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);

            int w = img.GetWidth();
            int h = img.GetHeight();
            if (w < 8 || h < 16) continue;

            loaded.Add((fileName, img.GetData(), w, h));
            sumW += w;
            if (h > maxH) maxH = h;
            _waterfallSlots[fileName] = default;
        }

        _waterfallSheetTex?.Dispose();
        _waterfallSheetTex = null;
        _waterfallSlots.Clear();
        if (loaded.Count == 0) return;

        _waterfallTexW = NextPow2(sumW);
        _waterfallTexH = NextPow2(maxH);
        byte[] atlasRgba = new byte[_waterfallTexW * _waterfallTexH * 4];
        int cursorX = 0;

        for (int i = 0; i < loaded.Count; i++)
        {
            var item = loaded[i];
            BlitRgba(item.Rgba, item.W, item.H, atlasRgba, _waterfallTexW, cursorX, 0);
            _waterfallSlots[item.FileName] = new SheetSlot(cursorX, 0, item.W, item.H);
            cursorX += item.W;
        }

        using var outImg = Godot.Image.CreateFromData(_waterfallTexW, _waterfallTexH, false, Godot.Image.Format.Rgba8, atlasRgba);
        _waterfallSheetTex = ImageTexture.CreateFromImage(outImg);
        if (_waterfallNode != null) _waterfallNode.Texture = _waterfallSheetTex;
        _waterfallMat?.SetShaderParameter("atlas_page_size", (float)Math.Max(_waterfallTexW, _waterfallTexH));
    }

    private static void BlitRgba(byte[] src, int sw, int sh, byte[] dst, int dw, int dstX, int dstY)
    {
        int rowBytes = sw * 4;
        for (int y = 0; y < sh; y++)
            Buffer.BlockCopy(src, y * rowBytes, dst, ((dstY + y) * dw + dstX) * 4, rowBytes);
    }

    private static int NextPow2(int v)
    {
        int p = 64;
        while (p < v && p < 4096) p <<= 1;
        return p;
    }

    private static void GrowBufferIfNeeded(MultiMesh mesh, ref float[] buf, int needed, int maxCap)
    {
        if (needed <= mesh.InstanceCount && buf.Length >= needed * Stride) return;
        int nextCap = Math.Max(1, mesh.InstanceCount);
        while (nextCap < needed && nextCap < maxCap) nextCap = Math.Min(maxCap, nextCap * 2);
        if (buf.Length < nextCap * Stride) Array.Resize(ref buf, nextCap * Stride);
        if (mesh.InstanceCount < nextCap) mesh.InstanceCount = nextCap;
    }

    private static void WriteQuad(
        float[] buf, int index,
        float cx, float cy, float w, float h,
        float u0, float v0, float du, float dv)
    {
        int off = index * Stride;
        buf[off + 0] = w;  buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = cx;
        buf[off + 4] = 0f; buf[off + 5] = h;  buf[off + 6] = 0f; buf[off + 7] = cy;
        buf[off + 8] = 1f; buf[off + 9] = 1f; buf[off + 10] = 1f; buf[off + 11] = 1f;
        buf[off + 12] = u0; buf[off + 13] = v0; buf[off + 14] = du; buf[off + 15] = dv;
    }

    public override void _ExitTree()
    {
        _waterSheetTex?.Dispose();
        _waterfallSheetTex?.Dispose();
    }
}
