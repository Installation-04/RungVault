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
