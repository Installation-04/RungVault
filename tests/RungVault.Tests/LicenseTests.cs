using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using RungVault.Domain.Licensing;
using RungVault.LicenseTool;

namespace RungVault.Tests;

public sealed class LicenseCodecAndPolicyTests
{
    private static readonly (string Private, string Public) Keys = LicenseCodec.GenerateKeyPair();
    private static IReadOnlyDictionary<string, byte[]> Trusted => new Dictionary<string, byte[]> { ["k1"] = Convert.FromBase64String(Keys.Public) };

    private static LicensePayload Sample() => new()
    {
        Id = "L-1",
        Customer = "Customer A",
        Modules = [LicenseModules.Connected],
        Issued = DateTimeOffset.UtcNow,
        Limits = new LicenseLimits(5, 3, 50, 4),
        Expires = new DateOnly(2027, 6, 30),
    };

    [Fact]
    public void A_signed_license_verifies_and_keeps_every_field()
    {
        using var key = LicenseCodec.LoadPrivateKey(Keys.Private);
        var r = LicenseCodec.Verify(LicenseCodec.Sign(Sample(), key, "k1"), Trusted);
        Assert.True(r.Ok);
        Assert.Equal("L-1", r.Value!.Id);
        Assert.Equal(new DateOnly(2027, 6, 30), r.Value.Expires);
        Assert.Equal(50, r.Value.Limits.Devices);
        Assert.Equal(4, r.Value.Limits.Concurrent); // floating seats travel in the signed payload
        Assert.Equal([LicenseModules.Connected], r.Value.Modules);
    }

    [Fact]
    public void Altered_unsigned_foreign_and_wrong_kind_files_are_refused()
    {
        using var key = LicenseCodec.LoadPrivateKey(Keys.Private);
        var text = LicenseCodec.Sign(Sample(), key, "k1");

        // Swap the payload for a bigger license while keeping the signature.
        using var key2 = LicenseCodec.LoadPrivateKey(LicenseCodec.GenerateKeyPair().PrivateKey);
        var other = JsonDocument.Parse(LicenseCodec.Sign(Sample() with { Limits = new(null, null, null) }, key2, "k1")).RootElement;
        var original = JsonDocument.Parse(text).RootElement;
        var forged = JsonSerializer.Serialize(new { format = "rungvault-license", kid = "k1", payload = other.GetProperty("payload").GetString(), signature = original.GetProperty("signature").GetString() });
        Assert.Equal(VerifyError.BadSignature, LicenseCodec.Verify(forged, Trusted).Error);

        // Signed by a key nobody trusts.
        Assert.Equal(VerifyError.BadSignature, LicenseCodec.Verify(LicenseCodec.Sign(Sample(), key2, "k1"), Trusted).Error);
        Assert.Equal(VerifyError.UnknownKey, LicenseCodec.Verify(LicenseCodec.Sign(Sample(), key, "k9"), Trusted).Error);
        Assert.Equal(VerifyError.Malformed, LicenseCodec.Verify("not json", Trusted).Error);
        Assert.Equal(VerifyError.Malformed, LicenseCodec.Verify("{}", Trusted).Error);

        // A revocation list is not a license.
        var rev = LicenseCodec.SignRevocations(new RevocationPayload(DateTimeOffset.UtcNow, ["L-1"]), key, "k1");
        Assert.Equal(VerifyError.WrongFormat, LicenseCodec.Verify(rev, Trusted).Error);
        Assert.True(LicenseCodec.VerifyRevocations(rev, Trusted).Ok);
    }

    private static LicensePolicy.Context Ctx(string today = "2026-06-01", string edition = "server", string install = "inst-1", string release = "2026-01-01", string? trial = null, bool revoked = false) =>
        new(DateOnly.Parse(today), edition, install, DateOnly.Parse(release), trial is null ? null : DateOnly.Parse(trial), revoked);

