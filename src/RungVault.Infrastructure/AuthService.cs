using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public enum LoginResult { Ok, Invalid, LockedOut, TotpRequired, TotpInvalid }

public sealed class AuthService(RungVaultDb db, AuditService audit, ILdapDirectory ldap, LdapOptions ldapOptions, ISecretProtector secrets)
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

    public async Task<(LoginResult Result, AppUser? User)> LoginAsync(string username, string password, string? totp = null, CancellationToken ct = default)
    {
        username = username.Trim().ToLowerInvariant();
        var u = await db.Users.SingleOrDefaultAsync(x => x.Username == username, ct);
        if (u is null && ldap.Enabled)
        {
            // First sign-in of a person known to the directory.
            var created = await TryProvisionFromDirectoryAsync(username, password, ct);
            if (created is not null) return await FinishAsync(created, true, totp, ct);
        }
        else if (u is { ExternalAuth: true, IsActive: true } && ldap.Enabled)
        {
            // The directory decides; the role follows the groups at every sign-in.
            var id = await ldap.AuthenticateAsync(username, password, ct);
            var role = id is null ? null : LdapRoles.Map(ldapOptions, id.Groups);
            if (id is null || role is null) { await audit.LogAsync(u, "login.failed", "user", u.Id, ct: ct); return (LoginResult.Invalid, null); }
            if (u.Role != role || u.DisplayName != id.DisplayName) { u.Role = role.Value; u.DisplayName = id.DisplayName; if (!string.IsNullOrWhiteSpace(id.Email)) u.Email = id.Email; await db.SaveChangesAsync(ct); }
            return await FinishAsync(u, true, totp, ct);
        }
        if (u is null || !u.IsActive || u.ExternalAuth)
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
        return await FinishAsync(u, PasswordHasher.Verify(password, u.PasswordHash), totp, ct);
    }

    private async Task<AppUser?> TryProvisionFromDirectoryAsync(string username, string password, CancellationToken ct)
    {
        var id = await ldap.AuthenticateAsync(username, password, ct);
        var role = id is null ? null : LdapRoles.Map(ldapOptions, id.Groups);
        if (id is null || role is null) return null;
        var u = new AppUser { Username = username, DisplayName = id.DisplayName, Email = id.Email, PasswordHash = PasswordHasher.Hash(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))), Role = role.Value, ExternalAuth = true };
        db.Users.Add(u);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "user.create", "user", u.Id, details: $"{username} ({role}) from the directory", ct: ct);
        return u;
    }

    /// <summary>Password (or directory) accepted or not, then the second factor if the person has one; applies the lockout counters.</summary>
    private async Task<(LoginResult, AppUser?)> FinishAsync(AppUser u, bool passwordOk, string? totp, CancellationToken ct)
    {
        if (u.LockedUntil is { } until && until > DateTimeOffset.UtcNow) { await audit.LogAsync(u, "login.blocked", "user", u.Id, ct: ct); return (LoginResult.LockedOut, null); }
        if (passwordOk && u.TotpEnabled && u.TotpSecret is not null)
        {
            if (string.IsNullOrWhiteSpace(totp)) return (LoginResult.TotpRequired, null); // not a failure: the form simply asks for the code
            if (Totp.Verify(secrets.Unprotect(u.TotpSecret), totp, DateTimeOffset.UtcNow, u.TotpLastStep) is { } step) u.TotpLastStep = step;
            else passwordOk = false;
        }
        if (!passwordOk)
        {
            u.FailedAttempts++;
            if (u.FailedAttempts >= MaxAttempts) { u.LockedUntil = DateTimeOffset.UtcNow + LockDuration; u.FailedAttempts = 0; }
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(u, "login.failed", "user", u.Id, ct: ct);
            return (u.TotpEnabled ? LoginResult.TotpInvalid : LoginResult.Invalid, null);
        }
        u.FailedAttempts = 0; u.LockedUntil = null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "login", "user", u.Id, ct: ct);
        return (LoginResult.Ok, u);
    }

    // ---------- Second factor ----------
    /// <summary>Starts the enrolment: a new secret, kept (protected) but not active until a code from the app proves it works.</summary>
    public async Task<string> BeginTotpAsync(AppUser u, CancellationToken ct = default)
    {
        var secret = Totp.NewSecret();
        u.TotpSecret = secrets.Protect(secret); u.TotpEnabled = false; u.TotpLastStep = 0;
        await db.SaveChangesAsync(ct);
        return secret;
    }

    public async Task<bool> EnableTotpAsync(AppUser u, string code, CancellationToken ct = default)
    {
        if (u.TotpSecret is null || u.TotpEnabled) return false;
        if (Totp.Verify(secrets.Unprotect(u.TotpSecret), code, DateTimeOffset.UtcNow, u.TotpLastStep) is not { } step) return false;
        u.TotpEnabled = true; u.TotpLastStep = step;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "totp.enable", "user", u.Id, ct: ct);
        return true;
    }

    /// <summary>The person turns their own second factor off: a current code is required (and the password, for local accounts).</summary>
    public async Task<bool> DisableTotpAsync(AppUser u, string? password, string code, CancellationToken ct = default)
    {
        if (!u.TotpEnabled || u.TotpSecret is null) return false;
        if (!u.ExternalAuth && !PasswordHasher.Verify(password ?? "", u.PasswordHash)) return false;
        if (Totp.Verify(secrets.Unprotect(u.TotpSecret), code, DateTimeOffset.UtcNow, u.TotpLastStep) is null) return false;
        u.TotpEnabled = false; u.TotpSecret = null; u.TotpLastStep = 0;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "totp.disable", "user", u.Id, ct: ct);
        return true;
    }

    /// <summary>An administrator removes the second factor of someone who lost their phone.</summary>
    public async Task ResetTotpAsync(AppUser target, AppUser admin, CancellationToken ct = default)
    {
        target.TotpEnabled = false; target.TotpSecret = null; target.TotpLastStep = 0;
        target.PasswordChangedAt = DateTimeOffset.UtcNow; // their open sessions end
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(admin, "totp.reset", "user", target.Id, details: target.Username, ct: ct);
    }

    public enum ChangeResult { Ok, WrongCurrent, TooShort, Same, LockedOut }

    /// <summary>A person changes their own password. A wrong current password counts toward the same lockout as sign-in.</summary>
    public async Task<ChangeResult> ChangePasswordAsync(AppUser u, string current, string next, CancellationToken ct = default)
    {
        if (u.LockedUntil is { } until && until > DateTimeOffset.UtcNow) return ChangeResult.LockedOut;
        if (!PasswordHasher.Verify(current, u.PasswordHash))
        {
            u.FailedAttempts++;
            if (u.FailedAttempts >= MaxAttempts) { u.LockedUntil = DateTimeOffset.UtcNow + LockDuration; u.FailedAttempts = 0; }
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(u, "password.change.failed", "user", u.Id, ct: ct);
            return ChangeResult.WrongCurrent;
        }
        if (next.Length < MinPasswordLength) return ChangeResult.TooShort;
        if (next == current) return ChangeResult.Same;
        u.PasswordHash = PasswordHasher.Hash(next);
        u.MustChangePassword = false; u.FailedAttempts = 0; u.LockedUntil = null;
        u.PasswordChangedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(u, "password.change", "user", u.Id, ct: ct);
        return ChangeResult.Ok;
    }

    /// <summary>An administrator sets a temporary password: the person must replace it at next sign-in, the account is unlocked and old sessions end.</summary>
    public async Task ResetPasswordAsync(AppUser target, string temporary, AppUser admin, CancellationToken ct = default)
    {
        if (temporary.Length < MinPasswordLength) throw new ArgumentException($"Password must be at least {MinPasswordLength} characters.");
        target.PasswordHash = PasswordHasher.Hash(temporary);
        target.MustChangePassword = true; target.FailedAttempts = 0; target.LockedUntil = null;
        target.PasswordChangedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(admin, "password.reset", "user", target.Id, details: target.Username, ct: ct);
    }

    /// <summary>The value stored in a session cookie to tie it to the current password.</summary>
    public static long Stamp(AppUser u) => (u.PasswordChangedAt?.UtcTicks ?? 0) / 10; // microseconds: PostgreSQL does not keep finer

    /// <summary>The customers the user may see only in part, with the sites they may see. Empty for administrators and for customers open to all their sites.</summary>
    public async Task<SiteScope> SiteScopeAsync(AppUser u, CancellationToken ct = default)
    {
        if (u.Role == Role.Admin) return SiteScope.Open;
        var rows = await db.UserSiteAccess.Where(a => a.UserId == u.Id).ToListAsync(ct);
        var clients = await db.UserAccess.Where(a => a.UserId == u.Id).Select(a => a.ClientId).ToListAsync(ct);
        return new SiteScope(rows.Where(r => clients.Contains(r.ClientId)).GroupBy(r => r.ClientId).ToDictionary(g => g.Key, g => g.Select(r => r.SiteId).ToHashSet()));
    }

    /// <summary>Customers the user may see; null means all (administrators).</summary>
    public async Task<HashSet<Guid>?> AllowedClientsAsync(AppUser u, CancellationToken ct = default) =>
        u.Role == Role.Admin ? null : (await db.UserAccess.Where(a => a.UserId == u.Id).Select(a => a.ClientId).ToListAsync(ct)).ToHashSet();
}

