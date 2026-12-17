using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private const int InitialViewportChunkBudget = 12;
    private const int VisibleChunkBakeCapPerFrame = 2;
    private const int BackgroundChunkBakePerFrame = 2;

    private sealed class CpuBakedChunk
    {
        public int Cx;
        public int Cy;
        public int StartTileX;
        public int StartTileY;
        public int CountX;
        public int CountY;
        public int ChunkPxW;
        public int ChunkPxH;
        public byte[] Pixels = Array.Empty<byte>();
        public byte[] WaterLavaMask = Array.Empty<byte>();
        public bool HasAnyPixel;
        public bool HasWater;
        public bool HasLava;
        public bool IsPooled;
    }

    public int LoadMap(
        RwTmxMap map,
        bool bakeGpuTextures = true,
        RwAssetVfs? vfs = null,
        Vector2? focusWorldPos = null,
        bool bakeAllImmediately = false)
    {
        CurrentMap = map;
        _animBatches.Clear();
        _pendingChunks.Clear();
        _pendingChunkSet.Clear();
        _pendingCursor = 0;
        _lastPropVersion = -1;
        foreach (BakedChunkRef oldChunk in _bakedChunks.Values)
        {
            oldChunk.Texture.Dispose();
            oldChunk.MaskTexture?.Dispose();
        }
        _bakedChunks.Clear();
        _animElapsedMs = 0.0;
        ResetFogOverlay();

        foreach (Node child in _chunksRoot.GetChildren()) { _chunksRoot.RemoveChild(child); child.QueueFree(); }
        foreach (Node child in _animTilesRoot.GetChildren()) { _animTilesRoot.RemoveChild(child); child.QueueFree(); }
        if (!bakeGpuTextures) return 0;

        EnsureShadersAndFancyWater(vfs);
        EnsurePropAtlasTexture(vfs);

        if (map.IsContinentWorld)
            return LoadContinentWorldMap(map, vfs, focusWorldPos);

        _worldWaterRenderer?.ClearMap();
        _worldPropBatchRenderer?.ClearMap();
        if (_worldWaterRenderer != null) _worldWaterRenderer.Visible = false;
        if (_worldPropBatchRenderer != null) _worldPropBatchRenderer.Visible = false;
        if (map.IsProcedural)
            return LoadProceduralMap(map, vfs, focusWorldPos);

        if (_overviewSprite != null) _overviewSprite.Visible = false;

        // Preload unique tileset bitmaps on CPU with transparent color-key applied (cached across map loads)
        var tilesetBitmaps = new TilesetBitmap?[map.Tilesets.Count];
        bool anyAnimatedTileset = false;
        for (int i = 0; i < map.Tilesets.Count; i++)
        {
            tilesetBitmaps[i] = GetOrLoadBitmap(map.Tilesets[i], vfs);
            if (map.Tilesets[i].Animations.Count > 0)
                anyAnimatedTileset = true;
        }
        _currentTilesetBitmaps = tilesetBitmaps;

        var tsIndexMap = new Dictionary<RwTileset, int>(map.Tilesets.Count);
        for (int i = 0; i < map.Tilesets.Count; i++)
            tsIndexMap[map.Tilesets[i]] = i;
        _currentTsIndexMap = tsIndexMap;

        // Exact RW visual terrain layers: Ground, GroundDetails, GroundDetails2, and *Items*
        // Excludes `Units`, `PathingOverride`, `set`, and `set-disabled`.
        var visualLayers = new List<RwMapLayer>(map.Layers.Count);
        foreach (RwMapLayer layer in map.Layers)
        {
            if (!layer.IsVisualTerrainLayer) continue;
            visualLayers.Add(layer);
        }
        _currentVisualLayers = visualLayers;

        if (anyAnimatedTileset)
        {
            Dictionary<int, List<AnimatedTileInstance>>? animByTileset = CollectAnimatedTiles(map, visualLayers, tsIndexMap);
            if (animByTileset != null)
                BuildAnimatedTileBatches(map, animByTileset);
        }

        int chunksX = (map.Width + ChunkTiles - 1) / ChunkTiles;
        int chunksY = (map.Height + ChunkTiles - 1) / ChunkTiles;
        int totalChunks = chunksX * chunksY;
        if (totalChunks == 0)
            return 0;

        float chunkWorldW = ChunkTiles * map.TileWidth;
        float chunkWorldH = ChunkTiles * map.TileHeight;
        Vector2 focus = focusWorldPos ?? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);

        var allCoords = new List<(int Cx, int Cy)>(totalChunks);
        for (int cy = 0; cy < chunksY; cy++)
            for (int cx = 0; cx < chunksX; cx++)
                allCoords.Add((cx, cy));

        allCoords.Sort((a, b) =>
        {
            float ax = (a.Cx + 0.5f) * chunkWorldW - focus.X;
            float ay = (a.Cy + 0.5f) * chunkWorldH - focus.Y;
            float bx = (b.Cx + 0.5f) * chunkWorldW - focus.X;
            float by = (b.Cy + 0.5f) * chunkWorldH - focus.Y;
            return (ax * ax + ay * ay).CompareTo(bx * bx + by * by);
        });

        int immediateCount = (bakeAllImmediately || totalChunks <= InitialViewportChunkBudget)
            ? totalChunks
            : InitialViewportChunkBudget;

        _frameChunkBatch.Clear();
        for (int i = 0; i < immediateCount; i++)
            _frameChunkBatch.Add(allCoords[i]);

        BakeChunkBatchParallel(map, _frameChunkBatch);

        for (int i = immediateCount; i < totalChunks; i++)
        {
            var coord = allCoords[i];
            _pendingChunks.Add(coord);
            _pendingChunkSet.Add(coord);
        }

        // Lazy passability debug texture: only build when ShowPassabilityOverlay is actually enabled
        if (_passabilitySprite != null && _passabilitySprite.Visible)
        {
            BuildPassabilityTexture(map);
            _passabilityDirty = false;
        }
        else
        {
            if (_passabilitySprite != null) _passabilitySprite.Texture = null;
            _passabilityDirty = true;
        }

        _markersOverlay.QueueRedraw();
        return totalChunks;
    }

    private void PumpPendingChunks()
    {
        if (CurrentMap == null || _pendingChunkSet.Count == 0)
            return;

        RwTmxMap map = CurrentMap;
        _frameChunkBatch.Clear();

        // Priority 1: immediately bake any unbaked chunks visible inside (or bordering) the active camera viewport
        if (_camera != null)
        {
            Rect2 vis = _camera.GetVisibleWorldRect();
            float chunkWorldW = ChunkTiles * map.TileWidth;
            float chunkWorldH = ChunkTiles * map.TileHeight;
            int chunksX = (map.Width + ChunkTiles - 1) / ChunkTiles;
            int chunksY = (map.Height + ChunkTiles - 1) / ChunkTiles;

            int minCx = Math.Clamp((int)MathF.Floor(vis.Position.X / chunkWorldW) - 1, 0, chunksX - 1);
            int maxCx = Math.Clamp((int)MathF.Floor((vis.Position.X + vis.Size.X) / chunkWorldW) + 1, 0, chunksX - 1);
            int minCy = Math.Clamp((int)MathF.Floor(vis.Position.Y / chunkWorldH) - 1, 0, chunksY - 1);
            int maxCy = Math.Clamp((int)MathF.Floor((vis.Position.Y + vis.Size.Y) / chunkWorldH) + 1, 0, chunksY - 1);

            for (int cy = minCy; cy <= maxCy && _frameChunkBatch.Count < VisibleChunkBakeCapPerFrame; cy++)
            {
                for (int cx = minCx; cx <= maxCx && _frameChunkBatch.Count < VisibleChunkBakeCapPerFrame; cx++)
                {
                    if (_pendingChunkSet.Remove((cx, cy)))
                        _frameChunkBatch.Add((cx, cy));
                }
            }
        }

        // Priority 2: warm up a small nearest-first batch in the background each frame
        if (_frameChunkBatch.Count == 0)
        {
            while (_pendingCursor < _pendingChunks.Count && _frameChunkBatch.Count < BackgroundChunkBakePerFrame)
            {
                var coord = _pendingChunks[_pendingCursor++];
                if (_pendingChunkSet.Remove(coord))
                    _frameChunkBatch.Add(coord);
            }
        }

        if (_frameChunkBatch.Count > 0)
            BakeChunkBatchParallel(map, _frameChunkBatch);

        if (_pendingChunkSet.Count == 0)
        {
            _pendingChunks.Clear();
            _pendingCursor = 0;
        }
    }

    private void BakeChunkBatchParallel(RwTmxMap map, List<(int Cx, int Cy)> coords)
    {
        int n = coords.Count;
        if (n == 0) return;

        var results = new CpuBakedChunk[n];
        if (map.IsProcedural)
        {
            int pxNeed = ChunkTiles * map.TileWidth * ChunkTiles * map.TileHeight * 4;
            int maskNeed = ChunkTiles * ChunkTiles * 4;
            var pxBufs = new byte[n][];
            var mkBufs = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                pxBufs[i] = (_chunkPixelPool.Count > 0 && _chunkPixelPool.Peek().Length == pxNeed)
                    ? _chunkPixelPool.Dequeue()
                    : new byte[pxNeed];
                mkBufs[i] = (_chunkMaskPool.Count > 0 && _chunkMaskPool.Peek().Length == maskNeed)
                    ? _chunkMaskPool.Dequeue()
                    : new byte[maskNeed];
            }

            if (n == 1)
                results[0] = BakeProceduralChunkCpu(map, coords[0].Cx, coords[0].Cy, pxBufs[0], mkBufs[0]);
            else
                Parallel.For(0, n, i => results[i] = BakeProceduralChunkCpu(map, coords[i].Cx, coords[i].Cy, pxBufs[i], mkBufs[i]));

            CommitCpuBakedChunks(results, map);
            for (int i = 0; i < n; i++)
            {
                if (_chunkPixelPool.Count < 8) _chunkPixelPool.Enqueue(pxBufs[i]);
                if (_chunkMaskPool.Count < 8) _chunkMaskPool.Enqueue(mkBufs[i]);
            }
            return;
        }

        if (n == 1)
        {
            results[0] = BakeChunkCpu(map, coords[0].Cx, coords[0].Cy);
        }
        else
        {
            Parallel.For(0, n, i =>
            {
                var c = coords[i];
                results[i] = BakeChunkCpu(map, c.Cx, c.Cy);
            });
        }

        CommitCpuBakedChunks(results, map);
    }

    private CpuBakedChunk BakeChunkCpu(RwTmxMap map, int cx, int cy)
    {
        int tileW = map.TileWidth;
        int tileH = map.TileHeight;
        int startTileX = cx * ChunkTiles;
        int startTileY = cy * ChunkTiles;
        int countX = Math.Min(ChunkTiles, map.Width - startTileX);
        int countY = Math.Min(ChunkTiles, map.Height - startTileY);
        int chunkPxW = countX * tileW;
        int chunkPxH = countY * tileH;

        byte[] chunkPixels = new byte[chunkPxW * chunkPxH * 4];
        byte[] waterLavaMask = new byte[countX * countY * 4];
        bool chunkHasAnyPixel = false;
        bool chunkHasWater = false;
        bool chunkHasLava = false;

        for (int ty = 0; ty < countY; ty++)
        {
            int mapY = startTileY + ty;
            int mapRow = mapY * map.Width;
            for (int tx = 0; tx < countX; tx++)
            {
                int mapX = startTileX + tx;
                TileTerrainFlags tf = map.TerrainGrid[mapRow + mapX];
                bool isCliff = (tf & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff)) != 0;
                bool isBridge = (tf & TileTerrainFlags.WaterBridge) != 0;
                bool isWater = !isBridge && !isCliff && (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
                bool isLava = !isBridge && (tf & (TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0;

                int mp = (ty * countX + tx) * 4;
                if (isWater)
                {
                    waterLavaMask[mp] = 255;
                    chunkHasWater = true;
                }
                if (isLava)
                {
                    waterLavaMask[mp + 1] = 255;
                    chunkHasLava = true;
                }
                waterLavaMask[mp + 3] = 255;
            }
        }

        List<RwMapLayer> visualLayers = _currentVisualLayers;
        TilesetBitmap?[] tilesetBitmaps = _currentTilesetBitmaps;
        Dictionary<RwTileset, int> tsIndexMap = _currentTsIndexMap;

        for (int layerIdx = 0; layerIdx < visualLayers.Count; layerIdx++)
        {
            RwMapLayer layer = visualLayers[layerIdx];
            int lw = Math.Min(layer.Width, map.Width);
            int lh = Math.Min(layer.Height, map.Height);
            float effectiveOpacity = layer.Name.Equals("Ground", StringComparison.OrdinalIgnoreCase)
                ? 1.0f
                : layer.Opacity;
            int layerOffsetX = (int)MathF.Round(layer.OffsetX);
            int layerOffsetY = (int)MathF.Round(layer.OffsetY);

            for (int ty = 0; ty < countY; ty++)
            {
                int mapY = startTileY + ty;
                if (mapY >= lh) continue;

                int layerRow = mapY * layer.Width;
                int dstYBase = ty * tileH + layerOffsetY;

                for (int tx = 0; tx < countX; tx++)
                {
                    int mapX = startTileX + tx;
                    if (mapX >= lw) continue;

                    uint rawGid = layer.Gids[layerRow + mapX];
                    if ((rawGid & RwTmxMap.GidMask) == 0) continue;

                    RwTileset? ts = map.ResolveGid(rawGid, out int localId);
                    if (ts == null) continue;

                    int tsIdx = tsIndexMap[ts];
                    TilesetBitmap? bmp = tilesetBitmaps[tsIdx];
                    if (bmp == null) continue;

                    if (ts.TryGetTileMetadata(localId, out TileMetadata? meta) &&
                        (meta.Flags & (TileTerrainFlags.ShowFog | TileTerrainFlags.UnitSpawn)) != 0)
                    {
                        continue;
                    }

                    if (ts.Animations.Count > 0 && ts.TryGetAnimation(localId, out AnimatedTileInfo? anim) && anim.Frames.Length > 0)
                        continue;

                    bool flipH = (rawGid & RwTmxMap.FlipHorizontalFlag) != 0;
                    bool flipV = (rawGid & RwTmxMap.FlipVerticalFlag) != 0;
                    bool flipD = (rawGid & RwTmxMap.FlipDiagonalFlag) != 0;

                    ts.GetSourceRect(localId, out int srcX, out int srcY);
                    int blitDstY = dstYBase + (tileH - ts.TileHeight);

                    RwTileBlitter.BlitTileRgba(
                        bmp.Rgba,
                        bmp.Width,
                        bmp.Height,
                        srcX,
                        srcY,
                        ts.TileWidth,
                        ts.TileHeight,
                        chunkPixels,
                        chunkPxW,
                        tx * tileW + layerOffsetX,
                        blitDstY,
                        flipH,
                        flipV,
                        flipD,
                        effectiveOpacity);

                    chunkHasAnyPixel = true;
                }
            }
        }

        return new CpuBakedChunk
        {
            Cx = cx,
            Cy = cy,
            StartTileX = startTileX,
            StartTileY = startTileY,
            CountX = countX,
            CountY = countY,
            ChunkPxW = chunkPxW,
            ChunkPxH = chunkPxH,
            Pixels = chunkPixels,
            WaterLavaMask = waterLavaMask,
            HasAnyPixel = chunkHasAnyPixel,
            HasWater = chunkHasWater,
            HasLava = chunkHasLava
        };
    }

    private void CommitCpuBakedChunks(CpuBakedChunk[] batch, RwTmxMap map)
    {
        int tileW = map.TileWidth;
        int tileH = map.TileHeight;
        var tintVec = new Vector3(_lastTintR, _lastTintG, _lastTintB);
        var tintCol = new Color(_lastTintR, _lastTintG, _lastTintB, 1f);
        float nightFactor = MathF.Max(0f, _lastNightFactor);

        for (int i = 0; i < batch.Length; i++)
        {
            CpuBakedChunk c = batch[i];
            if (!c.HasAnyPixel) continue;

            byte[] uploadPixels = c.Pixels;
            int expectedBytes = c.ChunkPxW * c.ChunkPxH * 4;
            if (c.IsPooled && uploadPixels.Length != expectedBytes)
            {
                uploadPixels = new byte[expectedBytes];
                for (int row = 0; row < c.ChunkPxH; row++)
                    Buffer.BlockCopy(c.Pixels, row * c.ChunkPxW * 4, uploadPixels, row * c.ChunkPxW * 4, c.ChunkPxW * 4);
            }

            using var img = Godot.Image.CreateFromData(c.ChunkPxW, c.ChunkPxH, false, Godot.Image.Format.Rgba8, uploadPixels);
            var tex = ImageTexture.CreateFromImage(img);
            var sprite = new Sprite2D
            {
                Texture = tex,
                Centered = false,
                Position = new Vector2(c.StartTileX * tileW, c.StartTileY * tileH),
                TextureFilter = TextureFilterEnum.Nearest
            };

            ImageTexture? maskTex = null;
            ShaderMaterial? mat = null;
            if ((c.HasWater || c.HasLava || map.IsProcedural) && _waterLavaShader != null)
            {
                byte[] maskUpload = c.WaterLavaMask;
                int expectedMask = c.CountX * c.CountY * 4;
                if (c.IsPooled && maskUpload.Length != expectedMask)
                {
                    maskUpload = new byte[expectedMask];
                    Buffer.BlockCopy(c.WaterLavaMask, 0, maskUpload, 0, expectedMask);
                }
                using var maskImg = Godot.Image.CreateFromData(c.CountX, c.CountY, false, Godot.Image.Format.Rgba8, maskUpload);
                maskTex = ImageTexture.CreateFromImage(maskImg);
                mat = new ShaderMaterial { Shader = _waterLavaShader };
                mat.SetShaderParameter("mask_tex", maskTex);
                mat.SetShaderParameter("chunk_tile_origin", new Vector2(c.StartTileX, c.StartTileY));
                mat.SetShaderParameter("chunk_tiles", new Vector2(c.CountX, c.CountY));
                mat.SetShaderParameter("has_fancy_water_textures", _hasFancyWaterTextures);
                mat.SetShaderParameter("day_night_tint", tintVec);
                mat.SetShaderParameter("night_factor", nightFactor);
                if (_hasFancyWaterTextures && _waterLayer1Tex != null && _waterLayer2Tex != null)
                {
                    mat.SetShaderParameter("water_layer1_tex", _waterLayer1Tex);
                    mat.SetShaderParameter("water_layer2_tex", _waterLayer2Tex);
                }
                sprite.Material = mat;
            }
            else
            {
                sprite.Modulate = tintCol;
            }

            _chunksRoot.AddChild(sprite);
            _bakedChunks[(c.Cx, c.Cy)] = new BakedChunkRef
            {
                Cx = c.Cx,
                Cy = c.Cy,
                StartTileX = c.StartTileX,
                StartTileY = c.StartTileY,
                ChunkPxW = c.ChunkPxW,
                ChunkPxH = c.ChunkPxH,
                Sprite = sprite,
                Texture = tex,
                MaskTexture = maskTex,
                Material = mat,
                LastUsedFrame = _streamFrameCounter
            };
        }
    }
}
