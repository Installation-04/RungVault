using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace RungVault.Tests;

public sealed class MetadataSyncTests : IDisposable
{
    private readonly TestApp _server = new();
    private readonly List<IDisposable> _peers = [];
    public void Dispose() { foreach (var p in _peers) p.Dispose(); _server.Dispose(); }

    private async Task<Peer> PeerAsync() { var p = await new Peer(_server).StartAsync(); _peers.Add(p); return p; }

    /// <summary>Two installations that already share one customer tree through the server.</summary>
    private async Task<(Peer A, Peer B, HttpClient Server, Guid Client, Guid Equipment, Guid Item, Guid Version)> SharedAsync()
    {
        var server = await _server.AdminAsync();
        var a = await PeerAsync(); var b = await PeerAsync();
        var (client, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "program rev A")).EnsureSuccessStatusCode();
        var eq = await a.WithClientAsync(async (_, db) => (await db.Items.SingleAsync(i => i.Id == item)).EquipmentId);
        var version = (await a.Admin.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("id").GetGuid();
        await a.ConnectAsync(); await a.SyncAsync();
        await b.ConnectAsync(); await b.SyncAsync();
        return (a, b, server, client, eq, item, version);
    }

    private static object Sheet(string? firmware = null, string? ip = null, string? notes = null) =>
        new { name = "PLC-01", type = "plc", firmware, ipAddress = ip, notes };

    [Fact]
    public async Task Review_comments_travel_both_ways_once_and_in_order()
    {
        var (a, b, server, _, _, _, version) = await SharedAsync();
        (await a.Admin.PostAsJsonAsync($"/api/versions/{version}/comments", new { text = "Check the timer preset" })).EnsureSuccessStatusCode();
        await a.SyncAsync(); await b.SyncAsync();
        (await b.Admin.PostAsJsonAsync($"/api/versions/{version}/comments", new { text = "Fixed in rev B" })).EnsureSuccessStatusCode();
        await b.SyncAsync(); await a.SyncAsync();
        // A second round changes nothing: no bounce, no duplicate.
        await a.SyncAsync(); await b.SyncAsync();

        foreach (var http in new[] { server, a.Admin, b.Admin })
        {
            var rows = await http.GetFromJsonAsync<JsonElement>($"/api/versions/{version}/comments");
            Assert.Equal("Check the timer preset|Fixed in rev B", string.Join("|", rows.EnumerateArray().Select(r => r.GetProperty("text").GetString())));
        }
        Assert.Equal(2, await a.CountAsync<RungVault.Domain.ReviewComment>());
    }

    [Fact]
    public async Task A_comment_on_a_local_only_customer_stays_on_the_machine()
    {
        var server = await _server.AdminAsync();
        var a = await PeerAsync();
        var (client, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, "secret program")).EnsureSuccessStatusCode();
        var version = (await a.Admin.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("id").GetGuid();
        await a.WithClientAsync(async (_, db) => { (await db.Clients.SingleAsync(c => c.Id == client)).LocalOnly = true; await db.SaveChangesAsync(); return 0; });
        (await a.Admin.PostAsJsonAsync($"/api/versions/{version}/comments", new { text = "private note" })).EnsureSuccessStatusCode();
        await a.ConnectAsync(); await a.SyncAsync();
        Assert.DoesNotContain("private note", await server.GetStringAsync("/api/clients"));
        Assert.Equal(HttpStatusCode.NotFound, (await server.GetAsync($"/api/versions/{version}/comments")).StatusCode);
    }

