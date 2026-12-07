using RungVault.Domain.Licensing;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Licensing;

namespace RungVault.Api;

public sealed record LicenseTextDto(string Text);

public static class LicenseEndpoints
{
    private static object View(LicenseStatus s, LicenseService svc, LicenseOptions o, int users, int clients, int devices) => new
    {
        state = s.State.ToString().ToLowerInvariant(),
        problem = s.Problem.ToString().ToLowerInvariant(),
        edition = svc.Edition,
        installationId = svc.InstallationId(),
        licenseId = s.License?.Id,
        customer = s.License?.Customer,
        kind = s.License?.Kind,
        tier = s.License?.Tier,
        licenseEdition = s.License?.Edition,
        expires = s.License?.Expires?.ToString("yyyy-MM-dd"),
        maintenanceUntil = s.License?.MaintenanceUntil?.ToString("yyyy-MM-dd"),
        boundToInstallation = s.License?.InstallationId is { Length: > 0 },
        daysLeft = s.DaysLeft,
        expiringSoon = s.ExpiringSoon,
        limits = new { users = s.Limits.Users, clients = s.Limits.Clients, devices = s.Limits.Devices },
        usage = new { users, clients, devices },
        modules = s.Modules.Order().ToArray(),
        keysConfigured = o.Keys.Count > 0,
        releaseDate = ProductInfo.ReleaseDate.ToString("yyyy-MM-dd"),
    };

    private static string Message(ImportError e) => e switch
    {
        ImportError.Malformed => "This is not a RungVault license file.",
        ImportError.WrongFormat => "This file is not a license (it may be another kind of RungVault file).",
        ImportError.UnknownKey => "This license was signed with a key this version does not trust.",
        ImportError.BadSignature => "The signature of this license is not valid. The file may be damaged or altered.",
        ImportError.Revoked => "This license has been revoked.",
        ImportError.WrongInstallation => "This license was issued for another installation.",
        ImportError.WrongEdition => "This license is for another edition (Windows app or Server).",
        ImportError.MaintenanceEnded => "The maintenance of this license ended before the release date of this version. Renew it to use this version.",
        _ => "Invalid license.",
    };

    public static void MapLicenseEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/license");

        api.MapGet("", async (Authz z, LicenseService svc, LicenseOptions o, LicenseGate gate) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            return Results.Ok(View(svc.Status(), svc, o, await gate.UsageAsync(LimitKind.Users), await gate.UsageAsync(LimitKind.Clients), await gate.UsageAsync(LimitKind.Devices)));
        });
        api.MapPost("", async (LicenseTextDto d, Authz z, LicenseService svc, LicenseOptions o, LicenseGate gate, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var r = svc.Import(d.Text ?? "");
            if (!r.Ok) return Results.Json(new { code = "license_" + r.Error.ToString().ToLowerInvariant(), message = Message(r.Error) }, statusCode: 422);
            await audit.LogAsync(await z.UserAsync(), "license.import", details: $"{r.Status.License?.Id} {r.Status.License?.Customer}");
            return Results.Ok(View(r.Status, svc, o, await gate.UsageAsync(LimitKind.Users), await gate.UsageAsync(LimitKind.Clients), await gate.UsageAsync(LimitKind.Devices)));
        });
        api.MapDelete("", async (Authz z, LicenseService svc, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            svc.Remove();
            await audit.LogAsync(await z.UserAsync(), "license.remove");
            return Results.NoContent();
        });
        api.MapPost("/revocations", async (LicenseTextDto d, Authz z, LicenseService svc, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (svc.ImportRevocations(d.Text ?? "") is not { } n)
                return Results.Json(new { code = "license_revocations_invalid", message = "This is not a valid revocation list." }, statusCode: 422);
            await audit.LogAsync(await z.UserAsync(), "license.revocations", details: $"{n} ids");
            return Results.Ok(new { count = n });
        });
        api.MapGet("/request", async (Authz z, LicenseService svc) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            return Results.File(System.Text.Encoding.UTF8.GetBytes(svc.ActivationRequest(ProductInfo.Version)), "application/json", "rungvault-activation-request.json");
        });
    }
}
