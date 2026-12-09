using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Api;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class ReminderTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task A_device_without_a_new_version_for_a_while_is_reported_once_to_the_people_of_its_customer()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc" });
        var i = await TestApp.PostIdAsync(admin, $"/api/equipment/{e}/items", new { name = "Line1.ACD" });
        (await TestApp.UploadAsync(admin, i, "rev 1")).EnsureSuccessStatusCode();
        await _app.NewUserAsync(admin, "eng", "Engineering", c);
        await _app.NewUserAsync(admin, "eng2", "Engineering", other);

        using var scope = _app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RungVaultDb>();
        var notes = scope.ServiceProvider.GetRequiredService<NotificationService>();
        Assert.Equal(0, await StaleBackupReminder.RunAsync(db, notes, 30, DateTimeOffset.UtcNow)); // fresh

        var later = DateTimeOffset.UtcNow.AddDays(45);
        Assert.Equal(2, await StaleBackupReminder.RunAsync(db, notes, 30, later)); // the administrator and the engineer of Customer A, not the other customer's engineer
        Assert.Equal(0, await StaleBackupReminder.RunAsync(db, notes, 30, later)); // not again before another period
        var mine = await (await _app.LoginAsync("eng")).GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Contains("backup.stale", mine.ToString());
        var theirs = await (await _app.LoginAsync("eng2")).GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.DoesNotContain("backup.stale", theirs.ToString());
    }
}
