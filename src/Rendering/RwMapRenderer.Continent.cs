using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;

namespace AetherCrown.Rendering;

public partial class RwMapRenderer
{
    private sealed class ContinentTilesetCache
    {
        public int TilesetId;
        public int Width;
        public int Height;
        public int TileCount;
        public byte[] Rgba = Array.Empty<byte>();
        public uint[] TileAvgRgba = Array.Empty<uint>();
    }

    private const int ContinentTilePx = 24;
    private const int ContinentMaxTilesets = 17;

    private readonly ContinentTilesetCache?[] _continentTilesets = new ContinentTilesetCache?[ContinentMaxTilesets];
    private bool _continentTilesetsLoaded;
    private Shader? _continentGroundChunkShader;

    private RealmMasterCatalog? _realmCatalog;
    private RealmSpriteAtlas? _realmAtlas;
    private RwAssetVfs? _realmVfs;

    private WorldWaterRenderer? _worldWaterRenderer;
    private WorldPropBatchRenderer? _worldPropBatchRenderer;

    public WorldWaterRenderer? WorldWaterRenderer => _worldWaterRenderer;
    public WorldPropBatchRenderer? WorldPropRenderer => _worldPropBatchRenderer;
    public ImageTexture? ContinentalOverviewTexture => _overviewTexture;
    public int LoadedContinentTilesetCount
    {
        get
        {
            int c = 0;
            for (int i = 0; i < _continentTilesets.Length; i++)
                if (_continentTilesets[i] != null) c++;
            return c;
        }
    }

    private void InitializeContinentWorldLayers()
    {
        if (_worldWaterRenderer == null)
        {
            _worldWaterRenderer = new WorldWaterRenderer
            {
                Name = "WorldWaterRenderer",
                ZIndex = 1,
                Visible = false
            };
            AddChild(_worldWaterRenderer);
        }

        if (_worldPropBatchRenderer == null)
        {
            _worldPropBatchRenderer = new WorldPropBatchRenderer
            {
                Name = "WorldPropBatchRenderer",
                ZIndex = 2,
                Visible = false
            };
            AddChild(_worldPropBatchRenderer);
        }
    }

    public void BindRealmAssets(RwAssetVfs vfs, RealmMasterCatalog? catalog, RealmSpriteAtlas? atlas)
    {
        _realmVfs = vfs;
        _realmCatalog = catalog;
        _realmAtlas = atlas;

        if (catalog != null)
        {
            EnsureContinentTilesetBuffers(vfs, catalog);
            _worldWaterRenderer?.BindAssets(vfs, catalog);
            if (atlas != null)
                _worldPropBatchRenderer?.BindAssets(vfs, catalog, atlas);
        }
    }

    private void EnsureContinentTilesetBuffers(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        if (_continentTilesetsLoaded) return;
        _continentTilesetsLoaded = true;

        for (int i = 0; i < catalog.AllTilesets.Length; i++)
        {
            TileInfo ti = catalog.AllTilesets[i];
            if ((uint)ti.TilesetId >= ContinentMaxTilesets || string.IsNullOrEmpty(ti.TilesetFile))
                continue;

            string vfsPath = RealmVfsBridge.ResolveWorldPath($"maps/tiles/{ti.TilesetFile}");
            if (!vfs.Exists(vfsPath)) continue;

            using var img = new Godot.Image();
            if (img.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok)
                continue;
            if (img.GetFormat() != Godot.Image.Format.Rgba8)
                img.Convert(Godot.Image.Format.Rgba8);

            int w = img.GetWidth();
            int h = img.GetHeight();
            if (w < ContinentTilePx || h < ContinentTilePx) continue;

            byte[] rgba = img.GetData();
            int tileCount = h / ContinentTilePx;
            uint[] avgs = new uint[tileCount];
            for (int t = 0; t < tileCount; t++)
            {
                long sr = 0, sg = 0, sb = 0, sc = 0;
                int yStart = t * ContinentTilePx;
                for (int py = 0; py < ContinentTilePx; py++)
                {
                    int row = (yStart + py) * w;
                    for (int px = 0; px < ContinentTilePx; px++)
                    {
                        int p = (row + px) * 4;
                        byte a = rgba[p + 3];
                        if (a < 32) continue;
                        sr += rgba[p];
                        sg += rgba[p + 1];
                        sb += rgba[p + 2];
                        sc++;
                    }
                }
                if (sc > 0)
                {
                    uint r = (uint)(sr / sc);
                    uint g = (uint)(sg / sc);
                    uint b = (uint)(sb / sc);
                    avgs[t] = (r & 0xFFu) | ((g & 0xFFu) << 8) | ((b & 0xFFu) << 16) | 0xFF000000u;
                }
                else
                {
                    avgs[t] = 0xFF282828u;
                }
            }

            _continentTilesets[ti.TilesetId] = new ContinentTilesetCache
            {
                TilesetId = ti.TilesetId,
                Width = w,
                Height = h,
                TileCount = tileCount,
                Rgba = rgba,
                TileAvgRgba = avgs
            };
        }
    }

