using System;
using System.Collections.Generic;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private static Dictionary<int, List<AnimatedTileInstance>>? CollectAnimatedTiles(
        RwTmxMap map,
        List<RwMapLayer> visualLayers,
        Dictionary<RwTileset, int> tsIndexMap)
    {
        Dictionary<int, List<AnimatedTileInstance>>? animByTileset = null;
        int tileW = map.TileWidth;
        int tileH = map.TileHeight;

        for (int layerIdx = 0; layerIdx < visualLayers.Count; layerIdx++)
        {
            RwMapLayer layer = visualLayers[layerIdx];
            int lw = Math.Min(layer.Width, map.Width);
            int lh = Math.Min(layer.Height, map.Height);
            float effectiveOpacity = layer.Name.Equals("Ground", StringComparison.OrdinalIgnoreCase) ? 1.0f : layer.Opacity;
            int layerOffsetX = (int)MathF.Round(layer.OffsetX);
            int layerOffsetY = (int)MathF.Round(layer.OffsetY);

            for (int mapY = 0; mapY < lh; mapY++)
            {
                int layerRow = mapY * layer.Width;
                for (int mapX = 0; mapX < lw; mapX++)
                {
                    uint rawGid = layer.Gids[layerRow + mapX];
                    if ((rawGid & RwTmxMap.GidMask) == 0) continue;

                    RwTileset? ts = map.ResolveGid(rawGid, out int localId);
                    if (ts == null || ts.Animations.Count == 0) continue;
                    if (!ts.TryGetAnimation(localId, out AnimatedTileInfo? anim) || anim.Frames.Length == 0) continue;
                    if (ts.TryGetTileMetadata(localId, out TileMetadata? meta) &&
                        (meta.Flags & (TileTerrainFlags.ShowFog | TileTerrainFlags.UnitSpawn)) != 0)
                        continue;

                    int tsIdx = tsIndexMap[ts];
                    animByTileset ??= new Dictionary<int, List<AnimatedTileInstance>>();
                    if (!animByTileset.TryGetValue(tsIdx, out var animList))
                    {
                        animList = new List<AnimatedTileInstance>(64);
                        animByTileset[tsIdx] = animList;
                    }

                    bool flipH = (rawGid & RwTmxMap.FlipHorizontalFlag) != 0;
                    bool flipV = (rawGid & RwTmxMap.FlipVerticalFlag) != 0;
                    bool flipD = (rawGid & RwTmxMap.FlipDiagonalFlag) != 0;
                    float drawW = flipD ? ts.TileHeight : ts.TileWidth;
                    float drawH = flipD ? ts.TileWidth : ts.TileHeight;
                    float worldX = (mapX * tileW + layerOffsetX) + drawW * 0.5f;
                    float worldY = (mapY * tileH + layerOffsetY + (tileH - ts.TileHeight)) + drawH * 0.5f;
                    animList.Add(new AnimatedTileInstance(
                        worldX, worldY, drawW, drawH, localId, flipH, flipV, flipD, effectiveOpacity));
                }
            }
        }

        return animByTileset;
    }

    private void BuildAnimatedTileBatches(RwTmxMap map, Dictionary<int, List<AnimatedTileInstance>> animByTileset)
    {
        if (_tileAnimShader == null)
            _tileAnimShader = ResourceLoader.Load<Shader>("res://shaders/rw_tile_anim.gdshader");
        if (_tileAnimShader == null) return;
        _tileQuad ??= new QuadMesh { Size = new Vector2(1f, 1f) };

        foreach (var kv in animByTileset)
        {
            int tsIdx = kv.Key;
            List<AnimatedTileInstance> insts = kv.Value;
            if (insts.Count == 0) continue;

            RwTileset ts = map.Tilesets[tsIdx];
            TilesetBitmap? bmp = _currentTilesetBitmaps[tsIdx];
            if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) continue;

            if (bmp.GpuTexture == null)
            {
                using var tsImg = Godot.Image.CreateFromData(bmp.Width, bmp.Height, false, Godot.Image.Format.Rgba8, bmp.Rgba);
                bmp.GpuTexture = ImageTexture.CreateFromImage(tsImg);
            }

            var mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
                UseColors = true,
                UseCustomData = true,
                Mesh = _tileQuad,
                CustomAabb = new Aabb(-100000f, -100000f, -100f, 200000f, 200000f, 200f),
                InstanceCount = insts.Count,
                VisibleInstanceCount = insts.Count
            };

            int stride = mesh.Buffer.Length > 0 && mesh.Buffer.Length % insts.Count == 0
                ? mesh.Buffer.Length / insts.Count
                : 16;
            float[] buf = new float[insts.Count * stride];
            int[] lastIds = new int[insts.Count];
            float invW = 1f / bmp.Width;
            float invH = 1f / bmp.Height;
            float du = ts.TileWidth * invW;
            float dv = ts.TileHeight * invH;

            for (int i = 0; i < insts.Count; i++)
            {
                AnimatedTileInstance inst = insts[i];
                int frameId = ts.ResolveAnimatedLocalId(inst.BaseLocalId, _animElapsedMs);
                lastIds[i] = frameId;
                ts.GetSourceRect(frameId, out int srcX, out int srcY);

                int off = i * stride;
                buf[off + 0] = inst.QuadW; buf[off + 1] = 0f; buf[off + 2] = 0f; buf[off + 3] = inst.WorldCenterX;
                buf[off + 4] = 0f; buf[off + 5] = inst.QuadH; buf[off + 6] = 0f; buf[off + 7] = inst.WorldCenterY;
                if (stride >= 12)
                {
                    buf[off + 8] = inst.FlipH ? 1f : 0f;
                    buf[off + 9] = inst.FlipV ? 1f : 0f;
                    buf[off + 10] = inst.FlipD ? 1f : 0f;
                    buf[off + 11] = inst.Opacity;
                }
                if (stride >= 16)
                {
                    buf[off + 12] = srcX * invW;
                    buf[off + 13] = srcY * invH;
                    buf[off + 14] = du;
                    buf[off + 15] = dv;
                }
            }

            RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buf);
            var mat = new ShaderMaterial { Shader = _tileAnimShader };
            var node = new MultiMeshInstance2D
            {
                Name = $"AnimTiles_{tsIdx}",
                Multimesh = mesh,
                Texture = bmp.GpuTexture,
                Material = mat,
                TextureFilter = TextureFilterEnum.Nearest
            };
            _animTilesRoot.AddChild(node);

            _animBatches.Add(new AnimatedTilesetBatch
            {
                TilesetIndex = tsIdx,
                Mesh = mesh,
                Buffer = buf,
                Stride = stride,
                Instances = insts,
                LastFrameIds = lastIds
            });
        }
    }

    private void EnsureShadersAndFancyWater(RwAssetVfs? vfs)
    {
        if (_waterLavaShader == null)
            _waterLavaShader = ResourceLoader.Load<Shader>("res://shaders/rw_terrain_water_lava.gdshader");
        if (_tileAnimShader == null)
            _tileAnimShader = ResourceLoader.Load<Shader>("res://shaders/rw_tile_anim.gdshader");

        if (_fancyWaterChecked || vfs == null)
            return;
        _fancyWaterChecked = true;

        _waterLayer1Tex = TryLoadNonStubTexture(vfs, "res/drawable/water_layer1.png");
        _waterLayer2Tex = TryLoadNonStubTexture(vfs, "res/drawable/water_layer2.png");
        _hasFancyWaterTextures = _waterLayer1Tex != null && _waterLayer2Tex != null;
    }

    private static Texture2D? TryLoadNonStubTexture(RwAssetVfs vfs, string vfsPath)
    {
        if (!vfs.Exists(vfsPath)) return null;
        byte[] bytes = vfs.ReadAllBytes(vfsPath);
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(bytes) != Error.Ok) return null;
        if (img.GetWidth() <= 1 || img.GetHeight() <= 1) return null;
        return ImageTexture.CreateFromImage(img);
    }

    private TilesetBitmap? GetOrLoadBitmap(RwTileset ts, RwAssetVfs? vfs)
    {
        if (string.IsNullOrEmpty(ts.ResolvedImagePath))
            return null;

        string key = ts.TransparentColor is { } trans
            ? $"{ts.ResolvedImagePath}|{trans.R},{trans.G},{trans.B}"
            : ts.ResolvedImagePath;

        if (_bitmapCache.TryGetValue(key, out TilesetBitmap? cached))
            return cached;

        Godot.Image? img;
        if (vfs != null)
        {
            byte[] bytes = vfs.ReadAllBytes(ts.ResolvedImagePath);
            img = new Godot.Image();
            if (img.LoadPngFromBuffer(bytes) != Error.Ok)
            {
                img.Dispose();
                return null;
            }
        }
        else
        {
            img = Godot.Image.LoadFromFile(ts.ResolvedImagePath);
            if (img == null)
                return null;
        }

        try
        {
            if (img.GetFormat() != Godot.Image.Format.Rgba8)
                img.Convert(Godot.Image.Format.Rgba8);

            byte[] data = img.GetData();

            // Apply color-key transparency from TMX/TSX `trans="rrggbb"`
            if (ts.TransparentColor is { } tc)
            {
                for (int i = 0; i < data.Length; i += 4)
                {
                    if (data[i] == tc.R && data[i + 1] == tc.G && data[i + 2] == tc.B)
                    {
                        data[i + 3] = 0;
                    }
                }
            }

            var bmp = new TilesetBitmap
            {
                Width = img.GetWidth(),
                Height = img.GetHeight(),
                Rgba = data
            };
            _bitmapCache[key] = bmp;
            return bmp;
        }
        finally
        {
            img.Dispose();
        }
    }

    private static void BlitTileRgba(
        TilesetBitmap src,
        int srcX,
        int srcY,
        int tileW,
        int tileH,
        byte[] dst,
        int dstStridePx,
        int dstX,
        int dstY,
        bool flipH,
        bool flipV,
        bool flipD,
        float opacity)
    {
        RwTileBlitter.BlitTileRgba(
            src.Rgba,
            src.Width,
            src.Height,
            srcX,
            srcY,
            tileW,
            tileH,
            dst,
            dstStridePx,
            dstX,
            dstY,
            flipH,
            flipV,
            flipD,
            opacity);
    }
}
