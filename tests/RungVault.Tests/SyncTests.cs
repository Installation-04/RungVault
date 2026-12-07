using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace RungVault.Tests;

/// <summary>Fails requests on demand to simulate a network cut.</summary>
public sealed class FlakyHandler : DelegatingHandler
{
    public int FailAfter = int.MaxValue;
    public int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (++Calls > FailAfter) throw new HttpRequestException("simulated network cut");
        return base.SendAsync(request, ct);
    }
}

/// <summary>One installation (own database and files) that can synchronize with a server installation.</summary>
public sealed class Peer : IDisposable
{
    public readonly TestApp App = new();
    public HttpClient Admin = null!;
    public FlakyHandler Net = new();
    public int? Chunk;
    public string PartialDir = Path.Combine(Path.GetTempPath(), "rvtest-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp _server;
    private HttpClient? _http;
    public Peer(TestApp server) { _server = server; }
    public async Task<Peer> StartAsync() { Admin = await App.AdminAsync(); return this; }

    public async Task<T> WithClientAsync<T>(Func<SyncClient, RungVaultDb, Task<T>> f)
    {
        using var scope = App.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var http = _http ??= _server.Factory.CreateDefaultClient(Net);
        var client = new SyncClient(sp.GetRequiredService<RungVaultDb>(), sp.GetRequiredService<IBlobStore>(), sp.GetRequiredService<ISecretProtector>(), http);
        if (Chunk is { } ch) client.ChunkBytes = ch;
        client.PartialDir = PartialDir;
        return await f(client, sp.GetRequiredService<RungVaultDb>());
    }

    public Task ConnectAsync(string user = "admin", string pass = TestApp.Password) =>
        WithClientAsync(async (c, _) => { await c.ConnectAsync("http://localhost", user, pass, "test-pc"); return 0; });
    public Task<SyncResult> SyncAsync() => WithClientAsync((c, _) => c.SyncAsync());
    public async Task<Guid?> CurrentAsync(Guid item) => await WithClientAsync(async (_, db) => (await db.Items.SingleAsync(i => i.Id == item)).CurrentVersionId);
    public async Task<int> CountAsync<T>() where T : class => await WithClientAsync(async (_, db) => await db.Set<T>().IgnoreQueryFilters().CountAsync());
    public void Dispose() { Admin.Dispose(); App.Dispose(); }
}

public sealed class SyncTests : IDisposable
{
    private readonly TestApp _server = new();
    private readonly List<IDisposable> _peers = [];
    private HttpClient _admin = null!;

    public void Dispose() { foreach (var p in _peers) p.Dispose(); _server.Dispose(); }

    private async Task<Peer> NewPeerAsync() { var p = await new Peer(_server).StartAsync(); _peers.Add(p); return p; }
    private async Task<HttpClient> ServerAdminAsync() => _admin ??= await _server.AdminAsync();

    private static async Task<List<ItemVersion>> VersionsAsync(HttpClient http, Guid item) =>
        (await http.GetFromJsonAsync<List<ItemVersion>>($"/api/items/{item}/versions", SyncModel.Json))!;

    [Fact]
    public async Task Two_installations_exchange_files_through_the_server_and_nothing_bounces()
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync(); var b = await NewPeerAsync();
        var (client, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "program rev A")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(a.Admin, item, "program rev B", "second")).EnsureSuccessStatusCode();

        await a.ConnectAsync();
        var preview = await a.WithClientAsync((c, _) => c.PreviewAsync());
        Assert.Equal(1, preview.ToSend["Client"]);
        Assert.Equal(2, preview.ToSend["Version"]);
        Assert.True(preview.BytesToSend > 0);

        var r = await a.SyncAsync();
        Assert.Equal(0, r.Conflicts);
        Assert.Equal(2, (await VersionsAsync(server, item)).Count);
        Assert.Contains("Customer A", (await server.GetStringAsync("/api/clients")));

        await b.ConnectAsync();
        var rb = await b.SyncAsync();
        Assert.True(rb.Pulled >= 7);
        Assert.Equal(2, rb.BlobsDownloaded);
        var bv = await VersionsAsync(b.Admin, item);
        Assert.Equal(2, bv.Count);
        Assert.Equal("program rev B", await b.Admin.GetStringAsync($"/api/versions/{bv[0].Id}/download"));