    private int LoadContinentWorldMap(RwTmxMap map, RwAssetVfs? vfs, Vector2? focusWorldPos)
    {
        if (_continentGroundChunkShader == null)
            _continentGroundChunkShader = ResourceLoader.Load<Shader>("res://shaders/continent_ground_chunk.gdshader");

        if (_realmCatalog != null && (vfs ?? _realmVfs) is { } activeVfs)
            EnsureContinentTilesetBuffers(activeVfs, _realmCatalog);

        BuildContinentWorldOverview(map);

        if (_worldWaterRenderer != null)
        {
            _worldWaterRenderer.Visible = true;
            _worldWaterRenderer.BindMap(map, _realmCatalog);
        }

        if (_worldPropBatchRenderer != null)
        {
            _worldPropBatchRenderer.Visible = true;
            _worldPropBatchRenderer.BindMap(map);
        }

        if (_propMeshNode != null)
            _propMeshNode.Visible = false;

        int chunksX = (map.Width + ChunkTiles - 1) / ChunkTiles;
        int chunksY = (map.Height + ChunkTiles - 1) / ChunkTiles;
        int totalChunks = chunksX * chunksY;
        if (totalChunks == 0) return 0;

        Vector2 focusP = focusWorldPos ?? new Vector2(map.WorldWidth * 0.5f, map.WorldHeight * 0.5f);
        float cw = ChunkTiles * map.TileWidth;
        float ch = ChunkTiles * map.TileHeight;
        int fcx = Math.Clamp((int)(focusP.X / cw), 0, chunksX - 1);
        int fcy = Math.Clamp((int)(focusP.Y / ch), 0, chunksY - 1);

        _frameChunkBatch.Clear();
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = fcx + dx;
                int cy = fcy + dy;
                if ((uint)cx < (uint)chunksX && (uint)cy < (uint)chunksY)
                    _frameChunkBatch.Add((cx, cy));
            }
        }
        BakeContinentChunkBatchParallel(map, _frameChunkBatch);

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

    private void BuildContinentWorldOverview(RwTmxMap map)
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
        bool hasWorldGrids = map.ZoneTilesetIdGrid.Length >= mw * mh && map.WorldGroundTileGrid.Length >= mw * mh;

        for (int y = 0; y < ovSize; y++)
        {
            int ty = Math.Clamp((y * mh) / ovSize, 0, mh - 1);
            int rowOff = ty * mw;
            for (int x = 0; x < ovSize; x++)
            {
                int tx = Math.Clamp((x * mw) / ovSize, 0, mw - 1);
                int idx = rowOff + tx;

                byte r = 48, g = 74, b = 46;
                if (hasWorldGrids)
                {
                    byte tsId = map.ZoneTilesetIdGrid[idx];
                    ushort tileVal = map.WorldGroundTileGrid[idx];
                    ContinentTilesetCache? ts = tsId < _continentTilesets.Length ? _continentTilesets[tsId] : null;
                    if (ts != null && tileVal > 0 && tileVal - 1 < ts.TileCount)
                    {
                        uint c = ts.TileAvgRgba[tileVal - 1];
                        r = (byte)(c & 0xFFu);
                        g = (byte)((c >> 8) & 0xFFu);
                        b = (byte)((c >> 16) & 0xFFu);
                    }
                    else if (map.BiomeGrid.Length > idx)
                    {
                        ref readonly BiomeSpec spec = ref BiomeCatalog.Get(map.BiomeGrid[idx]);
                        r = spec.MinimapR; g = spec.MinimapG; b = spec.MinimapB;
                    }
                }

                byte variant = map.TileVariantGrid.Length > idx ? map.TileVariantGrid[idx] : (byte)0;
                TileTerrainFlags tf = map.TerrainGrid[idx];
                if ((variant & OpenWorldGenerator.VariantBridgeFlag) != 0)
                {
                    r = (byte)Math.Min(255, (r + 178) / 2);
                    g = (byte)Math.Min(255, (g + 148) / 2);
                    b = (byte)Math.Min(255, (b + 102) / 2);
                }
                else if ((variant & OpenWorldGenerator.VariantRoadFlag) != 0)
                {
                    r = (byte)Math.Min(255, (r + 168) / 2);
                    g = (byte)Math.Min(255, (g + 150) / 2);
                    b = (byte)Math.Min(255, (b + 124) / 2);
                }
                else if ((tf & TileTerrainFlags.ResPool) != 0)
                {
                    r = 84; g = 225; b = 248;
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
        _overviewSprite.TextureFilter = TextureFilterEnum.Nearest;
        _overviewSprite.Scale = new Vector2(map.WorldWidth / ovSize, map.WorldHeight / ovSize);
        _overviewSprite.Visible = true;
    }
}
