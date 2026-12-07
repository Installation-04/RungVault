namespace RungVault.Domain.Licensing;

/// <summary>Facts about this build that the license rules need.</summary>
public static class ProductInfo
{
    /// <summary>Product version. Keep it equal to &lt;Version&gt; in Directory.Build.props.</summary>
    public const string Version = "0.1.0";

    /// <summary>
    /// Release date of this build. A license with a "maintenance until" date covers builds released on or before it.
    /// Update it with <c>Directory.Build.props</c> when a version is released.
    /// </summary>
    public static readonly DateOnly ReleaseDate = new(2026, 12, 7);

    /// <summary>
    /// Public keys that license files must be signed with (key id → SubjectPublicKeyInfo, base64). Fill it in once, with the
    /// output of <c>rungvault-license keygen</c>, before the first license is sold. The private key is never kept in the repository.
    /// More keys can be added without a new build through the setting <c>RungVault:License:PublicKeys:&lt;kid&gt;</c>.
    /// Keeping several keys allows rotation: sign new licenses with the new one, keep the old one until its licenses expire.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> TrustedPublicKeys = new Dictionary<string, string>
    {
    };
}