    [Fact]
    public void Without_a_license_the_trial_lasts_thirty_days_then_the_community_ceilings_apply()
    {
        var first = LicensePolicy.Evaluate(null, Ctx(trial: "2026-06-01"));
        Assert.Equal(LicenseState.Trial, first.State);
        Assert.Equal(30, first.DaysLeft);
        Assert.Null(first.Limits.Clients);
        Assert.Contains(LicenseModules.Connected, first.Modules);

        Assert.Equal(LicenseState.Trial, LicensePolicy.Evaluate(null, Ctx(today: "2026-06-30", trial: "2026-06-01")).State);
        var over = LicensePolicy.Evaluate(null, Ctx(today: "2026-07-01", trial: "2026-06-01"));
        Assert.Equal(LicenseState.Community, over.State);
        Assert.Equal(LicensePolicy.Community, over.Limits);
        Assert.Empty(over.Modules);
    }

    [Fact]
    public void A_license_runs_through_its_last_day_then_a_grace_period_then_falls_back_to_community()
    {
        var lic = Sample() with { Expires = new DateOnly(2026, 6, 30) };
        var ok = LicensePolicy.Evaluate(lic, Ctx(today: "2026-06-30"));
        Assert.Equal(LicenseState.Licensed, ok.State);
        Assert.Equal(0, ok.DaysLeft);
        Assert.True(ok.ExpiringSoon);
        Assert.Equal(5, ok.Limits.Users);

        Assert.False(LicensePolicy.Evaluate(lic, Ctx(today: "2026-04-01")).ExpiringSoon);
        Assert.True(LicensePolicy.Evaluate(lic, Ctx(today: "2026-05-01")).ExpiringSoon);

        var grace = LicensePolicy.Evaluate(lic, Ctx(today: "2026-07-30"));
        Assert.Equal(LicenseState.Grace, grace.State);
        Assert.Equal(5, grace.Limits.Users);
        Assert.Equal(0, grace.DaysLeft);

        var ended = LicensePolicy.Evaluate(lic, Ctx(today: "2026-07-31"));
        Assert.Equal(LicenseState.Community, ended.State);
        Assert.Equal(LicensePolicy.Community, ended.Limits);
        Assert.Empty(ended.Modules);
    }

    [Fact]
    public void A_perpetual_license_never_expires()
    {
        var s = LicensePolicy.Evaluate(Sample() with { Kind = LicenseKinds.Perpetual, Expires = null }, Ctx(today: "2035-01-01"));
        Assert.Equal(LicenseState.Licensed, s.State);
        Assert.Null(s.DaysLeft);
    }

    [Fact]
    public void A_license_for_another_installation_edition_or_ended_maintenance_does_not_apply()
    {
        var lic = Sample() with { Expires = null };
        Assert.Equal(LicenseProblem.WrongInstallation, LicensePolicy.Evaluate(lic with { InstallationId = "other" }, Ctx()).Problem);
        Assert.Equal(LicenseState.Licensed, LicensePolicy.Evaluate(lic with { InstallationId = "INST-1" }, Ctx()).State);
        Assert.Equal(LicenseProblem.WrongEdition, LicensePolicy.Evaluate(lic with { Edition = Editions.Local }, Ctx()).Problem);
        Assert.Equal(LicenseState.Licensed, LicensePolicy.Evaluate(lic with { Edition = Editions.Server }, Ctx()).State);

        var m = lic with { MaintenanceUntil = new DateOnly(2025, 12, 31) };
        Assert.Equal(LicenseProblem.MaintenanceEnded, LicensePolicy.Evaluate(m, Ctx(release: "2026-01-01")).Problem);
        Assert.Equal(LicenseState.Licensed, LicensePolicy.Evaluate(m, Ctx(release: "2025-12-31")).State);
    }

    [Fact]
    public void A_revoked_license_is_ignored_and_a_running_trial_still_counts()
    {
        var s = LicensePolicy.Evaluate(Sample(), Ctx(revoked: true, trial: "2026-05-25"));
        Assert.Equal(LicenseProblem.Revoked, s.Problem);
        Assert.Equal(LicenseState.Trial, s.State);
        Assert.Null(s.License);
        Assert.Equal(LicenseState.Community, LicensePolicy.Evaluate(Sample(), Ctx(revoked: true)).State);
    }
}