/// <summary>Which sites of a customer a person may see: all of them, unless the customer appears here with a list.</summary>
public sealed class SiteScope(Dictionary<Guid, HashSet<Guid>> restricted)
{
    public static readonly SiteScope Open = new([]);
    public bool IsRestricted(Guid clientId) => restricted.ContainsKey(clientId);
    public bool AnyRestricted => restricted.Count > 0;
    public bool Sees(Guid clientId, Guid siteId) => !restricted.TryGetValue(clientId, out var sites) || sites.Contains(siteId);
    public IReadOnlySet<Guid>? SitesOf(Guid clientId) => restricted.TryGetValue(clientId, out var s) ? s : null;

    /// <summary>Who can see a given site, from every person's customer and site rows (used to decide who is told about something).</summary>
    public static async Task<HashSet<Guid>> UsersWhoSeeAsync(RungVaultDb db, Guid clientId, Guid siteId, CancellationToken ct = default)
    {
        var withClient = await db.UserAccess.Where(a => a.ClientId == clientId).Select(a => a.UserId).ToListAsync(ct);
        var restrictedTo = await db.UserSiteAccess.Where(a => a.ClientId == clientId).Select(a => new { a.UserId, a.SiteId }).ToListAsync(ct);
        var restrictedUsers = restrictedTo.Select(r => r.UserId).ToHashSet();
        return withClient.Where(u => !restrictedUsers.Contains(u) || restrictedTo.Any(r => r.UserId == u && r.SiteId == siteId)).ToHashSet();
    }
}
