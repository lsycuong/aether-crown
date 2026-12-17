using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using AetherCrown.IO;

namespace AetherCrown.Map;

/// <summary>
/// Pure C# loader for Aether Crown Tiled (.tmx / .tsx) maps via RwAssetVfs
/// (supports both encrypted .acpack archives and loose game_data directories).
/// </summary>
public sealed partial class RwTmxLoader
{
    private readonly RwAssetVfs _vfs;
    private readonly string _assetsPrefix = "assets";
    private readonly string _tilesetsPrefix = "assets/tilesets";
    private readonly ConcurrentDictionary<string, string?> _imagePathCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (int Width, int Height)> _pngDimCache = new(StringComparer.OrdinalIgnoreCase);

    public RwTmxLoader(RwAssetVfs vfs)
    {
        _vfs = vfs ?? throw new ArgumentNullException(nameof(vfs));
    }

    public RwTmxLoader(string assetsRoot)
    {
        string fullAssets = Path.GetFullPath(assetsRoot);
        string gameDataRoot = Directory.GetParent(fullAssets)?.FullName ?? fullAssets;
        _vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
    }

    public string NormalizePath(string tmxPath) => _vfs.NormalizeAndResolveRelative(tmxPath);

    public RwTmxMap Load(string tmxPath)
    {
        string normTmxPath = _vfs.NormalizeAndResolveRelative(tmxPath);
        if (!_vfs.Exists(normTmxPath))
            throw new FileNotFoundException($"TMX map not found: {normTmxPath}", normTmxPath);

        string mapDir = RwAssetVfs.GetDirectory(normTmxPath);
        if (string.IsNullOrEmpty(mapDir)) mapDir = _assetsPrefix;

        XDocument doc = XDocument.Parse(_vfs.ReadAllText(normTmxPath), LoadOptions.None);
        XElement root = doc.Root ?? throw new InvalidDataException($"Empty TMX XML: {normTmxPath}");

        int width = ParseInt(root.Attribute("width"), 0);
        int height = ParseInt(root.Attribute("height"), 0);
        int tileW = ParseInt(root.Attribute("tilewidth"), 20);
        int tileH = ParseInt(root.Attribute("tileheight"), 20);

        if (width <= 0 || height <= 0)
            throw new InvalidDataException($"Invalid map dimensions {width}x{height} in {normTmxPath}");

        var map = new RwTmxMap
        {
            FilePath = normTmxPath,
            Width = width,
            Height = height,
            TileWidth = tileW,
            TileHeight = tileH
        };

        // 1. Parse all tilesets (external .tsx and inline)
        foreach (XElement tsElem in root.Elements("tileset"))
        {
            RwTileset ts = ParseTilesetElement(tsElem, mapDir, map);
            map.Tilesets.Add(ts);
        }

        map.Tilesets.Sort((a, b) => a.FirstGid.CompareTo(b.FirstGid));

        // 2. Parse tile layers
        foreach (XElement layerElem in root.Elements("layer"))
        {
            RwMapLayer layer = ParseLayerElement(layerElem, width, height);
            map.Layers.Add(layer);
            if (!string.IsNullOrEmpty(layer.Name))
                map.LayerByName[layer.Name] = layer;
        }

        // 3. Parse object groups (triggers, spawn objects, metadata)
        foreach (XElement objGroup in root.Elements("objectgroup"))
        {
            string groupName = objGroup.Attribute("name")?.Value ?? "";
            foreach (XElement objElem in objGroup.Elements("object"))
            {
                var props = ParseProperties(objElem.Element("properties"));
                map.Objects.Add(new MapObjectData(
                    Id: ParseInt(objElem.Attribute("id"), 0),
                    Name: objElem.Attribute("name")?.Value ?? "",
                    Type: objElem.Attribute("type")?.Value ?? "",
                    X: ParseFloat(objElem.Attribute("x"), 0f),
                    Y: ParseFloat(objElem.Attribute("y"), 0f),
                    Width: ParseFloat(objElem.Attribute("width"), 0f),
                    Height: ParseFloat(objElem.Attribute("height"), 0f),
                    GroupName: groupName,
                    Properties: props));
            }
        }

        // 4. Derive TerrainGrid, PassabilityGrid, ResourcePools, and UnitSpawns
        BakeSemanticsAndPassability(map);

        return map;
    }

