namespace RungVault.Domain;

public static class Ids
{
    /// <summary>Nouvel identifiant global (UUIDv7), généré côté client.</summary>
    public static Guid New() => Guid.CreateVersion7();
}
