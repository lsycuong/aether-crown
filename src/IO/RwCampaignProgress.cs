using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AetherCrown.IO;

public sealed class CampaignProgressData
{
    public List<string> CompletedMaps { get; set; } = new();
    public List<string> UnlockedMaps { get; set; } = new();
    public Dictionary<string, int> BestTimeSeconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string LastCompletedMap { get; set; } = "";
}

/// <summary>
/// Persists campaign mission completion &amp; unlocked progression to
/// <see cref="AcUserPaths.CampaignProgressPath"/> (`campaign_progress.json`).
/// </summary>
public static class RwCampaignProgress
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static string NormalizeMapKey(string? mapVfsPath)
        => string.IsNullOrWhiteSpace(mapVfsPath) ? "" : mapVfsPath.Trim().Replace('\\', '/');

    public static CampaignProgressData Load()
    {
        string path = AcUserPaths.CampaignProgressPath;
        if (!File.Exists(path)) return new CampaignProgressData();
        try
        {
            string json = File.ReadAllText(path);
            CampaignProgressData? data = JsonSerializer.Deserialize<CampaignProgressData>(json);
            if (data == null) return new CampaignProgressData();
            data.CompletedMaps ??= new List<string>();
            data.UnlockedMaps ??= new List<string>();
            data.BestTimeSeconds = data.BestTimeSeconds != null
                ? new Dictionary<string, int>(data.BestTimeSeconds, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            data.LastCompletedMap ??= "";
            return data;
        }
        catch
        {
            return new CampaignProgressData();
        }
    }

    public static void Save(CampaignProgressData data)
    {
        try
        {
            AcUserPaths.EnsureDirectories();
            File.WriteAllText(AcUserPaths.CampaignProgressPath, JsonSerializer.Serialize(data, JsonOpts));
        }
        catch { }
    }

    public static string? ResolveNextCampaignMission(string? currentMapVfsPath, IEnumerable<string> normalMaps)
    {
        string normCur = NormalizeMapKey(currentMapVfsPath);
        if (string.IsNullOrEmpty(normCur) ||
            !normCur.Contains("assets/maps/normal/", StringComparison.OrdinalIgnoreCase))
            return null;

        List<string> ordered = normalMaps
            .Select(NormalizeMapKey)
            .Where(p => !string.IsNullOrEmpty(p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (int i = 0; i + 1 < ordered.Count; i++)
        {
            if (string.Equals(ordered[i], normCur, StringComparison.OrdinalIgnoreCase))
                return ordered[i + 1];
        }
        return null;
    }

    public static bool IsCompleted(CampaignProgressData data, string mapVfsPath)
    {
        string key = NormalizeMapKey(mapVfsPath);
        for (int i = 0; i < data.CompletedMaps.Count; i++)
        {
            if (string.Equals(NormalizeMapKey(data.CompletedMaps[i]), key, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static bool IsUnlocked(CampaignProgressData data, string mapVfsPath, IReadOnlyList<string> orderedNormalMaps)
    {
        string key = NormalizeMapKey(mapVfsPath);
        if (orderedNormalMaps.Count > 0 &&
            string.Equals(NormalizeMapKey(orderedNormalMaps[0]), key, StringComparison.OrdinalIgnoreCase))
            return true;

        for (int i = 0; i < data.UnlockedMaps.Count; i++)
        {
            if (string.Equals(NormalizeMapKey(data.UnlockedMaps[i]), key, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        for (int i = 1; i < orderedNormalMaps.Count; i++)
        {
            if (string.Equals(NormalizeMapKey(orderedNormalMaps[i]), key, StringComparison.OrdinalIgnoreCase) &&
                IsCompleted(data, orderedNormalMaps[i - 1]))
                return true;
        }
        return IsCompleted(data, key);
    }

    public static CampaignProgressData RecordVictory(string mapVfsPath, int durationSeconds, string? nextMissionPath = null)
    {
        CampaignProgressData data = Load();
        string key = NormalizeMapKey(mapVfsPath);
        if (!string.IsNullOrEmpty(key))
        {
            if (!IsCompleted(data, key))
                data.CompletedMaps.Add(key);
            if (!data.UnlockedMaps.Any(u => string.Equals(NormalizeMapKey(u), key, StringComparison.OrdinalIgnoreCase)))
                data.UnlockedMaps.Add(key);

            if (durationSeconds >= 0 &&
                (!data.BestTimeSeconds.TryGetValue(key, out int prev) || durationSeconds < prev))
                data.BestTimeSeconds[key] = durationSeconds;

            data.LastCompletedMap = key;
        }

        string nextKey = NormalizeMapKey(nextMissionPath);
        if (!string.IsNullOrEmpty(nextKey) &&
            !data.UnlockedMaps.Any(u => string.Equals(NormalizeMapKey(u), nextKey, StringComparison.OrdinalIgnoreCase)))
        {
            data.UnlockedMaps.Add(nextKey);
        }

        Save(data);
        return data;
    }
}
