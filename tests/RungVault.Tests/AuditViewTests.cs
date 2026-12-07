using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RungVault.Tests;

public sealed class AuditViewTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task The_trail_can_be_filtered_paged_and_exported_by_administrators_only()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var (_, item) = await TestApp.BuildAsync(admin);
        (await TestApp.UploadAsync(admin, item, "x")).EnsureSuccessStatusCode();
        var tech = await _app.LoginAsync("tech");
        await tech.PostAsJsonAsync("/api/login", new { username = "tech", password = "wrong-password!" });

        var all = await admin.GetFromJsonAsync<JsonElement>("/api/audit?take=1000");
        Assert.True(all.GetArrayLength() > 5);

        var byAction = await admin.GetFromJsonAsync<JsonElement>("/api/audit?action=login.failed");
        Assert.True(byAction.GetArrayLength() >= 1);
        Assert.All(byAction.EnumerateArray(), e => Assert.Contains("login.failed", e.GetProperty("action").GetString()));

        var byUser = await admin.GetFromJsonAsync<JsonElement>("/api/audit?user=TECH");
        Assert.True(byUser.GetArrayLength() >= 1);
        Assert.All(byUser.EnumerateArray(), e => Assert.Equal("tech", e.GetProperty("username").GetString()));

        // Paging walks backwards without repeating or skipping entries.
        var page1 = await admin.GetFromJsonAsync<JsonElement>("/api/audit?take=3");
        var last = page1[2].GetProperty("seq").GetInt64();
        var page2 = await admin.GetFromJsonAsync<JsonElement>($"/api/audit?take=3&before={last}");
        Assert.Equal(last - 1, page2[0].GetProperty("seq").GetInt64());

        // Dates: nothing before the epoch, everything after it.
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/audit?to=2000-01-01T00:00:00Z")).GetArrayLength());
        Assert.Equal(all.GetArrayLength(), (await admin.GetFromJsonAsync<JsonElement>("/api/audit?take=1000&from=2000-01-01T00:00:00Z")).GetArrayLength());

        var csv = await admin.GetAsync("/api/audit.csv?action=login");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("seq,at,user,action", text);
        Assert.Contains("login", text);

        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/audit.csv")).StatusCode);
    }

    [Fact]
    public async Task Spreadsheet_formulas_in_the_export_are_neutralized()
    {
        var admin = await _app.AdminAsync();
        // A failed sign-in with a hostile user name lands in the trail verbatim.
        await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "=HYPERLINK(\"http://x\")", password = "wrong-password!" });
        var text = await admin.GetStringAsync("/api/audit.csv?action=login.failed");
        Assert.DoesNotContain(",\"=HYPERLINK", text);
        Assert.Contains("\"'=hyperlink", text.ToLowerInvariant());
    }
}
