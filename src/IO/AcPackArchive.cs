using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AetherCrown.IO;

/// <summary>
/// Encrypted, compressed virtual archive (.acpack) for offline &amp; Steam distribution.
/// Uses AES-256-GCM per entry + Deflate compression so shipped builds contain zero
/// loose source/asset files (.ini, .tmx, .png, .ogg). Thread-safe random access via RandomAccess.Read.
/// </summary>
public sealed class AcPackReader : IDisposable
{
    public readonly record struct PackEntry(
        string RelativePath,
        long DataOffset,
        int CipherLength,
        int PlainLength,
        bool Compressed,
        byte[] Nonce,
        byte[] Tag);

    // Default embedded distribution key (overrideable per-build via env/CLI for private releases)
    internal static readonly byte[] DefaultMasterSecret = SHA256.HashData(
        Encoding.UTF8.GetBytes("AETHERCROWN::STEAM_PACK_KEY_V1::9f3a7c12d8404b1e"));

    private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'P', (byte)'K' };
    private const uint FormatVersion = 1;

    private readonly SafeFileHandle _fileHandle;
    private readonly byte[] _derivedKey;
    private readonly long _blobsBaseOffset;
    private readonly Dictionary<string, PackEntry> _entries;
    private readonly string[] _sortedPaths;

    public string PackPath { get; }
    public int FileCount => _sortedPaths.Length;

    private AcPackReader(
        string packPath,
        SafeFileHandle fileHandle,
        byte[] derivedKey,
        long blobsBaseOffset,
        Dictionary<string, PackEntry> entries)
    {
        PackPath = packPath;
        _fileHandle = fileHandle;
        _derivedKey = derivedKey;
        _blobsBaseOffset = blobsBaseOffset;
        _entries = entries;
        _sortedPaths = entries.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static AcPackReader Open(string packPath, byte[]? masterSecret = null)
    {
        string full = Path.GetFullPath(packPath);
        byte[] secret = masterSecret ?? DefaultMasterSecret;

        SafeFileHandle handle = File.OpenHandle(full, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        try
        {
            Span<byte> header = stackalloc byte[4 + 4 + 16 + 12 + 4 + 16]; // 56 bytes
            int readHeader = RandomAccessReadExact(handle, header, 0);
            if (readHeader != header.Length ||
                header[0] != Magic[0] || header[1] != Magic[1] || header[2] != Magic[2] || header[3] != Magic[3])
            {
                throw new InvalidDataException($"Invalid ACPK archive magic: {full}");
            }

            uint version = BitConverter.ToUInt32(header.Slice(4, 4));
            if (version != FormatVersion)
                throw new InvalidDataException($"Unsupported ACPK version {version} in {full}");

            byte[] salt = header.Slice(8, 16).ToArray();
            byte[] tocNonce = header.Slice(24, 12).ToArray();
            int tocCipherLen = BitConverter.ToInt32(header.Slice(36, 4));
            byte[] tocTag = header.Slice(40, 16).ToArray();

            byte[] key = DeriveKey(secret, salt);

            byte[] tocCipher = new byte[tocCipherLen];
            RandomAccessReadExact(handle, tocCipher, header.Length);

            byte[] tocCompressed = new byte[tocCipherLen];
            using (var aes = new AesGcm(key, 16))
            {
                aes.Decrypt(tocNonce, tocCipher, tocTag, tocCompressed);
            }

            byte[] tocRaw = Decompress(tocCompressed);
            var entries = DeserializeToc(tocRaw);
            long blobsBaseOffset = header.Length + tocCipherLen;
            return new AcPackReader(full, handle, key, blobsBaseOffset, entries);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public bool FileExists(string relativePath)
        => _entries.ContainsKey(NormalizePath(relativePath));

    public byte[] ReadAllBytes(string relativePath)
    {
        string norm = NormalizePath(relativePath);
        if (!_entries.TryGetValue(norm, out PackEntry entry))
            throw new FileNotFoundException($"File not found in .acpack: {norm}", norm);

        byte[] cipher = new byte[entry.CipherLength];
        RandomAccessReadExact(_fileHandle, cipher, _blobsBaseOffset + entry.DataOffset);

        byte[] decrypted = new byte[entry.CipherLength];
        using (var aes = new AesGcm(_derivedKey, 16))
        {
            aes.Decrypt(entry.Nonce, cipher, entry.Tag, decrypted);
        }

        if (!entry.Compressed)
            return decrypted;

        return Decompress(decrypted, entry.PlainLength);
    }

    public string ReadAllText(string relativePath)
    {
        byte[] bytes = ReadAllBytes(relativePath);
        using var ms = new MemoryStream(bytes, writable: false);
        using var sr = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    public IEnumerable<string> EnumerateFiles(string relativePrefix = "", string? extensionFilter = null)
    {
        string normPrefix = NormalizePath(relativePrefix);
        if (!string.IsNullOrEmpty(normPrefix) && !normPrefix.EndsWith('/'))
            normPrefix += "/";

        foreach (string path in _sortedPaths)
        {
            if (!string.IsNullOrEmpty(normPrefix) &&
                !path.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(extensionFilter) &&
                !path.EndsWith(extensionFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            yield return path;
        }
    }

    public static void PackDirectory(string sourceDirectory, string outputPackPath, byte[]? masterSecret = null)
    {
        string srcRoot = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(srcRoot))
            throw new DirectoryNotFoundException($"Pack source directory not found: {srcRoot}");

        string outFull = Path.GetFullPath(outputPackPath);
        string? outDir = Path.GetDirectoryName(outFull);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        byte[] secret = masterSecret ?? DefaultMasterSecret;
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] key = DeriveKey(secret, salt);

        string[] files = Directory.GetFiles(srcRoot, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var entries = new List<PackEntry>(files.Length);
        using var blobsStream = new MemoryStream(capacity: 1024 * 1024);

        using (var aes = new AesGcm(key, 16))
        {
            foreach (string file in files)
            {
                string rel = NormalizePath(Path.GetRelativePath(srcRoot, file));
                byte[] plain = File.ReadAllBytes(file);
                byte[] compressed = Compress(plain);

                bool useCompressed = compressed.Length < plain.Length;
                byte[] payload = useCompressed ? compressed : plain;

                byte[] nonce = RandomNumberGenerator.GetBytes(12);
                byte[] cipher = new byte[payload.Length];
                byte[] tag = new byte[16];
                aes.Encrypt(nonce, payload, cipher, tag);

                long relOffset = blobsStream.Position;
                blobsStream.Write(cipher, 0, cipher.Length);

                entries.Add(new PackEntry(
                    RelativePath: rel,
                    DataOffset: relOffset, // Adjusted after TOC size is known
                    CipherLength: cipher.Length,
                    PlainLength: plain.Length,
                    Compressed: useCompressed,
                    Nonce: nonce,
                    Tag: tag));
            }
        }

        byte[] tocNonce = RandomNumberGenerator.GetBytes(12);
        byte[] tocPlain = SerializeToc(entries, baseOffset: 0);
        byte[] tocCompressed = Compress(tocPlain);
        int tocCipherLen = tocCompressed.Length;

        byte[] tocCipher = new byte[tocCipherLen];
        byte[] tocTag = new byte[16];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(tocNonce, tocCompressed, tocCipher, tocTag);
        }

        using var fs = new FileStream(outFull, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(Magic);
        fs.Write(BitConverter.GetBytes(FormatVersion));
        fs.Write(salt);
        fs.Write(tocNonce);
        fs.Write(BitConverter.GetBytes(tocCipherLen));
        fs.Write(tocTag);
        fs.Write(tocCipher);
        blobsStream.Position = 0;
        blobsStream.CopyTo(fs);
    }

    private static byte[] SerializeToc(List<PackEntry> entries, long baseOffset)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(entries.Count);
        foreach (PackEntry e in entries)
        {
            bw.Write(e.RelativePath);
            bw.Write(e.DataOffset + baseOffset);
            bw.Write(e.CipherLength);
            bw.Write(e.PlainLength);
            bw.Write(e.Compressed);
            bw.Write(e.Nonce);
            bw.Write(e.Tag);
        }
        bw.Flush();
        return ms.ToArray();
    }

    private static Dictionary<string, PackEntry> DeserializeToc(byte[] raw)
    {
        using var ms = new MemoryStream(raw);
        using var br = new BinaryReader(ms, Encoding.UTF8);
        int count = br.ReadInt32();
        var dict = new Dictionary<string, PackEntry>(count, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < count; i++)
        {
            string rel = br.ReadString();
            long offset = br.ReadInt64();
            int cLen = br.ReadInt32();
            int pLen = br.ReadInt32();
            bool comp = br.ReadBoolean();
            byte[] nonce = br.ReadBytes(12);
            byte[] tag = br.ReadBytes(16);
            dict[rel] = new PackEntry(rel, offset, cLen, pLen, comp, nonce, tag);
        }

        return dict;
    }

    private static byte[] DeriveKey(byte[] secret, byte[] salt)
    {
        byte[] combined = new byte[secret.Length + salt.Length];
        Buffer.BlockCopy(secret, 0, combined, 0, secret.Length);
        Buffer.BlockCopy(salt, 0, combined, secret.Length, salt.Length);
        return SHA256.HashData(combined);
    }

    private static byte[] Compress(byte[] plain)
    {
        using var ms = new MemoryStream();
        using (var df = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            df.Write(plain, 0, plain.Length);
        }
        return ms.ToArray();
    }

    private static byte[] Decompress(byte[] compressed, int expectedSize = 0)
    {
        using var input = new MemoryStream(compressed);
        using var df = new DeflateStream(input, CompressionMode.Decompress);
        using var output = expectedSize > 0 ? new MemoryStream(expectedSize) : new MemoryStream();
        df.CopyTo(output);
        return output.ToArray();
    }

    private static int RandomAccessReadExact(SafeFileHandle handle, Span<byte> dest, long offset)
    {
        int total = 0;
        while (total < dest.Length)
        {
            int n = RandomAccess.Read(handle, dest.Slice(total), offset + total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        return path.Replace('\\', '/').Trim().TrimStart('/');
    }

    public void Dispose()
    {
        _fileHandle.Dispose();
        Array.Clear(_derivedKey);
    }
}
