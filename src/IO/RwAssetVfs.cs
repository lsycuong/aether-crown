using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AetherCrown.IO;

/// <summary>
/// Unified Virtual File System seamlessly reading from either encrypted `game_data.acpack`
/// (Steam/offline shipped build) or loose `game_data/` folder (development).
/// All paths inside VFS are normalized relative to `game_data/` (e.g. `assets/units/...`).
/// </summary>
public sealed class RwAssetVfs : IDisposable
{
    private readonly string? _looseRoot;
    private readonly AcPackReader? _packReader;
    private Dictionary<string, string>? _looseRelativeIndex;

    public bool IsEncryptedPack => _packReader != null;
    public string SourceDescription => _packReader != null ? $"EncryptedPack ({_packReader.FileCount} files)" : $"LooseDir ({_looseRoot})";
    public string? LooseRoot => _looseRoot;

    private RwAssetVfs(string? looseRoot, AcPackReader? packReader)
    {
        _looseRoot = looseRoot;
        _packReader = packReader;
        if (_looseRoot != null)
        {
            BuildLooseIndex();
        }
    }

    public static RwAssetVfs OpenFromDirectory(string gameDataRoot)
    {
        string full = Path.GetFullPath(gameDataRoot);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"game_data directory not found: {full}");
        return new RwAssetVfs(full, null);
    }

    public static RwAssetVfs OpenFromPack(string packPath, byte[]? masterSecret = null)
    {
        return new RwAssetVfs(null, AcPackReader.Open(packPath, masterSecret));
    }

    /// <summary>
    /// Auto-detects best asset store: prefers `game_data.acpack` next to exe/project in shipped builds,
    /// falling back to `game_data/` directory in dev.
    /// </summary>
    public static RwAssetVfs AutoDetect(params string[] candidateRoots)
    {
        foreach (string root in candidateRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string pack = Path.Combine(root, "game_data.acpack");
            if (File.Exists(pack))
                return OpenFromPack(pack);

            string dir = Path.Combine(root, "game_data");
            if (Directory.Exists(dir))
                return OpenFromDirectory(dir);
        }

        throw new DirectoryNotFoundException("Could not locate game_data.acpack or game_data directory.");
    }

    private void BuildLooseIndex()
    {
        _looseRelativeIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string full in Directory.EnumerateFiles(_looseRoot!, "*", SearchOption.AllDirectories))
        {
            string rel = NormalizeVfsPath(Path.GetRelativePath(_looseRoot!, full));
            _looseRelativeIndex[rel] = full;
        }
    }

    public string NormalizeAndResolveRelative(string inputPath)
    {
        string p = inputPath.Replace('\\', '/').Trim();

        // Allow callers to pass either an absolute path inside _looseRoot OR a VFS-relative path
        if (_looseRoot != null && Path.IsPathRooted(inputPath))
        {
            string full = Path.GetFullPath(inputPath);
            if (full.StartsWith(_looseRoot, StringComparison.OrdinalIgnoreCase))
                p = Path.GetRelativePath(_looseRoot, full).Replace('\\', '/');
        }

        return CollapseDotSegments(p);
    }

    public bool Exists(string vfsPath)
    {
        string norm = NormalizeAndResolveRelative(vfsPath);
        if (_packReader != null)
            return _packReader.FileExists(norm);
        return _looseRelativeIndex != null && _looseRelativeIndex.ContainsKey(norm);
    }

    public byte[] ReadAllBytes(string vfsPath)
    {
        string norm = NormalizeAndResolveRelative(vfsPath);
        if (_packReader != null)
            return _packReader.ReadAllBytes(norm);

        if (_looseRelativeIndex != null && _looseRelativeIndex.TryGetValue(norm, out string? full))
            return File.ReadAllBytes(full);

        throw new FileNotFoundException($"Asset not found in VFS: {norm}", norm);
    }

    public string ReadAllText(string vfsPath)
    {
        string norm = NormalizeAndResolveRelative(vfsPath);
        if (_packReader != null)
            return _packReader.ReadAllText(norm);

        if (_looseRelativeIndex != null && _looseRelativeIndex.TryGetValue(norm, out string? full))
            return File.ReadAllText(full);

        throw new FileNotFoundException($"Asset not found in VFS: {norm}", norm);
    }

    public Stream OpenRead(string vfsPath)
        => new MemoryStream(ReadAllBytes(vfsPath), writable: false);

    public IEnumerable<string> EnumerateFiles(string prefix = "", string? extension = null)
    {
        string normPrefix = CollapseDotSegments(prefix.Replace('\\', '/').Trim('/'));
        string dirPrefix = string.IsNullOrEmpty(normPrefix) ? "" : normPrefix + "/";
        IEnumerable<string> baseFiles = _packReader != null
            ? _packReader.EnumerateFiles(normPrefix, extension)
            : _looseRelativeIndex!.Keys
                .Where(k =>
                    (string.IsNullOrEmpty(dirPrefix) || k.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase)) &&
                    (string.IsNullOrEmpty(extension) || k.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));

        return baseFiles.OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
    }

    public string? FindFirstByFileName(string searchPrefix, string fileName)
    {
        string normPrefix = CollapseDotSegments(searchPrefix.Replace('\\', '/').Trim('/'));
        string dirPrefix = string.IsNullOrEmpty(normPrefix) ? "" : normPrefix + "/";

        IEnumerable<string> pool = _packReader != null
            ? _packReader.EnumerateFiles(normPrefix)
            : _looseRelativeIndex!.Keys.Where(k => string.IsNullOrEmpty(dirPrefix) || k.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase));

        foreach (string candidate in pool)
        {
            int slash = candidate.LastIndexOf('/');
            ReadOnlySpan<char> name = slash >= 0 ? candidate.AsSpan(slash + 1) : candidate.AsSpan();
            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return null;
    }

    public static string Combine(params string[] parts)
    {
        return CollapseDotSegments(string.Join('/', parts.Where(p => !string.IsNullOrEmpty(p))).Replace('\\', '/'));
    }

    public static string GetDirectory(string vfsPath)
    {
        string norm = NormalizeVfsPath(vfsPath);
        int idx = norm.LastIndexOf('/');
        return idx > 0 ? norm[..idx] : "";
    }

    public static string NormalizeVfsPath(string p) => p.Replace('\\', '/').Trim().TrimStart('/');

    public static string CollapseDotSegments(string path)
    {
        string clean = NormalizeVfsPath(path);
        var parts = clean.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>(parts.Length);
        foreach (string part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                stack.Add(part);
            }
        }
        return string.Join('/', stack);
    }

    public void Dispose()
    {
        _packReader?.Dispose();
    }
}
