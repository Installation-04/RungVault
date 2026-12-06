using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;

namespace RungVault.Infrastructure.Backup;

/// <summary>
/// Creates, validates and restores .rvbackup archives: a ZIP with manifest.json (hashes, schema version),
/// data/&lt;Table&gt;.jsonl (neutral per-table export, portable between SQLite and PostgreSQL) and blobs/&lt;sha256&gt;.
/// Optionally encrypted as a whole (see <see cref="BackupCrypto"/>).
/// </summary>
public sealed partial class BackupService(RungVaultDb db, IBlobStore blobs, BackupOptions options)
{
    private const long MaxDataEntryBytes = 2L << 30, MaxBlobBytes = 64L << 30, MaxManifestBytes = 5 << 20;
    private const int MaxEntries = 2_000_000;
    private static readonly JsonSerializerOptions Json = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,120}\.rvbackup$")] private static partial Regex NameRx();
    [GeneratedRegex(@"^data/[A-Za-z0-9_]+\.jsonl$")] private static partial Regex DataRx();
    [GeneratedRegex(@"^blobs/[0-9a-f]{64}$")] private static partial Regex BlobRx();

    public static bool IsValidName(string name) => NameRx().IsMatch(name);

    public string PathOf(string name)
    {
        if (!IsValidName(name)) throw new BackupException(BackupError.NotFound, "Invalid backup name.");
        return Path.Combine(options.Dir, name);
    }

    // ---------------------------------------------------------------- listing

    public IReadOnlyList<BackupInfo> List()
    {
        if (!Directory.Exists(options.Dir)) return [];
        return new DirectoryInfo(options.Dir).GetFiles("*" + BackupFormat.Extension)
            .Where(f => IsValidName(f.Name)).OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new BackupInfo(f.Name, f.Length, f.LastWriteTimeUtc, BackupCrypto.IsEncrypted(f.FullName))).ToList();
    }

    /// <summary>Deletes the oldest automatic backups beyond <paramref name="keep"/>. Manual and pre-restore copies are never removed.</summary>
    public int ApplyRetention(int keep)
    {
        var auto = List().Where(b => b.Name.StartsWith("auto-", StringComparison.Ordinal)).Skip(Math.Max(keep, 1)).ToList();
        foreach (var b in auto) File.Delete(PathOf(b.Name));
        return auto.Count;
    }

    // ---------------------------------------------------------------- create

    public async Task<BackupInfo> CreateAsync(string prefix, string? password, CancellationToken ct = default)
    {
        Directory.CreateDirectory(options.Dir);
        var name = $"{prefix}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}{BackupFormat.Extension}";
        var final = PathOf(name);
        var plainTmp = Path.Combine(options.Dir, $".{Guid.NewGuid():N}.tmp");
        var encTmp = plainTmp + ".enc";
        try
        {
            await using (var fs = File.Create(plainTmp))
                await WriteArchiveAsync(fs, ct);
            if (string.IsNullOrEmpty(password)) File.Move(plainTmp, final);
            else
            {
                await using (var src = File.OpenRead(plainTmp))
                await using (var dst = File.Create(encTmp))
                    await BackupCrypto.EncryptAsync(src, dst, password, ct);
                File.Move(encTmp, final);
            }
        }
        finally { foreach (var t in new[] { plainTmp, encTmp }) if (File.Exists(t)) File.Delete(t); }
        var fi = new FileInfo(final);
        return new BackupInfo(name, fi.Length, fi.LastWriteTimeUtc, !string.IsNullOrEmpty(password));
    }

    private static IEnumerable<Type> EntityTypes(RungVaultDb db) =>
        db.Model.GetEntityTypes().Select(e => e.ClrType).Where(t => !t.IsDefined(typeof(RungVault.Domain.NotBackedUpAttribute), false)).OrderBy(t => t.Name, StringComparer.Ordinal);

    private async Task WriteArchiveAsync(Stream output, CancellationToken ct)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var tables = new List<ManifestTable>();
        foreach (var t in EntityTypes(db))
        {
            var m = typeof(BackupService).GetMethod(nameof(ExportTableAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(t);
            tables.Add(await (Task<ManifestTable>)m.Invoke(this, [zip, ct])!);
        }

        var blobList = new List<ManifestBlob>();
        var shas = (await db.Versions.IgnoreQueryFilters().Select(v => v.Sha256).ToListAsync(ct))
            .Concat(await db.Attachments.IgnoreQueryFilters().Select(a => a.Sha256).ToListAsync(ct)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        foreach (var sha in shas)
        {
            if (!await blobs.ExistsAsync(sha, ct)) throw new BackupException(BackupError.Invalid, $"Stored file {sha} is missing: the vault is damaged.");
            var entry = zip.CreateEntry($"blobs/{sha}", CompressionLevel.Fastest);
            long size;
            string actual;
            await using (var es = entry.Open())
            await using (var src = await blobs.OpenReadAsync(sha, ct))
            using (var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buf = new byte[81920]; int n; size = 0;
                while ((n = await src.ReadAsync(buf, ct)) > 0) { h.AppendData(buf, 0, n); await es.WriteAsync(buf.AsMemory(0, n), ct); size += n; }
                actual = Convert.ToHexStringLower(h.GetHashAndReset());
            }
            if (actual != sha) throw new BackupException(BackupError.Invalid, $"Stored file {sha} is corrupted (content hash differs).");
            blobList.Add(new ManifestBlob(sha, size));
        }

        var lastAudit = await db.Audit.OrderByDescending(a => a.Seq).Select(a => a.Hash).FirstOrDefaultAsync(ct);
        var manifest = new BackupManifest(BackupFormat.Name, BackupFormat.FormatVersion, BackupFormat.SchemaVersion,
            typeof(BackupService).Assembly.GetName().Version?.ToString(3) ?? "0", options.Provider, DateTimeOffset.UtcNow, tables, blobList, lastAudit);
        var me = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
        await using var ms = me.Open();
        await JsonSerializer.SerializeAsync(ms, manifest, new JsonSerializerOptions { WriteIndented = true }, ct);
    }

    private async Task<ManifestTable> ExportTableAsync<T>(ZipArchive zip, CancellationToken ct) where T : class
    {
        var name = typeof(T).Name;
        var entry = zip.CreateEntry($"data/{name}.jsonl", CompressionLevel.Optimal);
        long rows = 0;
        string sha;
        await using (var es = entry.Open())
        using (var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            await using var hs = new HashingStream(es, h);
            await using var w = new StreamWriter(hs, new UTF8Encoding(false)) { NewLine = "\n" };
            var q = db.Set<T>().IgnoreQueryFilters().AsNoTracking();
            await foreach (var row in q.AsAsyncEnumerable().WithCancellation(ct))
            {
                await w.WriteLineAsync(JsonSerializer.Serialize(row, Json));
                rows++;
            }
            await w.FlushAsync(ct);
            sha = Convert.ToHexStringLower(h.GetHashAndReset());
        }
        return new ManifestTable(name, rows, sha);
    }

    // ---------------------------------------------------------------- inspect (validate without changing anything)

    private sealed class Opened(string? tempPlain, FileStream file, ZipArchive zip) : IDisposable
    {
        public ZipArchive Zip { get; } = zip;
        public void Dispose() { Zip.Dispose(); file.Dispose(); if (tempPlain is not null && File.Exists(tempPlain)) File.Delete(tempPlain); }
    }

    private async Task<Opened> OpenAsync(string name, string? password, CancellationToken ct)
    {
        var path = PathOf(name);
        if (!File.Exists(path)) throw new BackupException(BackupError.NotFound, "Backup not found.");
        string? temp = null;
        var source = path;
        if (BackupCrypto.IsEncrypted(path))
        {
            if (string.IsNullOrEmpty(password)) throw new BackupException(BackupError.PasswordRequired, "This backup is encrypted: a password is required.");
            Directory.CreateDirectory(options.Dir);
            temp = Path.Combine(options.Dir, $".{Guid.NewGuid():N}.dec.tmp");
            try
            {
                await using var src = File.OpenRead(path);
                await using var dst = File.Create(temp);
                await BackupCrypto.DecryptAsync(src, dst, password, ct);
            }
            catch { if (File.Exists(temp)) File.Delete(temp); throw; }
            source = temp;
        }
        var fs = File.OpenRead(source);
        try { return new Opened(temp, fs, new ZipArchive(fs, ZipArchiveMode.Read)); }
        catch (InvalidDataException)
        {
            fs.Dispose(); if (temp is not null) File.Delete(temp);
            throw new BackupException(BackupError.Invalid, "Not a valid backup archive.");
        }
    }

    private static async Task<BackupManifest> ReadManifestAsync(ZipArchive zip, CancellationToken ct)
    {
        if (zip.Entries.Count > MaxEntries) throw new BackupException(BackupError.Invalid, "Too many entries.");
        foreach (var e in zip.Entries)
            if (e.FullName != "manifest.json" && !DataRx().IsMatch(e.FullName) && !BlobRx().IsMatch(e.FullName))
                throw new BackupException(BackupError.Invalid, $"Unexpected entry in archive: {e.FullName}");
        var me = zip.GetEntry("manifest.json") ?? throw new BackupException(BackupError.Invalid, "manifest.json is missing.");
        await using var s = me.Open();
        using var ms = new MemoryStream();
        await CopyLimitedAsync(s, ms, MaxManifestBytes, ct);
        ms.Position = 0;
        BackupManifest? m;
        try { m = await JsonSerializer.DeserializeAsync<BackupManifest>(ms, cancellationToken: ct); }
        catch (JsonException) { throw new BackupException(BackupError.Invalid, "manifest.json is not valid."); }
        if (m is null || m.Format != BackupFormat.Name) throw new BackupException(BackupError.Invalid, "Not a RungVault backup.");
        if (m.FormatVersion != BackupFormat.FormatVersion) throw new BackupException(BackupError.TooNew, $"Unsupported archive format version {m.FormatVersion}.");
        if (m.SchemaVersion > BackupFormat.SchemaVersion)
            throw new BackupException(BackupError.TooNew, $"This backup comes from a newer RungVault (schema {m.SchemaVersion}); this one supports up to {BackupFormat.SchemaVersion}. Upgrade first.");
        if (m.SchemaVersion < 1) throw new BackupException(BackupError.Invalid, "manifest.json is not valid.");
        var declared = m.Tables.Select(t => $"data/{t.Name}.jsonl").Concat(m.Blobs.Select(b => $"blobs/{b.Sha256}")).Append("manifest.json").ToHashSet();
        if (zip.Entries.Any(e => !declared.Contains(e.FullName)) || declared.Any(d => zip.GetEntry(d) is null))
            throw new BackupException(BackupError.Invalid, "Archive contents do not match the manifest.");
        return m;
    }

    /// <summary>Verifies every hash in the archive and reports what it contains. Changes nothing.</summary>
    public async Task<BackupSummary> InspectAsync(string name, string? password, CancellationToken ct = default)
    {
        using var o = await OpenAsync(name, password, ct);
        var m = await ReadManifestAsync(o.Zip, ct);
        var known = EntityTypes(db).Select(t => t.Name).ToHashSet();
        foreach (var t in m.Tables)
        {
            if (!known.Contains(t.Name)) throw new BackupException(BackupError.Invalid, $"Unknown table {t.Name}.");
            await using var s = o.Zip.GetEntry($"data/{t.Name}.jsonl")!.Open();
            var (sha, _, lines) = await HashAsync(s, MaxDataEntryBytes, countLines: true, ct);
            if (sha != t.Sha256 || lines != t.Rows) throw new BackupException(BackupError.Invalid, $"Table {t.Name} is corrupted.");
        }
        foreach (var b in m.Blobs)
        {
            await using var s = o.Zip.GetEntry($"blobs/{b.Sha256}")!.Open();
            var (sha, size, _) = await HashAsync(s, MaxBlobBytes, countLines: false, ct);
            if (sha != b.Sha256 || size != b.Size) throw new BackupException(BackupError.Invalid, $"Stored file {b.Sha256} is corrupted.");
        }
        return new BackupSummary(m.CreatedAt, m.SourceProvider, m.SchemaVersion, m.AppVersion, m.Tables.Sum(t => t.Rows),
            m.Blobs.Count, m.Blobs.Sum(b => b.Size), m.Tables.ToDictionary(t => t.Name, t => t.Rows));
    }

    // ---------------------------------------------------------------- restore

    /// <summary>
    /// Validates the archive, makes a safety copy of the current vault, then replaces all data in a single
    /// transaction. Stored files are added (never deleted), so a failed restore leaves the database untouched.
    /// </summary>
    public async Task<(BackupSummary Restored, BackupInfo SafetyCopy)> RestoreAsync(string name, string? password, CancellationToken ct = default)
    {
        var summary = await InspectAsync(name, password, ct);
        var safety = await CreateAsync("pre-restore", password, ct);

        using var o = await OpenAsync(name, password, ct);
        var m = await ReadManifestAsync(o.Zip, ct);
        foreach (var b in m.Blobs)
        {
            await using var s = o.Zip.GetEntry($"blobs/{b.Sha256}")!.Open();
            var sha = await blobs.PutAsync(s, ct);
            if (sha != b.Sha256) throw new BackupException(BackupError.Invalid, $"Stored file {b.Sha256} changed while restoring.");
        }

        db.SuppressChangeLog = true; // imported rows keep their own change-log entries
        db.ChangeTracker.Clear(); // entities loaded earlier in this request (e.g. the signed-in user) would clash with imported rows
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var t in EntityTypes(db))
            await (Task)typeof(BackupService).GetMethod(nameof(DeleteTableAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(t).Invoke(this, [ct])!;
        foreach (var t in m.Tables)
        {
            var type = EntityTypes(db).Single(x => x.Name == t.Name);
            await (Task)typeof(BackupService).GetMethod(nameof(ImportTableAsync), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(type).Invoke(this, [o.Zip, t.Name, ct])!;
        }
        if (options.Provider.Equals("postgres", StringComparison.OrdinalIgnoreCase))
        {
            await db.Database.ExecuteSqlRawAsync("SELECT setval(pg_get_serial_sequence('\"Audit\"', 'Seq'), COALESCE((SELECT MAX(\"Seq\") FROM \"Audit\"), 0) + 1, false)", ct);
            await db.Database.ExecuteSqlRawAsync("SELECT setval(pg_get_serial_sequence('\"ChangeLog\"', 'Seq'), COALESCE((SELECT MAX(\"Seq\") FROM \"ChangeLog\"), 0) + 1, false)", ct);
        }
        await tx.CommitAsync(ct);
        db.SuppressChangeLog = false;
        db.ChangeTracker.Clear();
        return (summary, safety);
    }

    private async Task DeleteTableAsync<T>(CancellationToken ct) where T : class =>
        await db.Set<T>().IgnoreQueryFilters().ExecuteDeleteAsync(ct);

    private async Task ImportTableAsync<T>(ZipArchive zip, string table, CancellationToken ct) where T : class
    {
        await using var s = zip.GetEntry($"data/{table}.jsonl")!.Open();
        using var r = new StreamReader(s, Encoding.UTF8);
        var batch = 0;
        string? line;
        while ((line = await r.ReadLineAsync(ct)) is not null)
        {
            if (line.Length == 0) continue;
            var row = JsonSerializer.Deserialize<T>(line, Json) ?? throw new BackupException(BackupError.Invalid, $"Bad row in {table}.");
            db.Set<T>().Add(row);
            if (++batch % 1000 == 0) { await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    // ---------------------------------------------------------------- helpers

    private static async Task CopyLimitedAsync(Stream src, Stream dst, long limit, CancellationToken ct)
    {
        var buf = new byte[81920]; long total = 0; int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > limit) throw new BackupException(BackupError.Invalid, "Archive entry is larger than allowed.");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    private static async Task<(string Sha, long Size, long Lines)> HashAsync(Stream s, long limit, bool countLines, CancellationToken ct)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[81920]; long total = 0, lines = 0; int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > limit) throw new BackupException(BackupError.Invalid, "Archive entry is larger than allowed.");
            h.AppendData(buf, 0, n);
            if (countLines) for (var i = 0; i < n; i++) if (buf[i] == (byte)'\n') lines++;
        }
        return (Convert.ToHexStringLower(h.GetHashAndReset()), total, lines);
    }

    private sealed class HashingStream(Stream inner, IncrementalHash hash) : Stream
    {
        public override void Write(byte[] buffer, int offset, int count) { hash.AppendData(buffer, offset, count); inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { hash.AppendData(buffer); inner.Write(buffer); }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { hash.AppendData(buffer.Span); await inner.WriteAsync(buffer, ct); }
        public override void Flush() => inner.Flush();
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
