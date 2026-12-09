using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RungVault.Tests;

public sealed class FieldToolsTests : IDisposable
{
    private readonly TestApp _app = new(extraSettings: new Dictionary<string, string?> { ["RungVault:Audit:RequireReason"] = "true" });
    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Admin, Guid Client, Guid Panel, Guid Eq, Guid Item)> SetupAsync()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc", ipAddress = "192.0.2.10" });
        var i = await TestApp.PostIdAsync(admin, $"/api/equipment/{e}/items", new { name = "Line1.ACD" });
        return (admin, c, p, e, i);
    }

    private static StringContent Csv(string text) => new(text, Encoding.UTF8, "text/csv");

    [Fact]
    public async Task The_wizard_can_ask_which_devices_of_the_site_already_use_an_address()
    {
        var (admin, _, p, e, _) = await SetupAsync();
        var same = await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/ip-check?ip=192.0.2.10");
        Assert.Equal("PLC-01", same[0].GetProperty("name").GetString());
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/ip-check?ip=192.0.2.10&exclude={e}")).GetArrayLength()); // editing the device itself
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/ip-check?ip=192.0.2.99")).GetArrayLength());
    }

    [Fact]
    public async Task A_csv_import_checks_first_and_creates_everything_or_nothing()
    {
        var (admin, _, p, _, _) = await SetupAsync();
        var good = "name;type;manufacturer;model;ip;vlan\nHMI-01;hmi;Acme;X1;192.0.2.20;10\n\"Drive, main\";drive;Acme;D1;192.0.2.10;\n";
        var dry = await (await admin.PostAsync($"/api/panels/{p}/equipment/import?dryRun=true", Csv(good))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, dry.GetProperty("failed").GetInt32());
        Assert.Contains("ip_duplicate", dry.GetProperty("lines")[1].GetProperty("warnings").ToString()); // the address of PLC-01
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/equipment")).GetArrayLength()); // dry run created nothing

        var bad = "name,ip\nOK-1,192.0.2.30\nBAD-1,300.1.1.1\n,192.0.2.31\n";
        var r = await admin.PostAsync($"/api/panels/{p}/equipment/import", Csv(bad));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("failed").GetInt32());
        Assert.Contains("ip_invalid", body.GetProperty("lines")[1].GetProperty("errors").ToString());
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/equipment")).GetArrayLength()); // nothing created

        var ok = await admin.PostAsync($"/api/panels/{p}/equipment/import", Csv(good));
        Assert.Equal(2, (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());
        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/panels/{p}/equipment");
        Assert.Equal(3, list.GetArrayLength());
        Assert.Contains("Drive, main", list.ToString());
        Assert.Contains("equipment.import", await admin.GetStringAsync("/api/audit"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/panels/{p}/equipment/import", Csv("model\nX\n"))).StatusCode); // no name column
    }

    [Fact]
    public async Task A_csv_import_needs_write_rights_in_scope()
    {
        var (admin, c, p, _, _) = await SetupAsync();
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", c);
        await _app.NewUserAsync(admin, "outsider", "Technician", other);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await _app.LoginAsync("viewer")).PostAsync($"/api/panels/{p}/equipment/import", Csv("name\nA\n"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await _app.LoginAsync("outsider")).PostAsync($"/api/panels/{p}/equipment/import", Csv("name\nA\n"))).StatusCode);
    }

    [Fact]
    public async Task The_reference_version_flags_a_program_whose_latest_version_differs()
    {
        var (admin, _, _, _, i) = await SetupAsync();
        (await TestApp.UploadAsync(admin, i, "rev 1")).EnsureSuccessStatusCode();
        var v1 = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{i}/versions"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/items/{i}/reference", new { versionId = v1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/items/{i}/reference", new { versionId = v1, reason = "Running since the last shutdown" })).StatusCode);
        Assert.Contains("Running since the last shutdown", await admin.GetStringAsync($"/api/versions/{v1}/comments"));
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/inventory"))[0].GetProperty("outOfReference").GetInt32());

        (await TestApp.UploadAsync(admin, i, "rev 2", "second")).EnsureSuccessStatusCode();
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>("/api/inventory"))[0].GetProperty("outOfReference").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/items/{i}/reference", new { versionId = Guid.NewGuid(), reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/items/{i}/reference", new { versionId = (Guid?)null, reason = "Machine replaced" })).StatusCode);
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/inventory"))[0].GetProperty("outOfReference").GetInt32());
    }

    [Fact]
    public async Task The_report_is_printable_html_with_encoded_values_and_the_notes()
    {
        var (admin, _, _, e, i) = await SetupAsync();
        await admin.PutAsJsonAsync($"/api/equipment/{e}", new { name = "PLC-01", type = "plc", notes = "<script>alert(1)</script>", reason = "Add a note" });
        (await TestApp.UploadAsync(admin, i, "rev 1")).EnsureSuccessStatusCode();
        var v = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{i}/versions"))[0].GetProperty("id").GetGuid();
        await admin.PostAsJsonAsync($"/api/versions/{v}/state", new { state = "inreview", reason = "Ready for review" });
        var html = await admin.GetStringAsync($"/api/equipment/{e}/report?lang=en");
        Assert.Contains("Device report", html);
        Assert.Contains("Ready for review", html);
        Assert.DoesNotContain("<script>alert", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Rapport d", await admin.GetStringAsync($"/api/equipment/{e}/report?lang=fr-CA"));
    }
}

public sealed class RestoreSheetTests : IDisposable
{
    private readonly TestApp _app = new(extraSettings: new Dictionary<string, string?> { ["RungVault:Audit:RequireReason"] = "true" });
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task A_restore_sheet_needs_a_reason_leaves_a_trace_and_encodes_values()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", client);
        (await TestApp.UploadAsync(admin, item, "one", "first", "prog<b>.l5k")).EnsureSuccessStatusCode();
        var v = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("id").GetGuid();

        Assert.Equal(422, (int)(await admin.PostAsJsonAsync($"/api/versions/{v}/restore-sheet", new { reason = " " })).StatusCode);
        var r = await admin.PostAsJsonAsync($"/api/versions/{v}/restore-sheet", new { reason = "Drive replaced <script>", lang = "fr-CA" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var html = await r.Content.ReadAsStringAsync();
        Assert.Contains("Feuille de restauration", html);
        Assert.Contains("prog&lt;b&gt;.l5k", html);
        Assert.Contains("Drive replaced &lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("one"u8)), html);
        Assert.Contains("Aucune version de référence", WebUtility.HtmlDecode(html));

        Assert.Contains("version.restore-sheet", await admin.GetStringAsync("/api/audit"));
        Assert.Contains("Restore sheet prepared", await admin.GetStringAsync($"/api/versions/{v}/comments"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await _app.LoginAsync("viewer")).PostAsJsonAsync($"/api/versions/{v}/restore-sheet", new { reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/versions/{Guid.NewGuid()}/restore-sheet", new { reason = "x" })).StatusCode);
    }
}
