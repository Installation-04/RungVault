using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace RungVault.Tests;

public sealed class OfflineLockTests : IDisposable
{
    private readonly TestApp _server = new();
    private readonly List<IDisposable> _peers = [];
    public void Dispose() { foreach (var p in _peers) p.Dispose(); _server.Dispose(); }

    private async Task SetLastSyncAsync(Peer p, DateTimeOffset when) =>
        await p.WithClientAsync(async (_, db) => { (await db.SyncStates.SingleAsync()).LastSyncAt = when; await db.SaveChangesAsync(); return 0; });

    [Fact]
    public async Task A_connected_installation_offline_for_too_long_locks_itself_until_it_synchronizes()
    {
        await _server.AdminAsync();
        var a = await new Peer(_server).StartAsync(); _peers.Add(a);
        await TestApp.BuildAsync(a.Admin);
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/clients")).StatusCode); // not connected: never locked
        await a.ConnectAsync(); await a.SyncAsync();
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/clients")).StatusCode);

        await SetLastSyncAsync(a, DateTimeOffset.UtcNow.AddDays(-89));
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/clients")).StatusCode);

        await SetLastSyncAsync(a, DateTimeOffset.UtcNow.AddDays(-91));
        var locked = await a.Admin.GetAsync("/api/clients");
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        Assert.Equal("offline_expired", (await locked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Locked, (await a.Admin.PostAsJsonAsync("/api/clients", new { name = "Another" })).StatusCode);
        // Signing in and the connection screen stay reachable, so the person can fix it.
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/me")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Locked, (await a.Admin.GetAsync("/api/connection/status")).StatusCode);

        await a.SyncAsync(); // reaching the server unlocks it
        Assert.Equal(HttpStatusCode.OK, (await a.Admin.GetAsync("/api/clients")).StatusCode);
    }
}
