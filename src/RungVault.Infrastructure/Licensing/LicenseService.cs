using System.Text.Json;
using RungVault.Domain;
using RungVault.Domain.Licensing;

namespace RungVault.Infrastructure.Licensing;

public sealed class LicenseOptions
{
    /// <summary>Folder for <c>license.rvlic</c>, the installation id, the trial start and the revocations. It is not part of backups.</summary>
    public required string Dir { get; init; }
    /// <summary>"local" for the Windows app, "server" for the Server edition.</summary>
    public required string Edition { get; init; }
    /// <summary>Trusted public keys: key id → SubjectPublicKeyInfo DER.</summary>
    public required IReadOnlyDictionary<string, byte[]> Keys { get; init; }
    /// <summary>Vendor activation service, or empty when activation is by file only.</summary>
    public string ActivationUrl { get; init; } = "";
}

public enum ImportError { None, Malformed, UnknownKey, BadSignature, WrongFormat, Revoked, WrongInstallation, WrongEdition, MaintenanceEnded }

public sealed record ImportResult(ImportError Error, LicenseStatus Status)
{
    public bool Ok => Error == ImportError.None;
}

/// <summary>
/// Reads and writes the license files and evaluates them. It never calls out: the license is checked locally against the public
/// keys shipped in the application.
/// </summary>
public sealed class LicenseService(LicenseOptions options, TimeProvider clock)
{
    private readonly object _gate = new();

    private string Path(string name) => System.IO.Path.Combine(options.Dir, name);

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public string Edition => options.Edition;

    /// <summary>Identifier of this installation, created on first use. Shown to the user for license requests; carries no personal data.</summary>
    public string InstallationId()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(options.Dir);
            var p = Path("installation-id");
            if (File.Exists(p) && File.ReadAllText(p).Trim() is { Length: > 0 } existing) return existing;
            var id = Ids.New().ToString("N");
            File.WriteAllText(p, id);
            return id;
        }
    }

    private DateOnly TrialStarted()
    {
        Directory.CreateDirectory(options.Dir);
        var p = Path("trial.json");
        try
        {
            if (File.Exists(p) && JsonSerializer.Deserialize<TrialFile>(File.ReadAllText(p)) is { } t
                && DateOnly.TryParseExact(t.Started, "yyyy-MM-dd", out var d)) return d;
        }
        catch (Exception e) when (e is IOException or JsonException) { /* start the trial again below */ }
        var today = Today;
        File.WriteAllText(p, JsonSerializer.Serialize(new TrialFile(today.ToString("yyyy-MM-dd"))));
        return today;
    }

    private HashSet<string> Revoked()
    {
        try
        {
            var p = Path("revoked.json");
            if (File.Exists(p)) return new(JsonSerializer.Deserialize<string[]>(File.ReadAllText(p)) ?? [], StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or JsonException) { /* unreadable list: treat as empty */ }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private LicensePayload? Installed()
    {
        var p = Path("license.rvlic");
        if (!File.Exists(p)) return null;
        try { return LicenseCodec.Verify(File.ReadAllText(p), options.Keys) is { Ok: true } r ? r.Value : null; }
        catch (IOException) { return null; }
    }

    private LicenseStatus Evaluate(LicensePayload? license, HashSet<string> revoked) =>
        LicensePolicy.Evaluate(license, new LicensePolicy.Context(
            Today, options.Edition, InstallationId(), ProductInfo.ReleaseDate, TrialStarted(),
            license is not null && revoked.Contains(license.Id)));

    public LicenseStatus Status()
    {
        lock (_gate) return Evaluate(Installed(), Revoked());
    }

    /// <summary>Checks a license file and, when it applies to this installation, stores it in place of the current one.</summary>
    public ImportResult Import(string text)
    {
        lock (_gate)
        {
            var revoked = Revoked();
            var v = LicenseCodec.Verify(text, options.Keys);
            if (!v.Ok)
                return new(v.Error switch
                {
                    VerifyError.UnknownKey => ImportError.UnknownKey,
                    VerifyError.BadSignature => ImportError.BadSignature,
                    VerifyError.WrongFormat => ImportError.WrongFormat,
                    _ => ImportError.Malformed,
                }, Evaluate(Installed(), revoked));
            var status = Evaluate(v.Value, revoked);
            if (status.Problem != LicenseProblem.None)
                return new(status.Problem switch
                {
                    LicenseProblem.Revoked => ImportError.Revoked,
                    LicenseProblem.WrongInstallation => ImportError.WrongInstallation,
                    LicenseProblem.WrongEdition => ImportError.WrongEdition,
                    _ => ImportError.MaintenanceEnded,
                }, Evaluate(Installed(), revoked));
            Directory.CreateDirectory(options.Dir);
            var tmp = Path("license.rvlic.tmp");
            File.WriteAllText(tmp, text);
            File.Move(tmp, Path("license.rvlic"), overwrite: true);
            return new(ImportError.None, status);
        }
    }

    public void Remove()
    {
        lock (_gate) { if (File.Exists(Path("license.rvlic"))) File.Delete(Path("license.rvlic")); }
    }

    /// <summary>Adds the ids of a signed revocation list to the ones already known. Returns how many ids the file held, or null if it is not valid.</summary>
    public int? ImportRevocations(string text)
    {
        lock (_gate)
        {
            var v = LicenseCodec.VerifyRevocations(text, options.Keys);
            if (!v.Ok) return null;
            var all = Revoked();
            foreach (var id in v.Value!.Ids) all.Add(id);
            Directory.CreateDirectory(options.Dir);
            File.WriteAllText(Path("revoked.json"), JsonSerializer.Serialize(all.Order().ToArray()));
            return v.Value.Ids.Length;
        }
    }

    /// <summary>The file a customer uploads to the vendor's site to get a license bound to this installation. No personal data.</summary>
    public string ActivationRequest(string version) => JsonSerializer.Serialize(new
    {
        format = "rungvault-activation-request",
        installationId = InstallationId(),
        edition = options.Edition,
        product = "RungVault",
        version,
        createdAt = clock.GetUtcNow(),
    }, new JsonSerializerOptions { WriteIndented = true });

    private sealed record TrialFile(string Started);
}
