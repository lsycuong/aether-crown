using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.SimCore;

public readonly record struct RwColorRgb(byte R, byte G, byte B, byte A = 255);

/// <summary>
/// 20-faction Aether Crown team color palette + neutral (-1) and aggressive/creep (-2) teams.
/// Classic 0..9 match `SettingsEngine.teamColors` (`#00ff00,#d02013,#0463f3,#ffff40,#00ffff,#d0f8f7,#000000,#ff00ea,#ff7f18,#9368c4`);
/// 10..19 extend cleanly for 20-player World War Crucible, and per-slot overrides support Battleroom player color picks.
/// </summary>
public static class RwTeamColors
{
    public static readonly string[] ClassicTenHexes =
    {
        "#00ff00", "#d02013", "#0463f3", "#ffff40", "#00ffff",
        "#d0f8f7", "#000000", "#ff00ea", "#ff7f18", "#9368c4"
    };

    public static readonly string[] ClassicTenNames =
    {
        "GREEN", "RED", "BLUE", "YELLOW", "CYAN",
        "WHITE", "BLACK", "PINK", "ORANGE", "PURPLE"
    };

    public static readonly string[] ExtendedNames =
    {
        "GREEN", "RED", "BLUE", "YELLOW", "CYAN",
        "WHITE", "BLACK", "PINK", "ORANGE", "PURPLE",
        "LIME", "CRIMSON", "SKY", "GOLD", "SEAFOAM",
        "BRONZE", "INDIGO", "PEACH", "STEEL", "FOREST"
    };

    private static readonly RwColorRgb[] Palette =
    {
        new(0, 255, 0),     // 0: #00ff00 GREEN
        new(208, 32, 19),   // 1: #d02013 RED
        new(4, 99, 243),    // 2: #0463f3 BLUE
        new(255, 255, 64),  // 3: #ffff40 YELLOW
        new(0, 255, 255),   // 4: #00ffff CYAN
        new(208, 248, 247), // 5: #d0f8f7 WHITE
        new(0, 0, 0),       // 6: #000000 BLACK
        new(255, 0, 234),   // 7: #ff00ea PINK
        new(255, 127, 24),  // 8: #ff7f18 ORANGE
        new(147, 104, 196), // 9: #9368c4 PURPLE
        new(150, 235, 65),  // 10: Lime
        new(175, 45, 70),   // 11: Crimson
        new(95, 185, 255),  // 12: Sky Blue
        new(205, 165, 65),  // 13: Gold
        new(45, 165, 140),  // 14: Seafoam
        new(155, 110, 80),  // 15: Bronze
        new(135, 95, 255),  // 16: Indigo
        new(255, 175, 105), // 17: Peach
        new(125, 140, 155), // 18: Steel Grey
        new(20, 135, 70)    // 19: Forest Green
    };

    private static readonly RwColorRgb?[] TeamOverrides = new RwColorRgb?[20];

    public static readonly RwColorRgb NeutralGrey = new(160, 165, 170);
    public static readonly RwColorRgb AggressivePurple = new(135, 40, 155);

    public static void ClearOverrides() => Array.Clear(TeamOverrides);

    public static void SetTeamColorOverride(int teamId, int colorIndex)
    {
        if ((uint)teamId >= 20) return;
        TeamOverrides[teamId] = (uint)colorIndex < Palette.Length ? Palette[colorIndex] : null;
    }

    public static RwColorRgb GetPaletteColor(int colorIndex)
    {
        if ((uint)colorIndex < Palette.Length)
            return Palette[colorIndex];
        return Palette[Math.Abs(colorIndex) % Palette.Length];
    }

    public static RwColorRgb GetColor(int teamId)
    {
        if ((uint)teamId < 20 && TeamOverrides[teamId] is { } ov)
            return ov;
        if (teamId >= 0 && teamId < Palette.Length)
            return Palette[teamId];
        if (teamId == -2)
            return AggressivePurple;
        if (teamId < 0)
            return NeutralGrey;
        return Palette[teamId % Palette.Length];
    }

    public static bool TryParseHex(string hex, out RwColorRgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string s = hex.Trim().TrimStart('#');
        if (s.Length != 6) return false;
        if (!byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            return false;
        color = new RwColorRgb(r, g, b);
        return true;
    }
}

public sealed class TeamState
{
    public int TeamId { get; init; }
    public int Alliance { get; set; }
    public double Credits { get; set; } = 4000.0;
    public int UnitCount { get; set; }
    public bool Defeated { get; set; }
    public int UnitsCreated { get; set; }
    public int BuildingsBuilt { get; set; }
    public int UnitsLost { get; set; }
    public int BuildingsLost { get; set; }
    public int UnitsKilled { get; set; }
    public int BuildingsKilled { get; set; }
    public bool AiDisabled { get; set; }
    public bool IsAi { get; set; }
    public int AiDifficulty { get; set; }
    public int ColorIndex { get; set; }
    public bool IsSpectator { get; set; }
    public HashSet<string> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> GlobalResources { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Exact 1:1 port of AetherCrown simulation architecture AI difficulty income multiplier:
    /// -2=0.4x, -1=0.7x, 0=1.0x, 1=1.4x, 2=1.8x, 3=3.7x.
    /// </summary>
    public static float GetAiIncomeMultiplier(int aiDifficulty)
    {
        float m = aiDifficulty > 0 ? 1.0f + aiDifficulty * 0.4f : 1.0f + aiDifficulty * 0.3f;
        if (aiDifficulty == 3) m += 1.5f;
        return MathF.Max(0.1f, m);
    }

    public double GetEffectiveIncomeMultiplier(double globalMultiplier = 1.0)
        => globalMultiplier * (IsAi ? GetAiIncomeMultiplier(AiDifficulty) : 1.0);

    public float GetGlobalResource(string name)
        => !string.IsNullOrWhiteSpace(name) && GlobalResources.TryGetValue(name, out float v) ? v : 0f;

    public void SetGlobalResource(string name, float value)
    {
        if (!string.IsNullOrWhiteSpace(name))
            GlobalResources[name] = value;
    }

    public void AddGlobalResource(string name, float delta)
    {
        if (!string.IsNullOrWhiteSpace(name))
            GlobalResources[name] = GetGlobalResource(name) + delta;
    }

    public TeamState(int teamId, int? alliance = null)
    {
        TeamId = teamId;
        Alliance = alliance ?? teamId;
        ColorIndex = teamId;
    }
}
