using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;

namespace AetherCrown.Units;

public enum AnimationTargetKind : byte
{
    Body = 0,
    Leg = 1,
    Arm = 2,
    Turret = 3,
    Effect = 4
}

public sealed class AnimationKeyframe
{
    public float TimeSeconds { get; set; }
    public float? X { get; set; }
    public float? Y { get; set; }
    public float? Dir { get; set; }
    public float? Height { get; set; }
    public float? Alpha { get; set; }
    public float? Scale { get; set; }
    public float? Frame { get; set; }
    public string? EffectName { get; set; }
}

public sealed class AnimationTrackDef
{
    public AnimationTargetKind TargetKind { get; set; }
    public int TargetIndex { get; set; } = -1; // 0-based; -1 applies to first/body
    public List<AnimationKeyframe> Keyframes { get; } = new();
}

public sealed class AnimationDef
{
    public string Name { get; set; } = "";
    public float BlendInSeconds { get; set; }
    public float BlendOutSeconds { get; set; }
    public bool PingPong { get; set; }
    public float KeyframeTimeScale { get; set; } = 1f;
    public List<string> OnActions { get; } = new();
    public float OnActionsQueuedUnitPlayAt { get; set; } = -1f;
    public List<AnimationTrackDef> Tracks { get; } = new();

    public float DurationSeconds
    {
        get
        {
            float maxT = 0f;
            foreach (AnimationTrackDef tr in Tracks)
                foreach (AnimationKeyframe kf in tr.Keyframes)
                    if (kf.TimeSeconds > maxT) maxT = kf.TimeSeconds;
            return maxT;
        }
    }

    public static AnimationDef Parse(string name, Dictionary<string, string> d)
    {
        var anim = new AnimationDef
        {
            Name = name,
            BlendInSeconds = RwUnitDef.ParseTimeSeconds(d, "blendIn", 0f),
            BlendOutSeconds = RwUnitDef.ParseTimeSeconds(d, "blendOut", 0f),
            PingPong = RwUnitDef.ParseBool(d, "pingPong", false),
            KeyframeTimeScale = MathF.Max(0.01f, RwUnitDef.ParseFloat(d, "KeyframeTimeScale", 1f)),
            OnActionsQueuedUnitPlayAt = RwUnitDef.ParseFloat(d, "onActionsQueuedUnitPlayAt", -1f)
        };
        if (d.TryGetValue("onActions", out var oa))
        {
            foreach (string act in RwIniDocument.SplitCommaList(oa))
                anim.OnActions.Add(act.Trim().ToLowerInvariant());
        }

        var trackMap = new Dictionary<(AnimationTargetKind, int), AnimationTrackDef>();
        foreach (var kv in d)
        {
            int underscore = kv.Key.IndexOf('_');
            if (underscore <= 0) continue;
            string prefix = kv.Key[..underscore].Trim().ToLowerInvariant();
            string timeRaw = kv.Key[(underscore + 1)..].Trim().ToLowerInvariant();
            if (!TryParseTime(timeRaw, anim.KeyframeTimeScale, out float timeSec)) continue;

            if (!TryParseTarget(prefix, out var kind, out var indices)) continue;
            var values = ParseKeyframeProps(kv.Value, timeSec);
            foreach (int idx in indices)
            {
                var key = (kind, idx);
                if (!trackMap.TryGetValue(key, out var track))
                {
                    track = new AnimationTrackDef { TargetKind = kind, TargetIndex = idx };
                    trackMap[key] = track;
                    anim.Tracks.Add(track);
                }
                track.Keyframes.Add(values);
            }
        }
        foreach (AnimationTrackDef t in anim.Tracks)
            t.Keyframes.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return anim;
    }

    private static bool TryParseTime(string timeRaw, float timeScale, out float seconds)
    {
        seconds = 0f;
        if (string.IsNullOrEmpty(timeRaw)) return false;
        bool isSec = timeRaw.EndsWith('s');
        string num = isSec ? timeRaw[..^1] : timeRaw;
        if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float val)) return false;
        seconds = (isSec ? val : val / 60f) * timeScale;
        return true;
    }

    private static bool TryParseTarget(string prefix, out AnimationTargetKind kind, out List<int> indices)
    {
        indices = new List<int>();
        if (prefix == "body") { kind = AnimationTargetKind.Body; indices.Add(0); return true; }
        if (prefix == "effect") { kind = AnimationTargetKind.Effect; indices.Add(0); return true; }
        string rest;
        if (prefix.StartsWith("leg", StringComparison.Ordinal)) { kind = AnimationTargetKind.Leg; rest = prefix[3..]; }
        else if (prefix.StartsWith("arm", StringComparison.Ordinal)) { kind = AnimationTargetKind.Arm; rest = prefix[3..]; }
        else if (prefix.StartsWith("turret", StringComparison.Ordinal)) { kind = AnimationTargetKind.Turret; rest = prefix[6..]; }
        else { kind = AnimationTargetKind.Body; return false; }

        int dash = rest.IndexOf('-');
        if (dash > 0 &&
            int.TryParse(rest[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a) &&
            int.TryParse(rest[(dash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) &&
            a >= 1 && b >= a && b - a < 32)
        {
            for (int i = a; i <= b; i++) indices.Add(i - 1);
            return true;
        }
        if (int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out int single) && single >= 1)
        {
            indices.Add(single - 1);
            return true;
        }
        if (rest.Length == 0) { indices.Add(0); return true; }
        return false;
    }

    private static AnimationKeyframe ParseKeyframeProps(string raw, float timeSec)
    {
        var kf = new AnimationKeyframe { TimeSeconds = timeSec };
        string inner = raw.Trim();
        if (inner.StartsWith('{') && inner.EndsWith('}')) inner = inner[1..^1];
        foreach (string part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            string k = part[..colon].Trim().ToLowerInvariant();
            string v = part[(colon + 1)..].Trim();
            float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float fv);
            switch (k)
            {
                case "x": kf.X = fv; break;
                case "y": kf.Y = fv; break;
                case "dir": kf.Dir = fv; break;
                case "height": kf.Height = fv; break;
                case "alpha": kf.Alpha = fv; break;
                case "scale": kf.Scale = fv; break;
                case "frame": kf.Frame = fv; break;
                case "name": kf.EffectName = v; break;
            }
        }
        return kf;
    }
}
