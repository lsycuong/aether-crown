using System;
using Godot;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private void PumpProceduralChunkStreaming()
    {
        if (CurrentMap == null || _camera == null) return;
        float zoom = _camera.Zoom.X;
        bool strategicZoom = zoom < 0.28f;
        if (_chunksRoot != null)
            _chunksRoot.Visible = !strategicZoom;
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

        int cap = _frameChunkBatch.Count > 6 ? 4 : VisibleChunkBakeCapPerFrame;
        if (_frameChunkBatch.Count > cap)
            _frameChunkBatch.RemoveRange(cap, _frameChunkBatch.Count - cap);

        if (_frameChunkBatch.Count > 0)
            BakeChunkBatchParallel(map, _frameChunkBatch);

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
}
