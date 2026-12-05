namespace RungVault.Application;

/// <summary>Stockage adressé par contenu (SHA-256), abstrait.</summary>
public interface IBlobStore
{
    Task<bool> ExistsAsync(string sha256, CancellationToken ct = default);
    Task<Stream> OpenReadAsync(string sha256, CancellationToken ct = default);
    /// <summary>Écrit le flux, retourne son SHA-256 (hex minuscule). Déduplique.</summary>
    /// <summary>Removes a stored file. Callers must make sure nothing references it.</summary>
    Task DeleteAsync(string sha256, CancellationToken ct = default);
    Task<string> PutAsync(Stream content, CancellationToken ct = default);
}
