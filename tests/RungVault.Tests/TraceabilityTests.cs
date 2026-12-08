using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RungVault.Tests;

public sealed class TraceabilityTests : IDisposable
{
    private readonly TestApp _app = new(extraSettings: new Dictionary<string, string?> { ["RungVault:Audit:RequireReason"] = "true" });
    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Admin, Guid Eq, Guid Item, Guid Version)> SetupAsync()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc" });
        var i = await TestApp.PostIdAsync(admin, $"/api/equipment/{e}/items", new { name = "Line1.ACD" });
        (await TestApp.UploadAsync(admin, i, "rev 1")).EnsureSuccessStatusCode();
        var v = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{i}/versions"))[0].GetProperty("id").GetGuid();
        return (admin, e, i, v);
    }

    private static async Task<string> NotesAsync(HttpClient h, Guid version) => await h.GetStringAsync($"/api/versions/{version}/comments");

    [Fact]
    public async Task A_state_change_needs_a_reason_which_lands_in_the_audit_trail_and_as_a_note_on_the_version()
    {
        var (admin, _, _, v) = await SetupAsync();
        var r = await admin.PostAsJsonAsync($"/api/versions/{v}/state", new { state = "inreview" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Contains("reason_required", await r.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/versions/{v}/state", new { state = "inreview", reason = "   " })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/versions/{v}/state", new { state = "inreview", reason = "Ready for the commissioning review" })).StatusCode);
        Assert.Contains("Ready for the commissioning review", await NotesAsync(admin, v));
        Assert.Contains("Ready for the commissioning review", await admin.GetStringAsync("/api/audit"));
    }

    [Fact]
    public async Task Edits_renames_deletions_and_forced_unlocks_need_a_reason()
    {
        var (admin, e, i, v) = await SetupAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync($"/api/items/{i}", new { name = "Renamed.ACD" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/items/{i}", new { name = "Renamed.ACD", reason = "Typo in the file name" })).StatusCode);
        Assert.Contains("Typo in the file name", await NotesAsync(admin, v));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync($"/api/equipment/{e}", new { name = "PLC-01", type = "plc", ipAddress = "192.0.2.10" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/equipment/{e}", new { name = "PLC-01", type = "plc", ipAddress = "192.0.2.10", reason = "New addressing plan" })).StatusCode);
        Assert.Contains("New addressing plan", await NotesAsync(admin, v));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync($"/api/items/{i}/force-unlock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/items/{i}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/items/{i}?reason=Duplicate%20of%20another%20program")).StatusCode);
        Assert.Contains("Duplicate of another program", await admin.GetStringAsync("/api/audit"));
    }

    [Fact]
    public async Task Versions_list_who_made_them()
    {
        var (admin, _, i, _) = await SetupAsync();
        var v = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{i}/versions"))[0];
        Assert.False(string.IsNullOrWhiteSpace(v.GetProperty("authorName").GetString()));
    }
}
