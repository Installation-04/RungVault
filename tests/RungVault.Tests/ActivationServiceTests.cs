using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RungVault.ActivationService;
using RungVault.Domain.Licensing;

namespace RungVault.Tests;

/// <summary>The reference activation service, hosted in memory with a throw-away key and database.</summary>
public sealed class ServiceHost : IDisposable
{
    public const string AdminToken = "admin-token-for-tests-0123456789";
    public const string WebhookSecret = "webhook-secret-for-tests-0123456789";
    public readonly (string PrivateKey, string PublicKey) Keys = LicenseCodec.GenerateKeyPair();
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "rv-act-" + Guid.NewGuid().ToString("N"));
    public readonly WebApplicationFactory<ActivationHost> Factory;
    public IReadOnlyDictionary<string, byte[]> Trusted => new Dictionary<string, byte[]> { ["test"] = Convert.FromBase64String(Keys.PublicKey) };

    public ServiceHost(bool webhook = true)
    {
        Directory.CreateDirectory(Dir);
        var settings = new Dictionary<string, string?>
        {
            ["Activation:Kid"] = "test",
            ["Activation:PrivateKey"] = Keys.PrivateKey,
            ["Activation:DbPath"] = Path.Combine(Dir, "activation.db"),
            ["Activation:AdminToken"] = AdminToken,
            ["Activation:WebhookSecret"] = webhook ? WebhookSecret : "",
            ["Activation:Plans:server-only:Tier"] = "Server",
            ["Activation:Plans:server-only:Edition"] = "server",
            ["Activation:Plans:server-only:Modules:0"] = "connected",
            ["Activation:Plans:server-only:MaxActivations"] = "1",
        };
        Factory = new WebApplicationFactory<ActivationHost>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings)));
    }

    public HttpClient Admin()
    {
        var c = Factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", AdminToken);
        return c;
    }

    public async Task<string> NewCodeAsync(string plan = "pro", string customer = "Customer A")
    {
        var r = await Admin().PostAsJsonAsync("/admin/codes", new { customer, plan });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
    }

    public Task<HttpResponseMessage> ActivateAsync(string code, string installation = "0123456789abcdef0123456789abcdef", string edition = "server") =>
        Factory.CreateClient().PostAsJsonAsync("/activate", new { code, installationId = installation, edition, product = "RungVault", version = "0.1.0" });

    public void Dispose()
    {
        Factory.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
    }
}

public sealed class ActivationServiceTests : IDisposable
{
    private readonly List<ServiceHost> _hosts = [];
    public void Dispose() { foreach (var h in _hosts) h.Dispose(); }
    private ServiceHost Host(bool webhook = true) { var h = new ServiceHost(webhook); _hosts.Add(h); return h; }

    private static async Task<LicensePayload> LicenseOf(HttpResponseMessage r, ServiceHost h)
    {
        r.EnsureSuccessStatusCode();
        var text = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("license").GetString()!;
        var v = LicenseCodec.Verify(text, h.Trusted);
        Assert.True(v.Ok);
        return v.Value!;
    }

    [Fact]
    public async Task A_code_gives_a_signed_license_bound_to_the_installation_with_the_plan_terms()
    {
        var h = Host();
        var code = await h.NewCodeAsync("pro", "Customer A");
        Assert.Matches("^[A-Z2-9]{4}(-[A-Z2-9]{4}){3}$", code);

        var lic = await LicenseOf(await h.ActivateAsync(code), h);
        Assert.Equal("Customer A", lic.Customer);
        Assert.Equal("Pro", lic.Tier);
        Assert.Equal(LicenseKinds.Perpetual, lic.Kind);
        Assert.Equal([LicenseModules.Connected], lic.Modules);
        Assert.Equal(new LicenseLimits(10, 10, 300, 5), lic.Limits);
        Assert.Equal("0123456789abcdef0123456789abcdef", lic.InstallationId);
        Assert.Null(lic.Expires);
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(12), lic.MaintenanceUntil);

