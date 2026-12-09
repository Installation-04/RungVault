namespace RungVault.Domain;

public enum Role { Admin, Engineering, Technician, ReadOnly }

public sealed class AppUser
{
    public Guid Id { get; init; } = Ids.New();
    public required string Username { get; init; }
    public required string DisplayName { get; set; }
    public string? Email { get; set; }
    public required string PasswordHash { get; set; }
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    /// <summary>Set by an administrator's reset: the person must choose their own password before doing anything else.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Sessions opened before this moment are no longer valid.</summary>
    public DateTimeOffset? PasswordChangedAt { get; set; }
    /// <summary>Signs in through the directory (LDAP / Active Directory); the local password is then unusable.</summary>
    public bool ExternalAuth { get; set; }
    /// <summary>Second factor (RFC 6238). The secret is protected at rest; <see cref="TotpLastStep"/> refuses the reuse of a code.</summary>
    public string? TotpSecret { get; set; }
    public bool TotpEnabled { get; set; }
    public long TotpLastStep { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Non-admin users only see the customers listed here.</summary>
public sealed class UserClientAccess
{
    public required Guid UserId { get; init; }
    public required Guid ClientId { get; init; }
}

/// <summary>
/// Narrows a user's access to one customer down to some of its sites. A customer the user may see with no row here is open to all its sites;
/// with one or more rows, only those sites are visible (and everything below them).
/// </summary>
public sealed class UserSiteAccess
{
    public required Guid UserId { get; init; }
    public required Guid ClientId { get; init; }
    public required Guid SiteId { get; init; }
}

/// <summary>Append-only, hash-chained: hash = SHA-256(prevHash | at | userId | action | entityType | entityId | details).</summary>
public sealed class AuditEntry
{
    public long Seq { get; set; }
    public DateTimeOffset At { get; init; }
    public Guid? UserId { get; init; }
    public required string Username { get; init; }
    public required string Action { get; init; }
    public string? EntityType { get; init; }
    public Guid? EntityId { get; init; }
    public Guid? ClientId { get; init; }
    public string? Details { get; init; }
    public required string PrevHash { get; init; }
    public required string Hash { get; init; }
}