        // Entities received from the server are not sent back, and syncing again is a no-op.
        Assert.Equal(0, (await b.SyncAsync()).Pushed);
        Assert.Equal(0, (await a.SyncAsync()).Pushed);
        Assert.Equal(1, await _server.Factory.Services.CreateScope().ServiceProvider.GetRequiredService<RungVaultDb>().Clients.CountAsync());
        Assert.Equal(client, (await a.WithClientAsync((_, db) => db.Clients.SingleAsync())).Id);
    }

    [Fact]
    public async Task Parallel_edits_keep_both_versions_and_a_person_chooses()
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync(); var b = await NewPeerAsync();
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "base")).EnsureSuccessStatusCode();
        await a.ConnectAsync(); await a.SyncAsync();
        await b.ConnectAsync(); await b.SyncAsync();

        (await TestApp.UploadAsync(a.Admin, item, "edit by A", "A offline")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(b.Admin, item, "edit by B", "B offline")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await a.SyncAsync()).Conflicts);
        var rb = await b.SyncAsync();
        Assert.Equal(1, rb.Conflicts);

        var versions = await VersionsAsync(server, item);
        Assert.Equal(3, versions.Count); // nothing was overwritten
        var aVer = versions.Single(v => v.Comment == "A offline");
        var bVer = versions.Single(v => v.Comment == "B offline");
        Assert.NotEqual(aVer.Number, bVer.Number);
        var open = await server.GetFromJsonAsync<JsonElement>("/api/conflicts");
        Assert.Equal(1, open.GetArrayLength());
        Assert.Equal(aVer.Id, open[0].GetProperty("current").GetGuid()); // first writer stays current until a person decides

        var conflictId = open[0].GetProperty("id").GetGuid();
        var bad = await server.PostAsJsonAsync($"/api/conflicts/{conflictId}/resolve", new { versionId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        (await server.PostAsJsonAsync($"/api/conflicts/{conflictId}/resolve", new { versionId = bVer.Id })).EnsureSuccessStatusCode();
        Assert.Equal(0, (await server.GetFromJsonAsync<JsonElement>("/api/conflicts")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await server.PostAsJsonAsync($"/api/conflicts/{conflictId}/resolve", new { versionId = bVer.Id })).StatusCode);

        await a.SyncAsync(); await b.SyncAsync();
        Assert.Equal(bVer.Id, await a.CurrentAsync(item));
        Assert.Equal(bVer.Id, await b.CurrentAsync(item));
        Assert.Equal(3, (await VersionsAsync(a.Admin, item)).Count);
    }

    [Fact]
    public async Task A_second_offline_version_extends_the_same_conflict()
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync(); var b = await NewPeerAsync();
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "base")).EnsureSuccessStatusCode();
        await a.ConnectAsync(); await a.SyncAsync(); await b.ConnectAsync(); await b.SyncAsync();
        (await TestApp.UploadAsync(a.Admin, item, "A1", "A1")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(b.Admin, item, "B1", "B1")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(b.Admin, item, "B2", "B2")).EnsureSuccessStatusCode();
        await a.SyncAsync();
        await b.SyncAsync();
        Assert.Equal(1, (await server.GetFromJsonAsync<JsonElement>("/api/conflicts")).GetArrayLength());
        Assert.Equal(4, (await VersionsAsync(server, item)).Count);
    }

    [Fact]
    public async Task A_revoked_device_is_cut_off_and_keeps_its_local_data()
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync();
        await TestApp.BuildAsync(a.Admin);
        var wrong = await Assert.ThrowsAsync<SyncException>(() => a.ConnectAsync("admin", "not-the-password-1"));
        Assert.Equal("bad_credentials", wrong.Code);
        await a.ConnectAsync();
        await a.SyncAsync();

        var devices = await server.GetFromJsonAsync<JsonElement>("/api/devices");
        var id = devices[0].GetProperty("id").GetGuid();
        (await server.DeleteAsync($"/api/devices/{id}")).EnsureSuccessStatusCode();
        var ex = await Assert.ThrowsAsync<SyncException>(() => a.SyncAsync());
        Assert.Equal("device_revoked", ex.Code);
        Assert.Equal(1, await a.CountAsync<Client>());
        Assert.Contains("Customer A", await a.Admin.GetStringAsync("/api/clients"));
    }

    [Fact]
    public async Task Sync_never_widens_access_per_customer()
    {
        var server = await ServerAdminAsync();
        var (clientA, itemA) = await TestApp.BuildAsync(server, "Customer A");
        var (clientB, itemB) = await TestApp.BuildAsync(server, "Customer B");
        (await TestApp.UploadAsync(server, itemA, "secret A")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(server, itemB, "secret B")).EnsureSuccessStatusCode();
        await _server.NewUserAsync(server, "tech", "Technician", clientA);

        var p = await NewPeerAsync();
        await p.ConnectAsync("tech");
        await p.SyncAsync();
        var clients = await p.Admin.GetStringAsync("/api/clients");
        Assert.Contains("Customer A", clients);
        Assert.DoesNotContain("Customer B", clients);
        Assert.Equal(1, await p.CountAsync<Client>());

        // Straight to the API with the device token: other customers are invisible and unwritable.
        var raw = _server.Factory.CreateClient();
        raw.DefaultRequestHeaders.Add("X-RungVault-Sync", SyncModel.Protocol.ToString());
        var reg = await (await raw.PostAsJsonAsync("/api/sync/v1/devices", new { username = "tech", password = TestApp.Password, deviceName = "x" })).Content.ReadFromJsonAsync<JsonElement>();
        raw.DefaultRequestHeaders.Authorization = new("Bearer", reg.GetProperty("token").GetString());
        var shaB = (await VersionsAsync(server, itemB))[0].Sha256;
        Assert.Equal(HttpStatusCode.NotFound, (await raw.GetAsync($"/api/sync/v1/blobs/{shaB}")).StatusCode);
        var shaA = (await VersionsAsync(server, itemA))[0].Sha256;
        Assert.Equal(HttpStatusCode.OK, (await raw.GetAsync($"/api/sync/v1/blobs/{shaA}")).StatusCode);
        var site = new Site { ClientId = clientB, Name = "Intruder" };
        var push = await raw.PostAsJsonAsync("/api/sync/v1/push", new { ops = new[] { new { type = "Site", data = site } } }, SyncModel.Json);
        var res = await push.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("denied", res[0].GetProperty("status").GetString());
        Assert.DoesNotContain("Intruder", await server.GetStringAsync($"/api/clients/{clientB}/sites"));
        // Replaying the same creation under an allowed customer is idempotent.
        var okSite = new Site { ClientId = clientA, Name = "Legit" };
        for (var i = 0; i < 2; i++)
        {
            var r = await (await raw.PostAsJsonAsync("/api/sync/v1/push", new { ops = new[] { new { type = "Site", data = okSite } } }, SyncModel.Json)).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(i == 0 ? "created" : "exists", r[0].GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Selected_customers_only_are_kept_offline()
    {
        var server = await ServerAdminAsync();
        var (clientA, _) = await TestApp.BuildAsync(server, "Customer A");
        await TestApp.BuildAsync(server, "Customer B");
        var p = await NewPeerAsync();
        await p.ConnectAsync();
        await p.WithClientAsync(async (c, _) => { await c.SetScopeAsync([clientA]); return 0; });
        await p.SyncAsync();
        var clients = await p.Admin.GetStringAsync("/api/clients");
        Assert.Contains("Customer A", clients);
        Assert.DoesNotContain("Customer B", clients);
    }

    [Fact]
    public async Task A_customer_marked_local_only_never_leaves_the_machine()
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync();
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "private")).EnsureSuccessStatusCode();
        await a.WithClientAsync(async (_, db) => { foreach (var c in db.Clients) c.LocalOnly = true; await db.SaveChangesAsync(); return 0; });
        await a.ConnectAsync();
        await a.SyncAsync();
        Assert.Equal("[]", (await server.GetStringAsync("/api/clients")).Replace(" ", ""));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_network_cut_while_sending_at_any_point_loses_nothing_and_duplicates_nothing(int cutAfter)
    {
        var server = await ServerAdminAsync();
        var a = await NewPeerAsync();
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "one")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(a.Admin, item, "two", "second")).EnsureSuccessStatusCode();
        await a.ConnectAsync();
        a.Net.FailAfter = a.Net.Calls + cutAfter;
        var cut = await Assert.ThrowsAsync<SyncException>(() => a.SyncAsync());
        Assert.Equal("network", cut.Code);

        a.Net.FailAfter = int.MaxValue;
        await a.SyncAsync();
        Assert.Equal(2, (await VersionsAsync(server, item)).Count);
        using var scope = _server.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RungVaultDb>();
        Assert.Equal(1, await db.Clients.CountAsync());
        Assert.Equal(1, await db.Items.CountAsync());
        Assert.Empty(await db.Conflicts.ToListAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_network_cut_while_receiving_at_any_point_loses_nothing(int cutAfter)
    {
        var server = await ServerAdminAsync();
        var (_, item) = await TestApp.BuildAsync(server);
        (await TestApp.UploadAsync(server, item, "one")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(server, item, "two", "second")).EnsureSuccessStatusCode();
        var b = await NewPeerAsync();
        await b.ConnectAsync();
        b.Net.FailAfter = b.Net.Calls + cutAfter;
        var cut = await Assert.ThrowsAsync<SyncException>(() => b.SyncAsync());
        Assert.Equal("network", cut.Code);
        b.Net.FailAfter = int.MaxValue;
        await b.SyncAsync();
        var versions = await VersionsAsync(b.Admin, item);
        Assert.Equal(2, versions.Count);
        Assert.Equal("two", await b.Admin.GetStringAsync($"/api/versions/{versions[0].Id}/download"));
        Assert.Equal(1, await b.CountAsync<Client>());
        Assert.Equal(1, await b.CountAsync<VersionedItem>());
    }

    [Fact]
    public async Task An_incompatible_protocol_gives_a_clear_error()
    {
        await ServerAdminAsync();
        var raw = _server.Factory.CreateClient();
        raw.DefaultRequestHeaders.Add("X-RungVault-Sync", "99");
        var r = await raw.PostAsJsonAsync("/api/sync/v1/devices", new { username = "admin", password = TestApp.Password, deviceName = "x" });
        Assert.Equal((HttpStatusCode)426, r.StatusCode);
        Assert.Equal("sync_incompatible", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var a = await NewPeerAsync();
        await a.ConnectAsync();
        var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage((HttpStatusCode)426) { Content = JsonContent.Create(new { code = "sync_incompatible", message = "Update the server." }) })) { BaseAddress = new Uri("http://localhost/") };
        using var scope = a.App.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var client = new SyncClient(sp.GetRequiredService<RungVaultDb>(), sp.GetRequiredService<IBlobStore>(), sp.GetRequiredService<ISecretProtector>(), http);
        var ex = await Assert.ThrowsAsync<SyncException>(() => client.SyncAsync());
        Assert.Equal("sync_incompatible", ex.Code);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(f(request));
    }

    [Fact]
    public async Task The_server_address_must_be_https_unless_it_is_this_machine()
    {
        Assert.True(SyncClient.IsAllowedUrl("https://vault.example.net", false));
        Assert.True(SyncClient.IsAllowedUrl("http://localhost:5080", false));
        Assert.True(SyncClient.IsAllowedUrl("http://127.0.0.1:5080", false));
        Assert.False(SyncClient.IsAllowedUrl("http://vault.example.net", false));
        Assert.True(SyncClient.IsAllowedUrl("http://vault.example.net", true));
        Assert.False(SyncClient.IsAllowedUrl("ftp://vault.example.net", true));
        var a = await NewPeerAsync();
        var ex = await Assert.ThrowsAsync<SyncException>(() => a.WithClientAsync(async (c, _) => { await c.ConnectAsync("http://vault.example.net", "admin", TestApp.Password, "x"); return 0; }));
        Assert.Equal("https_required", ex.Code);
    }

    [Fact]
    public async Task The_device_token_is_not_stored_in_clear()
    {
        await ServerAdminAsync();
        var a = await NewPeerAsync();
        await a.ConnectAsync();
        var (stored, deviceId) = await a.WithClientAsync(async (_, db) => { var st = await db.SyncStates.SingleAsync(); return (st.ProtectedToken, st.DeviceId); });
        Assert.DoesNotContain(deviceId.ToString(), stored); // the clear token is "{deviceId}.{secret}"
        Assert.DoesNotContain(deviceId.ToString("N"), stored);
        var tokenHash = await _server.Factory.Services.CreateScope().ServiceProvider.GetRequiredService<RungVaultDb>().Devices.Select(d => d.TokenHash).SingleAsync();
        Assert.Equal(64, tokenHash.Length);
        Assert.DoesNotContain(tokenHash, stored);
    }

    [Fact]
    public void An_internal_certificate_authority_is_trusted_only_for_its_own_certificates()
    {
        using var ca = Authority("CN=Test internal CA");
        using var otherCa = Authority("CN=Another CA");
        using var leaf = Leaf(ca, "CN=vault.example.net");
        var roots = new X509Certificate2Collection(X509CertificateLoader.LoadCertificate(ca.Export(X509ContentType.Cert)));
        var chainError = System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors;
        Assert.True(CustomCa.Validate(leaf, chainError, roots));
        Assert.False(CustomCa.Validate(leaf, chainError, new X509Certificate2Collection(X509CertificateLoader.LoadCertificate(otherCa.Export(X509ContentType.Cert)))));
        Assert.False(CustomCa.Validate(leaf, chainError, new X509Certificate2Collection()));
        Assert.False(CustomCa.Validate(leaf, chainError | System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch, roots));
        Assert.True(CustomCa.Validate(leaf, System.Net.Security.SslPolicyErrors.None, new X509Certificate2Collection()));
    }

    private static X509Certificate2 Authority(string name)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2 Leaf(X509Certificate2 ca, string name)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var cert = req.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10), RandomNumberGenerator.GetBytes(8));
        return X509CertificateLoader.LoadCertificate(cert.Export(X509ContentType.Cert));
    }
}
