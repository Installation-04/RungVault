using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Api;
using RungVault.Domain.Licensing;

namespace RungVault.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly List<TestApp> _apps = [];
    public void Dispose() { foreach (var a in _apps) a.Dispose(); }

    private sealed class FakeRelease(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls;
        public string? UserAgent;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            UserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(answer());
        }
    }
    private sealed class FakeHttp(HttpMessageHandler h) : ISyncHttp { public HttpClient Create(string serverUrl) => new(h, disposeHandler: false); }

    private static HttpResponseMessage Release(string tag) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            tag_name = tag,
            html_url = "https://example.test/releases/" + tag,
            body = "Notes for " + tag,
            published_at = "2026-12-09T10:00:00Z",
            assets = new[] { new { name = "RungVault-linux-x64.tar.gz", browser_download_url = "https://example.test/dl/RungVault-linux-x64.tar.gz" } },
        }),
    };

    private (TestApp app, string requestFile) NewApp(FakeRelease fake, string? url = "https://example.test/latest")
    {
        var requestFile = Path.Combine(Path.GetTempPath(), "rv-upd-" + Guid.NewGuid().ToString("N") + ".request");
        var settings = new Dictionary<string, string?> { ["RungVault:Update:Url"] = url, ["RungVault:Update:RequestFile"] = requestFile };
        var a = new TestApp(extraSettings: settings, services: sv => sv.AddSingleton<ISyncHttp>(new FakeHttp(fake)));
        _apps.Add(a);
        return (a, requestFile);
    }

    [Theory]
    [InlineData("0.5.1", "0.5.0", true)]
    [InlineData("v0.6.0", "0.5.9", true)]
    [InlineData("1.0.0", "0.9.9", true)]
    [InlineData("0.5.0", "0.5.0", false)]
    [InlineData("0.4.9", "0.5.0", false)]
    [InlineData("0.5.0-rc.1", "0.5.0", false)]
    [InlineData("garbage", "0.5.0", false)]
    public void Versions_are_compared_by_number(string latest, string current, bool newer) => Assert.Equal(newer, UpdateEndpoints.IsNewer(latest, current));

    [Fact]
    public async Task The_check_reports_a_newer_release_and_sends_nothing_identifying()
    {
        var fake = new FakeRelease(() => Release("v99.0.0"));
        var (app, _) = NewApp(fake);
        var admin = await app.AdminAsync();
        var r = await admin.GetFromJsonAsync<JsonElement>("/api/update/check");
        Assert.Equal(ProductInfo.Version, r.GetProperty("current").GetString());
        Assert.Equal("99.0.0", r.GetProperty("latest").GetString());
        Assert.True(r.GetProperty("available").GetBoolean());
        Assert.True(r.GetProperty("applySupported").GetBoolean());
        Assert.Equal("Notes for v99.0.0", r.GetProperty("notes").GetString());
        Assert.Equal("RungVault-linux-x64.tar.gz", r.GetProperty("assets")[0].GetProperty("name").GetString());
        Assert.Equal("RungVault-update-check", fake.UserAgent);
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task The_check_says_up_to_date_and_never_runs_by_itself()
    {
        var fake = new FakeRelease(() => Release("v" + ProductInfo.Version));
        var (app, _) = NewApp(fake);
        var admin = await app.AdminAsync();
        Assert.Equal(0, fake.Calls); // signing in and loading the page contact nobody
        var r = await admin.GetFromJsonAsync<JsonElement>("/api/update/check");
        Assert.False(r.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task Applying_writes_the_looked_up_version_for_the_host_service_and_is_audited()
    {
        var (app, file) = NewApp(new FakeRelease(() => Release("v99.1.2")));
        var admin = await app.AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/update/apply", new { version = "1.0.0; rm -rf /" }); // the body is ignored
        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        Assert.Equal("99.1.2", (await File.ReadAllTextAsync(file)).Trim());
        Assert.Contains("update.request", await admin.GetStringAsync("/api/audit?take=100"));
        File.Delete(file);
    }

    [Fact]
    public async Task Applying_is_refused_when_nothing_newer_exists_or_the_version_is_not_a_plain_release()
    {
        var (app, file) = NewApp(new FakeRelease(() => Release("v" + ProductInfo.Version)));
        var admin = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/update/apply", null)).StatusCode);
        Assert.False(File.Exists(file));

        var (app2, file2) = NewApp(new FakeRelease(() => Release("v99.0.0-rc.1")));
        var admin2 = await app2.AdminAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin2.PostAsync("/api/update/apply", null)).StatusCode);
        Assert.False(File.Exists(file2));
    }

    [Fact]
    public async Task The_check_can_be_turned_off_and_reports_network_failures()
    {
        var (off, _) = NewApp(new FakeRelease(() => Release("v99.0.0")), url: "");
        var admin = await off.AdminAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.GetAsync("/api/update/check")).StatusCode);

        var (down, _) = NewApp(new FakeRelease(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var admin2 = await down.AdminAsync();
        Assert.Equal(HttpStatusCode.BadGateway, (await admin2.GetAsync("/api/update/check")).StatusCode);
    }

    [Fact]
    public async Task Only_administrators_can_check_or_apply()
    {
        var (app, _) = NewApp(new FakeRelease(() => Release("v99.0.0")));
        _ = await app.AdminAsync();
        var anon = app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/update/check")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/update/apply", null)).StatusCode);
    }

    [Fact]
    public async Task Without_the_host_update_service_the_application_cannot_update_itself()
    {
        var a = new TestApp(extraSettings: new Dictionary<string, string?> { ["RungVault:Update:Url"] = "https://example.test/latest" },
            services: sv => sv.AddSingleton<ISyncHttp>(new FakeHttp(new FakeRelease(() => Release("v99.0.0")))));
        _apps.Add(a);
        var admin = await a.AdminAsync();
        var r = await admin.GetFromJsonAsync<JsonElement>("/api/update/check");
        Assert.False(r.GetProperty("applySupported").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/update/apply", null)).StatusCode);
    }
}
