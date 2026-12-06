namespace RungVault.Domain;

public static class Ids
{
    /// <summary>Nouvel identifiant global (UUIDv7), généré côté client.</summary>
    public static Guid New() => Guid.CreateVersion7();
}

/// <summary>Rows are never physically deleted: setting <see cref="DeletedAt"/> hides them.</summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; set; }
}
