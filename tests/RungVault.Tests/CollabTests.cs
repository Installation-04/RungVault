using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class FakeMail : IEmailSender
{
    public readonly List<(string To, string Subject, string Body)> Sent = [];
    public bool Fail;
    public bool Enabled => true;
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("smtp down");
        Sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
}

public sealed class CollabTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private sealed record Ver(Guid Id, int Number, string State);
    private static async Task<List<Ver>> VersionsAsync(HttpClient h, Guid item) =>
        (await h.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions")).EnumerateArray()
            .Select(v => new Ver(v.GetProperty("id").GetGuid(), v.GetProperty("number").GetInt32(), v.GetProperty("state").ToString())).ToList();
    private static Task<HttpResponseMessage> StateAsync(HttpClient h, Guid v, string s) => h.PostAsJsonAsync($"/api/versions/{v}/state", new { state = s });
    private static async Task<JsonElement> NotesAsync(HttpClient h) => await h.GetFromJsonAsync<JsonElement>("/api/notifications");
    private static IEnumerable<string> Kinds(JsonElement n) => n.EnumerateArray().Select(x => x.GetProperty("kind").GetString()!);

    [Fact]
    public async Task A_version_goes_through_review_and_the_right_people_are_told()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "tech", "Technician", client);
        await _app.NewUserAsync(admin, "eng", "Engineering", client);
        var tech = await _app.LoginAsync("tech"); var eng = await _app.LoginAsync("eng");
        (await TestApp.UploadAsync(tech, item, "rev 1")).EnsureSuccessStatusCode();
        var v = (await VersionsAsync(tech, item))[0].Id;

        Assert.Equal(HttpStatusCode.Conflict, (await StateAsync(tech, v, "production")).StatusCode); // no shortcut around review
        Assert.Equal(HttpStatusCode.Conflict, (await StateAsync(eng, v, "validated")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(tech, v, "inreview")).StatusCode);
        Assert.Contains("review.requested", Kinds(await NotesAsync(eng)));
        Assert.DoesNotContain("review.requested", Kinds(await NotesAsync(tech))); // not told about their own action

        Assert.Equal(HttpStatusCode.Forbidden, (await StateAsync(tech, v, "validated")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(eng, v, "validated")).StatusCode);
        Assert.Contains("review.approved", Kinds(await NotesAsync(tech)));
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(eng, v, "production")).StatusCode);
        Assert.Contains("review.production", Kinds(await NotesAsync(tech)));
        Assert.Equal(HttpStatusCode.Forbidden, (await StateAsync(tech, v, "draft")).StatusCode); // cannot pull a production version back
        Assert.Equal("2", (await VersionsAsync(tech, item))[0].State); // Production

        // Sent back from review
        (await TestApp.UploadAsync(tech, item, "rev 2", "second")).EnsureSuccessStatusCode();
        var v2 = (await VersionsAsync(tech, item))[0].Id;
        await StateAsync(tech, v2, "inreview");
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(eng, v2, "draft")).StatusCode);
        Assert.Contains("review.rejected", Kinds(await NotesAsync(tech)));
        // The author may withdraw their own submission.
        await StateAsync(tech, v2, "inreview");
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(tech, v2, "draft")).StatusCode);
    }

    [Fact]
    public async Task Notifications_are_private_and_can_be_marked_read()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "tech", "Technician", client);
        await _app.NewUserAsync(admin, "eng", "Engineering", client);
        var tech = await _app.LoginAsync("tech"); var eng = await _app.LoginAsync("eng");
        (await TestApp.UploadAsync(tech, item, "x")).EnsureSuccessStatusCode();
        await StateAsync(tech, (await VersionsAsync(tech, item))[0].Id, "inreview");
        var mine = await NotesAsync(eng);
        var id = mine[0].GetProperty("id").GetGuid();
        Assert.Equal("tech", mine[0].GetProperty("data").GetProperty("by").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await eng.PostAsync($"/api/notifications/{id}/read", null)).StatusCode);
        Assert.DoesNotContain(id, (await eng.GetFromJsonAsync<JsonElement>("/api/notifications?unread=true")).EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));
        (await eng.PostAsync("/api/notifications/read-all", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await eng.GetFromJsonAsync<JsonElement>("/api/notifications?unread=true")).GetArrayLength());
    }

    [Fact]
    public async Task Comments_are_kept_and_the_author_is_told()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "tech", "Technician", client);
        await _app.NewUserAsync(admin, "eng", "Engineering", client);
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", client);
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        await _app.NewUserAsync(admin, "outsider", "Technician", other);
        var tech = await _app.LoginAsync("tech"); var eng = await _app.LoginAsync("eng");
        (await TestApp.UploadAsync(tech, item, "x")).EnsureSuccessStatusCode();
        var v = (await VersionsAsync(tech, item))[0].Id;

        Assert.Equal(HttpStatusCode.BadRequest, (await eng.PostAsJsonAsync($"/api/versions/{v}/comments", new { text = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await eng.PostAsJsonAsync($"/api/versions/{v}/comments", new { text = "Please rename the timer." })).StatusCode);
        var list = await tech.GetFromJsonAsync<JsonElement>($"/api/versions/{v}/comments");
        Assert.Equal("Please rename the timer.", list[0].GetProperty("text").GetString());
        Assert.Contains("review.comment", Kinds(await NotesAsync(tech)));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await _app.LoginAsync("viewer")).PostAsJsonAsync($"/api/versions/{v}/comments", new { text = "hi" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await _app.LoginAsync("viewer")).GetAsync($"/api/versions/{v}/comments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await _app.LoginAsync("outsider")).GetAsync($"/api/versions/{v}/comments")).StatusCode);
    }

    [Fact]
    public async Task A_handover_carries_a_note_versions_and_attachments_to_someone_with_access()
    {
        var admin = await _app.AdminAsync();
        var c = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer A" });
        var s = await TestApp.PostIdAsync(admin, $"/api/clients/{c}/sites", new { name = "Plant" });
        var p = await TestApp.PostIdAsync(admin, $"/api/sites/{s}/panels", new { name = "P1" });
        var e1 = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc" });
        var e2 = await TestApp.PostIdAsync(admin, $"/api/panels/{p}/equipment", new { name = "PLC-02", type = "plc" });
        var i1 = await TestApp.PostIdAsync(admin, $"/api/equipment/{e1}/items", new { name = "a.acd" });
        var i2 = await TestApp.PostIdAsync(admin, $"/api/equipment/{e2}/items", new { name = "b.acd" });
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        var techId = await _app.NewUserAsync(admin, "tech", "Technician", c);
        var engId = await _app.NewUserAsync(admin, "eng", "Engineering", c);
        var outsiderId = await _app.NewUserAsync(admin, "outsider", "Technician", other);
        var tech = await _app.LoginAsync("tech"); var eng = await _app.LoginAsync("eng");
        (await TestApp.UploadAsync(tech, i1, "code")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(tech, i2, "other device")).EnsureSuccessStatusCode();
        var v1 = (await VersionsAsync(tech, i1))[0].Id; var v2 = (await VersionsAsync(tech, i2))[0].Id;
        var photo = new HttpRequestMessage(HttpMethod.Post, $"/api/equipment/{e1}/attachments") { Content = new ByteArrayContent([1, 2, 3]) };
        photo.Headers.Add("X-File-Name", "panel.png");
        var att = (await (await tech.SendAsync(photo)).Content.ReadFromJsonAsync<TestApp.Created>())!.Id;

        var who = (await tech.GetFromJsonAsync<JsonElement>($"/api/equipment/{e1}/recipients")).EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(engId, who); Assert.DoesNotContain(techId, who); Assert.DoesNotContain(outsiderId, who);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync($"/api/equipment/{e1}/handovers", new { toUserId = engId, note = "", versionIds = new[] { v1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync($"/api/equipment/{e1}/handovers", new { toUserId = outsiderId, note = "n", versionIds = new[] { v1 } })).StatusCode); // no access to this customer
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync($"/api/equipment/{e1}/handovers", new { toUserId = techId, note = "n" })).StatusCode); // to oneself
        Assert.Equal(HttpStatusCode.BadRequest, (await tech.PostAsJsonAsync($"/api/equipment/{e1}/handovers", new { toUserId = engId, note = "n", versionIds = new[] { v2 } })).StatusCode); // another device's version

        var ok = await tech.PostAsJsonAsync($"/api/equipment/{e1}/handovers", new { toUserId = engId, note = "Finish the HMI tags tomorrow.", versionIds = new[] { v1 }, attachmentIds = new[] { att } });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var hid = (await ok.Content.ReadFromJsonAsync<TestApp.Created>())!.Id;
        Assert.Contains("handover.received", Kinds(await NotesAsync(eng)));

        var inbox = await eng.GetFromJsonAsync<JsonElement>("/api/handovers");
        Assert.Equal(1, inbox.GetArrayLength());
        Assert.Equal("Finish the HMI tags tomorrow.", inbox[0].GetProperty("note").GetString());
        Assert.Equal(1, inbox[0].GetProperty("versionIds").GetArrayLength());
        Assert.Equal(1, inbox[0].GetProperty("attachmentIds").GetArrayLength());
        Assert.Equal(0, (await tech.GetFromJsonAsync<JsonElement>("/api/handovers")).GetArrayLength());
        Assert.Equal(1, (await tech.GetFromJsonAsync<JsonElement>("/api/handovers?box=sent")).GetArrayLength());

        Assert.Equal(HttpStatusCode.NotFound, (await tech.PostAsync($"/api/handovers/{hid}/acknowledge", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await eng.PostAsync($"/api/handovers/{hid}/acknowledge", null)).StatusCode);
        Assert.NotEqual(JsonValueKind.Null, (await eng.GetFromJsonAsync<JsonElement>("/api/handovers"))[0].GetProperty("acknowledgedAt").ValueKind);
    }

    [Fact]
    public async Task E_mail_is_sent_only_when_configured_and_never_blocks_the_work()
    {
        var mail = new FakeMail();
        using var factory = _app.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<IEmailSender>(); s.AddSingleton<IEmailSender>(mail); }));
        var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/setup", new { username = "admin", displayName = "Admin", password = TestApp.Password })).EnsureSuccessStatusCode();
        var (client, item) = await TestApp.BuildAsync(admin);
        var engId = await TestApp.PostIdAsync(admin, "/api/users", new { username = "eng", displayName = "Eng", password = TestApp.Password, role = "Engineering", clientIds = new[] { client } });
        await _app.NewUserAsync(admin, "tech", "Technician", client);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RungVaultDb>();
            (await db.Users.SingleAsync(u => u.Id == engId)).Email = "eng@example.test";
            await db.SaveChangesAsync();
        }
        var tech = factory.CreateClient();
        (await tech.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password })).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(tech, item, "x")).EnsureSuccessStatusCode();
        var v = (await VersionsAsync(tech, item))[0].Id;
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(tech, v, "inreview")).StatusCode);
        var m = Assert.Single(mail.Sent);
        Assert.Equal("eng@example.test", m.To);
        Assert.Contains("review", m.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("révision", m.Body); // English and French in one message

        mail.Fail = true;
        await StateAsync(tech, v, "draft");
        Assert.Equal(HttpStatusCode.NoContent, (await StateAsync(tech, v, "inreview")).StatusCode); // mail down: still works
        Assert.Single(mail.Sent);
    }

    // ---------- Comparison ----------

    private static string[] L(string s) => TextDiff.ReadLines(new MemoryStream(Encoding.UTF8.GetBytes(s)));

    [Fact]
    public void Text_comparison_reports_added_removed_and_ignores_line_endings()
    {
        var d = TextDiff.Compare(L("a\nb\nc\nd\n"), L("a\r\nB\r\nc\r\nd\r\ne\r\n"));
        Assert.Equal(2, d.Added); Assert.Equal(1, d.Removed); Assert.False(d.Identical);
        Assert.Contains(d.Hunks.SelectMany(h => h.Lines), l => l.Op == '-' && l.Text == "b" && l.A == 2);
        Assert.Contains(d.Hunks.SelectMany(h => h.Lines), l => l.Op == '+' && l.Text == "e" && l.B == 5);
        Assert.True(TextDiff.Compare(L("x\ny\n"), L("x\r\ny")).Identical);
        Assert.True(TextDiff.Compare(L(""), L("")).Identical);
        var fromEmpty = TextDiff.Compare(L(""), L("one\ntwo"));
        Assert.Equal(2, fromEmpty.Added);
    }

    [Fact]
    public void Text_comparison_matches_a_brute_force_check_on_random_inputs()
    {
        var rnd = new Random(7);
        for (var t = 0; t < 300; t++)
        {
            var a = Enumerable.Range(0, rnd.Next(0, 25)).Select(_ => "l" + rnd.Next(0, 6)).ToArray();
            var b = Enumerable.Range(0, rnd.Next(0, 25)).Select(_ => "l" + rnd.Next(0, 6)).ToArray();
            var d = TextDiff.Compare(a, b, context: 1000);
            var lines = d.Hunks.SelectMany(h => h.Lines).ToList();
            Assert.Equal(a, lines.Where(l => l.Op != '+').Select(l => l.Text)); // old side is rebuilt exactly
            Assert.Equal(b, lines.Where(l => l.Op != '-').Select(l => l.Text)); // so is the new side
            Assert.Equal(a.Length - d.Removed, d.Unchanged);
            Assert.Equal(LcsLength(a, b), d.Unchanged); // and the common part is the longest possible
        }
    }

    private static int LcsLength(string[] a, string[] b)
    {
        var t = new int[a.Length + 1, b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                t[i, j] = a[i - 1] == b[j - 1] ? t[i - 1, j - 1] + 1 : Math.Max(t[i - 1, j], t[i, j - 1]);
        return t[a.Length, b.Length];
    }

    [Fact]
    public void Text_comparison_refuses_binary_and_huge_files_and_survives_total_rewrites()
    {
        Assert.Throws<NotTextException>(() => TextDiff.ReadLines(new MemoryStream([65, 0, 66])));
        Assert.Throws<TooLargeException>(() => TextDiff.ReadLines(new MemoryStream(new byte[TextDiff.MaxBytes + 1])));
        var a = Enumerable.Range(0, 6000).Select(i => "old " + i).ToArray();
        var b = Enumerable.Range(0, 6000).Select(i => "new " + i).ToArray();
        var d = TextDiff.Compare(a, b);
        Assert.Equal(6000, d.Added); Assert.Equal(6000, d.Removed);
        Assert.Equal("é", TextDiff.ReadLines(new MemoryStream([0xE9]))[0]); // legacy Latin-1 export
    }

    [Fact]
    public async Task Two_versions_of_an_item_can_be_compared_through_the_api()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        var other = await TestApp.PostIdAsync(admin, "/api/clients", new { name = "Customer B" });
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", client);
        await _app.NewUserAsync(admin, "outsider", "Technician", other);
        (await TestApp.UploadAsync(admin, item, "alpha\nbeta\ngamma\n", "one", "prog.l5k")).EnsureSuccessStatusCode();
        (await TestApp.UploadAsync(admin, item, "alpha\nBETA\ngamma\ndelta\n", "two", "prog.l5k")).EnsureSuccessStatusCode();
        var vs = await VersionsAsync(admin, item); // newest first
        var r = await (await _app.LoginAsync("viewer")).GetFromJsonAsync<JsonElement>($"/api/versions/{vs[1].Id}/compare/{vs[0].Id}");
        Assert.Equal(2, r.GetProperty("added").GetInt32()); Assert.Equal(1, r.GetProperty("removed").GetInt32());
        Assert.Equal(1, r.GetProperty("a").GetProperty("number").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await (await _app.LoginAsync("outsider")).GetAsync($"/api/versions/{vs[1].Id}/compare/{vs[0].Id}")).StatusCode);
        var (_, item2) = await TestApp.BuildAsync(admin, "Customer C");
        (await TestApp.UploadAsync(admin, item2, "zzz")).EnsureSuccessStatusCode();
        var foreign = (await VersionsAsync(admin, item2))[0].Id;
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/versions/{vs[0].Id}/compare/{foreign}")).StatusCode); // must be the same item

        var bin = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item}/versions") { Content = new ByteArrayContent([1, 0, 2, 0]) };
        bin.Headers.Add("X-File-Name", "prog.l5k"); bin.Headers.Add("X-Comment", "binary");
        (await admin.SendAsync(bin)).EnsureSuccessStatusCode();
        var vs2 = await VersionsAsync(admin, item);
        var refused = await admin.GetAsync($"/api/versions/{vs2[1].Id}/compare/{vs2[0].Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("not_text", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