        // Typed any way a person might: lower case, spaces, no dashes.
        var typed = code.Replace("-", " ").ToLowerInvariant();
        Assert.Equal(lic.Id, (await LicenseOf(await h.ActivateAsync(typed), h)).Id);
    }

    [Fact]
    public async Task A_subscription_plan_ends_after_its_term()
    {
        var h = Host();
        var lic = await LicenseOf(await h.ActivateAsync(await h.NewCodeAsync("pro-subscription")), h);
        Assert.Equal(LicenseKinds.Subscription, lic.Kind);
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(12), lic.Expires);
        Assert.Null(lic.MaintenanceUntil);
    }

    [Fact]
    public async Task Re_activating_the_same_installation_is_free_and_new_installations_are_counted()
    {
        var h = Host();
        var code = await h.NewCodeAsync("starter"); // two installations allowed
        var a = await LicenseOf(await h.ActivateAsync(code, "aaaaaaaaaaaaaaaaaaaaaaaa"), h);
        var again = await LicenseOf(await h.ActivateAsync(code, "aaaaaaaaaaaaaaaaaaaaaaaa"), h);
        Assert.Equal(a.Id, again.Id);
        var b = await LicenseOf(await h.ActivateAsync(code, "bbbbbbbbbbbbbbbbbbbbbbbb"), h);
        Assert.NotEqual(a.Id, b.Id);

        var third = await h.ActivateAsync(code, "cccccccccccccccccccccccc");
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        Assert.Contains("number of installations", (await third.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        // The first two still work after the refusal.
        Assert.Equal(b.Id, (await LicenseOf(await h.ActivateAsync(code, "bbbbbbbbbbbbbbbbbbbbbbbb"), h)).Id);
    }

    [Fact]
    public async Task Bad_requests_unknown_revoked_and_wrong_edition_codes_are_refused_without_using_up_a_place()
    {
        var h = Host();
        Assert.Equal(HttpStatusCode.NotFound, (await h.ActivateAsync("ZZZZ-ZZZZ-ZZZZ-ZZZZ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.ActivateAsync("abc")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.ActivateAsync("ZZZZ-ZZZZ-ZZZZ-ZZZZ", installation: "short")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.ActivateAsync("ZZZZ-ZZZZ-ZZZZ-ZZZZ", edition: "cloud")).StatusCode);
        var wrongProduct = await h.Factory.CreateClient().PostAsJsonAsync("/activate", new { code = "ZZZZ-ZZZZ-ZZZZ-ZZZZ", installationId = "0123456789abcdef0123456789abcdef", edition = "server", product = "Other", version = "1" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongProduct.StatusCode);

        // A code for the server edition refuses the Windows app, and that refusal does not use the single place.
        var code = await h.NewCodeAsync("server-only");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await h.ActivateAsync(code, edition: "local")).StatusCode);
        Assert.Equal("server", (await LicenseOf(await h.ActivateAsync(code, edition: "server"), h)).Edition);

        // Revoked codes stop working, and work again when restored.
        var admin = h.Admin();
        var id = (await admin.GetFromJsonAsync<JsonElement>("/admin/codes")).EnumerateArray().First().GetProperty("id").GetInt64();
        (await admin.PostAsync($"/admin/codes/{id}/revoke", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await h.ActivateAsync(code)).StatusCode);
        (await admin.PostAsync($"/admin/codes/{id}/restore", null)).EnsureSuccessStatusCode();
        (await h.ActivateAsync(code)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task The_administration_needs_the_token_and_never_shows_a_plain_code()
    {
        var h = Host();
        var code = await h.NewCodeAsync();
        await h.ActivateAsync(code);

        var anon = h.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/admin/codes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/admin/codes", new { customer = "x", plan = "pro" })).StatusCode);
        var wrong = h.Factory.CreateClient();
        wrong.DefaultRequestHeaders.Authorization = new("Bearer", "not-the-token-not-the-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync("/admin/codes")).StatusCode);

        var list = await h.Admin().GetStringAsync("/admin/codes");
        Assert.DoesNotContain(code, list);
        Assert.DoesNotContain(ActivationStore.Normalize(code), list);
        var row = JsonDocument.Parse(list).RootElement.EnumerateArray().Single();
        Assert.Equal(1, row.GetProperty("installations").GetInt32());
        var detail = await h.Admin().GetFromJsonAsync<JsonElement>($"/admin/codes/{row.GetProperty("id").GetInt64()}");
        Assert.Equal("0123456789abcdef0123456789abcdef", detail.GetProperty("activations")[0].GetProperty("installationId").GetString());

        var bad = await h.Admin().PostAsJsonAsync("/admin/codes", new { customer = "x", plan = "nope" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Admin().PostAsJsonAsync("/admin/codes", new { customer = "", plan = "pro" })).StatusCode);
    }

    private static async Task<HttpResponseMessage> Webhook(ServiceHost h, object body, string? secret = null)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        var sig = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret ?? ServiceHost.WebhookSecret), bytes));
        var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/purchase") { Content = new ByteArrayContent(bytes) };
        req.Headers.Add("X-Signature", sig);
        return await h.Factory.CreateClient().SendAsync(req);
    }

    [Fact]
    public async Task The_purchase_webhook_creates_one_code_per_order_and_only_for_a_valid_signature()
    {
        var h = Host();
        var first = await Webhook(h, new { orderId = "ORD-1", customer = "Customer B", plan = "pro" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var code = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        Assert.Equal("Customer B", (await LicenseOf(await h.ActivateAsync(code), h)).Customer);

        var retry = await Webhook(h, new { orderId = "ORD-1", customer = "Customer B", plan = "pro" });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.DoesNotContain("code\":", await retry.Content.ReadAsStringAsync());
        Assert.Single(JsonDocument.Parse(await h.Admin().GetStringAsync("/admin/codes")).RootElement.EnumerateArray());

        Assert.Equal(HttpStatusCode.Unauthorized, (await Webhook(h, new { orderId = "ORD-2", customer = "C", plan = "pro" }, secret: "another-secret-another-secret")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook(h, new { customer = "C", plan = "pro" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook(h, new { orderId = "ORD-3", customer = "C", plan = "unknown" })).StatusCode);
        Assert.Single(JsonDocument.Parse(await h.Admin().GetStringAsync("/admin/codes")).RootElement.EnumerateArray());

        var off = Host(webhook: false);
        Assert.Equal(HttpStatusCode.NotFound, (await Webhook(off, new { orderId = "ORD-1", customer = "C", plan = "pro" })).StatusCode);
    }

    [Fact]
    public async Task The_revocation_list_names_every_license_issued_under_a_revoked_code()
    {
        var h = Host();
        var kept = await LicenseOf(await h.ActivateAsync(await h.NewCodeAsync("starter", "Kept"), "kkkkkkkkkkkkkkkkkkkkkkkk"), h);
        var code = await h.NewCodeAsync("starter", "Lost");
        var a = await LicenseOf(await h.ActivateAsync(code, "aaaaaaaaaaaaaaaaaaaaaaaa"), h);
        var b = await LicenseOf(await h.ActivateAsync(code, "bbbbbbbbbbbbbbbbbbbbbbbb"), h);
        var lostId = (await h.Admin().GetFromJsonAsync<JsonElement>("/admin/codes")).EnumerateArray().First(c => c.GetProperty("customer").GetString() == "Lost").GetProperty("id").GetInt64();
        (await h.Admin().PostAsync($"/admin/codes/{lostId}/revoke", null)).EnsureSuccessStatusCode();

        var list = LicenseCodec.VerifyRevocations(await h.Admin().GetStringAsync("/admin/revocations"), h.Trusted);
        Assert.True(list.Ok);
        Assert.Equal(new[] { a.Id, b.Id }.Order(), list.Value!.Ids.Order());
        Assert.DoesNotContain(kept.Id, list.Value.Ids);
    }

    [Fact]
    public async Task The_service_refuses_to_start_without_a_key_or_a_real_admin_token()
    {
        using var noKey = new WebApplicationFactory<ActivationHost>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Activation:Kid"] = "test",
            ["Activation:AdminToken"] = ServiceHost.AdminToken,
            ["Activation:DbPath"] = Path.Combine(Path.GetTempPath(), "rv-act-x-" + Guid.NewGuid().ToString("N"), "a.db"),
        })));
        Assert.ThrowsAny<Exception>(() => noKey.CreateClient());

        using var shortToken = new WebApplicationFactory<ActivationHost>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Activation:Kid"] = "test",
            ["Activation:PrivateKey"] = LicenseCodec.GenerateKeyPair().PrivateKey,
            ["Activation:AdminToken"] = "short",
            ["Activation:DbPath"] = Path.Combine(Path.GetTempPath(), "rv-act-y-" + Guid.NewGuid().ToString("N"), "a.db"),
        })));
        Assert.ThrowsAny<Exception>(() => shortToken.CreateClient());
        await Task.CompletedTask;
    }

    private sealed class ServiceHttp(ServiceHost host) : RungVault.Api.ISyncHttp
    {
        // A new client per call, as the real factory does: the application sets a timeout and disposes it.
        public HttpClient Create(string serverUrl) => host.Factory.CreateClient();
    }

    [Fact]
    public async Task The_application_activates_online_against_this_service_end_to_end()
    {
        var h = Host();
        var code = await h.NewCodeAsync("pro", "Customer A");
        using var app = new TestApp(
            extraSettings: new Dictionary<string, string?>
            {
                ["RungVault:License:PublicKeys:test"] = h.Keys.PublicKey,
                ["RungVault:License:ActivationUrl"] = "https://activation.example.test/activate",
            },
            services: sv => sv.AddSingleton<RungVault.Api.ISyncHttp>(new ServiceHttp(h)));
        var admin = await app.AdminAsync();

        var r = await admin.PostAsJsonAsync("/api/license/activate", new { code });
        r.EnsureSuccessStatusCode();
        var s = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("licensed", s.GetProperty("state").GetString());
        Assert.Equal("Customer A", s.GetProperty("customer").GetString());
        Assert.True(s.GetProperty("boundToInstallation").GetBoolean());
        Assert.Equal(10, s.GetProperty("limits").GetProperty("users").GetInt32());
        Assert.Contains(s.GetProperty("modules").EnumerateArray(), m => m.GetString() == "connected");

        // The service saw the installation of this application.
        var detail = await h.Admin().GetFromJsonAsync<JsonElement>("/admin/codes");
        Assert.Equal(1, detail[0].GetProperty("installations").GetInt32());

        // An unknown code comes back to the user as a refusal, not a crash.
        var bad = await admin.PostAsJsonAsync("/api/license/activate", new { code = "ZZZZ-ZZZZ-ZZZZ-ZZZZ" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        Assert.Contains("not recognized", (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }
}
