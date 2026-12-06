namespace RungVault.Domain;

public sealed class Client : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required string Name { get; set; }
    public bool LocalOnly { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}