public sealed class LicenseToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rv-lic-" + Guid.NewGuid().ToString("N"));
    public LicenseToolTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        return (LicenseCli.Run(args, o, e), o.ToString(), e.ToString());
    }

    [Fact]
    public void Keygen_sign_activate_revoke_and_inspect_produce_files_the_application_accepts()
    {
        var kg = Run("keygen", "--kid", "k1", "--out", _dir);
        Assert.Equal(0, kg.Code);
        var pub = System.Text.RegularExpressions.Regex.Match(kg.Out, "\"([A-Za-z0-9+/=]{80,})\"").Groups[1].Value;
        var keys = new Dictionary<string, byte[]> { ["k1"] = Convert.FromBase64String(pub) };
        var key = Path.Combine(_dir, "k1.private.key");
        Assert.Equal(1, Run("keygen", "--kid", "k1", "--out", _dir).Code); // never overwrites a key

        var file = Path.Combine(_dir, "a.rvlic");
        var s = Run("sign", "--key", key, "--kid", "k1", "--customer", "Customer A", "--modules", "connected", "--users", "3", "--clients", "2",
            "--expires", "2030-01-31", "--maintenance-until", "2029-12-31", "--kind", "subscription", "--out", file);
        Assert.Equal(0, s.Code);
        var v = LicenseCodec.Verify(File.ReadAllText(file), keys);
        Assert.True(v.Ok);
        Assert.Equal(3, v.Value!.Limits.Users);
        Assert.Null(v.Value.Limits.Devices);
        Assert.Equal(LicenseKinds.Subscription, v.Value.Kind);

        Assert.Equal(1, Run("sign", "--key", key, "--kid", "k1", "--customer", "C", "--kind", "subscription", "--out", file).Code); // needs --expires
        Assert.Equal(1, Run("sign", "--key", key, "--kid", "k1", "--customer", "C", "--modules", "teleport", "--out", file).Code);

        var req = Path.Combine(_dir, "req.json");
        File.WriteAllText(req, """{"format":"rungvault-activation-request","installationId":"abc123"}""");
        var bound = Path.Combine(_dir, "b.rvlic");
        Assert.Equal(0, Run("activate", "--request", req, "--key", key, "--kid", "k1", "--customer", "Customer A", "--out", bound).Code);
        Assert.Equal("abc123", LicenseCodec.Verify(File.ReadAllText(bound), keys).Value!.InstallationId);

        var rev = Path.Combine(_dir, "r.rvrev");
        Assert.Equal(0, Run("revoke", "--key", key, "--kid", "k1", "--ids", "L-1,L-2", "--out", rev).Code);
        Assert.Equal(["L-1", "L-2"], LicenseCodec.VerifyRevocations(File.ReadAllText(rev), keys).Value!.Ids);

        var i = Run("inspect", file);
        Assert.Equal(0, i.Code);
        Assert.Contains("Customer A", i.Out);
        Assert.Equal(2, Run().Code);
        Assert.Equal(2, Run("fly").Code);
    }
}

public sealed class LicenseApiTests : IDisposable
{
    private static readonly (string Private, string Public) Keys = LicenseCodec.GenerateKeyPair();
    private readonly List<TestApp> _apps = [];
    public void Dispose() { foreach (var a in _apps) a.Dispose(); }

    private TestApp NewApp()
    {
        var a = new TestApp(extraSettings: new Dictionary<string, string?> { ["RungVault:License:PublicKeys:test"] = Keys.Public });
        _apps.Add(a);
        return a;
    }

    private static string Sign(LicensePayload p, string kid = "test", string? privateKey = null)
    {
        using var k = LicenseCodec.LoadPrivateKey(privateKey ?? Keys.Private);
        return LicenseCodec.Sign(p, k, kid);
    }

