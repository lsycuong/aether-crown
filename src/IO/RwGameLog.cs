using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AetherCrown.IO;

/// <summary>
/// Thread-safe in-memory game log ring buffer backing `debugGameLog.rml` (`writeGameLog` / `exportGameLog`).
/// </summary>
public static class RwGameLog
{
    public const int MaxEntries = 3000;
    private static readonly object Sync = new();
    private static readonly LinkedList<string> Entries = new();

    public static void Info(string message) => Append("INFO", message);
    public static void Warn(string message) => Append("WARN", message);
    public static void Error(string message) => Append("ERROR", message);

    public static void Append(string level, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string line = $"[{DateTime.Now:HH:mm:ss}] [{level}] {message}";
        lock (Sync)
        {
            Entries.AddLast(line);
            while (Entries.Count > MaxEntries)
                Entries.RemoveFirst();
        }
    }

    public static string[] Snapshot()
    {
        lock (Sync)
        {
            var arr = new string[Entries.Count];
            Entries.CopyTo(arr, 0);
            return arr;
        }
    }

    public static string BuildFormattedLog(string? extraRuntimeStats = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(extraRuntimeStats))
        {
            sb.AppendLine(extraRuntimeStats.TrimEnd());
            sb.AppendLine("----------------------------------------");
        }
        foreach (string line in Snapshot())
            sb.AppendLine(line);
        return sb.ToString();
    }

    public static string ExportToUserLog(string? extraRuntimeStats = null)
    {
        AcUserPaths.EnsureDirectories();
        string path = Path.Combine(AcUserPaths.RootDir, "game_log.txt");
        File.WriteAllText(path, BuildFormattedLog(extraRuntimeStats));
        return path;
    }
}
