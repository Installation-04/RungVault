namespace RungVault.Domain;

/// <summary>A comment on a version during review. Comments are never edited or deleted.</summary>
public sealed class ReviewComment
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid VersionId { get; init; }
    public required Guid AuthorId { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>In-app notification. The text is built by the UI from <see cref="Kind"/> and <see cref="DataJson"/> so it follows the user's language.</summary>
public sealed class Notification
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid UserId { get; init; }
    /// <summary>review.requested, review.approved, review.rejected, review.comment, handover.received.</summary>
    public required string Kind { get; init; }
    public string? DataJson { get; init; }
    public string? EntityType { get; init; }
    public Guid? EntityId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>Work passed from one person to another: a note, the versions concerned, and optional photos or documents.</summary>
public sealed class Handover
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid EquipmentId { get; init; }
    public required Guid FromUserId { get; init; }
    public required Guid ToUserId { get; init; }
    public required string Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? AcknowledgedAt { get; set; }
}

public sealed class HandoverVersion
{
    public required Guid HandoverId { get; init; }
    public required Guid VersionId { get; init; }
}

public sealed class HandoverAttachment
{
    public required Guid HandoverId { get; init; }
    public required Guid AttachmentId { get; init; }
}
