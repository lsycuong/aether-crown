using System;
using Godot;
using AetherCrown.IO;
using AetherCrown.Map;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private const string BiomeAtlasPngPath = "assets/tilesets/aether_world/biome_terrain_atlas.png";

    private byte[]? _biomeAtlasRgba;
    private int _biomeAtlasW;
    private int _biomeAtlasH;
    private Sprite2D? _overviewSprite;
    private ImageTexture? _overviewTexture;
    private ShaderMaterial? _overviewMat;
    private float _lastTintR = 1f, _lastTintG = 1f, _lastTintB = 1f, _lastNightFactor = -1f;
    private float _lastSnowFactor = -1f, _lastEclipseFactor = -1f;

    public float CurrentTintR => _lastTintR;
    public float CurrentTintG => _lastTintG;
    public float CurrentTintB => _lastTintB;

    private bool EnsureBiomeTerrainAtlas(RwAssetVfs? vfs)
    {
        if (_biomeAtlasRgba != null) return true;
        if (vfs == null || !vfs.Exists(BiomeAtlasPngPath)) return false;

        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(BiomeAtlasPngPath)) != Error.Ok) return false;
        if (img.GetFormat() != Godot.Image.Format.Rgba8) img.Convert(Godot.Image.Format.Rgba8);

        _biomeAtlasW = img.GetWidth();
        _biomeAtlasH = img.GetHeight();
        _biomeAtlasRgba = img.GetData();
        return _biomeAtlasW >= 80 && _biomeAtlasH >= 160;
    }

    private void BuildContinentalOverview(RwTmxMap map)
    {
        if (_overviewSprite == null)
        {
            _overviewSprite = new Sprite2D
            {
                Name = "ContinentalOverview",
                Centered = false,
                ZIndex = -1,
                TextureFilter = TextureFilterEnum.Nearest
            };
            AddChild(_overviewSprite);
        }

        const int ovSize = 512;
        byte[] rgba = new byte[ovSize * ovSize * 4];
        int mw = map.Width;
        int mh = map.Height;

        for (int y = 0; y < ovSize; y++)
        {
            int ty = Math.Clamp((y * mh) / ovSize, 0, mh - 1);
            int rowOff = ty * mw;
            for (int x = 0; x < ovSize; x++)
            {
                int tx = Math.Clamp((x * mw) / ovSize, 0, mw - 1);
                int idx = rowOff + tx;
                TileTerrainFlags tf = map.TerrainGrid[idx];
                byte variant = map.TileVariantGrid.Length > idx ? map.TileVariantGrid[idx] : (byte)0;
                ref readonly BiomeSpec spec = ref BiomeCatalog.Get(map.BiomeGrid.Length > idx ? map.BiomeGrid[idx] : (byte)0);

                byte r = spec.MinimapR;
                byte g = spec.MinimapG;
                byte b = spec.MinimapB;

                if ((variant & OpenWorldGenerator.VariantBridgeFlag) != 0)
                {
                    r = 166; g = 142; b = 104;
                }
                else if ((variant & OpenWorldGenerator.VariantRoadFlag) != 0)
                {
                    r = (byte)Math.Min(255, (r + 172) / 2);
                    g = (byte)Math.Min(255, (g + 156) / 2);
                    b = (byte)Math.Min(255, (b + 128) / 2);
                }
                else if ((tf & TileTerrainFlags.Lava) != 0)
                {
                    r = 228; g = 82; b = 26;
                }
                else if ((tf & (TileTerrainFlags.LavaCliff | TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff)) != 0)
                {
                    r = (byte)(r * 55 / 100);
                    g = (byte)(g * 55 / 100);
                    b = (byte)(b * 55 / 100);
                }
                else if ((tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0)
                {
                    bool deep = (tf & TileTerrainFlags.DeepWater) != 0;
                    if (spec.Id == BiomeId.BrimstoneMarshes) { r = 42; g = 88; b = 54; }
                    else if (spec.Id == BiomeId.MycelialCanopy) { r = 64; g = 88; b = 138; }
                    else if (deep) { r = 24; g = 62; b = 112; }
                    else { r = 44; g = 98; b = 148; }
                }

                int p = (y * ovSize + x) * 4;
                rgba[p] = r;
                rgba[p + 1] = g;
                rgba[p + 2] = b;
                rgba[p + 3] = 255;
            }
        }

        using var img = Godot.Image.CreateFromData(ovSize, ovSize, false, Godot.Image.Format.Rgba8, rgba);
        _overviewTexture?.Dispose();
        _overviewTexture = ImageTexture.CreateFromImage(img);
        _overviewSprite.Texture = _overviewTexture;
        _overviewSprite.Scale = new Vector2(map.WorldWidth / ovSize, map.WorldHeight / ovSize);
        _overviewSprite.Visible = true;
    }

    private CpuBakedChunk BakeProceduralChunkCpu(RwTmxMap map, int cx, int cy, byte[] chunkPixels, byte[] waterLavaMask)
    {
        int tileW = map.TileWidth;
        int tileH = map.TileHeight;
        int startTileX = cx * ChunkTiles;
        int startTileY = cy * ChunkTiles;
        int countX = Math.Min(ChunkTiles, map.Width - startTileX);
        int countY = Math.Min(ChunkTiles, map.Height - startTileY);
        int chunkPxW = countX * tileW;
        int chunkPxH = countY * tileH;

        byte[]? atlas = _biomeAtlasRgba;
        int atlasW = _biomeAtlasW;
        int mapW = map.Width;
        bool hasWater = false;
        bool hasLava = false;
        bool hasBioOrIce = false;

        for (int ty = 0; ty < countY; ty++)
        {
            int mapY = startTileY + ty;
            int mapRow = mapY * mapW;
            int dstTileY = ty * tileH;

            for (int tx = 0; tx < countX; tx++)
            {
                int mapX = startTileX + tx;
                int idx = mapRow + mapX;

                byte biomeRaw = map.BiomeGrid[idx];
                byte variantRaw = map.TileVariantGrid[idx];
                byte dyn = map.TerrainDynamicGrid[idx];
                TileTerrainFlags tf = map.TerrainGrid[idx];

                int col = variantRaw & 0x3;
                int row = biomeRaw < 8 ? biomeRaw : 0;

                // Water / Lava / Spore mask
                bool isBridge = (tf & TileTerrainFlags.WaterBridge) != 0;
                bool isCliff = (tf & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff)) != 0;
                bool isWater = !isBridge && !isCliff && (tf & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
                bool isLava = !isBridge && (tf & (TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0;
                bool isBioOrIce = (biomeRaw == (byte)BiomeId.MycelialCanopy && (isWater || col == 1)) ||
                                  (biomeRaw == (byte)BiomeId.PrismfrostTundra && col == 2);

                int mp = (ty * countX + tx) * 4;
                waterLavaMask[mp] = isWater ? (byte)255 : (byte)0;
                waterLavaMask[mp + 1] = isLava ? (byte)255 : (byte)0;
                waterLavaMask[mp + 2] = isBioOrIce ? (byte)255 : (byte)0;
                waterLavaMask[mp + 3] = 255;
                if (isWater) hasWater = true;
                if (isLava) hasLava = true;
                if (isBioOrIce) hasBioOrIce = true;

                // Source tile rect in biome_terrain_atlas (4 cols x 8 rows @ cellSize x cellSize, e.g. 80x80 seamless)
                if (atlas != null)
                {
                    int cellSize = Math.Max(20, atlasW / 4);
                    ResolveProceduralAtlasCell(biomeRaw, variantRaw, isBridge, out int srcRow, out int srcCol);
                    int dstX = tx * tileW;
                    int heightTier = TileDynamicFlagsHelper.GetHeightTier(dyn);
                    bool canBlendCenter = !isCliff && !isBridge;

                    // Pre-resolve 4 cardinal neighbors for organic edge blending (zero-alloc)
                    bool blendL = false, blendR = false, blendU = false, blendD = false;
                    int rowL = 0, colL = 0, rowR = 0, colR = 0, rowU = 0, colU = 0, rowD = 0, colD = 0;
                    if (canBlendCenter)
                    {
                        if (mapX > 0)
                            blendL = TryResolveBlendNeighbor(map, idx - 1, srcRow, srcCol, out rowL, out colL);
                        if (mapX + 1 < mapW)
                            blendR = TryResolveBlendNeighbor(map, idx + 1, srcRow, srcCol, out rowR, out colR);
                        if (mapY > 0)
                            blendU = TryResolveBlendNeighbor(map, idx - mapW, srcRow, srcCol, out rowU, out colU);
                        if (mapY + 1 < map.Height)
                            blendD = TryResolveBlendNeighbor(map, idx + mapW, srcRow, srcCol, out rowD, out colD);
                    }
                    bool anyEdgeBlend = blendL || blendR || blendU || blendD;

                    int baseSrcX = srcCol * cellSize;
                    int baseSrcY = srcRow * cellSize;
                    int worldBaseX = mapX * tileW;
                    int worldBaseY = mapY * tileH;

                    for (int py = 0; py < tileH; py++)
                    {
                        int wy = worldBaseY + py;
                        int ay = wy % cellSize;
                        int syRow = (baseSrcY + ay) * atlasW;
                        int dy = (dstTileY + py) * chunkPxW + dstX;

                        for (int px = 0; px < tileW; px++)
                        {
                            int wx = worldBaseX + px;
                            int ax = wx % cellSize;
                            int sp = (syRow + baseSrcX + ax) * 4;
                            float r = atlas[sp];
                            float g = atlas[sp + 1];
                            float b = atlas[sp + 2];

                            if (anyEdgeBlend)
                            {
                                // Organic 2px-block noise wobble so grass/meadow/cobble borders curve naturally
                                uint nh = ((uint)(wx >> 1) * 374761393u) ^ ((uint)(wy >> 1) * 668265263u);
                                nh = (nh ^ (nh >> 13)) * 1274126177u;
                                float jitterA = ((nh & 15u) / 15f - 0.5f) * 4.5f;
                                float jitterB = (((nh >> 4) & 15u) / 15f - 0.5f) * 4.5f;
                                const float blendSpan = 8.5f;

                                float accR = 0f, accG = 0f, accB = 0f, accW = 0f;
                                if (blendL)
                                {
                                    float dist = px + jitterA;
                                    if (dist < blendSpan)
                                    {
                                        float w = SmoothEdgeWeight((blendSpan - dist) / blendSpan);
                                        int np = ((rowL * cellSize + ay) * atlasW + colL * cellSize + ax) * 4;
                                        accR += atlas[np] * w; accG += atlas[np + 1] * w; accB += atlas[np + 2] * w; accW += w;
                                    }
                                }
                                if (blendR)
                                {
                                    float dist = (tileW - 1 - px) - jitterA;
                                    if (dist < blendSpan)
                                    {
                                        float w = SmoothEdgeWeight((blendSpan - dist) / blendSpan);
                                        int np = ((rowR * cellSize + ay) * atlasW + colR * cellSize + ax) * 4;
                                        accR += atlas[np] * w; accG += atlas[np + 1] * w; accB += atlas[np + 2] * w; accW += w;
                                    }
                                }
                                if (blendU)
                                {
                                    float dist = py + jitterB;
                                    if (dist < blendSpan)
                                    {
                                        float w = SmoothEdgeWeight((blendSpan - dist) / blendSpan);
                                        int np = ((rowU * cellSize + ay) * atlasW + colU * cellSize + ax) * 4;
                                        accR += atlas[np] * w; accG += atlas[np + 1] * w; accB += atlas[np + 2] * w; accW += w;
                                    }
                                }
                                if (blendD)
                                {
                                    float dist = (tileH - 1 - py) - jitterB;
                                    if (dist < blendSpan)
                                    {
                                        float w = SmoothEdgeWeight((blendSpan - dist) / blendSpan);
                                        int np = ((rowD * cellSize + ay) * atlasW + colD * cellSize + ax) * 4;
                                        accR += atlas[np] * w; accG += atlas[np + 1] * w; accB += atlas[np + 2] * w; accW += w;
                                    }
                                }

                                if (accW > 0.001f)
                                {
                                    float mix = MathF.Min(0.55f, accW * 0.52f);
                                    float invW = 1f / accW;
                                    r = r * (1f - mix) + (accR * invW) * mix;
                                    g = g * (1f - mix) + (accG * invW) * mix;
                                    b = b * (1f - mix) + (accB * invW) * mix;
                                }
                            }

                            // Subtle organic sunlit ground modulation (breaks up large uniform plains without speckle)
                            if (canBlendCenter && !isWater && !isLava)
                            {
                                float wave = MathF.Sin(wx * 0.019f + wy * 0.013f) * MathF.Cos(wx * 0.011f - wy * 0.021f);
                                float shade = 1.0f + wave * 0.045f;
                                r *= shade;
                                g *= shade;
                                b *= shade;
                            }

                            int ri = Math.Clamp((int)r, 0, 255);
                            int gi = Math.Clamp((int)g, 0, 255);
                            int bi = Math.Clamp((int)b, 0, 255);

                            if (heightTier == 2 && py <= 1)
                            {
                                ri = Math.Min(255, ri + 18);
                                gi = Math.Min(255, gi + 18);
                                bi = Math.Min(255, bi + 16);
                            }
                            else if (isBridge && (py == 0 || py == tileH - 1))
                            {
                                ri = (ri * 72) / 100;
                                gi = (gi * 72) / 100;
                                bi = (bi * 72) / 100;
                            }

                            int dp = (dy + px) * 4;
                            chunkPixels[dp] = (byte)ri;
                            chunkPixels[dp + 1] = (byte)gi;
                            chunkPixels[dp + 2] = (byte)bi;
                            chunkPixels[dp + 3] = 255;
                        }
                    }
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
            HasAnyPixel = true,
            HasWater = hasWater,
            HasLava = hasLava || hasBioOrIce,
            IsPooled = true
        };
    }

    private static void ResolveProceduralAtlasCell(byte biomeRaw, byte variantRaw, bool isBridge, out int srcRow, out int srcCol)
    {
        srcRow = biomeRaw < 8 ? biomeRaw : 0;
        srcCol = variantRaw & 0x3;
        if ((variantRaw & OpenWorldGenerator.VariantRoadFlag) != 0) { srcRow = 0; srcCol = 2; }
        else if (isBridge) { srcRow = 1; srcCol = 3; }
    }

    private static bool TryResolveBlendNeighbor(RwTmxMap map, int nIdx, int centerRow, int centerCol, out int nRow, out int nCol)
    {
        TileTerrainFlags ntf = map.TerrainGrid[nIdx];
        bool nBridge = (ntf & TileTerrainFlags.WaterBridge) != 0;
        bool nCliff = (ntf & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff)) != 0;
        if (nBridge || nCliff) { nRow = 0; nCol = 0; return false; }
        ResolveProceduralAtlasCell(map.BiomeGrid[nIdx], map.TileVariantGrid[nIdx], false, out nRow, out nCol);
        return nRow != centerRow || nCol != centerCol;
    }

    private static float SmoothEdgeWeight(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }

    public void UpdateDayNightLighting(SimCore.WorldClock clock)
    {
        if (MathF.Abs(_lastTintR - clock.TintR) < 0.004f &&
            MathF.Abs(_lastTintG - clock.TintG) < 0.004f &&
            MathF.Abs(_lastTintB - clock.TintB) < 0.004f &&
            MathF.Abs(_lastNightFactor - clock.NightFactor) < 0.004f &&
            MathF.Abs(_lastSnowFactor - clock.WinterTintIntensity) < 0.004f &&
            MathF.Abs(_lastEclipseFactor - clock.BloodEclipseIntensity) < 0.004f)
            return;

        _lastTintR = clock.TintR;
        _lastTintG = clock.TintG;
        _lastTintB = clock.TintB;
        _lastNightFactor = clock.NightFactor;
        _lastSnowFactor = clock.WinterTintIntensity;
        _lastEclipseFactor = clock.BloodEclipseIntensity;

        var tintVec = new Vector3(_lastTintR, _lastTintG, _lastTintB);
        var tintCol = new Color(_lastTintR, _lastTintG, _lastTintB, 1f);

        if (_overviewSprite != null)
            _overviewSprite.Modulate = tintCol;

        foreach (BakedChunkRef c in _bakedChunks.Values)
        {
            if (c.Material != null)
            {
                c.Material.SetShaderParameter("day_night_tint", tintVec);
                c.Material.SetShaderParameter("night_factor", _lastNightFactor);
                c.Material.SetShaderParameter("season_snow", _lastSnowFactor);
                c.Material.SetShaderParameter("blood_eclipse", _lastEclipseFactor);
            }
            else if (c.Sprite != null)
            {
                c.Sprite.Modulate = tintCol;
            }
        }
    }

    private int LoadProceduralMap(RwTmxMap map, RwAssetVfs? vfs, Vector2? focusWorldPos)
    {
        EnsureBiomeTerrainAtlas(vfs);
        BuildContinentalOverview(map);

        int chunksXProc = (map.Width + ChunkTiles - 1) / ChunkTiles;
        int chunksYProc = (map.Height + ChunkTiles - 1) / ChunkTiles;
        int totalChunksProc = chunksXProc * chunksYProc;
        if (totalChunksProc == 0) return 0;

        Vector2 focusP = focusWorldPos ?? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
        float cw = ChunkTiles * map.TileWidth;
        float ch = ChunkTiles * map.TileHeight;
        int fcx = Math.Clamp((int)(focusP.X / cw), 0, chunksXProc - 1);
        int fcy = Math.Clamp((int)(focusP.Y / ch), 0, chunksYProc - 1);

        _frameChunkBatch.Clear();
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = fcx + dx, cy = fcy + dy;
                if ((uint)cx < (uint)chunksXProc && (uint)cy < (uint)chunksYProc)
                    _frameChunkBatch.Add((cx, cy));
            }
        }
        BakeChunkBatchParallel(map, _frameChunkBatch);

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
        return totalChunksProc;
    }
}
