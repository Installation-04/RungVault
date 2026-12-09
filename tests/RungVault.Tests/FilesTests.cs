using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class ResumableUploadTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static async Task<Guid> StartAsync(HttpClient http, Guid item, string name, long size)
    {
        var r = await http.PostAsJsonAsync("/api/uploads", new { fileName = name, totalSize = size, itemId = item });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<TestApp.Created>())!.Id;
    }

    private static Task<HttpResponseMessage> Put(HttpClient http, Guid id, long offset, byte[] data, int from, int count) =>
        http.PutAsync($"/api/uploads/{id}?offset={offset}", new ByteArrayContent(data, from, count));

    [Fact]
    public async Task Upload_can_be_resumed_and_is_verified()
    {
        var admin = await _app.AdminAsync();
        var (_, item) = await TestApp.BuildAsync(admin);
        var data = new byte[3 * 1024 * 1024 + 123]; RandomNumberGenerator.Fill(data);
        var id = await StartAsync(admin, item, "Big.ACD", data.Length);

        Assert.Equal(HttpStatusCode.OK, (await Put(admin, id, 0, data, 0, 1_000_000)).StatusCode);
        // The client lost track (e.g. a dropped connection): it asks where to continue.
        var status = await admin.GetFromJsonAsync<JsonElement>($"/api/uploads/{id}");
        Assert.Equal(1_000_000, status.GetProperty("receivedBytes").GetInt64());
        // Wrong offsets are refused and report the right one.
        var bad = await Put(admin, id, 5, data, 0, 10);
        Assert.Equal(HttpStatusCode.Conflict, bad.StatusCode);
        Assert.Equal(1_000_000, (await bad.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("receivedBytes").GetInt64());
        // Completing early is refused and keeps the session.
        var early = await admin.PostAsJsonAsync($"/api/uploads/{id}/complete", new { itemId = item, comment = "x" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Put(admin, id, 1_000_000, data, 1_000_000, data.Length - 1_000_000)).StatusCode);
        var done = await admin.PostAsJsonAsync($"/api/uploads/{id}/complete", new { itemId = item, comment = "Resumed upload", sha256 = Sha(data) });
        Assert.Equal(HttpStatusCode.Created, done.StatusCode);
        var v = await done.Content.ReadFromJsonAsync<TestApp.Created>();
        Assert.Equal(Sha(data), Sha(await admin.GetByteArrayAsync($"/api/versions/{v!.Id}/download")));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/uploads/{id}")).StatusCode); // session is gone
        Assert.Empty(Directory.GetFiles(Path.Combine(_app.Dir, "uploads"))); // temp file removed
    }

    [Fact]
    public async Task A_wrong_hash_is_rejected_and_nothing_is_stored()
    {
        var admin = await _app.AdminAsync();
        var (_, item) = await TestApp.BuildAsync(admin);
        var data = Encoding.UTF8.GetBytes("some content");
        var id = await StartAsync(admin, item, "a.cfg", data.Length);
        await Put(admin, id, 0, data, 0, data.Length);
        var r = await admin.PostAsJsonAsync($"/api/uploads/{id}/complete", new { itemId = item, comment = "x", sha256 = new string('0', 64) });
        Assert.Equal(422, (int)r.StatusCode);
        Assert.Contains("hash_mismatch", await r.Content.ReadAsStringAsync());
        Assert.Equal("[]", await admin.GetStringAsync($"/api/items/{item}/versions"));
    }

    [Fact]
    public async Task Sessions_are_private_and_respect_locks_and_access()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        var (_, otherItem) = await TestApp.BuildAsync(admin, "Customer B");
        await _app.NewUserAsync(admin, "t1", "Technician", client);
        await _app.NewUserAsync(admin, "t2", "Technician", client);
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", client);
        var t1 = await _app.LoginAsync("t1"); var t2 = await _app.LoginAsync("t2");

        var id = await StartAsync(t1, item, "a.cfg", 3);
        Assert.Equal(HttpStatusCode.NotFound, (await t2.GetAsync($"/api/uploads/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(t2, id, 0, [1, 2, 3], 0, 3)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await _app.LoginAsync("viewer")).PostAsJsonAsync("/api/uploads", new { fileName = "a", totalSize = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await t1.PostAsJsonAsync("/api/uploads", new { fileName = "a", totalSize = 1, itemId = otherItem })).StatusCode);

        // Someone else holds the lock: completing is refused, but the received data is kept for a retry.
        await t2.PostAsync($"/api/items/{item}/checkout", null);
        await Put(t1, id, 0, [1, 2, 3], 0, 3);
        Assert.Equal(HttpStatusCode.Conflict, (await t1.PostAsJsonAsync($"/api/uploads/{id}/complete", new { itemId = item, comment = "c" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await t1.GetAsync($"/api/uploads/{id}")).StatusCode);
        await t2.PostAsync($"/api/items/{item}/undo-checkout", null);
        Assert.Equal(HttpStatusCode.Created, (await t1.PostAsJsonAsync($"/api/uploads/{id}/complete", new { itemId = item, comment = "c" })).StatusCode);
    }

    private sealed class FailingStream(byte[] data, int failAfter) : Stream
    {
        private int _pos;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= failAfter) throw new IOException("connection lost");
            var n = Math.Min(Math.Min(count, data.Length - _pos), failAfter - _pos);
            Array.Copy(data, _pos, buffer, offset, n); _pos += n; return n;
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_chunk_interrupted_midway_is_discarded_and_can_be_resent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rv-up-" + Guid.NewGuid().ToString("N"));
        using var conn = new SqliteConnection("Data Source=:memory:"); conn.Open();
        using var db = new RungVaultDb(new DbContextOptionsBuilder<RungVaultDb>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        try
        {
            var svc = new UploadService(db, new UploadOptions { Dir = dir });
            var data = new byte[200_000]; RandomNumberGenerator.Fill(data);
            var s = await svc.CreateAsync(Guid.Empty, "f.bin", data.Length);
            await Assert.ThrowsAsync<IOException>(() => svc.AppendAsync(s, 0, new FailingStream(data, 70_000)));
            Assert.Equal(0, s.ReceivedBytes); // confirmed offset did not move
            await svc.AppendAsync(s, 0, new MemoryStream(data));
            using var f = svc.OpenComplete(s);
            using var ms = new MemoryStream(); f.CopyTo(ms);
            Assert.Equal(data, ms.ToArray()); // no leftover bytes from the failed attempt
        }
        finally { SqliteConnection.ClearAllPools(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Expired_sessions_are_purged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rv-up-" + Guid.NewGuid().ToString("N"));
        using var conn = new SqliteConnection("Data Source=:memory:"); conn.Open();
        using var db = new RungVaultDb(new DbContextOptionsBuilder<RungVaultDb>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        try
        {
            var svc = new UploadService(db, new UploadOptions { Dir = dir, Lifetime = TimeSpan.FromSeconds(-1) });
            var s = await svc.CreateAsync(Guid.Empty, "f.bin", 10);
            Assert.Null(await svc.GetAsync(s.Id, Guid.Empty));
            await svc.PurgeExpiredAsync();
            Assert.Empty(db.UploadSessions);
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { SqliteConnection.ClearAllPools(); if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

public sealed class ProjectFolderTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private static byte[] MakeZip(params (string Name, string Content)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (n, c) in files) { using var w = z.CreateEntry(n).Open(); w.Write(Encoding.UTF8.GetBytes(c)); }
        return ms.ToArray();
    }

    private static Stream S(byte[] b) => new MemoryStream(b);

    [Fact]
    public void Manifest_lists_every_file_with_its_hash()
    {
        var m = ZipSafety.BuildManifest(S(MakeZip(("Project/main.L5X", "<x/>"), ("Project/sub/io.cfg", "abc"))));
        Assert.Equal(2, m.Count);
        Assert.Equal(7, m.TotalSize);
        Assert.Equal("Project/main.L5X", m.Entries[0].Path);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("abc"u8)), m.Entries.Single(e => e.Path.EndsWith("io.cfg")).Sha256);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    [InlineData("..\\evil.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\x.dll")]
    [InlineData("C:/x")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("bad\u0001name")]
    public void Unsafe_entry_names_are_rejected(string name)
    {
        var ex = Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(MakeZip((name, "x")))));
        Assert.NotEmpty(ex.Message);
    }

    [Fact]
    public void Duplicates_symlinks_and_too_many_entries_are_rejected()
    {
        Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(MakeZip(("A.txt", "1"), ("a.TXT", "2")))));
        Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(MakeZip(("1", "x"), ("2", "x"), ("3", "x"))), new ZipLimits(MaxEntries: 2)));

        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var e = z.CreateEntry("link"); e.ExternalAttributes = (0xA000 | 0x1ED) << 16;
            using var w = e.Open(); w.Write("/etc/passwd"u8);
        }
        var ex = Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(ms.ToArray())));
        Assert.Contains("Symbolic", ex.Message);
    }

    [Fact]
    public void Zip_bombs_are_stopped_by_ratio_and_by_total_size()
    {
        // 40 MiB of zeros compresses to a few KiB (ratio far above the limit).
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = z.CreateEntry("zeros.bin", CompressionLevel.SmallestSize).Open();
            var chunk = new byte[1 << 20];
            for (var i = 0; i < 40; i++) w.Write(chunk);
        }
        Assert.True(ms.Length < 200_000);
        var ex = Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(ms.ToArray())));
        Assert.Contains("ZIP bomb", ex.Message);

        // Even with a permissive ratio, the total size cap applies to the bytes actually produced.
        var ex2 = Assert.Throws<UnsafeArchiveException>(() => ZipSafety.BuildManifest(S(ms.ToArray()), new ZipLimits(MaxRatio: 1e9, MaxTotalBytes: 10 << 20)));
        Assert.Contains("total size", ex2.Message);
    }

    [Fact]
    public void Nested_archives_are_kept_as_files_not_expanded()
    {
        var inner = MakeZip(("deep/../../x", "unsafe only if expanded")); // would be rejected if it were opened
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true)) { using var w = z.CreateEntry("inner.zip").Open(); w.Write(inner); }
        Assert.Equal(1, ZipSafety.BuildManifest(S(ms.ToArray())).Count);
    }

    [Fact]
    public async Task Two_versions_of_a_project_folder_list_the_files_that_differ_and_compare_one_file()
    {
        var admin = await _app.AdminAsync();
        await TestApp.BuildAsync(admin);
        var site = (await admin.GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites")[0];
        var eq = site.GetProperty("panels")[0].GetProperty("equipment")[0].GetProperty("id").GetGuid();
        var folder = await TestApp.PostIdAsync(admin, $"/api/equipment/{eq}/items", new { name = "Project", kind = "folder" });
        async Task Up(byte[] zip, string comment)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{folder}/versions") { Content = new ByteArrayContent(zip) };
            req.Headers.Add("X-File-Name", "Project.zip"); req.Headers.Add("X-Comment", comment);
            (await admin.SendAsync(req)).EnsureSuccessStatusCode();
        }
        await Up(MakeZip(("P/main.txt", "a\nb\nc\n"), ("P/io.cfg", "same"), ("P/old.txt", "gone")), "one");
        await Up(MakeZip(("P/main.txt", "a\nB\nc\n"), ("P/io.cfg", "same"), ("P/new.bin", "x")), "two");
        var vs = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{folder}/versions")).EnumerateArray().OrderBy(v => v.GetProperty("number").GetInt32()).ToList();
        var (a, b) = (vs[0].GetProperty("id").GetGuid(), vs[1].GetProperty("id").GetGuid());

        var r = await admin.GetFromJsonAsync<JsonElement>($"/api/versions/{a}/compare/{b}");
        Assert.Equal("archive", r.GetProperty("kind").GetString());
        Assert.Equal(1, r.GetProperty("added").GetInt32());
        Assert.Equal(1, r.GetProperty("removed").GetInt32());
        Assert.Equal(1, r.GetProperty("changed").GetInt32());
        Assert.Equal(1, r.GetProperty("unchanged").GetInt32());
        var files = r.GetProperty("files").EnumerateArray().ToDictionary(f => f.GetProperty("path").GetString()!, f => f.GetProperty("status").GetString());
        Assert.Equal("changed", files["P/main.txt"]); Assert.Equal("removed", files["P/old.txt"]); Assert.Equal("added", files["P/new.bin"]);

        var one = await admin.GetFromJsonAsync<JsonElement>($"/api/versions/{a}/compare/{b}/file?path=P/main.txt");
        Assert.Equal(1, one.GetProperty("added").GetInt32()); Assert.Equal(1, one.GetProperty("removed").GetInt32());
        var added = await admin.GetFromJsonAsync<JsonElement>($"/api/versions/{a}/compare/{b}/file?path=P/new.bin");
        Assert.Equal(1, added.GetProperty("added").GetInt32()); // absent on one side reads as empty
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/versions/{a}/compare/{Guid.NewGuid()}/file?path=P/main.txt")).StatusCode);
    }

    [Fact]
    public async Task A_project_folder_item_stores_the_zip_and_its_manifest()
    {
        var admin = await _app.AdminAsync();
        var (c, _) = await TestApp.BuildAsync(admin);
        var site = (await admin.GetFromJsonAsync<JsonElement>("/api/tree"))[0].GetProperty("sites")[0];
        var eq = site.GetProperty("panels")[0].GetProperty("equipment")[0].GetProperty("id").GetGuid();
        var folder = await TestApp.PostIdAsync(admin, $"/api/equipment/{eq}/items", new { name = "Project", kind = "folder" });

        var zip = MakeZip(("P/main.L5X", "<x/>"), ("P/io.cfg", "abc"));
        var r = await TestApp.UploadAsync(admin, folder, "", "ignored"); // empty body: not a ZIP
        Assert.Equal(422, (int)r.StatusCode);
        Assert.Contains("unsafe_archive", await r.Content.ReadAsStringAsync());

        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{folder}/versions") { Content = new ByteArrayContent(zip) };
        req.Headers.Add("X-File-Name", "Project.zip"); req.Headers.Add("X-Comment", "Initial");
        var ok = await admin.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var v = (await ok.Content.ReadFromJsonAsync<TestApp.Created>())!.Id;
        var manifest = await admin.GetFromJsonAsync<JsonElement>($"/api/versions/{v}/manifest");
        Assert.Equal(2, manifest.GetProperty("count").GetInt32());
        Assert.Equal(zip, await admin.GetByteArrayAsync($"/api/versions/{v}/download")); // stored exactly as uploaded

        // A hostile archive is rejected and its content is not kept in the store.
        var blobsBefore = Directory.GetFiles(Path.Combine(_app.Dir, "blobs"), "*", SearchOption.AllDirectories).Length;
        var evil = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{folder}/versions") { Content = new ByteArrayContent(MakeZip(("../x", "evil"))) };
        evil.Headers.Add("X-File-Name", "evil.zip"); evil.Headers.Add("X-Comment", "bad");
        Assert.Equal(422, (int)(await admin.SendAsync(evil)).StatusCode);
        Assert.Equal(blobsBefore, Directory.GetFiles(Path.Combine(_app.Dir, "blobs"), "*", SearchOption.AllDirectories).Length);
        Assert.Equal(1, JsonDocument.Parse(await admin.GetStringAsync($"/api/items/{folder}/versions")).RootElement.GetArrayLength());
    }
}

