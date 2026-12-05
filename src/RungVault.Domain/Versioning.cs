namespace RungVault.Domain;

public enum ItemKind { File, ProjectFolder }
public enum VersionState { Draft, Validated, Production }

public sealed class VersionedItem
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid EquipmentId { get; init; }
    public required string Name { get; set; }
    public ItemKind Kind { get; init; } = ItemKind.File;
    public Guid? CurrentVersionId { get; set; }
    public bool LocalOnly { get; set; }
    public Guid? LockedByUserId { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    /// <summary>False when taken offline and not yet confirmed by the server.</summary>
    public bool LockConfirmed { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Immutable once created, except <see cref="State"/>.</summary>
public sealed class ItemVersion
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