    private RwTileset ParseTilesetElement(XElement tsElem, string mapDir, RwTmxMap map)
    {
        int firstGid = ParseInt(tsElem.Attribute("firstgid"), 1);
        string? externalSource = tsElem.Attribute("source")?.Value;

        XElement activeElem = tsElem;
        string baseDir = mapDir;

        if (!string.IsNullOrWhiteSpace(externalSource))
        {
            string? resolvedTsx = ResolveTsxPath(externalSource, mapDir);
            if (resolvedTsx != null)
            {
                XDocument tsxDoc = XDocument.Parse(_vfs.ReadAllText(resolvedTsx), LoadOptions.None);
                if (tsxDoc.Root != null)
                {
                    activeElem = tsxDoc.Root;
                    string tsxDir = RwAssetVfs.GetDirectory(resolvedTsx);
                    baseDir = string.IsNullOrEmpty(tsxDir) ? _tilesetsPrefix : tsxDir;
                }
            }
            else
            {
                map.Warnings.Add($"Missing external TSX: {externalSource}");
            }
        }

        string name = activeElem.Attribute("name")?.Value ?? tsElem.Attribute("name")?.Value ?? "";
        int tileW = ParseInt(activeElem.Attribute("tilewidth"), map.TileWidth);
        int tileH = ParseInt(activeElem.Attribute("tileheight"), map.TileHeight);
        int spacing = ParseInt(activeElem.Attribute("spacing"), 0);
        int margin = ParseInt(activeElem.Attribute("margin"), 0);
        int tileCount = ParseInt(activeElem.Attribute("tilecount"), 0);
        int columns = ParseInt(activeElem.Attribute("columns"), 0);

        XElement? imageElem = activeElem.Element("image");
        string imgSrc = imageElem?.Attribute("source")?.Value ?? "";
        string? transHex = imageElem?.Attribute("trans")?.Value;
        int imgW = ParseInt(imageElem?.Attribute("width"), 0);
        int imgH = ParseInt(imageElem?.Attribute("height"), 0);

        string? resolvedImg = ResolveImagePath(imgSrc, baseDir, mapDir);
        if (!string.IsNullOrEmpty(imgSrc) && resolvedImg == null)
        {
            map.MissingImages.Add(imgSrc);
            map.Warnings.Add($"Missing tileset image '{imgSrc}' (tileset '{name}')");
        }

        if (resolvedImg != null && (imgW <= 0 || imgH <= 0))
        {
            var dims = GetPngDimensions(resolvedImg);
            if (dims.Width > 0 && dims.Height > 0)
            {
                imgW = dims.Width;
                imgH = dims.Height;
            }
        }

        if (columns <= 0 && imgW > 0 && tileW > 0)
        {
            int usableW = imgW - margin * 2 + spacing;
            int stepW = tileW + spacing;
            columns = stepW > 0 ? Math.Max(1, usableW / stepW) : 1;
        }
        if (columns <= 0) columns = 1;

        if (tileCount <= 0 && imgW > 0 && imgH > 0 && tileW > 0 && tileH > 0)
        {
            int usableH = imgH - margin * 2 + spacing;
            int stepH = tileH + spacing;
            int rows = stepH > 0 ? Math.Max(1, usableH / stepH) : 1;
            tileCount = columns * rows;
        }

        var tileset = new RwTileset
        {
            FirstGid = firstGid,
            Name = name,
            TileWidth = tileW,
            TileHeight = tileH,
            Spacing = spacing,
            Margin = margin,
            TileCount = tileCount,
            Columns = columns,
            ImageSourceRaw = imgSrc,
            ResolvedImagePath = resolvedImg,
            ImageWidth = imgW,
            ImageHeight = imgH,
            TransparentColor = RgbaColor.TryParseHex(transHex),
            DefaultTerrainFlags = RwTileset.InferDefaultFlagsFromName(name)
        };

        foreach (XElement tileElem in activeElem.Elements("tile"))
        {
            int localId = ParseInt(tileElem.Attribute("id"), -1);
            if (localId < 0) continue;

            var props = ParseProperties(tileElem.Element("properties"));
            AnimatedTileInfo? animInfo = ParseTileAnimation(tileElem.Element("animation"));
            if (animInfo != null)
                tileset.Animations[localId] = animInfo;

            if (props.Count == 0 && animInfo == null) continue;

            var meta = new TileMetadata
            {
                Animation = animInfo
            };
            TileTerrainFlags flags = TileTerrainFlags.None;

            foreach (var kv in props)
            {
                string key = kv.Key.Trim().ToLowerInvariant();
                string val = kv.Value.Trim();

                switch (key)
                {
                    case "water":
                        flags |= TileTerrainFlags.Water;
                        break;
                    case "shallowwater":
                        flags |= TileTerrainFlags.ShallowWater | TileTerrainFlags.Water;
                        break;
                    case "deepwater":
                        flags |= TileTerrainFlags.DeepWater | TileTerrainFlags.Water;
                        break;
                    case "water-bridge":
                        flags |= TileTerrainFlags.WaterBridge;
                        break;
                    case "lava":
                        flags |= TileTerrainFlags.Lava;
                        break;
                    case "cliff-soft":
                    case "small-cliff":
                        flags |= TileTerrainFlags.CliffSoft;
                        break;
                    case "cliff":
                        flags |= TileTerrainFlags.Cliff;
                        break;
                    case "large-cliff":
                        flags |= TileTerrainFlags.LargeCliff;
                        break;
                    case "lava-cliff":
                        flags |= TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff;
                        break;
                    case "res_pool":
                        flags |= TileTerrainFlags.ResPool;
                        break;
                    case "trees":
                    case "tree":
                        flags |= TileTerrainFlags.Tree;
                        break;
                    case "small-rock":
                        flags |= TileTerrainFlags.SmallRock;
                        break;
                    case "large-rock":
                    case "block-land":
                        flags |= TileTerrainFlags.LargeRock;
                        break;
                    case "block-buildings":
                        flags |= TileTerrainFlags.BlockBuildings;
                        break;
                    case "showfog":
                        flags |= TileTerrainFlags.ShowFog;
                        break;
                    case "unit":
                    case "customunit":
                        flags |= TileTerrainFlags.UnitSpawn;
                        meta.UnitName = val;
                        if (val.Equals("tree", StringComparison.OrdinalIgnoreCase))
                            flags |= TileTerrainFlags.Tree;
                        break;
                    case "team":
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int teamId))
                            meta.TeamId = teamId;
                        break;
                    case "type":
                        meta.CustomType = val;
                        if (val.Equals("lava", StringComparison.OrdinalIgnoreCase))
                            flags |= TileTerrainFlags.Lava;
                        else if (val.Equals("water", StringComparison.OrdinalIgnoreCase))
                            flags |= TileTerrainFlags.Water;
                        break;
                    default:
                        meta.ExtraProperties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        meta.ExtraProperties[kv.Key] = kv.Value;
                        break;
                }
            }

