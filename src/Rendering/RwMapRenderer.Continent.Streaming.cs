using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private void PumpContinentChunkStreaming()
    {
        if (CurrentMap == null || _camera == null) return;
        float zoom = _camera.Zoom.X;
        bool strategicZoom = zoom < 0.28f;
        if (_chunksRoot != null)
            _chunksRoot.Visible = !strategicZoom;
        if (_worldWaterRenderer != null)
            _worldWaterRenderer.Visible = !strategicZoom;
        if (strategicZoom)
            return;

        RwTmxMap map = CurrentMap;
        Rect2 vis = _camera.GetVisibleWorldRect();
        float chunkWorldW = ChunkTiles * map.TileWidth;
        float chunkWorldH = ChunkTiles * map.TileHeight;
        int chunksX = (map.Width + ChunkTiles - 1) / ChunkTiles;
        int chunksY = (map.Height + ChunkTiles - 1) / ChunkTiles;

        int minCx = Math.Clamp((int)MathF.Floor(vis.Position.X / chunkWorldW) - 1, 0, chunksX - 1);
        int maxCx = Math.Clamp((int)MathF.Floor((vis.Position.X + vis.Size.X) / chunkWorldW) + 1, 0, chunksX - 1);
        int minCy = Math.Clamp((int)MathF.Floor(vis.Position.Y / chunkWorldH) - 1, 0, chunksY - 1);
        int maxCy = Math.Clamp((int)MathF.Floor((vis.Position.Y + vis.Size.Y) / chunkWorldH) + 1, 0, chunksY - 1);

        _frameChunkBatch.Clear();
        for (int cy = minCy; cy <= maxCy; cy++)
        {
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                if (_bakedChunks.TryGetValue((cx, cy), out BakedChunkRef? existing))
                    existing.LastUsedFrame = _streamFrameCounter;
                else
                    _frameChunkBatch.Add((cx, cy));
            }
        }

        if (_frameChunkBatch.Count > 1)
        {
            Vector2 camCenter = _camera.Position;
            _frameChunkBatch.Sort((a, b) =>
            {
                float ax = (a.Cx + 0.5f) * chunkWorldW - camCenter.X;
                float ay = (a.Cy + 0.5f) * chunkWorldH - camCenter.Y;
                float bx = (b.Cx + 0.5f) * chunkWorldW - camCenter.X;
                float by = (b.Cy + 0.5f) * chunkWorldH - camCenter.Y;
                return (ax * ax + ay * ay).CompareTo(bx * bx + by * by);
            });
        }

        // Strict <= 2 chunks per frame streaming budget
        if (_frameChunkBatch.Count > VisibleChunkBakeCapPerFrame)
            _frameChunkBatch.RemoveRange(VisibleChunkBakeCapPerFrame, _frameChunkBatch.Count - VisibleChunkBakeCapPerFrame);

        if (_frameChunkBatch.Count > 0)
            BakeContinentChunkBatchParallel(map, _frameChunkBatch);

        if (_bakedChunks.Count > MaxLoadedChunks)
        {
            _evictScratch.Clear();
            foreach (BakedChunkRef c in _bakedChunks.Values)
            {
                if (c.Cx < minCx || c.Cx > maxCx || c.Cy < minCy || c.Cy > maxCy)
                    _evictScratch.Add(c);
            }
            _evictScratch.Sort((a, b) => a.LastUsedFrame.CompareTo(b.LastUsedFrame));
            int toEvict = Math.Min(_evictScratch.Count, _bakedChunks.Count - MaxLoadedChunks);
            for (int i = 0; i < toEvict; i++)
            {
                BakedChunkRef ev = _evictScratch[i];
                _bakedChunks.Remove((ev.Cx, ev.Cy));
                if (ev.Sprite != null)
                {
                    _chunksRoot?.RemoveChild(ev.Sprite);
                    ev.Sprite.QueueFree();
                }
                ev.Texture.Dispose();
                ev.MaskTexture?.Dispose();
            }
        }
    }

    private void BakeContinentChunkBatchParallel(RwTmxMap map, List<(int Cx, int Cy)> coords)
    {
        int n = coords.Count;
        if (n == 0) return;

        int pxNeed = ChunkTiles * map.TileWidth * ChunkTiles * map.TileHeight * 4;
        var results = new CpuBakedChunk[n];
        var pxBufs = new byte[n][];
        for (int i = 0; i < n; i++)
        {
            pxBufs[i] = (_chunkPixelPool.Count > 0 && _chunkPixelPool.Peek().Length == pxNeed)
                ? _chunkPixelPool.Dequeue()
                : new byte[pxNeed];
        }

        if (n == 1)
            results[0] = BakeContinentChunkCpu(map, coords[0].Cx, coords[0].Cy, pxBufs[0]);
        else
            Parallel.For(0, n, i => results[i] = BakeContinentChunkCpu(map, coords[i].Cx, coords[i].Cy, pxBufs[i]));

        CommitContinentBakedChunks(results, map);
        for (int i = 0; i < n; i++)
        {
            if (_chunkPixelPool.Count < 8)
                _chunkPixelPool.Enqueue(pxBufs[i]);
        }
    }

    private CpuBakedChunk BakeContinentChunkCpu(RwTmxMap map, int cx, int cy, byte[] chunkPixels)
    {
        int tw = map.TileWidth;
        int th = map.TileHeight;
        int startTileX = cx * ChunkTiles;
        int startTileY = cy * ChunkTiles;
        int countX = Math.Min(ChunkTiles, map.Width - startTileX);
        int countY = Math.Min(ChunkTiles, map.Height - startTileY);
        int chunkPxW = countX * tw;
        int chunkPxH = countY * th;

        Array.Clear(chunkPixels, 0, chunkPxW * chunkPxH * 4);

        byte[] tsGrid = map.ZoneTilesetIdGrid;
        ushort[] gGrid = map.WorldGroundTileGrid;
        int mapW = map.Width;
        int rowBytesDst = chunkPxW * 4;
        int copyTileRowBytes = Math.Min(tw, ContinentTilePx) * 4;

        for (int ty = 0; ty < countY; ty++)
        {
            int mapY = startTileY + ty;
            int mapRow = mapY * mapW;
            int dstYBase = ty * th;

            for (int tx = 0; tx < countX; tx++)
            {
                int idx = mapRow + startTileX + tx;
                ushort tileVal = gGrid[idx];
                if (tileVal == 0) continue;

                byte tsId = tsGrid[idx];
                ContinentTilesetCache? ts = tsId < _continentTilesets.Length ? _continentTilesets[tsId] : null;
                if (ts == null) continue;

                int zeroBased = tileVal - 1;
                if ((uint)zeroBased >= (uint)ts.TileCount) continue;

                int srcYBase = zeroBased * ContinentTilePx;
                int srcStride = ts.Width * 4;
                int dstXBytes = tx * tw * 4;
                byte[] srcRgba = ts.Rgba;

                int maxPy = Math.Min(th, ContinentTilePx);
                for (int py = 0; py < maxPy; py++)
                {
                    int srcOff = (srcYBase + py) * srcStride;
                    int dstOff = (dstYBase + py) * rowBytesDst + dstXBytes;
                    Buffer.BlockCopy(srcRgba, srcOff, chunkPixels, dstOff, copyTileRowBytes);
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
            HasAnyPixel = true,
            IsPooled = true
        };
    }

    private void CommitContinentBakedChunks(CpuBakedChunk[] batch, RwTmxMap map)
    {
        int tw = map.TileWidth;
        int th = map.TileHeight;
        var tintVec = new Vector3(_lastTintR, _lastTintG, _lastTintB);
        var tintCol = new Color(_lastTintR, _lastTintG, _lastTintB, 1f);
        float nightFactor = MathF.Max(0f, _lastNightFactor);
        float snowFactor = MathF.Max(0f, _lastSnowFactor);
        float eclipseFactor = MathF.Max(0f, _lastEclipseFactor);

        for (int i = 0; i < batch.Length; i++)
        {
            CpuBakedChunk c = batch[i];
            if (!c.HasAnyPixel) continue;

            byte[] uploadPixels = c.Pixels;
            int expectedBytes = c.ChunkPxW * c.ChunkPxH * 4;
            if (c.IsPooled && uploadPixels.Length != expectedBytes)
            {
                uploadPixels = new byte[expectedBytes];
                Buffer.BlockCopy(c.Pixels, 0, uploadPixels, 0, expectedBytes);
            }

            using var img = Godot.Image.CreateFromData(c.ChunkPxW, c.ChunkPxH, false, Godot.Image.Format.Rgba8, uploadPixels);
            var tex = ImageTexture.CreateFromImage(img);
            var sprite = new Sprite2D
            {
                Texture = tex,
                Centered = false,
                Position = new Vector2(c.StartTileX * tw, c.StartTileY * th),
                TextureFilter = TextureFilterEnum.Nearest
            };

            ShaderMaterial? mat = null;
            if (_continentGroundChunkShader != null)
            {
                mat = new ShaderMaterial { Shader = _continentGroundChunkShader };
                mat.SetShaderParameter("day_night_tint", tintVec);
                mat.SetShaderParameter("night_factor", nightFactor);
                mat.SetShaderParameter("season_snow", snowFactor);
                mat.SetShaderParameter("blood_eclipse", eclipseFactor);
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
                MaskTexture = null,
                Material = mat,
                LastUsedFrame = _streamFrameCounter
            };
        }
    }
}
