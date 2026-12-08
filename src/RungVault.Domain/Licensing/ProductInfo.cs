namespace RungVault.Domain.Licensing;

/// <summary>Facts about this build that the license rules need.</summary>
public static class ProductInfo
{
    /// <summary>Product version. Keep it equal to &lt;Version&gt; in Directory.Build.props.</summary>
    public const string Version = "0.4.0";

    /// <summary>
    /// Release date of this build. A license with a "maintenance until" date covers builds released on or before it.
    /// Update it with <c>Directory.Build.props</c> when a version is released.
    /// </summary>
    public static readonly DateOnly ReleaseDate = new(2026, 12, 8);

    /// <summary>
    /// Public keys that license files must be signed with (key id → SubjectPublicKeyInfo, base64). Created with
    /// <c>rungvault-license keygen</c> (key id k1). The private key is never kept in the repository.
    /// More keys can be added without a new build through the setting <c>RungVault:License:PublicKeys:&lt;kid&gt;</c>.
    /// Keeping several keys allows rotation: sign new licenses with the new one, keep the old one until its licenses expire.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> TrustedPublicKeys = new Dictionary<string, string>
    {
        ["k1"] = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAElkH3hzXg9GMR4c7xZdUZ4irrv0eZ1Z1l3FXq2EzMwqW3YxJnSm1ws5ktysVvEGp6VR9713If41WIM94OrvEJEg==",
        ["k2"] = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEPHgQXN2jNTwvDkOPt3+Zf3Okq4d5q2CZrJ1zPLOOpY97V/TmyOR4+VFoJLWRnWUWtKz8ovtHcJmB8K9ukYSsnQ==",
    };

    /// <summary>
    /// Address of the vendor's activation service (see docs/licensing-vendor.md). Empty: the "Activate online" option is not
    /// offered and activation is by file only. Can be overridden with <c>RungVault:License:ActivationUrl</c> (for example by a
    /// reseller). Contacted only when an administrator clicks the button, never in the background.
    /// </summary>
    public const string ActivationUrl = "";
}
