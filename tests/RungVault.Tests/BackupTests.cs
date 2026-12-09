using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Api;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Backup;

namespace RungVault.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly List<TestApp> _apps = [];
    public BackupTests() => BackupCrypto.DefaultMemoryKb = 1024; // fast key derivation in tests
    public void Dispose() { foreach (var a in _apps) a.Dispose(); }

    private TestApp NewApp(bool? pg = null) { var a = new TestApp(pg); _apps.Add(a); return a; }

    private sealed record Seeded(Guid Client, Guid Item, string Tree, string Versions, Dictionary<Guid, string> Hashes);

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static async Task<Seeded> SeedAsync(TestApp app, HttpClient admin)
    {
        var (client, item) = await TestApp.BuildAsync(admin, "Customer A");
        await app.NewUserAsync(admin, "tech", "Technician", client);
        var big = new byte[3 * 1024 * 1024 + 17];
        RandomNumberGenerator.Fill(big);
        foreach (var (content, comment) in new[] { (Encoding.UTF8.GetBytes("first"), "one"), (big, "big binary") })
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item}/versions") { Content = new ByteArrayContent(content) };
            req.Headers.Add("X-File-Name", "Line1.ACD"); req.Headers.Add("X-Comment", comment);
            (await admin.SendAsync(req)).EnsureSuccessStatusCode();
        }
        return await SnapshotAsync(admin, client, item);
    }

    private static async Task<Seeded> SnapshotAsync(HttpClient http, Guid client, Guid item)
    {
        var versions = await http.GetStringAsync($"/api/items/{item}/versions");
        var hashes = new Dictionary<Guid, string>();
        foreach (var v in JsonDocument.Parse(versions).RootElement.EnumerateArray())
        {
            var id = v.GetProperty("id").GetGuid();
            hashes[id] = Sha(await http.GetByteArrayAsync($"/api/versions/{id}/download"));
        }
        return new Seeded(client, item, await http.GetStringAsync("/api/tree"), versions, hashes);
    }

    private static async Task<string> CreateBackupAsync(HttpClient admin, string? password = null)
    {
        var r = await admin.PostAsJsonAsync("/api/backups", new { password });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;
    }

    private static Task<HttpResponseMessage> Restore(HttpClient admin, string name, string? password = null, string confirm = "RESTORE") =>
        admin.PostAsJsonAsync($"/api/backups/{name}/restore", new { password, confirm });

    private static void Wipe(TestApp app)
    {
        app.ExecuteSql(
            "DELETE FROM Clients; DELETE FROM Sites; DELETE FROM Zones; DELETE FROM Panels; DELETE FROM Equipment; DELETE FROM Items; DELETE FROM Versions; DELETE FROM Operations;",
            "DELETE FROM \"Clients\"; DELETE FROM \"Sites\"; DELETE FROM \"Zones\"; DELETE FROM \"Panels\"; DELETE FROM \"Equipment\"; DELETE FROM \"Items\"; DELETE FROM \"Versions\"; DELETE FROM \"Operations\";");
        var blobs = Path.Combine(app.Dir, "blobs");
        if (Directory.Exists(blobs)) Directory.Delete(blobs, true);
    }

    [Fact]
    public async Task Backup_erase_restore_and_compare()
    {
        var app = NewApp(); var admin = await app.AdminAsync();
        var before = await SeedAsync(app, admin);
        var name = await CreateBackupAsync(admin);

        Wipe(app);
        Assert.Equal("[]", await admin.GetStringAsync("/api/tree"));

        var r = await Restore(admin, name);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var after = await SnapshotAsync(admin, before.Client, before.Item);
        Assert.Equal(before.Tree, after.Tree);
        Assert.Equal(before.Versions, after.Versions);
        Assert.Equal(before.Hashes, after.Hashes);
        // The restore leaves a verifiable audit chain that includes the restore itself.
        var verify = await admin.GetFromJsonAsync<JsonElement>("/api/audit/verify");
        Assert.True(verify.GetProperty("intact").GetBoolean());
        Assert.Contains("backup.restore", await admin.GetStringAsync("/api/audit?take=5"));
        // A safety copy of the pre-restore state was kept.
        Assert.Contains((await admin.GetFromJsonAsync<JsonElement>("/api/backups")).EnumerateArray(), b => b.GetProperty("name").GetString()!.StartsWith("pre-restore-"));
    }

    [Fact]
    public async Task Archive_restores_into_a_fresh_vault_and_users_can_sign_in()
    {
        var src = NewApp(); var admin = await src.AdminAsync();
        var before = await SeedAsync(src, admin);
        var name = await CreateBackupAsync(admin);
        var bytes = await admin.GetByteArrayAsync($"/api/backups/{name}/download");

        var dst = NewApp(); var dstAdmin = await dst.AdminAsync();
        var up = await dstAdmin.PostAsync("/api/backups/upload", new ByteArrayContent(bytes));
        up.EnsureSuccessStatusCode();
        var uploaded = (await up.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;
        var inspect = await dstAdmin.PostAsJsonAsync($"/api/backups/{uploaded}/inspect", new { });
        Assert.Equal(HttpStatusCode.OK, inspect.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Restore(dstAdmin, uploaded)).StatusCode);

        var tech = await dst.LoginAsync("tech");
        Assert.Equal(before.Tree, await tech.GetStringAsync("/api/tree"));
        var after = await SnapshotAsync(tech, before.Client, before.Item);
        Assert.Equal(before.Hashes, after.Hashes);
    }

    [Fact]
    public async Task Backups_move_between_SQLite_and_PostgreSQL_in_both_directions()
    {
        if (!TestApp.PostgresAvailable) return; // needs RV_TEST_POSTGRES
        foreach (var (fromPg, toPg) in new[] { (false, true), (true, false) })
        {
            var src = NewApp(fromPg); var admin = await src.AdminAsync();
            var before = await SeedAsync(src, admin);
            var name = await CreateBackupAsync(admin);
            var bytes = await admin.GetByteArrayAsync($"/api/backups/{name}/download");
            var dst = NewApp(toPg); var dstAdmin = await dst.AdminAsync();
            var uploaded = (await (await dstAdmin.PostAsync("/api/backups/upload", new ByteArrayContent(bytes))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;
            Assert.Equal(HttpStatusCode.OK, (await Restore(dstAdmin, uploaded)).StatusCode);
            // Users came from the archive, so the old session is gone: sign in again with the source credentials.
            dstAdmin = await dst.LoginAsync("admin");
            var after = await SnapshotAsync(dstAdmin, before.Client, before.Item);
            Assert.Equal(before.Hashes, after.Hashes);
            Assert.True((await dstAdmin.GetFromJsonAsync<JsonElement>("/api/audit/verify")).GetProperty("intact").GetBoolean());
            // New audit entries after a cross-provider restore keep working (sequence reset).
            await TestApp.PostIdAsync(dstAdmin, "/api/clients", new { name = "Customer B" });
        }
    }

    [Fact]
    public async Task Encrypted_backup_needs_the_right_password()
    {
        var app = NewApp(); var admin = await app.AdminAsync();
        await SeedAsync(app, admin);
        var name = await CreateBackupAsync(admin, "a-strong-passphrase");
        var raw = await admin.GetByteArrayAsync($"/api/backups/{name}/download");
        Assert.Equal("RVBK", Encoding.ASCII.GetString(raw, 0, 4));

        async Task<(HttpStatusCode, string)> Inspect(string? pw)
        {
            var r = await admin.PostAsJsonAsync($"/api/backups/{name}/inspect", new { password = pw });
            return (r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        var none = await Inspect(null);
        Assert.Equal(422, (int)none.Item1); Assert.Contains("password_required", none.Item2);
        var wrong = await Inspect("not-the-passphrase");
        Assert.Equal(422, (int)wrong.Item1); Assert.Contains("wrong_password", wrong.Item2);
        Assert.Equal(HttpStatusCode.OK, (await Inspect("a-strong-passphrase")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Restore(admin, name, "a-strong-passphrase")).StatusCode);
    }

    [Fact]
    public async Task Tampered_archives_are_rejected_before_anything_changes()
    {
        var app = NewApp(); var admin = await app.AdminAsync();
        var before = await SeedAsync(app, admin);
        var name = await CreateBackupAsync(admin);
        var path = Path.Combine(app.Dir, "backups", name);

        // 1. Change the content of one stored file but keep its name.
        var forged = Path.Combine(app.Dir, "backups", "forged.rvbackup");
        File.Copy(path, forged);
        using (var z = ZipFile.Open(forged, ZipArchiveMode.Update))
        {
            var entry = z.Entries.First(e => e.FullName.StartsWith("blobs/"));
            var n = entry.FullName; entry.Delete();
            using var w = z.CreateEntry(n).Open(); w.Write("tampered"u8);
        }
        var r = await admin.PostAsJsonAsync("/api/backups/forged.rvbackup/restore", new { confirm = "RESTORE" });
        Assert.Equal(422, (int)r.StatusCode);
        Assert.Contains("corrupted", await r.Content.ReadAsStringAsync());
        Assert.Equal(before.Tree, await admin.GetStringAsync("/api/tree")); // untouched

        // 2. An encrypted archive with one flipped byte fails authentication.
        var enc = await CreateBackupAsync(admin, "pw-for-tamper-test");
        var encPath = Path.Combine(app.Dir, "backups", enc);
        var bytes = File.ReadAllBytes(encPath); bytes[bytes.Length / 2] ^= 0x55; File.WriteAllBytes(encPath, bytes);
        var r2 = await admin.PostAsJsonAsync($"/api/backups/{enc}/inspect", new { password = "pw-for-tamper-test" });
        Assert.Equal(422, (int)r2.StatusCode);

        // 3. A truncated encrypted archive is detected.
        var enc2 = await CreateBackupAsync(admin, "pw-for-tamper-test");
        var p2 = Path.Combine(app.Dir, "backups", enc2);
        var all = File.ReadAllBytes(p2); File.WriteAllBytes(p2, all[..(all.Length - 40000)]);
        Assert.Equal(422, (int)(await admin.PostAsJsonAsync($"/api/backups/{enc2}/inspect", new { password = "pw-for-tamper-test" })).StatusCode);
    }

    [Fact]
    public async Task Hostile_entry_names_and_newer_schemas_are_refused()
    {
        var app = NewApp(); var admin = await app.AdminAsync();
        await SeedAsync(app, admin);
        var name = await CreateBackupAsync(admin);

        var slip = Path.Combine(app.Dir, "backups", "slip.rvbackup");
        File.Copy(Path.Combine(app.Dir, "backups", name), slip);
        using (var z = ZipFile.Open(slip, ZipArchiveMode.Update)) { using var w = z.CreateEntry("../../evil.txt").Open(); w.Write("x"u8); }
        var r = await admin.PostAsJsonAsync("/api/backups/slip.rvbackup/inspect", new { });
        Assert.Equal(422, (int)r.StatusCode);
        Assert.Contains("Unexpected entry", await r.Content.ReadAsStringAsync());

        var newer = Path.Combine(app.Dir, "backups", "newer.rvbackup");
        File.Copy(Path.Combine(app.Dir, "backups", name), newer);
        using (var z = ZipFile.Open(newer, ZipArchiveMode.Update))
        {
            string text; using (var rd = new StreamReader(z.GetEntry("manifest.json")!.Open())) text = rd.ReadToEnd();
            z.GetEntry("manifest.json")!.Delete();
            using var w = new StreamWriter(z.CreateEntry("manifest.json").Open());
            w.Write(text.Replace($"\"SchemaVersion\": {BackupFormat.SchemaVersion}", "\"SchemaVersion\": 99"));
        }
        var r2 = await admin.PostAsJsonAsync("/api/backups/newer.rvbackup/inspect", new { });
        Assert.Equal(422, (int)r2.StatusCode);
        Assert.Contains("too_new", await r2.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/backups/..%2F..%2Fetc%2Fpasswd/inspect", new { })).StatusCode);
    }

    [Fact]
    public async Task Only_administrators_can_use_backups_and_restore_needs_confirmation()
    {
        var app = NewApp(); var admin = await app.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(admin);
        await app.NewUserAsync(admin, "eng", "Engineering", client);
        var eng = await app.LoginAsync("eng");
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync("/api/backups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.PostAsJsonAsync("/api/backups", new { })).StatusCode);
        var name = await CreateBackupAsync(admin);
        Assert.Equal(HttpStatusCode.BadRequest, (await Restore(admin, name, confirm: "yes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Factory.CreateClient().GetAsync("/api/backups")).StatusCode);
    }

    [Fact]
    public void Retention_removes_only_old_automatic_backups()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rv-ret-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var svc = new BackupService(null!, null!, new BackupOptions { Dir = dir });
            var t0 = DateTime.UtcNow;
            for (var i = 0; i < 5; i++) { var f = Path.Combine(dir, $"auto-{i}.rvbackup"); File.WriteAllText(f, "x"); File.SetLastWriteTimeUtc(f, t0.AddHours(-i)); }
            File.WriteAllText(Path.Combine(dir, "manual-1.rvbackup"), "x"); File.SetLastWriteTimeUtc(Path.Combine(dir, "manual-1.rvbackup"), t0.AddDays(-30));
            Assert.Equal(3, svc.ApplyRetention(2));
            var left = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x).ToList();
            Assert.Equal(["auto-0.rvbackup", "auto-1.rvbackup", "manual-1.rvbackup"], left);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Scheduler_picks_the_next_occurrence()
    {
        var t = new TimeOnly(2, 0);
        Assert.Equal(new DateTime(2026, 12, 6, 2, 0, 0), BackupScheduler.NextRun(new DateTime(2026, 12, 5, 15, 0, 0), t));
        Assert.Equal(new DateTime(2026, 12, 5, 2, 0, 0), BackupScheduler.NextRun(new DateTime(2026, 12, 5, 1, 59, 0), t));
    }

    [Fact]
    public async Task Schedule_can_be_read_and_changed_by_an_administrator_only()
    {
        var app = NewApp();
        var admin = await app.AdminAsync();
        var (client, _) = await TestApp.BuildAsync(admin, "Customer A");
        await app.NewUserAsync(admin, "tech", "Technician", client);
        var tech = await app.LoginAsync("tech");

        var initial = await admin.GetFromJsonAsync<JsonElement>("/api/backup-schedule");
        Assert.False(initial.GetProperty("enabled").GetBoolean());
        Assert.Equal("02:00", initial.GetProperty("timeOfDay").GetString());
        Assert.Equal(14, initial.GetProperty("keep").GetInt32());

        var put = await admin.PutAsJsonAsync("/api/backup-schedule", new { enabled = true, timeOfDay = "03:30", keep = 7 });
        put.EnsureSuccessStatusCode();
        var now = await admin.GetFromJsonAsync<JsonElement>("/api/backup-schedule");
        Assert.True(now.GetProperty("enabled").GetBoolean());
        Assert.Equal("03:30", now.GetProperty("timeOfDay").GetString());
        Assert.Equal(7, now.GetProperty("keep").GetInt32());
        Assert.Contains("backup.schedule", await admin.GetStringAsync("/api/audit"));

        foreach (var bad in new object[] { new { enabled = true, timeOfDay = "25:00", keep = 7 }, new { enabled = true, timeOfDay = "03:30", keep = 0 }, new { enabled = true, timeOfDay = "soon", keep = 7 } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/backup-schedule", bad)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/backup-schedule")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PutAsJsonAsync("/api/backup-schedule", new { enabled = true, timeOfDay = "01:00", keep = 3 })).StatusCode);
    }

    [Fact]
    public void Schedule_store_falls_back_to_configuration_when_the_file_is_damaged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rvsched-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new BackupScheduleStore(new BackupOptions { Dir = dir, Enabled = true, TimeOfDay = "04:15", Keep = 5, Password = "x" });
            Assert.Equal(new BackupScheduleSettings(true, "04:15", 5), store.Current());
            Assert.True(store.PasswordConfigured);
            store.Save(new BackupScheduleSettings(false, "06:00", 9));
            Assert.Equal(new BackupScheduleSettings(false, "06:00", 9), store.Current());
            File.WriteAllText(Path.Combine(dir, "schedule.json"), "{ not json");
            Assert.Equal(new BackupScheduleSettings(true, "04:15", 5), store.Current());
            Assert.Throws<ArgumentException>(() => store.Save(new BackupScheduleSettings(true, "99:99", 5)));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Schema_version_matches_the_number_of_migrations()
    {
        using var db = new RungVaultDb(new DbContextOptionsBuilder<RungVaultDb>()
            .UseSqlite("Data Source=:memory:", b => b.MigrationsAssembly("RungVault.Migrations.Sqlite")).Options);
        var migrations = db.Database.GetMigrations().Count();
        Assert.True(migrations == BackupFormat.SchemaVersion,
            $"Bump BackupFormat.SchemaVersion ({BackupFormat.SchemaVersion}) to match the {migrations} migrations.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1024 * 1024)]
    [InlineData(3 * 1024 * 1024 + 5)]
    public async Task Crypto_round_trips_across_chunk_boundaries(int size)
    {
        var data = new byte[size]; RandomNumberGenerator.Fill(data);
        var enc = new MemoryStream();
        await BackupCrypto.EncryptAsync(new MemoryStream(data), enc, "pw");
        enc.Position = 0; var dec = new MemoryStream();
        await BackupCrypto.DecryptAsync(enc, dec, "pw");
        Assert.Equal(data, dec.ToArray());
    }

    [Fact]
    public async Task Crypto_detects_chunk_removal()
    {
        var data = new byte[3 * 1024 * 1024]; RandomNumberGenerator.Fill(data);
        var enc = new MemoryStream();
        await BackupCrypto.EncryptAsync(new MemoryStream(data), enc, "pw");
        var all = enc.ToArray();
        var cut = new MemoryStream(all, 0, all.Length - (4 + (1 << 20) + 16)); // drop the last full chunk
        await Assert.ThrowsAsync<BackupException>(() => BackupCrypto.DecryptAsync(cut, new MemoryStream(), "pw"));
    }
}

public sealed class AutomaticBackupAlertTests
{
    private static async Task<bool> RunAsync(TestApp app)
    {
        using var scope = app.Factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        return await BackupScheduler.RunOnceAsync(sp, sp.GetRequiredService<RungVault.Infrastructure.Backup.BackupOptions>(), sp.GetRequiredService<RungVault.Infrastructure.Backup.BackupScheduleStore>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, CancellationToken.None);
    }

    [Fact]
    public async Task A_good_automatic_backup_is_verified_and_reported_as_the_last_run()
    {
        using var app = new TestApp();
        var admin = await app.AdminAsync();
        Assert.True(await RunAsync(app));
        var sched = await admin.GetFromJsonAsync<JsonElement>("/api/backup-schedule");
        Assert.True(sched.GetProperty("last").GetProperty("ok").GetBoolean());
        Assert.Contains("verified", sched.GetProperty("last").GetProperty("details").GetString());
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/backups")).EnumerateArray());
    }

    [Fact]
    public async Task A_failed_automatic_backup_is_audited_and_the_administrators_are_told()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "rv-not-a-dir-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "x"); // the backup folder cannot be created: it is a file
        try
        {
            using var app = new TestApp(extraSettings: new Dictionary<string, string?> { ["RungVault:Backup:Dir"] = blocker });
            var admin = await app.AdminAsync();
            Assert.False(await RunAsync(app));
            Assert.Contains("backup.auto.failed", await admin.GetStringAsync("/api/audit"));
            var notes = await admin.GetFromJsonAsync<JsonElement>("/api/notifications");
            Assert.Contains(notes.EnumerateArray(), n => n.GetProperty("kind").GetString() == "backup.failed");
        }
        finally { File.Delete(blocker); }
    }
}
