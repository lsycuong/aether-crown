using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using AetherCrown.IO;

namespace AetherCrown.Map;

public sealed partial class RwTmxLoader
{
    private static void BakeSemanticsAndPassability(RwTmxMap map)
    {
        int total = map.Width * map.Height;
        var terrainGrid = new TileTerrainFlags[total];
        var passGrid = new byte[total];

        // Scan layers in RW order: skip editor helper `set`/`set-disabled` layers (b.b skips them completely)
        foreach (RwMapLayer layer in map.Layers)
        {
            if (layer.IsEditorSetLayer)
                continue;

            bool isUnitsLayer = layer.Name.Equals("Units", StringComparison.OrdinalIgnoreCase);
            bool isItemsLayer = layer.Name.Contains("items", StringComparison.OrdinalIgnoreCase);
            bool isPathOverrideLayer = layer.Name.Equals("PathingOverride", StringComparison.OrdinalIgnoreCase);
            bool isOverlayLayer = layer.Name.Contains("GroundDetails", StringComparison.OrdinalIgnoreCase)
                                  || isItemsLayer
                                  || isPathOverrideLayer;

            int lw = Math.Min(layer.Width, map.Width);
            int lh = Math.Min(layer.Height, map.Height);

            for (int y = 0; y < lh; y++)
            {
                int rowOffset = y * map.Width;
                int layerRowOffset = y * layer.Width;
                for (int x = 0; x < lw; x++)
                {
                    uint rawGid = layer.Gids[layerRowOffset + x];
                    if ((rawGid & RwTmxMap.GidMask) == 0) continue;

                    RwTileset? ts = map.ResolveGid(rawGid, out int localId);
                    if (ts == null) continue;

                    ts.TryGetTileMetadata(localId, out TileMetadata? meta);

                    // Unit spawns come from Units layer (or any tile carrying `unit`/`customUnit` outside Ground unless tree)
                    if (meta?.UnitName != null && (isUnitsLayer || isItemsLayer || !meta.UnitName.Equals("tree", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (isUnitsLayer || meta.TeamId.HasValue)
                        {
                            map.UnitSpawns.Add(new UnitSpawnPoint(
                                x,
                                y,
                                meta.UnitName,
                                meta.TeamId ?? -1,
                                layer.Name));
                        }
                    }

                    if (isUnitsLayer)
                    {
                        // Units layer never alters terrain tiles
                        continue;
                    }

                    int idx = rowOffset + x;
                    TileTerrainFlags tileFlags = meta?.Flags ?? TileTerrainFlags.None;

                    // Combine tileset default flags unless explicitly a cliff/terrain override
                    if (!isOverlayLayer || ts.DefaultTerrainFlags != TileTerrainFlags.None)
                    {
                        tileFlags |= ts.DefaultTerrainFlags;
                    }

                    if ((tileFlags & TileTerrainFlags.ResPool) != 0)
                    {
                        map.ResourcePools.Add((x, y));
                    }

                    // Overlay tiles like GroundDetails bridges/roads over water/cliffs:
                    // keep accumulating special flags on Items/Details, but Ground establishes base.
                    terrainGrid[idx] |= tileFlags;
                }
            }
        }

        // Convert terrainGrid flags into 8-bit PassabilityGrid per tile matching b.g / b.i rules
        for (int i = 0; i < total; i++)
        {
            TileTerrainFlags f = terrainGrid[i];

            bool isCliff = (f & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff)) != 0;
            bool isSoftCliff = (f & TileTerrainFlags.CliffSoft) != 0;
            bool isLava = (f & (TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0;
            bool isAnyWater = (f & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
            bool isWaterBridge = (f & TileTerrainFlags.WaterBridge) != 0;
            bool isLargeRock = (f & TileTerrainFlags.LargeRock) != 0;
            bool isBlockBuildings = (f & TileTerrainFlags.BlockBuildings) != 0;

            bool effectiveWater = isAnyWater && !isWaterBridge;

            byte mask = 0;

            // None & Air always passable
            mask |= (byte)(1 << (int)MovementType.None);
            mask |= (byte)(1 << (int)MovementType.Air);

            // Land: dry ground or water-bridge only (no unbridged water, no lava, no cliffs, no large-rock/block-land)
            if (!isCliff && !isSoftCliff && !effectiveWater && !isLava && !isLargeRock)
                mask |= (byte)(1 << (int)MovementType.Land);

            // Building placement baseline: flat ground without block-buildings or large-rock
            if (!isCliff && !isSoftCliff && !effectiveWater && !isLava && !isLargeRock && !isBlockBuildings)
                mask |= (byte)(1 << (int)MovementType.Building);

            // Water: water tiles (not cliffs, not lava)
            if (isAnyWater && !isCliff && !isSoftCliff && !isLava)
                mask |= (byte)(1 << (int)MovementType.Water);

            // Hover: land + water + lava + cliff-soft + large-rock (blocked by real cliffs)
            if (!isCliff)
                mask |= (byte)(1 << (int)MovementType.Hover);

            // OverCliff (amphibious/spider climbing cliffs, blocked by deep water and lava)
            if (!isLava && (f & TileTerrainFlags.DeepWater) == 0)
                mask |= (byte)(1 << (int)MovementType.OverCliff);

            // OverCliffWater: everything except lava-cliff
            if ((f & TileTerrainFlags.LavaCliff) == 0)
                mask |= (byte)(1 << (int)MovementType.OverCliffWater);

            passGrid[i] = mask;
        }

        map.TerrainGrid = terrainGrid;
        map.PassabilityGrid = passGrid;
    }

    private string? ResolveTsxPath(string source, string mapDir)
    {
        string normalized = source.Replace('\\', '/');

        string[] candidates =
        {
            RwAssetVfs.Combine(mapDir, normalized),
            RwAssetVfs.Combine(_tilesetsPrefix, normalized),
            RwAssetVfs.Combine(_assetsPrefix, normalized)
        };

        foreach (string c in candidates)
        {
            if (_vfs.Exists(c)) return c;
        }

        string fileName = Path.GetFileName(normalized);
        return _vfs.FindFirstByFileName(_tilesetsPrefix, fileName);
    }

    private string? ResolveImagePath(string source, string tilesetDir, string mapDir)
    {
        if (string.IsNullOrWhiteSpace(source))
            return null;

        string cacheKey = $"{tilesetDir}|{source}";
        if (_imagePathCache.TryGetValue(cacheKey, out string? cached))
            return cached;

        string normalized = source.Replace('\\', '/');
        string fileName = Path.GetFileName(normalized);

        string[] candidates =
        {
            RwAssetVfs.Combine(tilesetDir, normalized),
            RwAssetVfs.Combine(_tilesetsPrefix, normalized),
            RwAssetVfs.Combine(mapDir, normalized),
            RwAssetVfs.Combine(_tilesetsPrefix, "bitmaps", fileName),
            RwAssetVfs.Combine(_tilesetsPrefix, "terrain/bitmaps", fileName),
            RwAssetVfs.Combine(_tilesetsPrefix, "ridges/bitmaps", fileName)
        };

        string? result = null;
        foreach (string c in candidates)
        {
            if (_vfs.Exists(c))
            {
                result = c;
                break;
            }
        }

        if (result == null && !string.IsNullOrEmpty(fileName))
        {
            result = _vfs.FindFirstByFileName(_tilesetsPrefix, fileName);
        }

        _imagePathCache[cacheKey] = result;
        return result;
    }

    private (int Width, int Height) GetPngDimensions(string vfsPath)
    {
        if (_pngDimCache.TryGetValue(vfsPath, out var cached))
            return cached;

        try
        {
            byte[] bytes = _vfs.ReadAllBytes(vfsPath);
            if (bytes.Length >= 24 &&
                bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            {
                int w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
                int h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
                var dims = (w, h);
                _pngDimCache[vfsPath] = dims;
                return dims;
            }
        }
        catch
        {
            // Ignore IO/non-PNG; fallback dimensions stay 0
        }

        return (0, 0);
    }

    private static Dictionary<string, string> ParseProperties(XElement? propsElem)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (propsElem == null) return dict;

        foreach (XElement p in propsElem.Elements("property"))
        {
            string? k = p.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(k)) continue;
            string v = p.Attribute("value")?.Value ?? p.Value ?? "";
            dict[k] = v;
        }
        return dict;
    }

    private static byte[] DecompressGzip(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] DecompressZlib(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    private static int ParseInt(XAttribute? attr, int fallback)
    {
        if (attr == null) return fallback;
        return int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) ? val : fallback;
    }

    private static float ParseFloat(XAttribute? attr, float fallback)
    {
        if (attr == null) return fallback;
        return float.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float val) ? val : fallback;
    }
}
