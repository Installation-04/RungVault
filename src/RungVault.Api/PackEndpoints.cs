using System.Text.RegularExpressions;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Backup;

namespace RungVault.Api;

public sealed record PackExportDto(List<Guid>? ClientIds, string? Password);

/// <summary>Moving customers between installations with a password-protected file (.rvpack), without a server.</summary>
public static partial class PackEndpoints
{
    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sha();

    public static void MapPackEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/rvpack");

        api.MapPost("/export", async (PackExportDto d, Authz z, RungVaultDb db, IBlobStore blobs, AuditService audit, HttpContext http, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            if ((d.Password ?? "").Length < RvPack.MinPasswordLength) return Results.BadRequest(new { code = "password_too_short", min = RvPack.MinPasswordLength });
            var wanted = (d.ClientIds ?? []).Distinct().ToList();
            if (wanted.Count == 0) return Results.BadRequest(new { code = "no_clients" });
            // Customers outside the account's scope read as missing, like everywhere else.
            if (z.Allowed is not null && wanted.Any(c => !z.Allowed.Contains(c))) return Results.NotFound();
            var user = (await z.UserAsync())!;
            var temp = Path.Combine(Path.GetTempPath(), "rvpack-out-" + Guid.NewGuid().ToString("N"));
            await using (var f = File.Create(temp)) await RvPack.ExportAsync(db, blobs, wanted, d.Password!, f, ct);
            await audit.LogAsync(user, "rvpack.export", details: $"{wanted.Count} customer(s)", ct: ct);
            var stream = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.DeleteOnClose);
            return Results.File(stream, "application/octet-stream", $"rungvault-{DateTime.UtcNow:yyyyMMdd-HHmmss}{RvPack.Extension}");
        });

        // Raw body = the package; the password travels in a header so it never lands in a URL or a log line.
        // Importing a package creates data and needs the "connected" module; exporting never does.
        api.MapGroup("").RequireModule(RungVault.Domain.Licensing.LicenseModules.Connected).MapPost("/import", async (HttpRequest req, Authz z, RungVaultDb db, IBlobStore blobs, AuditService audit, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var password = req.Headers["X-RvPack-Password"].ToString();
            if (password.Length == 0) return Results.BadRequest(new { code = "password_required" });
            var user = (await z.UserAsync())!;
            var temp = Path.Combine(Path.GetTempPath(), "rvpack-in-" + Guid.NewGuid().ToString("N"));
            try
            {
                await using (var f = File.Create(temp)) await req.Body.CopyToAsync(f, ct);
                RvPack.Opened pack;
                await using (var src = File.OpenRead(temp))
                {
                    try { pack = await RvPack.OpenAsync(src, password, ct); }
                    catch (BackupException e)
                    {
                        return Results.Json(new { code = e.Code.ToString(), message = e.Message }, statusCode: e.Code == BackupError.WrongPassword ? StatusCodes.Status403Forbidden : StatusCodes.Status422UnprocessableEntity);
                    }
                }
                using (pack)
                {
                    foreach (var e in pack.Zip.Entries.Where(e => e.FullName.StartsWith("blobs/", StringComparison.Ordinal)))
                    {
                        var sha = e.FullName["blobs/".Length..];
                        if (!Sha().IsMatch(sha)) continue;
                        await using var s = e.Open();
                        if (await blobs.PutAsync(s, ct) != sha) return Results.Json(new { code = "hash_mismatch" }, statusCode: StatusCodes.Status422UnprocessableEntity);
                    }
                    var counts = new Dictionary<string, int>();
                    foreach (var op in (await pack.OpsAsync(ct)).Take(200_000))
                    {
                        var r = await SyncEndpoints.ApplyAsync(new PushOp(op.Type, op.Data), user, z, db, blobs, ct);
                        counts[r.Status] = counts.GetValueOrDefault(r.Status) + 1;
                    }
                    await audit.LogAsync(user, "rvpack.import", details: string.Join(", ", counts.Select(c => $"{c.Value} {c.Key}")), ct: ct);
                    return Results.Ok(new { counts });
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }).DisableAntiforgery();
    }
}
