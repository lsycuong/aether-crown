using System;
using System.Collections.Generic;
using System.Globalization;

namespace AetherCrown.Units;

/// <summary>
/// Full 1:1 Aether Crown [effect_*] specification (AetherCrown simulation architecture
/// </summary>
public sealed class EffectDef
{
    public string Name { get; set; } = "";
    public string Image { get; set; } = "";
    public string? ResolvedImagePath { get; set; }
    public float LifeSeconds { get; set; } = 0.5f;
    public float LifeRandomSeconds { get; set; }
    public float ScaleFrom { get; set; } = 1f;
    public float ScaleTo { get; set; } = 1f;
    public float Alpha { get; set; } = 1f;
    public string Color { get; set; } = "";
    public uint ColorRgba { get; set; } = 0xFFFFFFFFu;
    public bool AttachedToUnit { get; set; }
    public bool LiveAfterAttachedDies { get; set; } = true;
    public bool DrawUnderUnits { get; set; }
    public bool CreateWhenZoomedOut { get; set; } = true;
    public bool FadeOut { get; set; } = true;
    public float FadeInTimeSeconds { get; set; }
    public float DelayedStartTimerSeconds { get; set; }
    public float XOffsetRelative { get; set; }
    public float YOffsetRelative { get; set; }
    public float HOffset { get; set; }
    public float XSpeedRelative { get; set; }
    public float YSpeedRelative { get; set; }
    public float XSpeedAbsolute { get; set; }
    public float YSpeedAbsolute { get; set; }
    public float HSpeed { get; set; }
    public bool Physics { get; set; }
    public float PhysicsGravity { get; set; } = 1f;
    public float DirOffset { get; set; }
    public bool AlwaysStartDirAtZero { get; set; }
    public int TotalFrames { get; set; } = 1;
    public int FrameIndex { get; set; }
    public string AlsoEmitEffects { get; set; } = "";
    public string AlsoEmitEffectsOnDeath { get; set; } = "";

    public static EffectDef Parse(string name, Dictionary<string, string> d)
    {
        string rawCol = d.TryGetValue("color", out var col) ? col.Trim() : "";
        return new EffectDef
        {
            Name = name,
            Image = d.TryGetValue("image", out var im) ? im.Trim() : "",
            LifeSeconds = MathF.Max(0.05f, RwUnitDef.ParseTimeSeconds(d, "life", 0.5f)),
            LifeRandomSeconds = RwUnitDef.ParseTimeSeconds(d, "lifeRandom", 0f),
            ScaleFrom = RwUnitDef.ParseFloat(d, "scaleFrom", 1f),
            ScaleTo = RwUnitDef.ParseFloat(d, "scaleTo", 1f),
            Alpha = Math.Clamp(RwUnitDef.ParseFloat(d, "alpha", 1f), 0f, 1f),
            Color = rawCol,
            ColorRgba = ParseHexColorRgba(rawCol),
            AttachedToUnit = RwUnitDef.ParseBool(d, "attachedToUnit", false),
            LiveAfterAttachedDies = RwUnitDef.ParseBool(d, "liveAfterAttachedDies", true),
            DrawUnderUnits = RwUnitDef.ParseBool(d, "drawUnderUnits", false),
            CreateWhenZoomedOut = RwUnitDef.ParseBool(d, "createWhenZoomedOut", true),
            FadeOut = RwUnitDef.ParseBool(d, "fadeOut", true),
            FadeInTimeSeconds = RwUnitDef.ParseTimeSeconds(d, "fadeInTime", 0f),
            DelayedStartTimerSeconds = RwUnitDef.ParseTimeSeconds(d, "delayedStartTimer", 0f),
            XOffsetRelative = RwUnitDef.ParseFloat(d, "xOffsetRelative", 0f),
            YOffsetRelative = RwUnitDef.ParseFloat(d, "yOffsetRelative", 0f),
            HOffset = RwUnitDef.ParseFloat(d, "hOffset", 0f),
            XSpeedRelative = RwUnitDef.ParseFloat(d, "xSpeedRelative", 0f),
            YSpeedRelative = RwUnitDef.ParseFloat(d, "ySpeedRelative", 0f),
            XSpeedAbsolute = RwUnitDef.ParseFloat(d, "xSpeedAbsolute", 0f),
            YSpeedAbsolute = RwUnitDef.ParseFloat(d, "ySpeedAbsolute", 0f),
            HSpeed = RwUnitDef.ParseFloat(d, "hSpeed", 0f),
            Physics = RwUnitDef.ParseBool(d, "physics", false),
            PhysicsGravity = RwUnitDef.ParseFloat(d, "physicsGravity", 1f),
            DirOffset = RwUnitDef.ParseFloat(d, "dirOffset", 0f),
            AlwaysStartDirAtZero = RwUnitDef.ParseBool(d, "alwayStartDirAtZero", false),
            TotalFrames = Math.Max(1, RwUnitDef.ParseInt(d, "total_frames", 1)),
            FrameIndex = Math.Max(0, RwUnitDef.ParseInt(d, "frameIndex", 0)),
            AlsoEmitEffects = d.TryGetValue("alsoEmitEffects", out var aee) ? aee.Trim() : "",
            AlsoEmitEffectsOnDeath = d.TryGetValue("alsoEmitEffectsOnDeath", out var aeed) ? aeed.Trim() : ""
        };
    }

    public static uint ParseHexColorRgba(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return 0xFFFFFFFFu;
        string s = hex.Trim().TrimStart('#');
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return (rgb << 8) | 0xFFu;
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            uint a = (argb >> 24) & 0xFFu;
            uint r = (argb >> 16) & 0xFFu;
            uint g = (argb >> 8) & 0xFFu;
            uint b = argb & 0xFFu;
            return (r << 24) | (g << 16) | (b << 8) | a;
        }
        return 0xFFFFFFFFu;
    }
}
