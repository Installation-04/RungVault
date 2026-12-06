using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class UploadOffsetException(long received) : Exception($"Expected offset {received}.")
{
    public long Received { get; } = received;
}

public sealed class UploadOptions
{
    public required string Dir { get; init; }
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromDays(2);
}

/// <summary>
/// Resumable uploads: the client creates a session, sends chunks at explicit offsets and can ask how many bytes
/// the server holds after any failure. Progress is stored in the database, so it also survives a server restart.
/// A chunk interrupted halfway is discarded (the file is truncated back to the last confirmed offset).
/// </summary>
public sealed class UploadService(RungVaultDb db, UploadOptions options)
{
    private string PathOf(Guid id) => Path.Combine(options.Dir, $"{id:N}.part");

    public async Task<UploadSession> CreateAsync(Guid userId, string fileName, long totalSize, CancellationToken ct = default)
    {
        if (totalSize < 0) throw new ArgumentException("Invalid size.");
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Invalid file name.");
        await PurgeExpiredAsync(ct);
        Directory.CreateDirectory(options.Dir);
        var s = new UploadSession { UserId = userId, FileName = name, TotalSize = totalSize, ExpiresAt = DateTimeOffset.UtcNow + options.Lifetime };
        db.UploadSessions.Add(s);
        await db.SaveChangesAsync(ct);
        await using (File.Create(PathOf(s.Id))) { }
        return s;
    }

    /// <summary>Returns the session if it exists, belongs to the user and has not expired; otherwise null.</summary>
    public async Task<UploadSession?> GetAsync(Guid id, Guid userId, CancellationToken ct = default)
    {
        var s = await db.UploadSessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        return s is null || s.ExpiresAt < DateTimeOffset.UtcNow ? null : s;
    }

    public async Task<long> AppendAsync(UploadSession s, long offset, Stream body, CancellationToken ct = default)
    {
        if (offset != s.ReceivedBytes) throw new UploadOffsetException(s.ReceivedBytes);
        var path = PathOf(s.Id);
        await using (var f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            f.SetLength(s.ReceivedBytes); // drop bytes of a previously interrupted chunk
            f.Seek(0, SeekOrigin.End);
            var buf = new byte[81920];
            long added = 0; int n;
            while ((n = await body.ReadAsync(buf, ct)) > 0)
            {
                added += n;
                if (s.ReceivedBytes + added > s.TotalSize) { f.SetLength(s.ReceivedBytes); throw new ArgumentException("More data than the declared size."); }
                await f.WriteAsync(buf.AsMemory(0, n), ct);
            }
            await f.FlushAsync(ct);
            s.ReceivedBytes += added;
        }
        await db.SaveChangesAsync(ct);
        return s.ReceivedBytes;
    }

    /// <summary>Opens the finished file for reading. The caller must call <see cref="DiscardAsync"/> afterwards.</summary>
    public FileStream OpenComplete(UploadSession s)
    {
        if (s.ReceivedBytes != s.TotalSize) throw new InvalidOperationException($"Upload incomplete: {s.ReceivedBytes} of {s.TotalSize} bytes.");
        return new FileStream(PathOf(s.Id), FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public async Task DiscardAsync(UploadSession s, CancellationToken ct = default)
    {
        db.UploadSessions.Remove(s);
        await db.SaveChangesAsync(ct);
        if (File.Exists(PathOf(s.Id))) File.Delete(PathOf(s.Id));
    }

    public async Task PurgeExpiredAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var old = (await db.UploadSessions.ToListAsync(ct)).Where(x => x.ExpiresAt < now).ToList();
        foreach (var s in old) await DiscardAsync(s, ct);
    }
}
