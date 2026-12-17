using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AetherCrown.Map;

/// <summary>
/// Represents a Tiled tileset (.tsx or inline TMX tileset) with RW terrain defaults,
/// tile metadata, transparency key, and resolved atlas dimensions.
/// </summary>
public sealed class RwTileset
{
    public int FirstGid { get; init; }
    public string Name { get; init; } = "";
    public int TileWidth { get; init; } = 20;
    public int TileHeight { get; init; } = 20;
    public int Spacing { get; init; }
    public int Margin { get; init; }
    public int TileCount { get; set; }
    public int Columns { get; set; }

    public string ImageSourceRaw { get; init; } = "";
    public string? ResolvedImagePath { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public RgbaColor? TransparentColor { get; init; }

    /// <summary>
    /// Baseline terrain flags implied by tileset name (e.g. "Deep Water", "Shallow Water", "Lava")
    /// when individual tile properties omit explicit tags.
    /// </summary>
    public TileTerrainFlags DefaultTerrainFlags { get; init; }

    public Dictionary<int, TileMetadata> TileProperties { get; } = new();
    public Dictionary<int, AnimatedTileInfo> Animations { get; } = new();

    public bool TryGetTileMetadata(int localId, [NotNullWhen(true)] out TileMetadata? meta)
        => TileProperties.TryGetValue(localId, out meta);

    public bool TryGetAnimation(int localId, [NotNullWhen(true)] out AnimatedTileInfo? anim)
        => Animations.TryGetValue(localId, out anim);

    public int ResolveAnimatedLocalId(int localId, double elapsedMs)
    {
        if (!Animations.TryGetValue(localId, out AnimatedTileInfo? anim) || anim.Frames.Length == 0)
            return localId;
        return anim.ResolveFrameTileId(elapsedMs);
    }

    public void GetSourceRect(int localId, out int srcX, out int srcY)
    {
        int cols = Columns > 0 ? Columns : 1;
        int col = localId % cols;
        int row = localId / cols;
        srcX = Margin + col * (TileWidth + Spacing);
        srcY = Margin + row * (TileHeight + Spacing);
    }

    public static TileTerrainFlags InferDefaultFlagsFromName(string tilesetName)
    {
        if (string.IsNullOrWhiteSpace(tilesetName))
            return TileTerrainFlags.None;

        string n = tilesetName.Trim().ToLowerInvariant();

        // Exact base terrain sheets without per-tile properties in RW
        if (n == "deep water" || n == "deepwater")
            return TileTerrainFlags.DeepWater | TileTerrainFlags.Water;

        if (n == "shallow water" || n == "shallowwater")
            return TileTerrainFlags.ShallowWater | TileTerrainFlags.Water;

        if (n == "water")
            return TileTerrainFlags.Water | TileTerrainFlags.ShallowWater;

        if (n == "lava")
            return TileTerrainFlags.Lava;

        return TileTerrainFlags.None;
    }
}
