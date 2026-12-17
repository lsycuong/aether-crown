using System;
using System.Collections.Generic;

namespace AetherCrown.Map;

/// <summary>
/// 8 movement domains matching Aether Crown / ww_ai movement layers 1:1.
/// Bit index corresponds directly to bit in PassabilityMask[tileIndex].
/// </summary>
public enum MovementType : byte
{
    None = 0,
    Land = 1,
    Building = 2,
    Air = 3,
    Water = 4,
    Hover = 5,
    OverCliff = 6,
    OverCliffWater = 7
}

[Flags]
public enum TileTerrainFlags : ushort
{
    None = 0,
    Water = 1 << 0,
    DeepWater = 1 << 1,
    ShallowWater = 1 << 2,
    Lava = 1 << 3,
    CliffSoft = 1 << 4,
    Cliff = 1 << 5,
    LargeCliff = 1 << 6,
    LavaCliff = 1 << 7,
    ResPool = 1 << 8,
    Tree = 1 << 9,
    UnitSpawn = 1 << 10,
    ShowFog = 1 << 11,
    WaterBridge = 1 << 12,
    SmallRock = 1 << 13,
    LargeRock = 1 << 14,
    BlockBuildings = 1 << 15
}

public readonly record struct RgbaColor(byte R, byte G, byte B, byte A = 255)
{
    public static RgbaColor? TryParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return null;

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 &&
            byte.TryParse(clean.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(clean.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(clean.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return new RgbaColor(r, g, b, 255);
        }

        if (clean.Length == 8 &&
            byte.TryParse(clean.AsSpan(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r8) &&
            byte.TryParse(clean.AsSpan(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g8) &&
            byte.TryParse(clean.AsSpan(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b8) &&
            byte.TryParse(clean.AsSpan(6, 2), System.Globalization.NumberStyles.HexNumber, null, out byte a8))
        {
            return new RgbaColor(r8, g8, b8, a8);
        }

        return null;
    }
}

public sealed class AnimatedTileInfo
{
    public AnimatedTileFrame[] Frames { get; init; } = Array.Empty<AnimatedTileFrame>();
    public int TotalDurationMs { get; init; }

    public int ResolveFrameTileId(double elapsedMs)
    {
        if (Frames.Length == 0) return 0;
        if (TotalDurationMs <= 0) return Frames[0].TileId;

        double t = elapsedMs % TotalDurationMs;
        if (t < 0) t += TotalDurationMs;

        int acc = 0;
        for (int i = 0; i < Frames.Length; i++)
        {
            acc += Math.Max(1, Frames[i].DurationMs);
            if (t < acc) return Frames[i].TileId;
        }
        return Frames[Frames.Length - 1].TileId;
    }
}

public readonly record struct AnimatedTileFrame(int TileId, int DurationMs);

public sealed class TileMetadata
{
    public TileTerrainFlags Flags { get; set; }
    public string? UnitName { get; set; }
    public int? TeamId { get; set; }
    public string? CustomType { get; set; }
    public Dictionary<string, string>? ExtraProperties { get; set; }
    public AnimatedTileInfo? Animation { get; set; }
}

public readonly record struct TilePlacement(
    int TileX,
    int TileY,
    uint RawGid,
    int TilesetIndex,
    int LocalTileId,
    bool FlipH,
    bool FlipV,
    bool FlipDiag);

public readonly record struct UnitSpawnPoint(
    int TileX,
    int TileY,
    string UnitName,
    int TeamId,
    string SourceLayer);

public readonly record struct MapObjectData(
    int Id,
    string Name,
    string Type,
    float X,
    float Y,
    float Width,
    float Height,
    string GroupName,
    Dictionary<string, string> Properties);

public sealed class RwMapLayer
{
    public string Name { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public bool Visible { get; init; } = true;
    public float Opacity { get; init; } = 1.0f;
    public float OffsetX { get; init; }
    public float OffsetY { get; init; }
    public bool IsEditorSetLayer { get; init; }
    public uint[] Gids { get; init; } = Array.Empty<uint>();

    /// <summary>
    /// Matches Aether Crown original engine (AetherCrown simulation architecture / c / e):
    /// `set` and `set-disabled` editor helper layers and `Units` / `PathingOverride`
    /// logic layers are never rendered as map terrain graphics.
    /// Ground, GroundDetails, GroundDetails2, and layers containing "items" are rendered.
    /// </summary>
    public bool IsVisualTerrainLayer =>
        !IsEditorSetLayer &&
        Visible &&
        (Name.Equals("Ground", StringComparison.OrdinalIgnoreCase) ||
         Name.Equals("GroundDetails", StringComparison.OrdinalIgnoreCase) ||
         Name.Equals("GroundDetails2", StringComparison.OrdinalIgnoreCase) ||
         Name.Contains("items", StringComparison.OrdinalIgnoreCase));
}

public sealed class TmxValidationSummary
{
    public string FilePath { get; init; } = "";
    public string MapName { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public int TileWidth { get; init; }
    public int TileHeight { get; init; }
    public int LayerCount { get; init; }
    public int TilesetCount { get; init; }
    public int ResPoolCount { get; init; }
    public int SpawnCount { get; init; }
    public int ObjectCount { get; init; }
    public int MissingImageCount { get; init; }
    public List<string> Warnings { get; } = new();
}
