namespace RungVault.Domain;

/// <summary>A registered installation allowed to synchronize. Only a hash of its token is stored; revoking cuts access at the next call.</summary>
public sealed class Device
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid UserId { get; init; }
    public required string Name { get; set; }
    public required string TokenHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>Appended by the database context for every create or change of a syncable entity.</summary>
public sealed class ChangeLogEntry
{
    public long Seq { get; set; }
    /// <summary>Client, Site, Zone, Panel, Equipment, Item, Version or Attachment.</summary>
    public required string EntityType { get; init; }
    public required Guid EntityId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Two versions of one item share the same parent: both are kept and a person picks the current one.</summary>
public sealed class SyncConflict
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid ItemId { get; init; }
    public required Guid ServerVersionId { get; init; }
    public required Guid IncomingVersionId { get; set; }
    public DateTimeOffset DetectedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedVersionId { get; set; }
    public Guid? ResolvedByUserId { get; set; }
}

/// <summary>Connection to a server, kept on the local installation only (single row, not part of backups).</summary>
[NotBackedUp]
public sealed class SyncState
{
    public int Id { get; init; } = 1;
    public required string ServerUrl { get; set; }
    public required Guid DeviceId { get; set; }
    /// <summary>Device token protected with the installation's data-protection keys.</summary>
    public required string ProtectedToken { get; set; }
    public long LastPulledSeq { get; set; }
    public long LastPushedSeq { get; set; }
    /// <summary>JSON array of customer ids kept offline; empty means everything the account may see.</summary>
    public string ScopeJson { get; set; } = "[]";
    public DateTimeOffset? LastSyncAt { get; set; }
    public bool AllowInsecure { get; set; }
}

/// <summary>Two installations changed the same field of the same row. The server keeps its value until a person chooses.</summary>
public sealed class MetadataConflict
{
    public Guid Id { get; init; } = Ids.New();
    public required string EntityType { get; init; }
    public required Guid EntityId { get; init; }
    public required string Field { get; init; }
    /// <summary>JSON of the value both sides started from, the server's current value, and the value that came in.</summary>
    public string? BaseValue { get; init; }
    public string? ServerValue { get; init; }
    public string? IncomingValue { get; set; }
    public Guid? ByUserId { get; init; }
    public DateTimeOffset DetectedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>"server" or "incoming".</summary>
    public string? Choice { get; set; }
    public Guid? ResolvedByUserId { get; set; }
}

/// <summary>What a row looked like when this installation last agreed with the server: the starting point for merging edits. Local only.</summary>
[NotBackedUp]
public sealed class SyncBase
{
    public required string EntityType { get; init; }
    public required Guid EntityId { get; init; }
    public required string Json { get; set; }
}