public sealed class AttachmentTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private static async Task<Guid> EquipmentOf(HttpClient http)
    {
        var tree = await http.GetFromJsonAsync<JsonElement>("/api/tree");
        return tree[0].GetProperty("sites")[0].GetProperty("panels")[0].GetProperty("equipment")[0].GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> Attach(HttpClient http, Guid eq, string name, byte[] data)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/equipment/{eq}/attachments") { Content = new ByteArrayContent(data) };
        req.Headers.Add("X-File-Name", Uri.EscapeDataString(name));
        var r = await http.SendAsync(req); r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task A_photo_can_be_linked_to_a_version_of_a_program_of_the_same_device_only()
    {
        var admin = await _app.AdminAsync();
        var (_, item) = await TestApp.BuildAsync(admin);
        (await TestApp.UploadAsync(admin, item, "one")).EnsureSuccessStatusCode();
        var v = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("id").GetGuid();
        var eq = await EquipmentOf(admin);

        async Task<HttpResponseMessage> Post(Guid equipment, Guid? version)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/equipment/{equipment}/attachments") { Content = new ByteArrayContent([1, 2, 3]) };
            req.Headers.Add("X-File-Name", "panel.jpg");
            if (version is { } g) req.Headers.Add("X-Version-Id", g.ToString());
            return await admin.SendAsync(req);
        }
        Assert.Equal(HttpStatusCode.Created, (await Post(eq, v)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Post(eq, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(eq, Guid.NewGuid())).StatusCode);

        var (_, other) = await TestApp.BuildAsync(admin, "Customer B");
        (await TestApp.UploadAsync(admin, other, "zzz")).EnsureSuccessStatusCode();
        var foreign = (await admin.GetFromJsonAsync<JsonElement>($"/api/items/{other}/versions"))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await Post(eq, foreign)).StatusCode); // a version of another device

        var list = await admin.GetFromJsonAsync<JsonElement>($"/api/equipment/{eq}/attachments");
        var linked = list.EnumerateArray().Single(a => a.GetProperty("versionId").ValueKind == JsonValueKind.String);
        Assert.Equal(v, linked.GetProperty("versionId").GetGuid());
        Assert.Equal("Line1.ACD v1", linked.GetProperty("versionLabel").GetString());
    }

    [Fact]
    public async Task Sending_the_same_photo_twice_with_the_same_operation_id_stores_it_once()
    {
        var admin = await _app.AdminAsync();
        await TestApp.BuildAsync(admin);
        var eq = await EquipmentOf(admin);
        var op = Guid.NewGuid();
        async Task<HttpResponseMessage> Post()
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/equipment/{eq}/attachments") { Content = new ByteArrayContent([9, 9, 9]) };
            req.Headers.Add("X-File-Name", "retry.jpg"); req.Headers.Add("X-Operation-Id", op.ToString());
            return await admin.SendAsync(req);
        }
        var first = await Post(); var second = await Post();
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid(), (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>($"/api/equipment/{eq}/attachments")).GetArrayLength());
    }

    [Fact]
    public async Task Photos_show_inline_everything_else_is_a_forced_download()
    {
        var admin = await _app.AdminAsync(); await TestApp.BuildAsync(admin);
        var eq = await EquipmentOf(admin);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg==");
        var photo = await Attach(admin, eq, "panel front.png", png);
        Assert.Equal("photo", photo.GetProperty("kind").GetString());
        var inline = await admin.GetAsync($"/api/attachments/{photo.GetProperty("id").GetGuid()}/download?inline=true");
        Assert.Equal("image/png", inline.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", inline.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(png, await inline.Content.ReadAsByteArrayAsync());

        foreach (var hostile in new[] { "page.html", "image.svg", "run.exe", "manual.pdf" })
        {
            var a = await Attach(admin, eq, hostile, "<script>alert(1)</script>"u8.ToArray());
            Assert.Equal("document", a.GetProperty("kind").GetString());
            var r = await admin.GetAsync($"/api/attachments/{a.GetProperty("id").GetGuid()}/download?inline=true");
            Assert.Equal("application/octet-stream", r.Content.Headers.ContentType!.MediaType); // never rendered, even if inline is asked
            Assert.Equal(hostile, r.Content.Headers.ContentDisposition!.FileNameStar ?? r.Content.Headers.ContentDisposition.FileName);
        }
        Assert.Equal(5, (await admin.GetFromJsonAsync<JsonElement>($"/api/equipment/{eq}/attachments")).GetArrayLength());
    }

    [Fact]
    public async Task Attachments_follow_roles_access_and_soft_delete()
    {
        var admin = await _app.AdminAsync();
        var (a, _) = await TestApp.BuildAsync(admin, "Customer A");
        await TestApp.BuildAsync(admin, "Customer B");
        var tree = await admin.GetFromJsonAsync<JsonElement>("/api/tree");
        var eqB = tree[1].GetProperty("sites")[0].GetProperty("panels")[0].GetProperty("equipment")[0].GetProperty("id").GetGuid();
        var eqA = tree[0].GetProperty("sites")[0].GetProperty("panels")[0].GetProperty("equipment")[0].GetProperty("id").GetGuid();
        var attB = await Attach(admin, eqB, "b.pdf", [1, 2, 3]);
        await _app.NewUserAsync(admin, "tech", "Technician", a);
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", a);
        var tech = await _app.LoginAsync("tech"); var viewer = await _app.LoginAsync("viewer");

        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync($"/api/equipment/{eqB}/attachments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync($"/api/attachments/{attB.GetProperty("id").GetGuid()}/download")).StatusCode);
        var mine = await Attach(tech, eqA, "mine.pdf", [9, 9]);
        var up = new HttpRequestMessage(HttpMethod.Post, $"/api/equipment/{eqA}/attachments") { Content = new ByteArrayContent([1]) };
        up.Headers.Add("X-File-Name", "v.pdf");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendAsync(up)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/attachments/{mine.GetProperty("id").GetGuid()}/download")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/attachments/{mine.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await tech.DeleteAsync($"/api/attachments/{mine.GetProperty("id").GetGuid()}")).StatusCode);
        Assert.Equal(0, (await tech.GetFromJsonAsync<JsonElement>($"/api/equipment/{eqA}/attachments")).GetArrayLength());
        Assert.Contains("attachment.delete", await admin.GetStringAsync("/api/audit?take=5"));
    }

    [Fact]
    public async Task Attachments_survive_backup_and_restore()
    {
        var admin = await _app.AdminAsync(); await TestApp.BuildAsync(admin);
        var eq = await EquipmentOf(admin);
        var data = new byte[200_000]; RandomNumberGenerator.Fill(data);
        var att = await Attach(admin, eq, "wiring.pdf", data);
        var id = att.GetProperty("id").GetGuid();
        var created = await admin.PostAsJsonAsync("/api/backups", new { });
        var name = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;

        _app.ExecuteSql("DELETE FROM Attachments;", "DELETE FROM \"Attachments\";");
        Directory.Delete(Path.Combine(_app.Dir, "blobs"), true);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/attachments/{id}/download")).StatusCode);

        var restore = await admin.PostAsJsonAsync($"/api/backups/{name}/restore", new { confirm = "RESTORE" });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal(data, await admin.GetByteArrayAsync($"/api/attachments/{id}/download"));
    }
}
