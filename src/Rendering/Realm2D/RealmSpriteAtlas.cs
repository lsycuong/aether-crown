using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using AetherCrown.IO;
using AetherCrown.RealmData;

namespace AetherCrown.Rendering.Realm2D;

/// <summary>
/// GPU Multi-Page <see cref="Texture2DArray"/> sprite atlas for all realm characters, mounts, pets,
/// skills/VFX, world props, monsters, bosses, NPCs, and ambient sprites.
/// Static world tilesets (<c>tile0..16.png</c>), animated water tiles (<c>tilewater*.png</c>),
/// and waterfall sheets (<c>tilethac*.png</c>) are cached separately as <see cref="Texture2D"/>.
/// Disposes all temporary <see cref="Godot.Image"/> instances and CPU pixel buffers immediately after GPU upload.
/// </summary>
public sealed partial class RealmSpriteAtlas : IDisposable
{
    public const int PageSize = RealmSpriteAtlasPacker.DefaultPageSize;
    public const int Padding = RealmSpriteAtlasPacker.DefaultPadding;

    private readonly RealmSpriteAtlasPacker _packer = new(PageSize, Padding, allocatePixels: true);
    private readonly Dictionary<string, int> _handleByVfsPath = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<int, ImageTexture> _tilesetTextures = new();
    private readonly Dictionary<int, ImageTexture> _waterTilesetTextures = new();
    private readonly Dictionary<string, ImageTexture> _waterfallTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageTexture> _backgroundTextures = new(StringComparer.OrdinalIgnoreCase);

    public Texture2DArray? AtlasTextureArray { get; private set; }
    public ImageTexture? FallbackPage0Texture { get; private set; }
    public RealmSpriteAtlasPacker Packer => _packer;
    public int PackedPages => _packer.PackedPages;
    public int PackedSpriteCount => _packer.PackedCount;
    public int DroppedSpriteCount => _packer.DroppedCount;
    public long EstimatedVramBytes => _packer.EstimatedVramBytes;

    public int CachedTilesetCount => _tilesetTextures.Count;
    public int CachedWaterTilesetCount => _waterTilesetTextures.Count;
    public int CachedWaterfallCount => _waterfallTextures.Count;
    public int CachedBackgroundCount => _backgroundTextures.Count;

    public bool IsBuilt => AtlasTextureArray != null || FallbackPage0Texture != null;

    /// <summary>
    /// Packs all MultiMesh sprites into <see cref="Texture2DArray"/> and caches tile/water/waterfall textures.
    /// </summary>
    public void BuildFromCatalog(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        ClearGpuResources();
        _packer.Reset();
        _handleByVfsPath.Clear();

        // 1. Enumerate all PNGs under assets/realm_pack/ and partition into MultiMesh atlas vs tile/bg caches
        var atlasPaths = new List<string>(2400);
        var tilePaths = new List<string>(64);
        var bgPaths = new List<string>(32);

        foreach (string vfsPath in vfs.EnumerateFiles(RealmVfsBridge.RootPrefix, ".png"))
        {
            if (IsTilesetOrWaterPath(vfsPath))
                tilePaths.Add(vfsPath);
            else if (IsBackgroundPath(vfsPath))
                bgPaths.Add(vfsPath);
            else
                atlasPaths.Add(vfsPath);
        }

        // 2. Decode MultiMesh sprites, pack sorted by height descending for tight shelf utilization
        var decoded = new List<(byte[]? Rgba, int Width, int Height)>(atlasPaths.Count);
        for (int i = 0; i < atlasPaths.Count; i++)
        {
            byte[] pngBytes = vfs.ReadAllBytes(atlasPaths[i]);
            using var img = new Godot.Image();
            if (img.LoadPngFromBuffer(pngBytes) != Error.Ok)
            {
                decoded.Add((null, 0, 0));
                continue;
            }
            if (img.GetFormat() != Godot.Image.Format.Rgba8)
                img.Convert(Godot.Image.Format.Rgba8);

            int w = img.GetWidth();
            int h = img.GetHeight();
            if (w <= 0 || h <= 0 || w > PageSize - Padding * 2 || h > PageSize - Padding * 2)
            {
                decoded.Add((null, 0, 0));
                continue;
            }

            decoded.Add((img.GetData(), w, h));
        }

        int[] handles = _packer.PackBatchSorted(decoded);
        decoded.Clear();

        for (int i = 0; i < atlasPaths.Count; i++)
        {
            int h = handles[i];
            if (h >= 0)
                _handleByVfsPath[atlasPaths[i]] = h;
        }

        // 3. Upload Texture2DArray and immediately dispose all Godot.Image + CPU byte[] RAM
        UploadGpuTextureArray();

        // 4. Cache static world tilesets (tile0..16.png), tilewater*.png, waterfall sheets, and backgrounds
        CacheTilesetTextures(vfs, catalog, tilePaths);
        CacheBackgroundTextures(vfs, bgPaths);
    }

