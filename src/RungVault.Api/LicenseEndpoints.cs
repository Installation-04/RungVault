using System.Net.Http.Json;
using RungVault.Domain.Licensing;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Licensing;

namespace RungVault.Api;

public sealed record LicenseTextDto(string Text);
public sealed record ActivateDto(string? Code);

public static class LicenseEndpoints
{
    private static object View(LicenseStatus s, LicenseService svc, LicenseOptions o, int users, int clients, int devices, int seats) => new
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
        limits = new { users = s.Limits.Users, clients = s.Limits.Clients, devices = s.Limits.Devices, concurrent = s.Limits.Concurrent },
        usage = new { users, clients, devices, concurrent = seats },
        modules = s.Modules.Order().ToArray(),
        keysConfigured = o.Keys.Count > 0,
        onlineActivation = o.ActivationUrl.Length > 0,
        activationHost = o.ActivationUrl.Length > 0 && Uri.TryCreate(o.ActivationUrl, UriKind.Absolute, out var u) ? u.Host : null,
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

        api.MapGet("", async (Authz z, LicenseService svc, LicenseOptions o, LicenseGate gate, SeatTracker seatTracker) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            return Results.Ok(View(svc.Status(), svc, o, await gate.UsageAsync(LimitKind.Users), await gate.UsageAsync(LimitKind.Clients), await gate.UsageAsync(LimitKind.Devices), seatTracker.Count()));
        });
        api.MapPost("", async (LicenseTextDto d, Authz z, LicenseService svc, LicenseOptions o, LicenseGate gate, SeatTracker seatTracker, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var r = svc.Import(d.Text ?? "");
            if (!r.Ok) return Results.Json(new { code = "license_" + r.Error.ToString().ToLowerInvariant(), message = Message(r.Error) }, statusCode: 422);
            await audit.LogAsync(await z.UserAsync(), "license.import", details: $"{r.Status.License?.Id} {r.Status.License?.Customer}");
            return Results.Ok(View(r.Status, svc, o, await gate.UsageAsync(LimitKind.Users), await gate.UsageAsync(LimitKind.Clients), await gate.UsageAsync(LimitKind.Devices), seatTracker.Count()));
        });
        // Online activation: the administrator types the activation code from the purchase; the application sends it, with the
        // installation identifier, edition and version (nothing else), to the vendor's service and imports the license it returns.
        // This is the only call RungVault makes for licensing, and only when this button is used.
        api.MapPost("/activate", async (ActivateDto d, Authz z, LicenseService svc, LicenseOptions o, LicenseGate gate, SeatTracker seatTracker, ISyncHttp http, IHostEnvironment env, AuditService audit, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (o.ActivationUrl.Length == 0)
                return Results.Json(new { code = "license_online_unavailable", message = "Online activation is not available." }, statusCode: 409);
            var code = (d.Code ?? "").Trim();
            if (code.Length is < 4 or > 200) return Results.Json(new { code = "license_online_code", message = "Enter the activation code." }, statusCode: 422);
            if (!Uri.TryCreate(o.ActivationUrl, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && !env.IsDevelopment()))
                return Results.Json(new { code = "license_online_unavailable", message = "The activation address must use HTTPS." }, statusCode: 409);
            string text;
            try
            {
                using var client = http.Create(o.ActivationUrl);
                client.Timeout = TimeSpan.FromSeconds(30);
                var res = await client.PostAsJsonAsync(url, new { code, installationId = svc.InstallationId(), edition = svc.Edition, product = "RungVault", version = ProductInfo.Version }, ct);
                var body = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode)
                {
                    string? msg = null;
                    try { msg = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("message").GetString(); } catch (Exception e) when (e is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException) { /* no message */ }
                    return Results.Json(new { code = "license_online_rejected", message = msg ?? "The activation code was refused." }, statusCode: 422);
                }
                text = System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("license").GetString() ?? "";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.Json(new { code = "license_online_network", message = "The activation service could not be reached or answered unexpectedly." }, statusCode: 502);
            }
            var r = svc.Import(text);
            if (!r.Ok) return Results.Json(new { code = "license_" + r.Error.ToString().ToLowerInvariant(), message = Message(r.Error) }, statusCode: 422);
            await audit.LogAsync(await z.UserAsync(), "license.activate", details: $"online {r.Status.License?.Id} {r.Status.License?.Customer}");
            return Results.Ok(View(r.Status, svc, o, await gate.UsageAsync(LimitKind.Users), await gate.UsageAsync(LimitKind.Clients), await gate.UsageAsync(LimitKind.Devices), seatTracker.Count()));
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
