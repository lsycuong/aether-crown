using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using AetherCrown.IO;

namespace AetherCrown.UI;

public sealed record LeaderboardScoreEntry(
    string MapName,
    string Outcome,
    int DurationSeconds,
    int UnitsCreated,
    int UnitsKilled,
    int BuildingsBuilt,
    int Difficulty,
    string TimestampUtc);

/// <summary>
/// Persists local match outcomes &amp; high-score history to `AcUserPaths.LeaderboardPath` (`scores.json`).
/// </summary>
public static class RwLeaderboardStore
{
    public const int MaxEntries = 100;

    public static List<LeaderboardScoreEntry> Load()
    {
        string path = AcUserPaths.LeaderboardPath;
        if (!File.Exists(path)) return new List<LeaderboardScoreEntry>();
        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<LeaderboardScoreEntry>>(json) ?? new List<LeaderboardScoreEntry>();
        }
        catch
        {
            return new List<LeaderboardScoreEntry>();
        }
    }

    public static void Record(LeaderboardScoreEntry entry)
    {
        try
        {
            AcUserPaths.EnsureDirectories();
            List<LeaderboardScoreEntry> list = Load();
            list.Insert(0, entry);
            if (list.Count > MaxEntries)
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            string json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(AcUserPaths.LeaderboardPath, json);
        }
        catch { }
    }
}
