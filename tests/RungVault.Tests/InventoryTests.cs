using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RungVault.Tests;

public sealed class InventoryTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Inventory_shows_freshness_duplicate_ips_search_and_a_formula_safe_csv_within_the_users_scope()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e1 = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "=PLC-01", type = "plc", ipAddress = "192.0.2.10", serialNumber = "SN-123" });
        var e2 = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "HMI-01", type = "hmi", ipAddress = "192.0.2.10" });
        var i = await TestApp.PostIdAsync(admin, $"/api/equipment/{e1}/items", new { name = "Line1.ACD" });
        (await TestApp.UploadAsync(admin, i, "rev 1")).EnsureSuccessStatusCode();

        var rows = await admin.GetFromJsonAsync<JsonElement>("/api/inventory");
        var plc = rows.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == e1);
        var hmi = rows.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == e2);
        Assert.Equal("fresh", plc.GetProperty("status").GetString());
        Assert.Equal("never", hmi.GetProperty("status").GetString());
        Assert.True(plc.GetProperty("duplicateIp").GetBoolean());
        Assert.True(hmi.GetProperty("duplicateIp").GetBoolean());

        var csv = await admin.GetStringAsync("/api/inventory.csv");
        Assert.Contains("\"'=PLC-01\"", csv);

        var found = await admin.GetFromJsonAsync<JsonElement>("/api/search?q=sn-123");
        Assert.Equal(1, found.GetProperty("devices").GetArrayLength());
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>("/api/search?q=line1")).GetProperty("items").GetArrayLength());

        await _app.NewUserAsync(admin, "viewer", "ReadOnly", other);
        var v = await _app.LoginAsync("viewer");
        Assert.Equal(0, (await v.GetFromJsonAsync<JsonElement>("/api/inventory")).GetArrayLength());
        Assert.Equal(0, (await v.GetFromJsonAsync<JsonElement>("/api/search?q=plc")).GetProperty("devices").GetArrayLength());
    }
}

public sealed class ComplianceTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Devices_missing_what_an_audit_asks_for_are_listed_and_scoped_to_the_customer()
    {
        var admin = await _app.AdminAsync();
        var (clientA, item) = await TestApp.BuildAsync(admin, "Customer A"); // PLC-01: no IP, no serial
        (await TestApp.UploadAsync(admin, item, "one")).EnsureSuccessStatusCode();
        var (clientB, _) = await TestApp.BuildAsync(admin, "Customer B"); // never backed up
        await _app.NewUserAsync(admin, "tech", "Technician", clientA);

        var r = await admin.GetFromJsonAsync<JsonElement>("/api/compliance");
        Assert.Equal(2, r.GetProperty("total").GetInt32());
        Assert.Equal(0, r.GetProperty("compliant").GetInt32());
        var byClient = r.GetProperty("devices").EnumerateArray().ToDictionary(d => d.GetProperty("client").GetString()!, d => d.GetProperty("issues").EnumerateArray().Select(x => x.GetString()).ToList());
        Assert.Contains("noReference", byClient["Customer A"]);
        Assert.Contains("noProduction", byClient["Customer A"]);
        Assert.Contains("noSerial", byClient["Customer A"]);
        Assert.DoesNotContain("never", byClient["Customer A"]);
        Assert.Contains("never", byClient["Customer B"]);
        Assert.Equal(1, r.GetProperty("counts").GetProperty("never").GetInt32());

        var mine = await (await _app.LoginAsync("tech")).GetFromJsonAsync<JsonElement>("/api/compliance");
        Assert.Equal(1, mine.GetProperty("total").GetInt32()); // only the customer they can see

        var html = await admin.GetStringAsync("/api/compliance/report?lang=en");
        Assert.Contains("Compliance report", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().GetAsync("/api/compliance")).StatusCode);
    }
}