    [Fact]
    public async Task Edits_to_different_fields_of_the_same_row_are_both_kept()
    {
        var (a, b, server, _, eq, _, _) = await SharedAsync();
        (await a.Admin.PutAsJsonAsync($"/api/equipment/{eq}", Sheet(firmware: "v2"))).EnsureSuccessStatusCode();
        (await b.Admin.PutAsJsonAsync($"/api/equipment/{eq}", Sheet(ip: "192.0.2.10"))).EnsureSuccessStatusCode();

        var ra = await a.SyncAsync();
        var rb = await b.SyncAsync();
        Assert.Equal(0, ra.Conflicts + rb.Conflicts);
        await a.SyncAsync();

        foreach (var http in new[] { server, a.Admin, b.Admin })
        {
            var e = await http.GetFromJsonAsync<JsonElement>($"/api/equipment/{eq}");
            Assert.Equal("v2", e.GetProperty("firmware").GetString());
            Assert.Equal("192.0.2.10", e.GetProperty("ipAddress").GetString());
        }
        Assert.Equal(0, (await server.GetFromJsonAsync<JsonElement>("/api/metadata-conflicts")).GetArrayLength());
    }

    [Fact]
    public async Task The_same_field_changed_on_both_sides_waits_for_a_person_and_either_answer_spreads()
    {
        var (a, b, server, client, _, _, _) = await SharedAsync();
        (await a.Admin.PutAsJsonAsync($"/api/clients/{client}", new { name = "Customer Alpha" })).EnsureSuccessStatusCode();
        (await b.Admin.PutAsJsonAsync($"/api/clients/{client}", new { name = "Customer Beta" })).EnsureSuccessStatusCode();

        await a.SyncAsync();
        var rb = await b.SyncAsync();
        Assert.Equal(1, rb.Conflicts);

        // The first writer stays until someone decides; the second installation falls back to the shared value.
        Assert.Contains("Customer Alpha", await server.GetStringAsync("/api/clients"));
        Assert.Contains("Customer Alpha", await b.Admin.GetStringAsync("/api/clients"));
        var open = await server.GetFromJsonAsync<JsonElement>("/api/metadata-conflicts");
        Assert.Equal(1, open.GetArrayLength());
        Assert.Equal("Name", open[0].GetProperty("field").GetString());
        var id = open[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.BadRequest, (await server.PostAsJsonAsync($"/api/metadata-conflicts/{id}/resolve", new { choice = "both" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await server.PostAsJsonAsync($"/api/metadata-conflicts/{id}/resolve", new { choice = "incoming" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await server.PostAsJsonAsync($"/api/metadata-conflicts/{id}/resolve", new { choice = "server" })).StatusCode);

        await a.SyncAsync(); await b.SyncAsync();
        foreach (var http in new[] { server, a.Admin, b.Admin })
            Assert.Contains("Customer Beta", await http.GetStringAsync("/api/clients"));
        Assert.Equal(0, (await server.GetFromJsonAsync<JsonElement>("/api/metadata-conflicts")).GetArrayLength());
    }

    [Fact]
    public async Task Deleting_an_item_on_one_installation_removes_it_on_the_others_and_a_replay_changes_nothing()
    {
        var (a, b, server, _, eq, item, _) = await SharedAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await a.Admin.DeleteAsync($"/api/items/{item}")).StatusCode);
        await a.SyncAsync(); await b.SyncAsync();
        Assert.DoesNotContain("Line1", await b.Admin.GetStringAsync($"/api/equipment/{eq}/items"));
        Assert.DoesNotContain("Line1", await server.GetStringAsync($"/api/equipment/{eq}/items"));
        var again = await a.SyncAsync();
        Assert.Equal(0, again.Pushed);
    }

    [Fact]
    public async Task A_review_state_set_on_one_installation_reaches_the_others()
    {
        var (a, b, server, _, _, item, version) = await SharedAsync();
        (await a.Admin.PostAsJsonAsync($"/api/versions/{version}/state", new { state = "InReview" })).EnsureSuccessStatusCode();
        await a.SyncAsync(); await b.SyncAsync();
        foreach (var http in new[] { server, b.Admin })
            Assert.Equal(3, (await http.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("state").GetInt32()); // InReview

        // The transition table applies to the local app as well.
        var (a2, v2) = (a, version);
        Assert.Equal(HttpStatusCode.Conflict, (await a2.Admin.PostAsJsonAsync($"/api/versions/{v2}/state", new { state = "Production" })).StatusCode);
    }
}
