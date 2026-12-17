using System;
using System.IO;

namespace AetherCrown.IO;

/// <summary>
/// 1:1 port of AetherCrown simulation architecture:
/// Steamworks offline/standalone fallback wrapper. Never crashes when Steamworks is absent.
/// </summary>
public sealed class RwSteamPlatform
{
    public static RwSteamPlatform Instance { get; } = new();

    public bool IsSteamConnected => false;
    public bool IsDisabled => !IsSteamConnected;
    public string? DetectedSteamAppId { get; private set; }
    public string StatusMessage { get; private set; } = "SteamEngine - blank init (Offline standalone)";

    public void Initialize(string? probeDir = null)
    {
        DetectedSteamAppId = null;
        string[] candidates =
        {
            !string.IsNullOrWhiteSpace(probeDir) ? Path.Combine(probeDir, "steam_appid.txt") : "",
            Path.Combine(AppContext.BaseDirectory, "steam_appid.txt"),
            Path.Combine(Environment.CurrentDirectory, "steam_appid.txt")
        };

        foreach (string p in candidates)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
            try
            {
                string txt = File.ReadAllText(p).Trim();
                if (!string.IsNullOrEmpty(txt))
                {
                    DetectedSteamAppId = txt;
                    break;
                }
            }
            catch { }
        }

        StatusMessage = DetectedSteamAppId != null
            ? $"Steamworks offline fallback active (steam_appid={DetectedSteamAppId}, Steamworks=null)"
            : "Steamworks offline fallback active (standalone)";
        RwGameLog.Info(StatusMessage);
    }

    public string? GetSteamDisplayName() => null;

    public string GetPlayerNameFallback(string? configuredName)
    {
        if (!string.IsNullOrWhiteSpace(configuredName)) return configuredName.Trim();
        string? sysName = Environment.UserName;
        return string.IsNullOrWhiteSpace(sysName) ? "Commander" : sysName;
    }

    public string AlertNotEnabled()
    {
        const string msg = "steam API not connected";
        RwGameLog.Info($"Steam: alertNotEnabled ({msg})");
        return msg;
    }
}
