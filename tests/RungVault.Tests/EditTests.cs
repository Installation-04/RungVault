using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class EditTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Admin, Guid Client, Guid Site, Guid Panel, Guid Eq, Guid Item)> SetupAsync()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc" });
        var i = await TestApp.PostIdAsync(admin, $"/api/equipment/{e}/items", new { name = "Line1.ACD" });
        return (admin, c, s, p, e, i);
    }

    [Fact]
    public async Task Names_and_the_device_sheet_can_be_corrected_and_the_change_is_audited()
    {
        var (admin, c, s, p, e, i) = await SetupAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/clients/{c}", new { name = "Customer Alpha" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/sites/{s}", new { name = "Plant One", address = "1 Example Street" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/panels/{p}", new { name = "Panel 1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/items/{i}", new { name = "Line1-final.ACD" })).StatusCode);
        var r = await admin.PutAsJsonAsync($"/api/equipment/{e}", new { name = "PLC-01", type = "plc", manufacturer = "Acme", ipAddress = "192.0.2.10", vlan = 20, notes = " " });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var eq = await admin.GetFromJsonAsync<JsonElement>($"/api/equipment/{e}");
        Assert.Equal("Acme", eq.GetProperty("manufacturer").GetString());
        Assert.Equal(20, eq.GetProperty("vlan").GetInt32());
        Assert.Equal(JsonValueKind.Null, eq.GetProperty("notes").ValueKind); // blanks become empty
        Assert.Contains("Customer Alpha", await admin.GetStringAsync("/api/clients"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/clients/{c}", new { name = "  " })).StatusCode);

        var audit = await admin.GetStringAsync($"/api/items/{i}/audit");
        Assert.Contains("item.edit", audit);
        var all = await admin.GetStringAsync("/api/audit");
        Assert.Contains("equipment.edit", all);
        Assert.DoesNotContain("192.0.2.10", all); // values of a device sheet stay out of the trail; only field names are kept
        Assert.Contains("manufacturer", all);
    }

    [Fact]
    public async Task Editing_needs_write_rights_and_deleting_needs_engineering_within_scope()
    {
        var (admin, c, _, p, e, i) = await SetupAsync();
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", c);
        await _app.NewUserAsync(admin, "tech", "Technician", c);
        await _app.NewUserAsync(admin, "eng", "Engineering", c);
        await _app.NewUserAsync(admin, "outsider", "Engineering", other);
        var viewer = await _app.LoginAsync("viewer"); var tech = await _app.LoginAsync("tech");
        var eng = await _app.LoginAsync("eng"); var outsider = await _app.LoginAsync("outsider");

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"/api/panels/{p}", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.PutAsJsonAsync($"/api/panels/{p}", new { name = "Tech rename" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync($"/api/panels/{p}", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.DeleteAsync($"/api/equipment/{e}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.DeleteAsync($"/api/equipment/{e}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await eng.DeleteAsync($"/api/items/{i}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await eng.DeleteAsync($"/api/items/{i}")).StatusCode);
    }

    [Fact]
    public async Task Deleting_hides_but_keeps_the_data_and_a_checked_out_item_cannot_be_deleted()
    {
        var (admin, c, s, p, e, i) = await SetupAsync();
        (await TestApp.UploadAsync(admin, i, "program")).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/items/{i}/checkout", null)).EnsureSuccessStatusCode();
        var locked = await admin.DeleteAsync($"/api/items/{i}");
        Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
        Assert.Equal("locked", (await locked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        (await admin.PostAsync($"/api/items/{i}/undo-checkout", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/equipment/{e}")).StatusCode);
        Assert.DoesNotContain("PLC-01", await admin.GetStringAsync($"/api/panels/{p}/equipment"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/equipment/{e}")).StatusCode);
        Assert.DoesNotContain("PLC-01", await admin.GetStringAsync("/api/tree"));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/sites/{s}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/clients/{c}")).StatusCode);
        Assert.DoesNotContain("Customer A", await admin.GetStringAsync("/api/clients"));

        using var scope = _app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RungVaultDb>();
        var row = await db.Equipment.IgnoreQueryFilters().SingleAsync();
        Assert.NotNull(row.DeletedAt); // still there
        Assert.Equal(1, await db.Versions.IgnoreQueryFilters().CountAsync()); // and so are its versions
        Assert.Contains("equipment.delete", await admin.GetStringAsync("/api/audit"));
    }
}
