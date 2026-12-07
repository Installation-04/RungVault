using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RungVault.Domain.Licensing;

namespace RungVault.ActivationService;

public sealed record ActivateRequest(string? Code, string? InstallationId, string? Edition, string? Product, string? Version);
public sealed record CreateCodeRequest(string? Customer, string? Plan, string? OrderId);
public sealed record PurchaseWebhook(string? OrderId, string? Customer, string? Plan);

/// <summary>
/// The endpoints. The application contract is <c>POST /activate</c> (see docs/licensing-vendor.md of the RungVault repository);
/// everything under <c>/admin</c> needs the bearer token, and <c>/webhooks/purchase</c> needs a valid HMAC signature.
/// </summary>
public static class ActivationApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

        app.MapPost("/activate", (ActivateRequest d, HttpContext ctx, ActivationStore store, IOptions<ActivationOptions> o, LicenseSigner signer, ILogger<ActivationStore> log) =>
        {
            var code = d.Code?.Trim() ?? "";
            var iid = d.InstallationId?.Trim() ?? "";
            var edition = (d.Edition ?? "").Trim().ToLowerInvariant();
            if (code.Length is < 4 or > 200 || !IsInstallationId(iid) || edition is not (Editions.Local or Editions.Server) || d.Product != "RungVault")
                return Results.Json(new { message = "Invalid request." }, statusCode: 400);
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var (outcome, row, licenseId) = store.Activate(code, iid, edition, (d.Version ?? "").Trim()[..Math.Min(40, (d.Version ?? "").Trim().Length)], ip);
            log.LogInformation("activation {Outcome} code#{Code} installation {Installation} edition {Edition} ip {Ip}", outcome, row?.Id, iid, edition, ip);
            switch (outcome)
            {
                case ActivateOutcome.UnknownCode: return Results.Json(new { message = "This activation code is not recognized." }, statusCode: 404);
                case ActivateOutcome.Revoked: return Results.Json(new { message = "This activation code is no longer valid." }, statusCode: 403);
                case ActivateOutcome.WrongEdition: return Results.Json(new { message = $"This code is for the {row!.Edition} edition." }, statusCode: 422);
                case ActivateOutcome.TooManyInstallations:
                    return Results.Json(new { message = "This code has reached its number of installations. Contact your vendor to move it." }, statusCode: 409);
            }
            var payload = new LicensePayload
            {
                Id = licenseId!,
                Customer = row!.CustomerRef,
                Kind = row.Kind,
                Edition = row.Edition,
                Tier = row.Tier,
                Modules = row.Modules.Length == 0 ? [] : row.Modules.Split(','),
                Limits = new LicenseLimits(row.Users, row.Clients, row.Devices, row.Concurrent),
                Issued = DateTimeOffset.UtcNow,
                Expires = row.ExpiresOn is { } e ? DateOnly.ParseExact(e, "yyyy-MM-dd") : null,
                MaintenanceUntil = row.MaintenanceUntil is { } m ? DateOnly.ParseExact(m, "yyyy-MM-dd") : null,
                InstallationId = iid,
            };
            return Results.Ok(new { license = signer.Sign(payload) });
        }).RequireRateLimiting("activate");

        var admin = app.MapGroup("/admin").AddEndpointFilter(async (ctx, next) =>
        {
            var token = ctx.HttpContext.RequestServices.GetRequiredService<IOptions<ActivationOptions>>().Value.AdminToken;
            var header = ctx.HttpContext.Request.Headers.Authorization.ToString();
            return token.Length >= 16 && Constant(header, "Bearer " + token) ? await next(ctx) : Results.Unauthorized();
        });

        admin.MapPost("/codes", (CreateCodeRequest d, ActivationStore store, IOptions<ActivationOptions> o) => CreateCode(d.Customer, d.Plan, d.OrderId, store, o.Value));
        admin.MapGet("/codes", (ActivationStore store) => Results.Ok(store.List().Select(Summary)));
        admin.MapGet("/codes/{id:long}", (long id, ActivationStore store) =>
            store.Get(id) is { } c ? Results.Ok(new { code = Summary(c), activations = store.Activations(id) }) : Results.NotFound());
        admin.MapPost("/codes/{id:long}/revoke", (long id, ActivationStore store) => store.SetRevoked(id, true) ? Results.NoContent() : Results.NotFound());
        admin.MapPost("/codes/{id:long}/restore", (long id, ActivationStore store) => store.SetRevoked(id, false) ? Results.NoContent() : Results.NotFound());
        // A signed list of every license issued under a revoked code: send it to installations that have no Internet.
        admin.MapGet("/revocations", (ActivationStore store, LicenseSigner signer) =>
            Results.Content(signer.SignRevocations(store.RevokedLicenseIds()), "application/json"));

        // Called by the glue between the payment provider and this service. The body is signed so nobody else can mint codes.
        app.MapPost("/webhooks/purchase", async (HttpRequest req, ActivationStore store, IOptions<ActivationOptions> o) =>
        {
            var opts = o.Value;
            if (opts.WebhookSecret.Length < 16) return Results.NotFound();
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            var body = ms.ToArray();
            var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(opts.WebhookSecret), body));
            if (!Constant(req.Headers["X-Signature"].ToString().Trim().ToLowerInvariant(), expected)) return Results.Unauthorized();
            PurchaseWebhook? d;
            try { d = JsonSerializer.Deserialize<PurchaseWebhook>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (JsonException) { return Results.BadRequest(new { message = "Invalid body." }); }
            if (d is null || string.IsNullOrWhiteSpace(d.OrderId)) return Results.BadRequest(new { message = "orderId is required." });
            return CreateCode(d.Customer, d.Plan, d.OrderId, store, opts);
        });
    }

    private static IResult CreateCode(string? customer, string? plan, string? orderId, ActivationStore store, ActivationOptions o)
    {
        if (string.IsNullOrWhiteSpace(customer) || customer.Length > 200) return Results.BadRequest(new { message = "customer is required (200 characters at most)." });
        if (plan is null || !o.Plans.TryGetValue(plan, out var terms)) return Results.BadRequest(new { message = $"Unknown plan. Known: {string.Join(", ", o.Plans.Keys)}." });
        var code = store.CreateCode(new(customer.Trim(), plan, terms, DateOnly.FromDateTime(DateTime.UtcNow), string.IsNullOrWhiteSpace(orderId) ? null : orderId.Trim()));
        // A repeated order id means the provider retried: the code exists already and is not shown again.
        return code is null ? Results.Json(new { message = "A code was already created for this order." }, statusCode: 200) : Results.Created("/admin/codes", new { code });
    }

    private static object Summary(CodeRow c) => new
    {
        c.Id,
        customer = c.CustomerRef,
        c.Plan,
        c.Tier,
        c.Edition,
        c.Kind,
        c.Modules,
        c.Users,
        c.Clients,
        c.Devices,
        c.Concurrent,
        c.ExpiresOn,
        c.MaintenanceUntil,
        c.MaxActivations,
        installations = c.Activations,
        c.Revoked,
        c.CreatedAt,
        c.OrderId,
    };

    private static bool IsInstallationId(string s) => s.Length is >= 16 and <= 64 && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');

    private static bool Constant(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>Signs with the private key, which comes from configuration (a secret), never from the repository.</summary>
public sealed class LicenseSigner : IDisposable
{
    private readonly ECDsa _key;
    private readonly string _kid;

    public LicenseSigner(IOptions<ActivationOptions> options)
    {
        var o = options.Value;
        var b64 = !string.IsNullOrWhiteSpace(o.PrivateKey) ? o.PrivateKey
            : !string.IsNullOrWhiteSpace(o.PrivateKeyFile) ? File.ReadAllText(o.PrivateKeyFile).Trim()
            : throw new InvalidOperationException("Set Activation:PrivateKey (or Activation:PrivateKeyFile).");
        if (string.IsNullOrWhiteSpace(o.Kid)) throw new InvalidOperationException("Set Activation:Kid to the id of the key (for example k2).");
        _kid = o.Kid;
        _key = LicenseCodec.LoadPrivateKey(b64);
    }

    public string Sign(LicensePayload p) => LicenseCodec.Sign(p, _key, _kid);

    public string SignRevocations(IEnumerable<string> ids) => LicenseCodec.SignRevocations(new RevocationPayload(DateTimeOffset.UtcNow, ids.ToArray()), _key, _kid);

    public void Dispose() => _key.Dispose();
}
