using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AetherCrown.IO;

namespace AetherCrown.RealmData;

/// <summary>
/// Pure-C# VFS bridge for realm assets under <c>assets/realm_pack/</c>.
/// Works identically over loose <c>game_data/</c> folders and encrypted <c>game_data.acpack</c>.
/// </summary>
public sealed class RealmVfsBridge
{
    public const string RootPrefix = "assets/realm_pack";
    public const string CharacterPrefix = "assets/realm_pack/characters";
    public const string WorldPrefix = "assets/realm_pack/world";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RwAssetVfs _vfs;

    public RwAssetVfs Vfs => _vfs;

    public RealmVfsBridge(RwAssetVfs vfs)
    {
        _vfs = vfs ?? throw new ArgumentNullException(nameof(vfs));
    }

    public static string ResolveRootPath(string relativePath)
        => RwAssetVfs.Combine(RootPrefix, NormalizeRelative(relativePath));

    public static string ResolveCharacterPath(string relativePath)
    {
        string norm = NormalizeRelative(relativePath);
        if (norm.StartsWith(CharacterPrefix + "/", StringComparison.OrdinalIgnoreCase))
            return norm;
        if (norm.StartsWith("characters/", StringComparison.OrdinalIgnoreCase))
            return RwAssetVfs.Combine(RootPrefix, norm);
        return RwAssetVfs.Combine(CharacterPrefix, norm);
    }

    public static string ResolveWorldPath(string relativePath)
    {
        string norm = NormalizeRelative(relativePath);
        if (norm.StartsWith(WorldPrefix + "/", StringComparison.OrdinalIgnoreCase))
            return norm;
        if (norm.StartsWith("world/", StringComparison.OrdinalIgnoreCase))
            return RwAssetVfs.Combine(RootPrefix, norm);
        return RwAssetVfs.Combine(WorldPrefix, norm);
    }

    public bool ExistsRoot(string relativePath) => _vfs.Exists(ResolveRootPath(relativePath));
    public bool ExistsCharacter(string relativePath) => _vfs.Exists(ResolveCharacterPath(relativePath));
    public bool ExistsWorld(string relativePath) => _vfs.Exists(ResolveWorldPath(relativePath));

    public string ReadRootText(string relativePath) => _vfs.ReadAllText(ResolveRootPath(relativePath));
    public string ReadCharacterText(string relativePath) => _vfs.ReadAllText(ResolveCharacterPath(relativePath));
    public string ReadWorldText(string relativePath) => _vfs.ReadAllText(ResolveWorldPath(relativePath));

    public byte[] ReadRootBytes(string relativePath) => _vfs.ReadAllBytes(ResolveRootPath(relativePath));
    public byte[] ReadCharacterBytes(string relativePath) => _vfs.ReadAllBytes(ResolveCharacterPath(relativePath));
    public byte[] ReadWorldBytes(string relativePath) => _vfs.ReadAllBytes(ResolveWorldPath(relativePath));

    public Task<string> ReadRootTextAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadRootText(relativePath), ct);

    public Task<string> ReadCharacterTextAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadCharacterText(relativePath), ct);

    public Task<string> ReadWorldTextAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadWorldText(relativePath), ct);

    public Task<byte[]> ReadRootBytesAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadRootBytes(relativePath), ct);

    public Task<byte[]> ReadCharacterBytesAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadCharacterBytes(relativePath), ct);

    public Task<byte[]> ReadWorldBytesAsync(string relativePath, CancellationToken ct = default)
        => Task.Run(() => ReadWorldBytes(relativePath), ct);

    public T ReadRootJson<T>(string relativePath)
        => Deserialize<T>(ReadRootText(relativePath), ResolveRootPath(relativePath));

    public T ReadCharacterJson<T>(string relativePath)
        => Deserialize<T>(ReadCharacterText(relativePath), ResolveCharacterPath(relativePath));

    public T ReadWorldJson<T>(string relativePath)
        => Deserialize<T>(ReadWorldText(relativePath), ResolveWorldPath(relativePath));

    public async Task<T> ReadCharacterJsonAsync<T>(string relativePath, CancellationToken ct = default)
    {
        string text = await ReadCharacterTextAsync(relativePath, ct).ConfigureAwait(false);
        return Deserialize<T>(text, ResolveCharacterPath(relativePath));
    }

    public async Task<T> ReadWorldJsonAsync<T>(string relativePath, CancellationToken ct = default)
    {
        string text = await ReadWorldTextAsync(relativePath, ct).ConfigureAwait(false);
        return Deserialize<T>(text, ResolveWorldPath(relativePath));
    }

    public IEnumerable<string> EnumerateAllFiles(string? extension = null)
        => _vfs.EnumerateFiles(RootPrefix, extension);

    public IEnumerable<string> EnumerateCharacterFiles(string subPrefix = "", string? extension = null)
    {
        string fullPrefix = string.IsNullOrEmpty(subPrefix)
            ? CharacterPrefix
            : RwAssetVfs.Combine(CharacterPrefix, NormalizeRelative(subPrefix));
        return _vfs.EnumerateFiles(fullPrefix, extension);
    }

    public IEnumerable<string> EnumerateWorldFiles(string subPrefix = "", string? extension = null)
    {
        string fullPrefix = string.IsNullOrEmpty(subPrefix)
            ? WorldPrefix
            : RwAssetVfs.Combine(WorldPrefix, NormalizeRelative(subPrefix));
        return _vfs.EnumerateFiles(fullPrefix, extension);
    }

    public static T Deserialize<T>(string json, string sourceName)
    {
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidDataException($"Deserialized null JSON from '{sourceName}'.");
    }

    private static string NormalizeRelative(string path)
        => path.Replace('\\', '/').Trim().TrimStart('/');
}
