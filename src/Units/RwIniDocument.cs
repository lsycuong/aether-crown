using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AetherCrown.IO;

namespace AetherCrown.Units;

/// <summary>
/// Full Aether Crown .ini / .template parser supporting:
/// - # and // comments without corrupting #RRGGBB / #AARRGGBB hex colors
/// - """...""" multiline values
/// - @define / @global macros and ${...} template expressions (arithmetic + core/section refs)
/// - [core] copyFrom recursive file inheritance (ROOT: / relative paths)
/// - Section-level copyFrom (same prefix e.g. turret_arc2 -> turret_arc1) and @copyFromSection
/// - @copyFrom_skipThisSection suppression
/// </summary>
public sealed partial class RwIniDocument
{
    public string VfsPath { get; }
    public string ModRootPrefix { get; }
    public Dictionary<string, Dictionary<string, string>> Sections { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Defines { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> InheritedFiles { get; } = new();

    private RwIniDocument(string vfsPath, string modRootPrefix)
    {
        VfsPath = vfsPath;
        ModRootPrefix = modRootPrefix;
    }

    public static RwIniDocument Load(RwAssetVfs vfs, string vfsPath, string modRootPrefix, HashSet<string>? visitedStack = null)
    {
        string normPath = vfs.NormalizeAndResolveRelative(vfsPath);
        visitedStack ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!visitedStack.Add(normPath))
        {
            return new RwIniDocument(normPath, modRootPrefix);
        }

        string text = vfs.ReadAllText(normPath);
        var rawDoc = ParseRaw(normPath, modRootPrefix, text);

        // Resolve [core] copyFrom inheritance chain first
        var merged = new RwIniDocument(normPath, modRootPrefix);
        if (rawDoc.TryGetValue("core", "copyFrom", out string? copyFromList) && !string.IsNullOrWhiteSpace(copyFromList))
        {
            string curDir = RwAssetVfs.GetDirectory(normPath);
            foreach (string entry in SplitCommaList(copyFromList))
            {
                if (IsSentinelNone(entry)) continue;
                string? targetPath = ResolveIniReference(vfs, entry, curDir, modRootPrefix);
                if (targetPath == null)
                {
                    throw new FileNotFoundException($"copyFrom target '{entry}' not found (referenced from '{normPath}')");
                }

                RwIniDocument parent = Load(vfs, targetPath, modRootPrefix, new HashSet<string>(visitedStack, StringComparer.OrdinalIgnoreCase));
                merged.InheritedFiles.AddRange(parent.InheritedFiles);
                merged.InheritedFiles.Add(targetPath);

                foreach (var def in parent.Defines)
                    merged.Defines[def.Key] = def.Value;

                foreach (var sec in parent.Sections)
                {
                    // Skip copying parent section if child explicitly marks @copyFrom_skipThisSection: true
                    if (rawDoc.Sections.TryGetValue(sec.Key, out var childSec) &&
                        childSec.TryGetValue("@copyFrom_skipThisSection", out string? skipVal) &&
                        IsTrue(skipVal))
                    {
                        continue;
                    }

                    var targetSec = merged.GetOrAddSection(sec.Key);
                    foreach (var kv in sec.Value)
                        targetSec[kv.Key] = kv.Value;
                }
            }
        }

        // Overlay raw defines and sections onto merged document
        foreach (var def in rawDoc.Defines)
            merged.Defines[def.Key] = def.Value;

        foreach (var sec in rawDoc.Sections)
        {
            var targetSec = merged.GetOrAddSection(sec.Key);
            foreach (var kv in sec.Value)
            {
                if (kv.Key.Equals("@copyFrom_skipThisSection", StringComparison.OrdinalIgnoreCase))
                    continue;
                targetSec[kv.Key] = kv.Value;
            }
        }

        // Resolve intra-file section inheritance (@copyFromSection and section `copyFrom:`)
        ResolveIntraSectionCopies(merged);

        // Evaluate ${...} expressions across all sections
        EvaluateTemplates(merged);

        return merged;
    }

    public static RwIniDocument ParseRaw(string vfsPath, string modRootPrefix, string text)
    {
        var doc = new RwIniDocument(vfsPath, modRootPrefix);
        string currentSection = "";
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();
            if (string.IsNullOrWhiteSpace(trimmed))
                continue;

            if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';'))
                continue;

            // Section header [section_name]
            if (trimmed.StartsWith('['))
            {
                int closeIdx = trimmed.IndexOf(']');
                if (closeIdx > 1)
                {
                    currentSection = trimmed[1..closeIdx].Trim();
                    doc.GetOrAddSection(currentSection);
                    continue;
                }
            }