    private static LicensePayload Lic(int? users = null, int? clients = null, int? devices = null, int? expiresInDays = null, string[]? modules = null, int? concurrent = null) => new()
    {
        Id = Guid.NewGuid().ToString(),
        Customer = "Customer A",
        Issued = DateTimeOffset.UtcNow,
        Modules = modules ?? [LicenseModules.Connected],
        Limits = new LicenseLimits(users, clients, devices, concurrent),
        Expires = expiresInDays is { } d ? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(d)) : null,
    };

    private static async Task<JsonElement> StatusAsync(HttpClient http) => await http.GetFromJsonAsync<JsonElement>("/api/license");

    private static Task<HttpResponseMessage> Import(HttpClient http, string text) => http.PostAsJsonAsync("/api/license", new { text });

    private static async Task<string> CodeAsync(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

    [Fact]
    public async Task A_new_installation_is_a_thirty_day_trial_with_everything_unlocked()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var s = await StatusAsync(admin);
        Assert.Equal("trial", s.GetProperty("state").GetString());
        Assert.InRange(s.GetProperty("daysLeft").GetInt32(), 29, 30);
        Assert.Equal(JsonValueKind.Null, s.GetProperty("limits").GetProperty("clients").ValueKind);
        Assert.Contains(s.GetProperty("modules").EnumerateArray(), m => m.GetString() == "connected");
        Assert.Equal(1, s.GetProperty("usage").GetProperty("users").GetInt32());
        Assert.Equal(32, s.GetProperty("installationId").GetString()!.Length);
        Assert.Equal("server", s.GetProperty("edition").GetString());
    }

    [Fact]
    public async Task Limits_stop_creation_but_never_reading_and_each_kind_is_counted()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var r = await Import(admin, Sign(Lic(users: 2, clients: 1, devices: 1)));
        r.EnsureSuccessStatusCode();
        Assert.Equal("licensed", (await StatusAsync(admin)).GetProperty("state").GetString());

        var (client, _) = await TestApp.BuildAsync(admin); // one customer, one device
        var second = await admin.PostAsJsonAsync("/api/clients", new { name = "Customer B" });
        Assert.Equal(HttpStatusCode.PaymentRequired, second.StatusCode);
        var j = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("license_limit", j.GetProperty("code").GetString());
        Assert.Equal("clients", j.GetProperty("limit").GetString());
        Assert.Equal(1, j.GetProperty("max").GetInt32());

        var site = (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{client}/sites")).EnumerateArray().First().GetProperty("id").GetGuid();
        var panel = (await admin.GetFromJsonAsync<JsonElement>($"/api/sites/{site}/panels")).EnumerateArray().First().GetProperty("id").GetGuid();
        var device2 = await admin.PostAsJsonAsync($"/api/panels/{panel}/equipment", new { name = "PLC-02", type = "plc" });
        Assert.Equal(HttpStatusCode.PaymentRequired, device2.StatusCode);

        // Users: the administrator is the first of two.
        await app.NewUserAsync(admin, "tech", "Technician", client);
        var third = await admin.PostAsJsonAsync("/api/users", new { username = "tech2", displayName = "T2", password = TestApp.Password, role = "Technician", clientIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.PaymentRequired, third.StatusCode);

        // Reading, listing and downloading are untouched.
        (await admin.GetAsync("/api/tree")).EnsureSuccessStatusCode();
        (await admin.GetAsync("/api/clients")).EnsureSuccessStatusCode();

        // A deleted-and-deactivated user frees a seat: deactivate, then create works; reactivating is refused again.
        var users = await admin.GetFromJsonAsync<JsonElement>("/api/users");
        var techId = users.EnumerateArray().First(u => u.GetProperty("username").GetString() == "tech").GetProperty("id").GetGuid();
        (await admin.PostAsJsonAsync($"/api/users/{techId}/active", new { active = false })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/users", new { username = "tech2", displayName = "T2", password = TestApp.Password, role = "Technician", clientIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.PaymentRequired, (await admin.PostAsJsonAsync($"/api/users/{techId}/active", new { active = true })).StatusCode);
    }

    [Fact]
    public async Task Files_that_do_not_apply_are_refused_with_a_clear_code_and_change_nothing()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var good = Sign(Lic(users: 7));
        (await Import(admin, good)).EnsureSuccessStatusCode();

        Assert.Equal("license_malformed", await CodeAsync(await Import(admin, "hello")));
        Assert.Equal("license_unknownkey", await CodeAsync(await Import(admin, Sign(Lic(), kid: "nope"))));
        var other = LicenseCodec.GenerateKeyPair().PrivateKey;
        Assert.Equal("license_badsignature", await CodeAsync(await Import(admin, Sign(Lic(), privateKey: other))));
        Assert.Equal("license_wrongedition", await CodeAsync(await Import(admin, Sign(Lic() with { Edition = Editions.Local }))));
        Assert.Equal("license_wronginstallation", await CodeAsync(await Import(admin, Sign(Lic() with { InstallationId = "someone-else" }))));
        Assert.Equal("license_maintenanceended", await CodeAsync(await Import(admin, Sign(Lic() with { MaintenanceUntil = new DateOnly(2020, 1, 1) }))));

        // Nothing above replaced the license that works.
        Assert.Equal(7, (await StatusAsync(admin)).GetProperty("limits").GetProperty("users").GetInt32());
    }

    [Fact]
    public async Task A_license_bound_to_this_installation_through_the_activation_request_is_accepted()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var id = (await StatusAsync(admin)).GetProperty("installationId").GetString();
        var req = JsonDocument.Parse(await admin.GetStringAsync("/api/license/request")).RootElement;
        Assert.Equal("rungvault-activation-request", req.GetProperty("format").GetString());
        Assert.Equal(id, req.GetProperty("installationId").GetString());
        Assert.False(req.ToString().Contains("admin", StringComparison.OrdinalIgnoreCase)); // no user names in the request

        (await Import(admin, Sign(Lic() with { InstallationId = id }))).EnsureSuccessStatusCode();
        Assert.True((await StatusAsync(admin)).GetProperty("boundToInstallation").GetBoolean());
    }

    [Fact]
    public async Task Revoked_licenses_stop_applying_and_cannot_be_imported_again()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var lic = Lic(clients: 5);
        (await Import(admin, Sign(lic))).EnsureSuccessStatusCode();

        using var k = LicenseCodec.LoadPrivateKey(Keys.Private);
        var list = LicenseCodec.SignRevocations(new RevocationPayload(DateTimeOffset.UtcNow, [lic.Id]), k, "test");
        var r = await admin.PostAsJsonAsync("/api/license/revocations", new { text = list });
        r.EnsureSuccessStatusCode();
        Assert.Equal(1, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("count").GetInt32());

        var s = await StatusAsync(admin);
        Assert.Equal("revoked", s.GetProperty("problem").GetString());
        Assert.NotEqual("licensed", s.GetProperty("state").GetString());
        Assert.Equal("license_revoked", await CodeAsync(await Import(admin, Sign(lic))));
        Assert.Equal("license_revocations_invalid", await CodeAsync(await admin.PostAsJsonAsync("/api/license/revocations", new { text = Sign(Lic()) })));
    }

    [Fact]
    public async Task An_expired_license_leaves_the_data_readable_and_closes_the_connected_module()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(admin);
        // The installation is old: its evaluation period is long over.
        Directory.CreateDirectory(Path.Combine(app.Dir, "license"));
        File.WriteAllText(Path.Combine(app.Dir, "license", "trial.json"), """{"Started":"2020-01-01"}""");
        (await Import(admin, Sign(Lic(expiresInDays: -100)))).EnsureSuccessStatusCode();

        var s = await StatusAsync(admin);
        Assert.Equal("community", s.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, s.GetProperty("limits").GetProperty("clients").ValueKind);
        Assert.Empty(s.GetProperty("modules").EnumerateArray());

        // Everything created before stays, and creating more is allowed: the numbers are not limited without a license.
        Assert.Contains(client.ToString(), await admin.GetStringAsync("/api/tree"));
        (await admin.PostAsJsonAsync("/api/clients", new { name = "Customer B" })).EnsureSuccessStatusCode();

        // The connected module is closed, but looking at the status and exporting a backup still work.
        var connect = await admin.PostAsJsonAsync("/api/connection/connect", new { serverUrl = "http://example.invalid", username = "u", password = "p" });
        Assert.Equal(HttpStatusCode.PaymentRequired, connect.StatusCode);
        Assert.Equal("license_module", await CodeAsync(connect));
        (await admin.GetAsync("/api/connection/status")).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/backups", new { password = (string?)null })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task The_sync_api_and_package_import_need_the_connected_module()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        (await Import(admin, Sign(Lic(modules: [])))).EnsureSuccessStatusCode();

        var anon = app.Factory.CreateClient();
        anon.DefaultRequestHeaders.Add("X-RungVault-Sync", RungVault.Infrastructure.SyncModel.Protocol.ToString());
        var reg = await anon.PostAsJsonAsync("/api/sync/v1/devices", new { username = "admin", password = TestApp.Password, deviceName = "d" });
        Assert.Equal(HttpStatusCode.PaymentRequired, reg.StatusCode);
        Assert.Equal("license_module", await CodeAsync(reg));
        (await anon.GetAsync("/api/sync/v1/info")).EnsureSuccessStatusCode();

        var imp = await admin.PostAsync("/api/rvpack/import", new ByteArrayContent([1, 2, 3]));
        Assert.Equal(HttpStatusCode.PaymentRequired, imp.StatusCode);

        // With the module, the same registration works.
        (await Import(admin, Sign(Lic()))).EnsureSuccessStatusCode();
        (await anon.PostAsJsonAsync("/api/sync/v1/devices", new { username = "admin", password = TestApp.Password, deviceName = "d" })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Only_administrators_change_the_license_and_every_change_is_audited()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(admin);
        await app.NewUserAsync(admin, "tech", "Technician", client);
        var tech = await app.LoginAsync("tech");

        Assert.Equal(HttpStatusCode.Forbidden, (await Import(tech, Sign(Lic()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.DeleteAsync("/api/license")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/license/request")).StatusCode);
        (await tech.GetAsync("/api/license")).EnsureSuccessStatusCode(); // anyone signed in can see the state
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Factory.CreateClient().GetAsync("/api/license")).StatusCode);

        (await Import(admin, Sign(Lic(clients: 9)))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/license")).StatusCode);
        Assert.Equal("trial", (await StatusAsync(admin)).GetProperty("state").GetString());

        var audit = await admin.GetStringAsync("/api/audit?take=100");
        Assert.Contains("license.import", audit);
        Assert.Contains("license.remove", audit);
    }

    private sealed class FakeVendor(Func<JsonElement, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public JsonElement? LastRequest;
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequest = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
            return answer(LastRequest.Value);
        }
    }

    private sealed class FakeHttp(HttpMessageHandler h) : RungVault.Api.ISyncHttp
    {
        public HttpClient Create(string serverUrl) => new(h, disposeHandler: false);
    }

    private TestApp OnlineApp(FakeVendor vendor, bool configured = true)
    {
        var settings = new Dictionary<string, string?> { ["RungVault:License:PublicKeys:test"] = Keys.Public };
        if (configured) settings["RungVault:License:ActivationUrl"] = "https://license.example.test/activate";
        var a = new TestApp(extraSettings: settings, services: sv => sv.AddSingleton<RungVault.Api.ISyncHttp>(new FakeHttp(vendor)));
        _apps.Add(a);
        return a;
    }

    private static HttpResponseMessage Json(System.Net.HttpStatusCode code, object body) =>
        new(code) { Content = JsonContent.Create(body) };

    [Fact]
    public async Task Online_activation_sends_only_the_code_and_the_installation_facts_and_imports_the_answer()
    {
        var vendor = new FakeVendor(req => Json(HttpStatusCode.OK, new
        {
            license = Sign(Lic(users: 4) with { InstallationId = req.GetProperty("installationId").GetString() }),
        }));
        var app = OnlineApp(vendor);
        var admin = await app.AdminAsync();
        var before = await StatusAsync(admin);
        Assert.True(before.GetProperty("onlineActivation").GetBoolean());
        Assert.Equal("license.example.test", before.GetProperty("activationHost").GetString());

        var r = await admin.PostAsJsonAsync("/api/license/activate", new { code = "  ABCD-1234  " });
        r.EnsureSuccessStatusCode();
        var s = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("licensed", s.GetProperty("state").GetString());
        Assert.True(s.GetProperty("boundToInstallation").GetBoolean());
        Assert.Equal(4, s.GetProperty("limits").GetProperty("users").GetInt32());

        var sent = vendor.LastRequest!.Value;
        Assert.Equal(["code", "edition", "installationId", "product", "version"], sent.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("ABCD-1234", sent.GetProperty("code").GetString());
        Assert.Equal(before.GetProperty("installationId").GetString(), sent.GetProperty("installationId").GetString());
        Assert.Contains("license.activate", await admin.GetStringAsync("/api/audit?take=100"));
    }

    [Fact]
    public async Task Online_activation_reports_refusals_network_failures_and_licenses_that_do_not_apply()
    {
        var mode = "reject";
        var vendor = new FakeVendor(req => mode switch
        {
            "reject" => Json(HttpStatusCode.NotFound, new { message = "Unknown code." }),
            "garbage" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>") },
            "down" => throw new HttpRequestException("no route"),
            _ => Json(HttpStatusCode.OK, new { license = Sign(Lic() with { Edition = Editions.Local }) }),
        });
        var app = OnlineApp(vendor);
        var admin = await app.AdminAsync();
        async Task<(HttpStatusCode, JsonElement)> Go()
        {
            var r = await admin.PostAsJsonAsync("/api/license/activate", new { code = "ABCD-1234" });
            return (r.StatusCode, await r.Content.ReadFromJsonAsync<JsonElement>());
        }

        var (c1, b1) = await Go();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, c1);
        Assert.Equal("license_online_rejected", b1.GetProperty("code").GetString());
        Assert.Equal("Unknown code.", b1.GetProperty("message").GetString());
        mode = "garbage";
        var (c2, b2) = await Go();
        Assert.Equal(HttpStatusCode.BadGateway, c2);
        Assert.Equal("license_online_network", b2.GetProperty("code").GetString());
        mode = "down";
        Assert.Equal(HttpStatusCode.BadGateway, (await Go()).Item1);
        mode = "wrong";
        var (c4, b4) = await Go();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, c4);
        Assert.Equal("license_wrongedition", b4.GetProperty("code").GetString());
        Assert.Equal("trial", (await StatusAsync(admin)).GetProperty("state").GetString()); // nothing was installed

        Assert.Equal("license_online_code", await CodeAsync(await admin.PostAsJsonAsync("/api/license/activate", new { code = "x" })));
    }

    [Fact]
    public async Task Online_activation_is_off_without_an_address_and_reserved_to_administrators()
    {
        var vendor = new FakeVendor(_ => Json(HttpStatusCode.OK, new { license = "" }));
        var off = OnlineApp(vendor, configured: false);
        var admin = await off.AdminAsync();
        Assert.False((await StatusAsync(admin)).GetProperty("onlineActivation").GetBoolean());
        var r = await admin.PostAsJsonAsync("/api/license/activate", new { code = "ABCD-1234" });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(0, vendor.Calls);

        var on = OnlineApp(vendor);
        var admin2 = await on.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(admin2);
        await on.NewUserAsync(admin2, "tech", "Technician", client);
        var tech = await on.LoginAsync("tech");
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync("/api/license/activate", new { code = "ABCD-1234" })).StatusCode);
        Assert.Equal(0, vendor.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private (TestApp App, Clock Clock) NewSeatApp()
    {
        var clock = new Clock();
        var a = new TestApp(
            extraSettings: new Dictionary<string, string?> { ["RungVault:License:PublicKeys:test"] = Keys.Public },
            services: sv => { sv.RemoveAll<TimeProvider>(); sv.AddSingleton<TimeProvider>(clock); });
        _apps.Add(a);
        return (a, clock);
    }

    private static async Task<HttpResponseMessage> LoginRaw(TestApp app, string user) =>
        await app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = user, password = TestApp.Password });

    [Fact]
    public async Task Floating_license_limits_simultaneous_sign_ins_but_never_locks_out_an_administrator()
    {
        var (app, clock) = NewSeatApp();
        var admin = await app.AdminAsync(); // seat 1 (the administrator)
        (await Import(admin, Sign(Lic(concurrent: 2)))).EnsureSuccessStatusCode();
        await app.NewUserAsync(admin, "tech1", "Technician");
        await app.NewUserAsync(admin, "tech2", "Technician");

        var t1 = await app.LoginAsync("tech1"); // seat 2
        var refused = await LoginRaw(app, "tech2"); // no seat left
        Assert.Equal(HttpStatusCode.PaymentRequired, refused.StatusCode);
        Assert.Equal("license_seats", await CodeAsync(refused));

        // Another administrator session is never refused, and the usage is visible.
        var admin2 = await app.LoginAsync("admin");
        var s = await StatusAsync(admin2);
        Assert.Equal(2, s.GetProperty("limits").GetProperty("concurrent").GetInt32());
        Assert.Equal(3, s.GetProperty("usage").GetProperty("concurrent").GetInt32());

        // Signing out frees a seat... but the administrators still hold two, so wait for idle ones to expire instead.
        Assert.Equal(HttpStatusCode.NoContent, (await t1.PostAsync("/api/logout", null)).StatusCode);
        Assert.Equal(2, (await StatusAsync(admin2)).GetProperty("usage").GetProperty("concurrent").GetInt32());
        clock.Now = clock.Now.AddMinutes(SeatTrackerIdle + 1);
        var admin3 = await app.LoginAsync("admin"); // purged everyone; only this session counts
        Assert.Equal(1, (await StatusAsync(admin3)).GetProperty("usage").GetProperty("concurrent").GetInt32());
        var t2 = await app.LoginAsync("tech2");
        Assert.Equal(HttpStatusCode.OK, (await t2.GetAsync("/api/me")).StatusCode);
    }

    private const int SeatTrackerIdle = RungVault.Api.SeatTracker.IdleMinutes;

    [Fact]
    public async Task A_session_that_lost_its_seat_is_refused_on_its_next_request_and_without_a_floating_license_nobody_is()
    {
        var (app, clock) = NewSeatApp();
        var admin = await app.AdminAsync();
        await app.NewUserAsync(admin, "tech1", "Technician");
        await app.NewUserAsync(admin, "tech2", "Technician");
        var t1 = await app.LoginAsync("tech1");
        var t2 = await app.LoginAsync("tech2");
        Assert.Equal(HttpStatusCode.OK, (await t1.GetAsync("/api/me")).StatusCode); // no seat limit yet: everything works

        (await Import(admin, Sign(Lic(concurrent: 1)))).EnsureSuccessStatusCode();
        // admin holds the only seat; t1 and t2 were already signed in but are not known after the limit applies:
        // the first to ask takes a free seat only if one exists. Idle sessions expire, so move time forward first.
        clock.Now = clock.Now.AddMinutes(SeatTrackerIdle + 1);
        Assert.Equal(HttpStatusCode.OK, (await t1.GetAsync("/api/me")).StatusCode); // takes the seat
        var r = await t2.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.PaymentRequired, r.StatusCode);
        Assert.Equal("license_seats", await CodeAsync(r));
    }
}
