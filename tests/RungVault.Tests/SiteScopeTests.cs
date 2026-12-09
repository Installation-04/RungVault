using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RungVault.Tests;

/// <summary>A person can be limited to some sites of a customer: everything below the other sites must read as absent, whatever the route.</summary>
public sealed class SiteScopeTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private sealed record World(HttpClient Admin, Guid Client, Guid SiteA, Guid SiteB, Guid PanelA, Guid PanelB, Guid EqA, Guid EqB, Guid ItemA, Guid ItemB, Guid VerA, Guid VerB);

    private async Task<World> BuildAsync()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var sa = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant A" });
        var sb = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant B" });
        var pa = await TestApp.PostIdAsync(admin, $"/api/sites/{sa}/panels", new { name = "PA" });
        var pb = await TestApp.PostIdAsync(admin, $"/api/sites/{sb}/panels", new { name = "PB" });
        var ea = await TestApp.PostIdAsync(admin, $"/api/panels/{pa}/equipment", new { name = "PLC-A", type = "plc", ipAddress = "10.0.0.1" });
        var eb = await TestApp.PostIdAsync(admin, $"/api/panels/{pb}/equipment", new { name = "PLC-B", type = "plc", ipAddress = "10.0.0.2" });
        var ia = await TestApp.PostIdAsync(admin, $"/api/equipment/{ea}/items", new { name = "A.ACD" });
        var ib = await TestApp.PostIdAsync(admin, $"/api/equipment/{eb}/items", new { name = "B.ACD" });
        (await TestApp.UploadAsync(admin, ia, "a")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(admin, ib, "b")).EnsureSuccessStatusCode();
        var va = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{ia}/versions"))[0].GetProperty("id").GetGuid();
        var vb = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{ib}/versions"))[0].GetProperty("id").GetGuid();
        return new(admin, c, sa, sb, pa, pb, ea, eb, ia, ib, va, vb);
    }

    private static async Task SetAccess(World w, Guid user, Guid[] clients, Guid[] sites) =>
        (await w.Admin.PostAsJsonAsync($"/api/users/{user}/access", new { clientIds = clients, siteIds = sites })).EnsureSuccessStatusCode();

    [Fact]
    public async Task A_person_limited_to_one_site_sees_only_that_site_by_every_route()
    {
        var w = await BuildAsync();
        var id = await _app.NewUserAsync(w.Admin, "tech", "Technician", w.Client);
        var open = await _app.LoginAsync("tech");
        Assert.Equal(2, (await open.GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites").GetArrayLength()); // no site listed: the whole customer

        await SetAccess(w, id, [w.Client], [w.SiteA]);
        var tech = await _app.LoginAsync("tech");
        var tree = await tech.GetFromJsonAsync<JsonElement>("/api/tree");
        Assert.Single(tree.EnumerateArray());
        var sites = tree[0].GetProperty("sites");
        Assert.Equal(1, sites.GetArrayLength());
        Assert.Equal("Plant A", sites[0].GetProperty("name").GetString());
        Assert.Contains("Plant A", await tech.GetStringAsync($"/api/clients/{w.Client}/sites"));
        Assert.DoesNotContain("Plant B", await tech.GetStringAsync($"/api/clients/{w.Client}/sites"));

        // the other site, one level at a time: every id reads as absent
        foreach (var url in new[]
        {
            $"/api/sites/{w.SiteB}/panels", $"/api/panels/{w.PanelB}/equipment", $"/api/equipment/{w.EqB}", $"/api/equipment/{w.EqB}/items", $"/api/equipment/{w.EqB}/attachments",
            $"/api/items/{w.ItemB}/versions", $"/api/versions/{w.VerB}/manifest", $"/api/versions/{w.VerB}/download", $"/api/versions/{w.VerB}/comments",
            $"/api/versions/{w.VerA}/compare/{w.VerB}", $"/api/equipment/{w.EqB}/report", $"/api/panels/{w.PanelB}/ip-check?ip=10.0.0.2", $"/api/equipment/{w.EqB}/recipients",
        })
            Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsJsonAsync($"/api/sites/{w.SiteB}/panels", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsJsonAsync($"/api/equipment/{w.EqB}/items", new { name = "X.ACD" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TestApp.UploadAsync(tech, w.ItemB, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsJsonAsync($"/api/versions/{w.VerB}/restore-sheet", new { reason = "x" })).StatusCode);

        // ... while their own site works as usual
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/equipment/{w.EqA}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/versions/{w.VerA}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await TestApp.UploadAsync(tech, w.ItemA, "a2")).StatusCode);

        // lists built from many devices
        var inv = await tech.GetStringAsync("/api/inventory");
        Assert.Contains("PLC-A", inv); Assert.DoesNotContain("PLC-B", inv);
        var search = await tech.GetStringAsync("/api/search?q=PLC");
        Assert.Contains("PLC-A", search); Assert.DoesNotContain("PLC-B", search);
        Assert.DoesNotContain("PLC-B", await tech.GetStringAsync("/api/compliance"));
        Assert.DoesNotContain("B.ACD", await tech.GetStringAsync("/api/search?q=ACD"));
        Assert.DoesNotContain("PLC-B", await tech.GetStringAsync("/api/inventory.csv"));
    }

    [Fact]
    public async Task Whole_customer_features_do_not_open_a_customer_limited_to_some_sites()
    {
        var w = await BuildAsync();
        var id = await _app.NewUserAsync(w.Admin, "tech", "Technician", w.Client);
        await SetAccess(w, id, [w.Client], [w.SiteA]);
        var tech = await _app.LoginAsync("tech");
        // a pack covers a whole customer: refused for a partial customer
        var pack = await tech.PostAsJsonAsync("/api/export", new { clientIds = new[] { w.Client } });
        Assert.NotEqual(HttpStatusCode.OK, pack.StatusCode);
    }

    [Fact]
    public async Task The_administrator_sets_and_reads_the_sites_and_a_new_site_stays_visible_to_its_creator()
    {
        var w = await BuildAsync();
        var id = await _app.NewUserAsync(w.Admin, "tech", "Technician", w.Client);
        var other = await TestApp.PostIdAsync(w.Admin, "/api/clients", new { name = "Customer B" });
        var foreignSite = await TestApp.PostIdAsync(w.Admin, $"/api/clients/{other}/sites", new { name = "Elsewhere" });
        // a site of a customer the person does not have is ignored
        await SetAccess(w, id, [w.Client], [w.SiteA, foreignSite]);
        var row = (await w.Admin.GetFromJsonAsync<JsonElement>("/api/users")).EnumerateArray().Single(u => u.GetProperty("username").GetString() == "tech");
        Assert.Equal([w.SiteA], row.GetProperty("siteIds").EnumerateArray().Select(x => x.GetGuid()).ToArray());

        var tech = await _app.LoginAsync("tech");
        var created = await TestApp.PostIdAsync(tech, $"/api/clients/{w.Client}/sites", new { name = "Plant C" });
        var names = (await tech.GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites").EnumerateArray().Select(s => s.GetProperty("name").GetString()).ToList();
        Assert.Equal(["Plant A", "Plant C"], names);
        Assert.Equal(HttpStatusCode.Created, (await tech.PostAsJsonAsync($"/api/sites/{created}/panels", new { name = "PC" })).StatusCode);

        (await w.Admin.PostAsJsonAsync($"/api/users/{id}/access", new { clientIds = new[] { w.Client } })).EnsureSuccessStatusCode(); // sites not mentioned: unchanged
        Assert.Equal(2, (await (await _app.LoginAsync("tech")).GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites").GetArrayLength());
        await SetAccess(w, id, [w.Client], []); // back to the whole customer
        Assert.Equal(3, (await (await _app.LoginAsync("tech")).GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites").GetArrayLength());
    }

    [Fact]
    public async Task Handover_recipients_and_review_requests_respect_the_sites()
    {
        var w = await BuildAsync();
        var onlyA = await _app.NewUserAsync(w.Admin, "usera", "Technician", w.Client);
        var onlyB = await _app.NewUserAsync(w.Admin, "userb", "Technician", w.Client);
        await _app.NewUserAsync(w.Admin, "usern", "Technician", w.Client);
        await SetAccess(w, onlyA, [w.Client], [w.SiteA]);
        await SetAccess(w, onlyB, [w.Client], [w.SiteB]);
        var rec = await w.Admin.GetStringAsync($"/api/equipment/{w.EqA}/recipients");
        Assert.Contains("usera", rec); Assert.Contains("usern", rec); Assert.DoesNotContain("userb", rec);
        var bad = await w.Admin.PostAsJsonAsync($"/api/equipment/{w.EqA}/handovers", new { toUserId = onlyB, note = "take it" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("recipient_has_no_access", await bad.Content.ReadAsStringAsync());
        (await w.Admin.PostAsJsonAsync($"/api/equipment/{w.EqA}/handovers", new { toUserId = onlyA, note = "take it" })).EnsureSuccessStatusCode();
    }
}
