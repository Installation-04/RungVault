using System.Globalization;
using System.Text.Json;
using RungVault.Domain;
using RungVault.Domain.Licensing;

namespace RungVault.LicenseTool;

/// <summary>
/// The vendor's tool: creates the signing key, signs licenses and revocation lists, answers offline activation requests.
/// It runs on the vendor's machine or in the license service, never inside a customer installation. Keep the private key out of
/// the repository: it is the only thing that can create a valid license.
/// </summary>
public static class LicenseCli
{
    private const string Usage = """
        rungvault-license: sign RungVault licenses

          keygen   --kid ID --out DIR
                   Creates DIR/ID.private.key (keep secret) and prints the public key to add to ProductInfo.TrustedPublicKeys.
          sign     --key FILE --kid ID --customer NAME [--id LICENSE-ID] [--kind perpetual|subscription|trial]
                   [--edition any|local|server] [--tier NAME] [--modules connected,...]
                   [--users N] [--clients N] [--devices N] [--concurrent N]          (omit a limit for unlimited)
                   [--expires YYYY-MM-DD] [--maintenance-until YYYY-MM-DD] [--installation ID] --out FILE
          activate --request FILE   same options as sign: binds the license to the installation id found in the request file
          revoke   --key FILE --kid ID --ids ID1,ID2 --out FILE
          inspect  FILE             prints the payload of a license (the signature is NOT checked: use the application to verify)
        """;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { output.WriteLine(Usage); return args.Length == 0 ? 2 : 0; }
            var cmd = args[0];
            if (cmd == "inspect") return Inspect(args.Skip(1).FirstOrDefault() ?? throw new ArgumentException("inspect needs a file"), output);
            var o = Options(args.Skip(1).ToArray());
            switch (cmd)
            {
                case "keygen": return KeyGen(o, output);
                case "sign": return Sign(o, output, null);
                case "activate":
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(Need(o, "request")));
                        if (doc.RootElement.GetProperty("format").GetString() != "rungvault-activation-request") throw new ArgumentException("Not an activation request file.");
                        return Sign(o, output, doc.RootElement.GetProperty("installationId").GetString());
                    }
                case "revoke": return Revoke(o, output);
                default: error.WriteLine($"Unknown command '{cmd}'.\n{Usage}"); return 2;
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or FormatException or JsonException or KeyNotFoundException)
        {
            error.WriteLine("Error: " + e.Message);
            return 1;
        }
    }

    private static Dictionary<string, string> Options(string[] a)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unexpected argument '{a[i]}'.");
            if (i + 1 >= a.Length) throw new ArgumentException($"{a[i]} needs a value.");
            d[a[i][2..]] = a[++i];
        }
        return d;
    }

    private static string Need(Dictionary<string, string> o, string name) =>
        o.TryGetValue(name, out var v) && v.Length > 0 ? v : throw new ArgumentException($"--{name} is required.");

    private static int KeyGen(Dictionary<string, string> o, TextWriter output)
    {
        var kid = Need(o, "kid");
        if (kid.Any(ch => !char.IsLetterOrDigit(ch) && ch is not '-' and not '_')) throw new ArgumentException("--kid may only contain letters, digits, - and _.");
        var dir = Need(o, "out");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, kid + ".private.key");
        if (File.Exists(path)) throw new ArgumentException($"{path} already exists; it is not overwritten.");
        var (priv, pub) = LicenseCodec.GenerateKeyPair();
        File.WriteAllText(path, priv);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        output.WriteLine($"Private key written to {path}. Keep it secret and backed up; it is not recoverable.");
        output.WriteLine("Add this line to ProductInfo.TrustedPublicKeys (src/RungVault.Domain/Licensing/ProductInfo.cs):");
        output.WriteLine($"        [\"{kid}\"] = \"{pub}\",");
        return 0;
    }

    private static int? Num(Dictionary<string, string> o, string name) =>
        o.TryGetValue(name, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) switch { < 0 => throw new ArgumentException($"--{name} cannot be negative."), var n => n } : null;

    private static DateOnly? Date(Dictionary<string, string> o, string name) =>
        o.TryGetValue(name, out var v) ? DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;

    private static int Sign(Dictionary<string, string> o, TextWriter output, string? installation)
    {
        var kind = o.GetValueOrDefault("kind", LicenseKinds.Perpetual).ToLowerInvariant();
        if (kind is not (LicenseKinds.Perpetual or LicenseKinds.Subscription or LicenseKinds.Trial)) throw new ArgumentException("--kind must be perpetual, subscription or trial.");
        var edition = o.GetValueOrDefault("edition", Editions.Any).ToLowerInvariant();
        if (edition is not (Editions.Any or Editions.Local or Editions.Server)) throw new ArgumentException("--edition must be any, local or server.");
        var modules = (o.GetValueOrDefault("modules") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToLowerInvariant()).ToArray();
        var unknown = modules.Except(LicenseModules.All).ToArray();
        if (unknown.Length > 0) throw new ArgumentException($"Unknown module(s): {string.Join(", ", unknown)}. Known: {string.Join(", ", LicenseModules.All)}.");
        var expires = Date(o, "expires");
        if (kind != LicenseKinds.Perpetual && expires is null) throw new ArgumentException($"A {kind} license needs --expires.");
        var payload = new LicensePayload
        {
            Id = o.GetValueOrDefault("id") ?? Ids.New().ToString(),
            Customer = Need(o, "customer"),
            Kind = kind,
            Edition = edition,
            Tier = o.GetValueOrDefault("tier"),
            Modules = modules,
            Limits = new LicenseLimits(Num(o, "users"), Num(o, "clients"), Num(o, "devices"), Num(o, "concurrent")),
            Issued = DateTimeOffset.UtcNow,
            Expires = expires,
            MaintenanceUntil = Date(o, "maintenance-until"),
            InstallationId = installation ?? o.GetValueOrDefault("installation"),
        };
        using var key = LicenseCodec.LoadPrivateKey(File.ReadAllText(Need(o, "key")).Trim());
        var text = LicenseCodec.Sign(payload, key, Need(o, "kid"));
        File.WriteAllText(Need(o, "out"), text);
        output.WriteLine($"License {payload.Id} for {payload.Customer} written to {o["out"]}.");
        return 0;
    }

    private static int Revoke(Dictionary<string, string> o, TextWriter output)
    {
        var ids = Need(o, "ids").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        using var key = LicenseCodec.LoadPrivateKey(File.ReadAllText(Need(o, "key")).Trim());
        File.WriteAllText(Need(o, "out"), LicenseCodec.SignRevocations(new RevocationPayload(DateTimeOffset.UtcNow, ids), key, Need(o, "kid")));
        output.WriteLine($"Revocation list with {ids.Length} id(s) written to {o["out"]}.");
        return 0;
    }

    private static int Inspect(string file, TextWriter output)
    {
        var env = JsonSerializer.Deserialize<LicenseEnvelope>(File.ReadAllText(file)) ?? throw new ArgumentException("Not a license file.");
        var b64 = env.Payload.Replace('-', '+').Replace('_', '/');
        var bytes = Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '='));
        output.WriteLine($"format {env.Format}, key {env.Kid}");
        output.WriteLine(JsonSerializer.Serialize(JsonDocument.Parse(bytes).RootElement, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
