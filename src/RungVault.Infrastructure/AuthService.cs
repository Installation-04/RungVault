using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public enum LoginResult { Ok, Invalid, LockedOut }

public sealed class AuthService(RungVaultDb db, AuditService audit)
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);
    public const int MinPasswordLength = 10;

    public Task<bool> NeedsSetupAsync(CancellationToken ct = default) => db.Users.AnyAsync(ct).ContinueWith(t => !t.Result, ct);

    public async Task<AppUser> CreateUserAsync(string username, string displayName, string password, Role role,
        AppUser? actor, IEnumerable<Guid>? clientIds = null, CancellationToken ct = default)
    {
        username = username.Trim().ToLowerInvariant();
        if (username.Length < 2) throw new ArgumentException("Username too short.");
        if (password.Length < MinPasswordLength) throw new ArgumentException($"Password must be at least {MinPasswordLength} characters.");
        if (await db.Users.AnyAsync(u => u.Username == username, ct)) throw new InvalidOperationException("Username already exists.");
        var u = new AppUser { Username = username, DisplayName = displayName.Trim(), PasswordHash = PasswordHasher.Hash(password), Role = role };
        db.Users.Add(u);
        foreach (var c in clientIds ?? []) db.UserAccess.Add(new UserClientAccess { UserId = u.Id, ClientId = c });
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(actor ?? u, "user.create", "user", u.Id, details: $"{username} ({role})", ct: ct);
        return u;
    }

    public async Task<(LoginResult Result, AppUser? User)> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        username = username.Trim().ToLowerInvariant();
        var u = await db.Users.SingleOrDefaultAsync(x => x.Username == username, ct);
        if (u is null || !u.IsActive)
        {
            // Burn comparable time so unknown users are not distinguishable by timing.
            PasswordHasher.Verify(password, PasswordHasher.Hash("dummy-password"));
            await audit.LogAsync(null, "login.failed", usernameOverride: username, ct: ct);
            return (LoginResult.Invalid, null);
        }
        if (u.LockedUntil is { } until && until > DateTimeOffset.UtcNow)
        {
            await audit.LogAsync(u, "login.blocked", "user", u.Id, ct: ct);
            return (LoginResult.LockedOut, null);
        }
        if (!PasswordHasher.Verify(password, u.PasswordHash))
        {
            u.FailedAttempts++;
            if (u.FailedAttempts >= MaxAttempts) { u.LockedUntil = DateTimeOffset.UtcNow + LockDuration; u.FailedAttempts = 0; }
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(u, "login.failed", "user", u.Id, ct: ct);
            return (LoginResult.Invalid, null);
        }
        u.FailedAttempts = 0; u.LockedUntil = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "login", "user", u.Id, ct: ct);
        return (LoginResult.Ok, u);
    }

    /// <summary>Customers the user may see; null means all (administrators).</summary>
    public async Task<HashSet<Guid>?> AllowedClientsAsync(AppUser u, CancellationToken ct = default) =>
        u.Role == Role.Admin ? null : (await db.UserAccess.Where(a => a.UserId == u.Id).Select(a => a.ClientId).ToListAsync(ct)).ToHashSet();
}
