using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class AuditService(RungVaultDb db)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>UTC now truncated to microseconds: PostgreSQL stores no finer, and the hash must survive a round trip.</summary>
    private static DateTimeOffset Now()
    {
        var t = DateTimeOffset.UtcNow;
        return new DateTimeOffset(t.UtcTicks - t.UtcTicks % 10, TimeSpan.Zero);
    }

    public static string ComputeHash(string prev, AuditEntry e) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|',
            prev, e.At.UtcTicks, e.UserId, e.Username, e.Action, e.EntityType, e.EntityId, e.ClientId, e.Details))));

    public async Task LogAsync(AppUser? user, string action, string? entityType = null, Guid? entityId = null,
        Guid? clientId = null, string? details = null, string? usernameOverride = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var prev = await db.Audit.OrderByDescending(a => a.Seq).Select(a => a.Hash).FirstOrDefaultAsync(ct) ?? Genesis;
            var draft = new AuditEntry
            {
                At = Now(),
                UserId = user?.Id,
                Username = user?.Username ?? usernameOverride ?? "system",
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                ClientId = clientId,
                Details = details,
                PrevHash = prev,
                Hash = "",
            };
            var entry = new AuditEntry
            {
                At = draft.At,
                UserId = draft.UserId,
                Username = draft.Username,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                ClientId = clientId,
                Details = details,
                PrevHash = prev,
                Hash = ComputeHash(prev, draft),
            };
            db.Audit.Add(entry);
            await db.SaveChangesAsync(ct);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Returns the sequence number of the first broken link, or null if the chain is intact.</summary>
    public async Task<long?> VerifyAsync(CancellationToken ct = default)
    {
        var prev = Genesis;
        await foreach (var e in db.Audit.AsNoTracking().OrderBy(a => a.Seq).AsAsyncEnumerable().WithCancellation(ct))
        {
            if (e.PrevHash != prev || ComputeHash(prev, e) != e.Hash) return e.Seq;
            prev = e.Hash;
        }
        return null;
    }
}
