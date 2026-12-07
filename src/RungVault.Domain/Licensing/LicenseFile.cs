using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RungVault.Domain.Licensing;

/// <summary>
/// Numeric ceilings of a license. A null ceiling means unlimited. <c>Concurrent</c> is the number of people signed in at the same
/// time on a server (a floating license); the other three count what exists.
/// </summary>
public sealed record LicenseLimits(int? Users, int? Clients, int? Devices, int? Concurrent = null);

/// <summary>What the vendor signs. Dates are calendar dates (UTC).</summary>
public sealed record LicensePayload
{
    /// <summary>Payload format version.</summary>
    public int V { get; init; } = 1;
    /// <summary>Unique license identifier (revocable).</summary>
    public string Id { get; init; } = "";
    public string Customer { get; init; } = "";
    /// <summary>"perpetual", "subscription" or "trial".</summary>
    public string Kind { get; init; } = LicenseKinds.Perpetual;
    /// <summary>"any", "local" (Windows app) or "server".</summary>
    public string Edition { get; init; } = Editions.Any;
    /// <summary>Optional label such as "Pro", shown to the user.</summary>
    public string? Tier { get; init; }
    public string[] Modules { get; init; } = [];
    public LicenseLimits Limits { get; init; } = new(null, null, null);
    public DateTimeOffset Issued { get; init; }
    /// <summary>Last day of validity. Null for a perpetual license.</summary>
    public DateOnly? Expires { get; init; }
    /// <summary>Builds released after this date need a renewed maintenance. Null: all versions.</summary>
    public DateOnly? MaintenanceUntil { get; init; }
    /// <summary>When set, only the installation with this identifier accepts the license.</summary>
    public string? InstallationId { get; init; }
}

public static class LicenseKinds
{
    public const string Perpetual = "perpetual", Subscription = "subscription", Trial = "trial";
}

public static class Editions
{
    public const string Any = "any", Local = "local", Server = "server";
}

/// <summary>Modules a license can unlock. Everything else is part of the core product.</summary>
public static class LicenseModules
{
    /// <summary>Connection to a company server, the sync API and transfer packages.</summary>
    public const string Connected = "connected";
    public static readonly string[] All = [Connected];
}

/// <summary>A license file: the signed payload plus the identifier of the key that signed it.</summary>
public sealed record LicenseEnvelope(
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("kid")] string Kid,
    [property: JsonPropertyName("payload")] string Payload,
    [property: JsonPropertyName("signature")] string Signature);

/// <summary>Signed list of revoked license ids, imported by an administrator on installations without Internet.</summary>
public sealed record RevocationPayload(DateTimeOffset Issued, string[] Ids);

public enum VerifyError { None, Malformed, UnknownKey, BadSignature, WrongFormat }

public sealed record VerifyResult<T>(T? Value, VerifyError Error) where T : class
{
    public bool Ok => Error == VerifyError.None && Value is not null;
}

/// <summary>
/// Signs and verifies license files: ECDSA P-256 with SHA-256 over the exact payload bytes, so the vendor's private key is the
/// only thing that can make a valid file. Verification needs only the public keys, which ship inside the application.
/// </summary>
public static class LicenseCodec
{
    public const string LicenseFormat = "rungvault-license", RevocationFormat = "rungvault-revocations";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        Converters = { new DateOnlyConverter() },
    };
    private static readonly JsonSerializerOptions Pretty = new(Json) { WriteIndented = true };

    public static string Sign(LicensePayload payload, ECDsa key, string kid) => Seal(LicenseFormat, payload, key, kid);

    public static string SignRevocations(RevocationPayload payload, ECDsa key, string kid) => Seal(RevocationFormat, payload, key, kid);

    private static string Seal<T>(string format, T payload, ECDsa key, string kid)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        var sig = key.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new LicenseEnvelope(format, kid, B64(bytes), B64(sig)), Pretty);
    }

    /// <summary>Verifies a license file against the trusted keys (key id → public key, SubjectPublicKeyInfo DER).</summary>
    public static VerifyResult<LicensePayload> Verify(string text, IReadOnlyDictionary<string, byte[]> keys) =>
        Open<LicensePayload>(text, LicenseFormat, keys);

    public static VerifyResult<RevocationPayload> VerifyRevocations(string text, IReadOnlyDictionary<string, byte[]> keys) =>
        Open<RevocationPayload>(text, RevocationFormat, keys);

    private static VerifyResult<T> Open<T>(string text, string format, IReadOnlyDictionary<string, byte[]> keys) where T : class
    {
        LicenseEnvelope? env;
        try { env = JsonSerializer.Deserialize<LicenseEnvelope>(text, Json); }
        catch (JsonException) { return new(null, VerifyError.Malformed); }
        if (env is null || string.IsNullOrEmpty(env.Payload) || string.IsNullOrEmpty(env.Signature)) return new(null, VerifyError.Malformed);
        if (env.Format != format) return new(null, VerifyError.WrongFormat);
        if (!keys.TryGetValue(env.Kid ?? "", out var spki)) return new(null, VerifyError.UnknownKey);
        byte[] payload, sig;
        try { payload = FromB64(env.Payload); sig = FromB64(env.Signature); }
        catch (FormatException) { return new(null, VerifyError.Malformed); }
        try
        {
            using var pub = ECDsa.Create();
            pub.ImportSubjectPublicKeyInfo(spki, out _);
            if (!pub.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return new(null, VerifyError.BadSignature);
        }
        catch (CryptographicException) { return new(null, VerifyError.BadSignature); }
        try
        {
            var value = JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(payload), Json);
            return value is null ? new(null, VerifyError.Malformed) : new(value, VerifyError.None);
        }
        catch (JsonException) { return new(null, VerifyError.Malformed); }
    }

    /// <summary>Creates a key pair: the PKCS#8 private key (keep it secret) and the SubjectPublicKeyInfo public key, both base64.</summary>
    public static (string PrivateKey, string PublicKey) GenerateKeyPair()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(k.ExportPkcs8PrivateKey()), Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()));
    }

    public static ECDsa LoadPrivateKey(string base64Pkcs8)
    {
        var k = ECDsa.Create();
        k.ImportPkcs8PrivateKey(Convert.FromBase64String(base64Pkcs8), out _);
        return k;
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    private sealed class DateOnlyConverter : JsonConverter<DateOnly>
    {
        public override DateOnly Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => DateOnly.ParseExact(r.GetString()!, "yyyy-MM-dd");
        public override void Write(Utf8JsonWriter w, DateOnly v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString("yyyy-MM-dd"));
    }
}
