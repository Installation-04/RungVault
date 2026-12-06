using System.IO.Compression;
using System.Text.Json;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure.Backup;

namespace RungVault.Infrastructure;

public sealed record PackManifest(string Format, int PackVersion, int Protocol, DateTimeOffset CreatedAt, Dictionary<string, int> Counts, int Blobs);
public sealed record PackOp(string Type, JsonElement Data);

/// <summary>
/// ".rvpack": some customers' data in one password-protected file, for moving work between installations that never meet
/// a server. It is a zip (manifest.json, ops.json, blobs/{sha256}) wrapped in the same Argon2id + AES-256-GCM envelope
/// as encrypted backups. Importing replays the rows like a synchronization push, so it only adds.
/// </summary>
public static class RvPack
{
    public const string Extension = ".rvpack", FormatName = "rvpack";
    public const int PackVersion = 1, MinPasswordLength = 8;
    public const long MaxOpsBytes = 256L << 20;

    public static async Task ExportAsync(RungVaultDb db, IBlobStore blobs, IReadOnlyCollection<Guid> clientIds, string password, Stream output, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetTempPath(), "rvpack-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ops = new List<object>();
            var counts = new Dictionary<string, int>();
            var shas = new HashSet<string>();
            foreach (var type in SyncModel.Order)
            {
                var ids = await SyncModel.AllIdsAsync(db, type, ct);
                var owners = await SyncModel.ClientsOfAsync(db, type, ids, ct);
                var rows = await SyncModel.LoadAsync(db, type, ids, ct);
                foreach (var id in ids.Where(i => owners.TryGetValue(i, out var o) && clientIds.Contains(o) && rows.ContainsKey(i)))
                {
                    var row = rows[id];
                    ops.Add(new { type, data = row });
                    counts[type] = counts.GetValueOrDefault(type) + 1;
                    if (row is ItemVersion v) shas.Add(v.Sha256);
                    if (row is EquipmentAttachment a) shas.Add(a.Sha256);
                }
            }
            await using (var f = File.Create(temp))
            using (var zip = new ZipArchive(f, ZipArchiveMode.Create))
            {
                async Task Json(string name, object o)
                {
                    await using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                    await JsonSerializer.SerializeAsync(s, o, SyncModel.Json, ct);
                }
                await Json("manifest.json", new PackManifest(FormatName, PackVersion, SyncModel.Protocol, DateTimeOffset.UtcNow, counts, shas.Count));
                await Json("ops.json", ops);
                foreach (var sha in shas)
                {
                    await using var src = await blobs.OpenReadAsync(sha, ct);
                    await using var dst = zip.CreateEntry("blobs/" + sha, CompressionLevel.NoCompression).Open();
                    await src.CopyToAsync(dst, ct);
                }
            }
            await using var plain = File.OpenRead(temp);
            await BackupCrypto.EncryptAsync(plain, output, password, ct);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>An opened package: decrypted to a temporary file that is removed on dispose.</summary>
    public sealed class Opened(ZipArchive zip, FileStream file, string path, PackManifest manifest) : IDisposable
    {
        public ZipArchive Zip { get; } = zip;
        public PackManifest Manifest { get; } = manifest;
        public void Dispose() { Zip.Dispose(); file.Dispose(); if (File.Exists(path)) File.Delete(path); }

        public async Task<List<PackOp>> OpsAsync(CancellationToken ct)
        {
            var e = Zip.GetEntry("ops.json") ?? throw new BackupException(BackupError.Invalid, "The package has no content list.");
            if (e.Length > MaxOpsBytes) throw new BackupException(BackupError.Invalid, "The package content list is too large.");
            await using var s = e.Open();
            return await JsonSerializer.DeserializeAsync<List<PackOp>>(s, SyncModel.Json, ct) ?? [];
        }
    }

    public static async Task<Opened> OpenAsync(Stream encrypted, string password, CancellationToken ct)
    {
        var path = Path.Combine(Path.GetTempPath(), "rvpack-" + Guid.NewGuid().ToString("N"));
        FileStream? file = null;
        try
        {
            await using (var tmp = File.Create(path)) await BackupCrypto.DecryptAsync(encrypted, tmp, password, ct);
            file = File.OpenRead(path);
            var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var m = zip.GetEntry("manifest.json") ?? throw new BackupException(BackupError.Invalid, "This is not a RungVault package.");
            PackManifest manifest;
            await using (var s = m.Open()) manifest = await JsonSerializer.DeserializeAsync<PackManifest>(s, SyncModel.Json, ct) ?? throw new BackupException(BackupError.Invalid, "Unreadable package manifest.");
            if (manifest.Format != FormatName) throw new BackupException(BackupError.Invalid, "This is not a RungVault package.");
            if (manifest.PackVersion > PackVersion || manifest.Protocol > SyncModel.Protocol) throw new BackupException(BackupError.TooNew, "This package was made by a newer version; update this application.");
            return new Opened(zip, file, path, manifest);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException)
        {
            file?.Dispose(); if (File.Exists(path)) File.Delete(path);
            throw new BackupException(BackupError.Invalid, "The package is damaged.");
        }
        catch { file?.Dispose(); if (File.Exists(path)) File.Delete(path); throw; }
    }
}
