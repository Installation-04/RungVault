namespace RungVault.Domain;

public enum ItemKind { File, ProjectFolder }
/// <summary>Validated is shown as "Approved". InReview was added later, so it keeps the last value to leave stored data valid.</summary>
public enum VersionState { Draft, Validated, Production, InReview }

public sealed class VersionedItem : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid EquipmentId { get; init; }
    public required string Name { get; set; }
    public ItemKind Kind { get; init; } = ItemKind.File;
    public Guid? CurrentVersionId { get; set; }
    /// <summary>The version known to run in production, set on purpose by an engineer; the item is flagged when its current version differs.</summary>
    public Guid? ReferenceVersionId { get; set; }
    public bool LocalOnly { get; set; }
    public Guid? LockedByUserId { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    /// <summary>False when taken offline and not yet confirmed by the server.</summary>
    public bool LockConfirmed { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Immutable once created, except <see cref="State"/>.</summary>
public sealed class ItemVersion : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid ItemId { get; init; }
    public required int Number { get; init; }
    public Guid? ParentVersionId { get; init; }
    public required Guid AuthorId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public required string Comment { get; init; }
    public required string Sha256 { get; init; }
    public required long SizeBytes { get; init; }
    public required string OriginalName { get; init; }
    public VersionState State { get; set; } = VersionState.Draft;
    public string? ManifestJson { get; init; }
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Records applied operation ids so replays are no-ops.</summary>
public sealed class AppliedOperation
{
    public required Guid OperationId { get; init; }
    public required Guid ResultId { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>A photo or document attached to a device.</summary>
public sealed class EquipmentAttachment : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid EquipmentId { get; init; }
    /// <summary>"photo" or "document".</summary>
    public required string Kind { get; init; }
    public required string Sha256 { get; init; }
    public required string OriginalName { get; init; }
    public required string MediaType { get; init; }
    public required long SizeBytes { get; init; }
    public required Guid AuthorId { get; init; }
    /// <summary>Optional: the version of a program this photo or document goes with (a panel photo taken during that backup, say).</summary>
    public Guid? VersionId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Marks transient tables that are not part of a backup.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NotBackedUpAttribute : Attribute;

/// <summary>An in-progress resumable upload. The bytes live in a temporary file until completion.</summary>
[NotBackedUp]
public sealed class UploadSession
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid UserId { get; init; }
    public required string FileName { get; init; }
    public required long TotalSize { get; init; }
    public long ReceivedBytes { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
}
