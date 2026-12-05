using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace RungVault.Infrastructure;

public sealed class UnsafeArchiveException(string message) : Exception(message);

public sealed record ZipLimits(
    int MaxEntries = 100_000,
    long MaxTotalBytes = 20L << 30,
    long MaxEntryBytes = 20L << 30,
    double MaxRatio = 200,
    int MaxPathLength = 400)
{
    /// <summary>Compression ratio is only judged once an entry exceeds this many bytes.</summary>
    public const long RatioFloor = 4L << 20;
}

public sealed record ManifestEntry(string Path, long Size, string Sha256);
public sealed record ProjectManifest(int Count, long TotalSize, List<ManifestEntry> Entries);

/// <summary>
/// Validates a project-folder ZIP and builds its manifest. Nothing is ever extracted to disk; entries are only read
/// and hashed, so path traversal cannot write anywhere. Sizes and ratios are enforced on the bytes actually read.
/// </summary>
public static class ZipSafety
{
    public static ProjectManifest BuildManifest(Stream zipStream, ZipLimits? limits = null)
    {
        limits ??= new ZipLimits();
        ZipArchive zip;
        try { zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { throw new UnsafeArchiveException("The file is not a valid ZIP archive."); }
        using (zip)
        {
            if (zip.Entries.Count > limits.MaxEntries) throw new UnsafeArchiveException($"Too many entries (limit {limits.MaxEntries}).");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<ManifestEntry>();
            long total = 0;
            foreach (var e in zip.Entries)
            {
                var path = NormalizePath(e.FullName, limits);
                var isDir = path.EndsWith('/');
                if (!seen.Add(path)) throw new UnsafeArchiveException($"Duplicate entry: {path}");
                if (IsSymlink(e)) throw new UnsafeArchiveException($"Symbolic links are not allowed: {path}");
                if (isDir) continue;
                var (sha, size) = HashEntry(e, path, limits, ref total);
                entries.Add(new ManifestEntry(path, size, sha));
            }
            return new ProjectManifest(entries.Count, total, entries.OrderBy(x => x.Path, StringComparer.Ordinal).ToList());
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static string ToJson(ProjectManifest m) => JsonSerializer.Serialize(m, JsonOpts);

    internal static string NormalizePath(string raw, ZipLimits limits)
    {
        var p = raw.Replace('\\', '/');
        if (p.Length == 0 || p.Length > limits.MaxPathLength) throw new UnsafeArchiveException($"Invalid entry name length: {Truncate(raw)}");
        if (p.StartsWith('/') || (p.Length >= 2 && p[1] == ':')) throw new UnsafeArchiveException($"Absolute paths are not allowed: {Truncate(raw)}");
        if (p.Any(c => c < ' ' || c == 0x7f)) throw new UnsafeArchiveException("Control characters in an entry name.");
        var isDir = p.EndsWith('/');
        foreach (var seg in p.TrimEnd('/').Split('/'))
            if (seg is "" or "." or "..") throw new UnsafeArchiveException($"Path traversal is not allowed: {Truncate(raw)}");
        return p;
    }

    private static string Truncate(string s) => s.Length > 80 ? s[..80] + "…" : s;

    private static bool IsSymlink(ZipArchiveEntry e) =>
        ((e.ExternalAttributes >> 16) & 0xF000) == 0xA000; // Unix mode S_IFLNK

    private static (string Sha, long Size) HashEntry(ZipArchiveEntry e, string path, ZipLimits lim, ref long total)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[81920];
        long read = 0;
        var compressed = Math.Max(e.CompressedLength, 1);
        try
        {
            using var s = e.Open();
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                read += n; total += n;
                if (read > lim.MaxEntryBytes) throw new UnsafeArchiveException($"Entry too large: {path}");
                if (total > lim.MaxTotalBytes) throw new UnsafeArchiveException("Archive expands to more than the allowed total size.");
                if (read > ZipLimits.RatioFloor && read > lim.MaxRatio * compressed)
                    throw new UnsafeArchiveException($"Suspicious compression ratio (possible ZIP bomb): {path}");
                h.AppendData(buf, 0, n);
            }
        }
        catch (InvalidDataException) { throw new UnsafeArchiveException($"Entry cannot be read (corrupted or encrypted): {path}"); }
        catch (NotSupportedException) { throw new UnsafeArchiveException($"Unsupported compression in entry: {path}"); }
        return (Convert.ToHexStringLower(h.GetHashAndReset()), read);
    }
}