            // Macro line outside/inside sections: @define foo: bar / @global foo: bar / @copyFromSection: ...
            if (trimmed.StartsWith("@define ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("@global ", StringComparison.OrdinalIgnoreCase))
            {
                bool isGlobal = trimmed.StartsWith("@global ", StringComparison.OrdinalIgnoreCase);
                int colonIdx = trimmed.IndexOf(':');
                int spaceIdx = trimmed.IndexOf(' ');
                if (colonIdx > spaceIdx && spaceIdx > 0)
                {
                    string varName = trimmed[(spaceIdx + 1)..colonIdx].Trim();
                    string varVal = StripInlineComment(trimmed[(colonIdx + 1)..]).Trim();
                    if (!isGlobal && !string.IsNullOrEmpty(currentSection))
                        doc.GetOrAddSection(currentSection)["@define:" + varName] = varVal;
                    doc.Defines[varName] = varVal;
                }
                continue;
            }

            int sepIdx = trimmed.IndexOf(':');
            if (sepIdx < 0)
                sepIdx = trimmed.IndexOf('=');
            if (sepIdx <= 0)
                continue;

            string key = trimmed[..sepIdx].Trim();
            string rawVal = trimmed[(sepIdx + 1)..].TrimStart();

            // Multiline """...""" handling
            if (rawVal.StartsWith("\"\"\"", StringComparison.Ordinal))
            {
                var sb = new StringBuilder();
                string afterStart = rawVal[3..];
                int inlineEnd = afterStart.IndexOf("\"\"\"", StringComparison.Ordinal);
                if (inlineEnd >= 0)
                {
                    rawVal = afterStart[..inlineEnd];
                }
                else
                {
                    sb.Append(afterStart);
                    while (++i < lines.Length)
                    {
                        string nextLine = lines[i];
                        int endIdx = nextLine.IndexOf("\"\"\"", StringComparison.Ordinal);
                        if (endIdx >= 0)
                        {
                            if (sb.Length > 0) sb.Append('\n');
                            sb.Append(nextLine[..endIdx]);
                            break;
                        }
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append(nextLine);
                    }
                    rawVal = sb.ToString();
                }
            }
            else
            {
                rawVal = StripInlineComment(rawVal).Trim();
            }

            if (string.IsNullOrEmpty(currentSection))
                currentSection = "core";

            var secDict = doc.GetOrAddSection(currentSection);
            secDict[key] = rawVal;
        }

        return doc;
    }

    public static string? ResolveIniReference(RwAssetVfs vfs, string rawRef, string currentDir, string modRootPrefix)
    {
        string clean = rawRef.Trim().Replace('\\', '/');
        if (clean.StartsWith("ROOT:", StringComparison.OrdinalIgnoreCase))
        {
            string tail = clean[5..].TrimStart('/');
            string[] rootCandidates =
            {
                RwAssetVfs.Combine(modRootPrefix, tail),
                RwAssetVfs.Combine("assets/aether_crown/units", tail)
            };
            foreach (string c in rootCandidates)
                if (vfs.Exists(c)) return c;
            return null;
        }

        string relCandidate = RwAssetVfs.Combine(currentDir, clean);
        if (vfs.Exists(relCandidate)) return relCandidate;

        string rootFallback = RwAssetVfs.Combine(modRootPrefix, clean);
        if (vfs.Exists(rootFallback)) return rootFallback;

        string coreFallback = RwAssetVfs.Combine("assets/aether_crown/units", clean);
        if (vfs.Exists(coreFallback)) return coreFallback;

        return null;
    }

    private Dictionary<string, string> GetOrAddSection(string name)
    {
        if (!Sections.TryGetValue(name, out var d))
        {
            d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Sections[name] = d;
        }
        return d;
    }

    public bool TryGetValue(string section, string key, out string? value)
    {
        value = null;
        return Sections.TryGetValue(section, out var sec) && sec.TryGetValue(key, out value);
    }

    public static string[] SplitCommaList(string raw)
        => raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool IsSentinelNone(string? s)
        => string.IsNullOrWhiteSpace(s)
           || s.Equals("NONE", StringComparison.OrdinalIgnoreCase)
           || s.Equals("AUTO", StringComparison.OrdinalIgnoreCase)
           || s.Equals("NULL", StringComparison.OrdinalIgnoreCase);

    public static bool IsTrue(string? s)
        => string.Equals(s?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static string GetSectionPrefix(string sectionName)
    {
        int idx = sectionName.IndexOf('_');
        return idx > 0 ? sectionName[..idx] : "";
    }

    private static string StripInlineComment(string val)
    {
        for (int i = 0; i < val.Length; i++)
        {
            if (val[i] == '#' && i > 0 && char.IsWhiteSpace(val[i - 1]))
            {
                // Preserve #RRGGBB / #AARRGGBB hex colors
                int hexLen = 0;
                int j = i + 1;
                while (j < val.Length && IsHexDigit(val[j]))
                {
                    hexLen++;
                    j++;
                }
                if ((hexLen == 6 || hexLen == 8) && (j == val.Length || char.IsWhiteSpace(val[j]) || val[j] == ','))
                {
                    i = j - 1;
                    continue;
                }
                return val[..i];
            }
        }
        return val;
    }

    private static bool IsHexDigit(char c)
        => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
}