            meta.Flags = flags;
            tileset.TileProperties[localId] = meta;
        }

        return tileset;
    }

    private static AnimatedTileInfo? ParseTileAnimation(XElement? animElem)
    {
        if (animElem == null) return null;
        var frames = new List<AnimatedTileFrame>();
        int totalMs = 0;
        foreach (XElement f in animElem.Elements("frame"))
        {
            int tid = ParseInt(f.Attribute("tileid"), -1);
            int dur = ParseInt(f.Attribute("duration"), 100);
            if (tid < 0) continue;
            if (dur <= 0) dur = 100;
            frames.Add(new AnimatedTileFrame(tid, dur));
            totalMs += dur;
        }
        if (frames.Count == 0) return null;
        return new AnimatedTileInfo
        {
            Frames = frames.ToArray(),
            TotalDurationMs = totalMs
        };
    }

    private static RwMapLayer ParseLayerElement(XElement layerElem, int mapW, int mapH)
    {
        string name = layerElem.Attribute("name")?.Value ?? "";
        int lw = ParseInt(layerElem.Attribute("width"), mapW);
        int lh = ParseInt(layerElem.Attribute("height"), mapH);
        bool visible = ParseInt(layerElem.Attribute("visible"), 1) != 0;
        float opacity = ParseFloat(layerElem.Attribute("opacity"), 1.0f);
        float offsetX = ParseFloat(layerElem.Attribute("offsetx"), 0f);
        float offsetY = ParseFloat(layerElem.Attribute("offsety"), 0f);
        bool isEditorSet = name.Equals("set", StringComparison.OrdinalIgnoreCase)
                           || name.Equals("set-disabled", StringComparison.OrdinalIgnoreCase);

        int expectedCount = lw * lh;
        uint[] gids = new uint[expectedCount];

        XElement? dataElem = layerElem.Element("data");
        if (dataElem != null)
        {
            string encoding = (dataElem.Attribute("encoding")?.Value ?? "").Trim().ToLowerInvariant();
            string compression = (dataElem.Attribute("compression")?.Value ?? "").Trim().ToLowerInvariant();

            if (encoding == "base64")
            {
                string rawB64 = dataElem.Value.Trim();
                if (!string.IsNullOrEmpty(rawB64))
                {
                    byte[] compressed = Convert.FromBase64String(rawB64);
                    byte[] rawBytes = compression switch
                    {
                        "gzip" => DecompressGzip(compressed),
                        "zlib" => DecompressZlib(compressed),
                        "" => compressed,
                        _ => throw new NotSupportedException($"Unsupported TMX compression: {compression}")
                    };

                    int count = Math.Min(expectedCount, rawBytes.Length / 4);
                    for (int i = 0; i < count; i++)
                    {
                        gids[i] = BitConverter.ToUInt32(rawBytes, i * 4);
                    }
                }
            }
            else if (encoding == "csv")
            {
                string csv = dataElem.Value;
                int idx = 0;
                ReadOnlySpan<char> span = csv.AsSpan();
                int tokenStart = -1;
                for (int i = 0; i <= span.Length && idx < expectedCount; i++)
                {
                    char c = i < span.Length ? span[i] : ',';
                    bool isSep = c == ',' || char.IsWhiteSpace(c);
                    if (!isSep)
                    {
                        if (tokenStart < 0) tokenStart = i;
                    }
                    else if (tokenStart >= 0)
                    {
                        if (uint.TryParse(span.Slice(tokenStart, i - tokenStart), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint val))
                            gids[idx++] = val;
                        tokenStart = -1;
                    }
                }
            }
            else
            {
                // Plain XML <tile gid="..."/>
                int idx = 0;
                foreach (XElement tile in dataElem.Elements("tile"))
                {
                    if (idx >= expectedCount) break;
                    if (uint.TryParse(tile.Attribute("gid")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint val))
                        gids[idx] = val;
                    idx++;
                }
            }
        }

        return new RwMapLayer
        {
            Name = name,
            Width = lw,
            Height = lh,
            Visible = visible,
            Opacity = opacity,
            OffsetX = offsetX,
            OffsetY = offsetY,
            IsEditorSetLayer = isEditorSet,
            Gids = gids
        };
    }
}