    public int ResolveHandle(string vfsOrDomainRelativePath, bool isWorldDomain = false)
    {
        if (string.IsNullOrEmpty(vfsOrDomainRelativePath)) return -1;
        if (_handleByVfsPath.TryGetValue(vfsOrDomainRelativePath, out int exact))
            return exact;

        string full = isWorldDomain
            ? RealmVfsBridge.ResolveWorldPath(vfsOrDomainRelativePath)
            : RealmVfsBridge.ResolveCharacterPath(vfsOrDomainRelativePath);
        return _handleByVfsPath.TryGetValue(full, out int resolved) ? resolved : -1;
    }

    public bool TryGetHandle(string vfsPath, out int handle)
        => _handleByVfsPath.TryGetValue(vfsPath, out handle);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref readonly RealmAtlasRect GetRectRef(int texHandle) => ref _packer.GetRectRef(texHandle);

    /// <summary>
    /// Hot-path 0-alloc UV sub-region resolver for Phase 03, 06, 07, 08 MultiMesh renderers.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ResolveSubRegion(
        int texHandle,
        int srcX,
        int srcY,
        int srcW,
        int srcH,
        out float page,
        out float u0,
        out float v0,
        out float du,
        out float dv)
    {
        return _packer.ResolveSubRegion(texHandle, srcX, srcY, srcW, srcH, out page, out u0, out v0, out du, out dv);
    }

    public Texture2D? GetTilesetTexture(int tilesetId)
        => _tilesetTextures.TryGetValue(tilesetId, out ImageTexture? tex) ? tex : null;

    public Texture2D? GetWaterTilesetTexture(int tilesetId)
        => _waterTilesetTextures.TryGetValue(tilesetId, out ImageTexture? tex) ? tex : null;

    public Texture2D? GetWaterfallTexture(string fileName)
        => _waterfallTextures.TryGetValue(fileName, out ImageTexture? tex) ? tex : null;

    public Texture2D? GetBackgroundTexture(string fileName)
        => _backgroundTextures.TryGetValue(fileName, out ImageTexture? tex) ? tex : null;

    private void UploadGpuTextureArray()
    {
        var pageImages = new Godot.Collections.Array<Godot.Image>();
        for (int i = 0; i < _packer.Pages.Count; i++)
        {
            var page = _packer.Pages[i];
            if (page.Pixels.Length == 0) continue;
            var img = Godot.Image.CreateFromData(PageSize, PageSize, false, Godot.Image.Format.Rgba8, page.Pixels);
            pageImages.Add(img);
        }

        if (pageImages.Count == 0)
        {
            _packer.ReleaseAllCpuPixels();
            return;
        }

        var texArr = new Texture2DArray();
        Error err = texArr.CreateFromImages(pageImages);
        if (err == Error.Ok)
        {
            AtlasTextureArray = texArr;
        }
        else
        {
            texArr.Dispose();
            FallbackPage0Texture = ImageTexture.CreateFromImage(pageImages[0]);
            GD.PushError($"[RealmSpriteAtlas] Failed to create Texture2DArray ({pageImages.Count} pages): {err}");
        }

        for (int i = 0; i < pageImages.Count; i++)
            pageImages[i].Dispose();

        _packer.ReleaseAllCpuPixels();
    }

    private void CacheTilesetTextures(RwAssetVfs vfs, RealmMasterCatalog catalog, List<string> tilePaths)
    {
        for (int i = 0; i < catalog.AllTilesets.Length; i++)
        {
            TileInfo ti = catalog.AllTilesets[i];
            if (!string.IsNullOrEmpty(ti.TilesetFile))
            {
                string path = RealmVfsBridge.ResolveWorldPath($"maps/tiles/{ti.TilesetFile}");
                ImageTexture? tex = LoadStandaloneTexture(vfs, path);
                if (tex != null) _tilesetTextures[ti.TilesetId] = tex;
            }
            if (!string.IsNullOrEmpty(ti.WaterTilesetFile))
            {
                string path = RealmVfsBridge.ResolveWorldPath($"maps/tiles/{ti.WaterTilesetFile}");
                ImageTexture? tex = LoadStandaloneTexture(vfs, path);
                if (tex != null) _waterTilesetTextures[ti.TilesetId] = tex;
            }
        }

        for (int i = 0; i < tilePaths.Count; i++)
        {
            string vfsPath = tilePaths[i];
            int slash = vfsPath.LastIndexOf('/');
            string fileName = slash >= 0 ? vfsPath[(slash + 1)..] : vfsPath;
            if (fileName.StartsWith("tilethac", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("water.png", StringComparison.OrdinalIgnoreCase))
            {
                if (_waterfallTextures.ContainsKey(fileName)) continue;
                ImageTexture? tex = LoadStandaloneTexture(vfs, vfsPath);
                if (tex != null) _waterfallTextures[fileName] = tex;
            }
        }
    }

    private void CacheBackgroundTextures(RwAssetVfs vfs, List<string> bgPaths)
    {
        for (int i = 0; i < bgPaths.Count; i++)
        {
            string vfsPath = bgPaths[i];
            int slash = vfsPath.LastIndexOf('/');
            string fileName = slash >= 0 ? vfsPath[(slash + 1)..] : vfsPath;
            if (_backgroundTextures.ContainsKey(fileName)) continue;
            ImageTexture? tex = LoadStandaloneTexture(vfs, vfsPath);
            if (tex != null) _backgroundTextures[fileName] = tex;
        }
    }

    private static ImageTexture? LoadStandaloneTexture(RwAssetVfs vfs, string vfsPath)
    {
        if (!vfs.Exists(vfsPath)) return null;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(vfs.ReadAllBytes(vfsPath)) != Error.Ok)
            return null;
        if (img.GetFormat() != Godot.Image.Format.Rgba8)
            img.Convert(Godot.Image.Format.Rgba8);
        return ImageTexture.CreateFromImage(img);
    }

    public static bool IsTilesetOrWaterPath(string vfsPath)
        => vfsPath.StartsWith("assets/realm_pack/world/maps/tiles/", StringComparison.OrdinalIgnoreCase);

    public static bool IsBackgroundPath(string vfsPath)
        => vfsPath.StartsWith("assets/realm_pack/world/maps/bg/", StringComparison.OrdinalIgnoreCase);

    private void ClearGpuResources()
    {
        AtlasTextureArray?.Dispose();
        AtlasTextureArray = null;
        FallbackPage0Texture?.Dispose();
        FallbackPage0Texture = null;

        foreach (ImageTexture tex in _tilesetTextures.Values) tex.Dispose();
        _tilesetTextures.Clear();
        foreach (ImageTexture tex in _waterTilesetTextures.Values) tex.Dispose();
        _waterTilesetTextures.Clear();
        foreach (ImageTexture tex in _waterfallTextures.Values) tex.Dispose();
        _waterfallTextures.Clear();
        foreach (ImageTexture tex in _backgroundTextures.Values) tex.Dispose();
        _backgroundTextures.Clear();
    }

    public void Dispose()
    {
        ClearGpuResources();
        _packer.Reset();
        _handleByVfsPath.Clear();
    }
}
