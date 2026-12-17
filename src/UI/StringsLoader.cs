using System;
using System.Collections.Generic;
using System.Text.Json;
using AetherCrown.IO;

namespace AetherCrown.UI;

/// <summary>
/// Pure C# localization loader for AETHER CROWN reading `assets/localization/ac_&lt;locale&gt;.json`
/// cleanly from VFS (supports encrypted .acpack &amp; loose dev files).
/// </summary>
public sealed class StringsLoader
{
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

    public string ActiveLocaleCode { get; private set; } = "en";
    public int KeyCount => _strings.Count;

    public static readonly (string Code, string Label)[] SupportedLocales =
    {
        ("en", "English"),
        ("vi", "Tiếng Việt"),
        ("ru", "Русский"),
        ("zh_cn", "简体中文"),
        ("zh", "繁體中文"),
        ("ja", "日本語"),
        ("de", "Deutsch"),
        ("fr", "Français"),
        ("es", "Español"),
        ("pt", "Português"),
        ("pl", "Polski"),
        ("tr", "Türkçe"),
        ("uk", "Українська"),
        ("it", "Italiano"),
        ("nl", "Nederlands")
    };

    public void Load(RwAssetVfs vfs, string localeCode = "en")
    {
        _strings.Clear();
        ActiveLocaleCode = string.IsNullOrWhiteSpace(localeCode) ? "en" : localeCode.Trim().ToLowerInvariant();

        if (vfs.Exists("assets/localization/ac_en.json"))
            ParseJsonInto(vfs.ReadAllText("assets/localization/ac_en.json"), _strings);

        if (ActiveLocaleCode != "en")
        {
            string locFile = $"assets/localization/ac_{ActiveLocaleCode}.json";
            if (vfs.Exists(locFile))
                ParseJsonInto(vfs.ReadAllText(locFile), _strings);
        }
    }

    public string T(string key, string fallback = "")
        => _strings.TryGetValue(key, out string? v) && !string.IsNullOrEmpty(v) ? v : (string.IsNullOrEmpty(fallback) ? key : fallback);

    public string Tf(string key, string fallback, params object[] args)
    {
        string fmt = T(key, fallback);
        try { return args.Length > 0 ? string.Format(fmt, args) : fmt; }
        catch { return fmt; }
    }

    private static void ParseJsonInto(string json, Dictionary<string, string> dict)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (parsed == null) return;
            foreach (var kv in parsed)
                dict[kv.Key] = kv.Value;
        }
        catch { }
    }
}
