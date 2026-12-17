using System;
using System.IO;

namespace AetherCrown.IO;

/// <summary>
/// Writable user-data directory resolver cleanly separated from read-only <see cref="RwAssetVfs"/>
/// (<c>game_data.acpack</c> / <c>game_data/</c>).
/// Supports:
/// 1) Portable mode when <c>portable.txt</c> or <c>.portable</c> exists next to the executable;
/// 2) Explicit Godot <c>OS.GetUserDataDir()</c> (or custom test root) via <see cref="Configure"/>;
/// 3) OS-standard user application data directory fallback for pure-C# / headless callers.
/// </summary>
public static class AcUserPaths
{
    public const string AppFolderName = "AetherCrown";
    public const string PackArchiveFile = "game_data.acpack";
    public const string ModExtension = ".acmod";
    public const string PortableMarkerFile = "portable.txt";
    public const string PortableDotMarkerFile = ".portable";

    private static readonly object Sync = new();
    private static string? _rootDir;
    private static bool _isPortable;

    public static string RootDir
    {
        get
        {
            if (_rootDir == null)
            {
                lock (Sync)
                {
                    if (_rootDir == null)
                        ConfigureInternal(explicitUserDataRoot: null, executableDir: AppContext.BaseDirectory);
                }
            }
            return _rootDir!;
        }
    }

    public static bool IsPortable
    {
        get
        {
            _ = RootDir;
            return _isPortable;
        }
    }

    public static string SettingsIniPath => Path.Combine(RootDir, "aether_settings.ini");
    public static string SavesDir => Path.Combine(RootDir, "saves");
    public static string ReplaysDir => Path.Combine(RootDir, "replays");
    public static string ModsDir => Path.Combine(RootDir, "mods");
    public static string CampaignProgressPath => Path.Combine(RootDir, "campaign_progress.json");
    public static string LeaderboardPath => Path.Combine(RootDir, "scores.json");

    /// <summary>
    /// Configures the active user-data root. If a portable marker file exists in
    /// <paramref name="executableDir"/>, portable mode takes precedence so the release bundle
    /// stays self-contained beside the executable.
    /// </summary>
    public static void Configure(string? explicitUserDataRoot = null, string? executableDir = null)
    {
        lock (Sync)
        {
            ConfigureInternal(explicitUserDataRoot, executableDir);
        }
    }

    /// <summary>
    /// Forces an explicit root directory (ignoring portable markers), intended for tests or CLI overrides.
    /// </summary>
    public static void SetOverrideRoot(string rootDir, bool isPortable = false)
    {
        if (string.IsNullOrWhiteSpace(rootDir))
            throw new ArgumentException("Override root path cannot be empty.", nameof(rootDir));

        lock (Sync)
        {
            _rootDir = Path.GetFullPath(rootDir);
            _isPortable = isPortable;
        }
    }

    public static void ResetToDefault()
    {
        lock (Sync)
        {
            _rootDir = null;
            _isPortable = false;
        }
    }

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(SavesDir);
        Directory.CreateDirectory(ReplaysDir);
        Directory.CreateDirectory(ModsDir);
    }

    public static string GetSaveFilePath(string fileName)
    {
        Directory.CreateDirectory(SavesDir);
        return Path.Combine(SavesDir, fileName);
    }

    public static string GetReplayFilePath(string fileName)
    {
        Directory.CreateDirectory(ReplaysDir);
        return Path.Combine(ReplaysDir, fileName);
    }

    public static bool HasPackArchive(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        return File.Exists(Path.Combine(directory, PackArchiveFile));
    }

    public static bool HasPortableMarker(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        return File.Exists(Path.Combine(directory, PortableMarkerFile)) ||
               File.Exists(Path.Combine(directory, PortableDotMarkerFile));
    }

    private static bool IsDirectoryWritable(string directory)
    {
        try
        {
            string probe = Path.Combine(directory, $".ac_write_probe_{Environment.ProcessId}_{Guid.NewGuid():N}");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ConfigureInternal(string? explicitUserDataRoot, string? executableDir)
    {
        string? exeDir = !string.IsNullOrWhiteSpace(executableDir)
            ? Path.GetFullPath(executableDir)
            : (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory) ? Path.GetFullPath(AppContext.BaseDirectory) : null);

        // Standalone / packaged distribution next to game_data.acpack: store saves/, replays/ directly at game root
        // regardless of folder rename or zip extraction location (falls back to AppData if directory is read-only).
        if (exeDir != null && HasPackArchive(exeDir) && IsDirectoryWritable(exeDir))
        {
            _rootDir = exeDir;
            _isPortable = true;
            return;
        }

        if (HasPortableMarker(exeDir))
        {
            _rootDir = Path.Combine(exeDir!, "user_data");
            _isPortable = true;
            return;
        }

        if (!string.IsNullOrWhiteSpace(explicitUserDataRoot))
        {
            _rootDir = Path.GetFullPath(explicitUserDataRoot);
            _isPortable = false;
            return;
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            appData = Environment.CurrentDirectory;

        _rootDir = Path.GetFullPath(Path.Combine(appData, AppFolderName));
        _isPortable = false;
    }
}
