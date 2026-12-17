using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using AetherCrown.IO;

namespace AetherCrown.UI;

public readonly record struct AtlasRegionDef(
    int X,
    int Y,
    int W,
    int H,
    int MarginLeft,
    int MarginTop,
    int MarginRight,
    int MarginBottom);

/// <summary>
/// Loads `assets/ui/aether_crown/ui_mega_atlas.png` + `ui_atlas_manifest.json` via RwAssetVfs
/// and serves nearest-neighbor StyleBoxTexture 9-Slice panels, buttons, icons, and map thumbnails.
/// </summary>
public sealed class AetherUiAtlas
{
    private const string AtlasPngPath = "assets/ui/aether_crown/ui_mega_atlas.png";
    private const string AtlasManifestPath = "assets/ui/aether_crown/ui_atlas_manifest.json";

    private readonly RwAssetVfs _vfs;
    private readonly Dictionary<string, AtlasRegionDef> _regions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AtlasTexture> _subTexCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> _looseTexCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Font> _fontCache = new(StringComparer.OrdinalIgnoreCase);

    public Texture2D? MegaAtlasTexture { get; private set; }
    public int RegionCount => _regions.Count;

    public AetherUiAtlas(RwAssetVfs vfs)
    {
        _vfs = vfs;
        LoadAtlas();
    }

    private void LoadAtlas()
    {
        if (_vfs.Exists(AtlasPngPath))
        {
            using var img = new Godot.Image();
            Error err = img.LoadPngFromBuffer(_vfs.ReadAllBytes(AtlasPngPath));
            if (err == Error.Ok)
            {
                if (img.GetFormat() == Godot.Image.Format.Rgb8)
                    img.Convert(Godot.Image.Format.Rgba8);
                MegaAtlasTexture = ImageTexture.CreateFromImage(img);
            }
            else
            {
                RwGameLog.Error($"[AetherUiAtlas] Failed to load {AtlasPngPath}: {err}");
            }
        }
        else
        {
            RwGameLog.Error($"[AetherUiAtlas] Missing atlas PNG in VFS: {AtlasPngPath}");
        }

        if (!_vfs.Exists(AtlasManifestPath))
        {
            RwGameLog.Error($"[AetherUiAtlas] Missing atlas manifest in VFS: {AtlasManifestPath}");
            return;
        }
        try
        {
            string rawJson = _vfs.ReadAllText(AtlasManifestPath).TrimStart('\uFEFF');
            using var doc = JsonDocument.Parse(rawJson);
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                JsonElement e = prop.Value;
                _regions[prop.Name] = new AtlasRegionDef(
                    e.GetProperty("x").GetInt32(),
                    e.GetProperty("y").GetInt32(),
                    e.GetProperty("w").GetInt32(),
                    e.GetProperty("h").GetInt32(),
                    e.TryGetProperty("ml", out var ml) ? ml.GetInt32() : 0,
                    e.TryGetProperty("mt", out var mt) ? mt.GetInt32() : 0,
                    e.TryGetProperty("mr", out var mr) ? mr.GetInt32() : 0,
                    e.TryGetProperty("mb", out var mb) ? mb.GetInt32() : 0);
            }
        }
        catch (Exception ex)
        {
            RwGameLog.Error($"[AetherUiAtlas] Failed to parse {AtlasManifestPath}: {ex.Message}");
        }
    }

    public bool TryGetRegion(string name, out AtlasRegionDef def)
        => _regions.TryGetValue(name, out def);

    public AtlasTexture? GetIcon(string name)
    {
        if (MegaAtlasTexture == null) return null;
        if (_subTexCache.TryGetValue(name, out var cached)) return cached;
        if (!_regions.TryGetValue(name, out var r)) return null;

        var tex = new AtlasTexture
        {
            Atlas = MegaAtlasTexture,
            Region = new Rect2(r.X, r.Y, r.W, r.H)
        };
        _subTexCache[name] = tex;
        return tex;
    }

    public StyleBoxTexture CreateNineSliceStyle(
        string regionName,
        int contentLeft = 10,
        int contentTop = 8,
        int contentRight = 10,
        int contentBottom = 8,
        Color? modulate = null)
    {
        var sb = new StyleBoxTexture
        {
            ContentMarginLeft = contentLeft,
            ContentMarginTop = contentTop,
            ContentMarginRight = contentRight,
            ContentMarginBottom = contentBottom,
            AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch,
            AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch
        };

        if (MegaAtlasTexture != null && _regions.TryGetValue(regionName, out var r))
        {
            sb.Texture = MegaAtlasTexture;
            sb.RegionRect = new Rect2(r.X, r.Y, r.W, r.H);
            sb.TextureMarginLeft = r.MarginLeft;
            sb.TextureMarginTop = r.MarginTop;
            sb.TextureMarginRight = r.MarginRight;
            sb.TextureMarginBottom = r.MarginBottom;
        }
        if (modulate.HasValue)
            sb.ModulateColor = modulate.Value;
        return sb;
    }

    public Texture2D? GetMapThumbnail(string mapVfsPath)
    {
        if (string.IsNullOrWhiteSpace(mapVfsPath)) return null;
        string basePath = mapVfsPath.EndsWith(".tmx", StringComparison.OrdinalIgnoreCase)
            ? mapVfsPath[..^4]
            : mapVfsPath;

        string? thumbPath = null;
        if (_vfs.Exists(basePath + "_map.png")) thumbPath = basePath + "_map.png";
        else if (_vfs.Exists(basePath + ".png")) thumbPath = basePath + ".png";
        if (thumbPath == null) return null;

        if (_looseTexCache.TryGetValue(thumbPath, out var cached)) return cached;
        using var img = new Godot.Image();
        if (img.LoadPngFromBuffer(_vfs.ReadAllBytes(thumbPath)) != Error.Ok) return null;
        if (img.GetFormat() == Godot.Image.Format.Rgb8) img.Convert(Godot.Image.Format.Rgba8);
        var tex = ImageTexture.CreateFromImage(img);
        _looseTexCache[thumbPath] = tex;
        return tex;
    }

    public Font? TryLoadFont(string vfsPath)
    {
        if (string.IsNullOrWhiteSpace(vfsPath)) return null;
        if (_fontCache.TryGetValue(vfsPath, out var f)) return f;
        if (!_vfs.Exists(vfsPath)) return null;

        var font = new FontFile();
        font.SetData(_vfs.ReadAllBytes(vfsPath));
        const string fallbackPath = "assets/fonts/aether_crown/BeVietnamPro-Regular.ttf";
        if (_vfs.Exists(fallbackPath) &&
            !vfsPath.Equals(fallbackPath, StringComparison.OrdinalIgnoreCase))
        {
            if (TryLoadFont(fallbackPath) is Font fallback)
                font.Fallbacks = new Godot.Collections.Array<Font> { fallback };
        }
        _fontCache[vfsPath] = font;
        return font;
    }
}
