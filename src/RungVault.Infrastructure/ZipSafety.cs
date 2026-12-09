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

    public static ProjectManifest? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ProjectManifest>(json, JsonOpts); } catch (JsonException) { return null; }
    }

    internal static bool SameEntry(string raw, string normalized) => raw.Replace('\\', '/') == normalized;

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

public sealed record ArchiveFileChange(string Path, string Status, long? SizeA, long? SizeB);

/// <summary>Compares two project folders (ZIP versions) from their manifests: which files were added, removed or changed. Nothing is extracted to disk.</summary>
public static class ArchiveDiff
{
    public static List<ArchiveFileChange> Compare(ProjectManifest a, ProjectManifest b)
    {
        var ea = a.Entries.ToDictionary(e => e.Path, StringComparer.Ordinal);
        var eb = b.Entries.ToDictionary(e => e.Path, StringComparer.Ordinal);
        var all = new List<ArchiveFileChange>();
        foreach (var p in ea.Keys.Union(eb.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            ea.TryGetValue(p, out var x); eb.TryGetValue(p, out var y);
            if (x is null) all.Add(new(p, "added", null, y!.Size));
            else if (y is null) all.Add(new(p, "removed", x.Size, null));
            else if (x.Sha256 != y.Sha256) all.Add(new(p, "changed", x.Size, y.Size));
        }
        return all;
    }

    /// <summary>The lines of one file inside a stored ZIP, or an empty file when the version does not hold it. Refuses binary or oversized files.</summary>
    public static string[] ReadEntryLines(Stream zip, string path)
    {
        using var za = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
        var entry = za.Entries.FirstOrDefault(e => ZipSafety.SameEntry(e.FullName, path));
        if (entry is null) return [];
        if (entry.Length > TextDiff.MaxBytes) throw new TooLargeException($"Files over {TextDiff.MaxBytes / 1024 / 1024} MB cannot be compared.");
        using var ms = new MemoryStream();
        using (var es = entry.Open()) es.CopyTo(ms);
        ms.Position = 0;
        return TextDiff.ReadLines(ms);
    }
}
