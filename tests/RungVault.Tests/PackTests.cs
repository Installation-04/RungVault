using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RungVault.Infrastructure.Backup;

namespace RungVault.Tests;

public sealed class PackTests : IDisposable
{
    private readonly TestApp _a = new(), _b = new();
    public PackTests() => BackupCrypto.DefaultMemoryKb = 1024;
    public void Dispose() { _a.Dispose(); _b.Dispose(); }

    private static async Task<byte[]> ExportAsync(HttpClient http, Guid client, string password = "correct horse")
    {
        var r = await http.PostAsJsonAsync("/api/rvpack/export", new { clientIds = new[] { client }, password });
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsByteArrayAsync();
    }

    private static Task<HttpResponseMessage> ImportAsync(HttpClient http, byte[] pack, string password = "correct horse")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/rvpack/import") { Content = new ByteArrayContent(pack) };
        req.Headers.Add("X-RvPack-Password", password);
        return http.SendAsync(req);
    }

    [Fact]
    public async Task A_package_carries_a_customer_and_its_files_to_another_installation_and_importing_twice_adds_nothing()
    {
        var a = await _a.AdminAsync(); var b = await _b.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(a);
        (await TestApp.UploadAsync(a, item, "program rev A")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(a, item, "program rev B", "second")).EnsureSuccessStatusCode();
        var pack = await ExportAsync(a, client);
        Assert.DoesNotContain("Customer A", System.Text.Encoding.UTF8.GetString(pack)); // encrypted

        var r = await ImportAsync(b, pack);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var counts = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("counts");
        Assert.True(counts.GetProperty("created").GetInt32() >= 6);
        Assert.Contains("Customer A", await b.GetStringAsync("/api/clients"));
        var versions = await b.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions");
        Assert.Equal(2, versions.GetArrayLength());
        var bytes = await b.GetByteArrayAsync($"/api/versions/{versions[0].GetProperty("id").GetGuid()}/download");
        Assert.Equal("program rev B", System.Text.Encoding.UTF8.GetString(bytes));

        var again = await (await ImportAsync(b, pack)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(again.GetProperty("counts").TryGetProperty("created", out _));
        Assert.Equal(2, (await b.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions")).GetArrayLength());
    }

    [Fact]
    public async Task Wrong_password_damage_and_foreign_files_are_refused_without_importing_anything()
    {
        var a = await _a.AdminAsync(); var b = await _b.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(a);
        (await TestApp.UploadAsync(a, item, "x")).EnsureSuccessStatusCode();
        var pack = await ExportAsync(a, client);

        Assert.Equal(HttpStatusCode.Forbidden, (await ImportAsync(b, pack, "not the password")).StatusCode);
        var damaged = (byte[])pack.Clone(); damaged[^20] ^= 0xFF;
        // A damaged single-chunk file cannot be told apart from a wrong password; either way nothing is imported.
        Assert.Contains((await ImportAsync(b, damaged)).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.UnprocessableEntity });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ImportAsync(b, new byte[] { 1, 2, 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.PostAsJsonAsync("/api/rvpack/import", new { })).StatusCode); // no password header
        Assert.DoesNotContain("Customer A", await b.GetStringAsync("/api/clients"));
    }

    [Fact]
    public async Task Export_needs_a_real_password_and_stays_inside_the_accounts_customers()
    {
        var a = await _a.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(a);
        var other = await TestApp.PostIdAsync(a, "/api/clients", new { name = "Customer B" });
        await _a.NewUserAsync(a, "eng", "Engineering", client);
        var eng = await _a.LoginAsync("eng");

        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/rvpack/export", new { clientIds = new[] { client }, password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync("/api/rvpack/export", new { clientIds = Array.Empty<Guid>(), password = "long enough pw" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.PostAsJsonAsync("/api/rvpack/export", new { clientIds = new[] { other }, password = "long enough pw" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await eng.PostAsJsonAsync("/api/rvpack/export", new { clientIds = new[] { client }, password = "long enough pw" })).StatusCode);
    }
}
