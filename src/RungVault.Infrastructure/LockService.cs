using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class LockedByOtherException(string by) : Exception($"Item is checked out by {by}.");

public sealed class LockService(RungVaultDb db, AuditService audit)
{
    public async Task CheckOutAsync(Guid itemId, AppUser user, Guid? clientId, CancellationToken ct = default)
    {
        var item = await db.Items.SingleAsync(i => i.Id == itemId, ct);
        if (item.LockedByUserId is { } holder && holder != user.Id)
            throw new LockedByOtherException((await db.Users.FindAsync([holder], ct))?.DisplayName ?? "another user");
        if (item.LockedByUserId == user.Id) return;
        item.LockedByUserId = user.Id; item.LockedAt = DateTimeOffset.UtcNow; item.LockConfirmed = true;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(user, "item.checkout", "item", itemId, clientId, item.Name, ct: ct);
    }

    /// <summary>Releases the user's own lock without a new version.</summary>
    public async Task UndoCheckOutAsync(Guid itemId, AppUser user, Guid? clientId, CancellationToken ct = default)
    {
        var item = await db.Items.SingleAsync(i => i.Id == itemId, ct);
        if (item.LockedByUserId != user.Id) throw new InvalidOperationException("You do not hold the lock.");
        Release(item);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(user, "item.undo-checkout", "item", itemId, clientId, item.Name, ct: ct);
    }

    /// <summary>Administrator only (enforced by the caller); always audited.</summary>
    public async Task ForceUnlockAsync(Guid itemId, AppUser admin, Guid? clientId, CancellationToken ct = default)
    {
        var item = await db.Items.SingleAsync(i => i.Id == itemId, ct);
        if (item.LockedByUserId is null) return;
        var was = (await db.Users.FindAsync([item.LockedByUserId], ct))?.Username;
        Release(item);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(admin, "item.force-unlock", "item", itemId, clientId, $"{item.Name}; lock held by {was}", ct: ct);
    }

    public static void Release(VersionedItem i) { i.LockedByUserId = null; i.LockedAt = null; i.LockConfirmed = true; }
}
