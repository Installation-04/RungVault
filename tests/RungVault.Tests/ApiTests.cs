using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace RungVault.Tests;

/// <summary>A fresh server (own database and blob folder) per test class instance.</summary>
public sealed class TestApp : IDisposable
{
    public const string Password = "correct-horse-battery";
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "rv-api-" + Guid.NewGuid().ToString("N"));
    public readonly WebApplicationFactory<Program> Factory;

    /// <summary>Set RV_TEST_PROVIDER=postgres and RV_TEST_POSTGRES=&lt;connection to a disposable server&gt; to run the same tests on PostgreSQL.</summary>
    public static readonly bool DefaultPostgres =
        string.Equals(Environment.GetEnvironmentVariable("RV_TEST_PROVIDER"), "postgres", StringComparison.OrdinalIgnoreCase);
    public static bool PostgresAvailable => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RV_TEST_POSTGRES"));

    public readonly bool UsePostgres;
    private readonly string? _pgAdmin = Environment.GetEnvironmentVariable("RV_TEST_POSTGRES");
    private readonly string _pgDb = "rvtest_" + Guid.NewGuid().ToString("N");

    public TestApp(bool? postgres = null, IReadOnlyDictionary<string, string?>? extraSettings = null, Action<IServiceCollection>? services = null)
    {
        UsePostgres = postgres ?? DefaultPostgres;
        Directory.CreateDirectory(Dir);
        var settings = new Dictionary<string, string?> { ["RungVault:DataDir"] = Dir, ["RungVault:Audit:RequireReason"] = "false" }; // the reason is required by default; TraceabilityTests turn it on
        foreach (var (k, v) in extraSettings ?? new Dictionary<string, string?>()) settings[k] = v;
        if (UsePostgres)
        {
            var admin = new NpgsqlConnectionStringBuilder(_pgAdmin ?? throw new InvalidOperationException("RV_TEST_POSTGRES is not set"));
            ExecAdmin($"CREATE DATABASE \"{_pgDb}\"");
            admin.Database = _pgDb;
            settings["RungVault:Provider"] = "postgres";
            settings["RungVault:ConnectionString"] = admin.ConnectionString;
        }
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
            if (services is not null) b.ConfigureServices(services);
        });
    }

    private void ExecAdmin(string sql)
    {
        using var c = new NpgsqlConnection(_pgAdmin);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Runs raw SQL directly on the test database, bypassing the application (used to simulate tampering).</summary>
    public int ExecuteSql(string sqliteSql, string postgresSql)
    {
        if (UsePostgres)
        {
            var b = new NpgsqlConnectionStringBuilder(_pgAdmin) { Database = _pgDb };
            using var c = new NpgsqlConnection(b.ConnectionString);
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = postgresSql;
            return cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        using var s = new SqliteConnection($"Data Source={Path.Combine(Dir, "rungvault.db")}");
        s.Open();
        using var sc = s.CreateCommand();
        sc.CommandText = sqliteSql;
        return sc.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Factory.Dispose();
        SqliteConnection.ClearAllPools();
        NpgsqlConnection.ClearAllPools();
        if (UsePostgres) ExecAdmin($"DROP DATABASE IF EXISTS \"{_pgDb}\" WITH (FORCE)");
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
    }

    public record Created(Guid Id);

    public async Task<HttpClient> AdminAsync()
    {
        var http = Factory.CreateClient();
        var r = await http.PostAsJsonAsync("/api/setup", new { username = "admin", displayName = "Admin", password = Password });
        r.EnsureSuccessStatusCode();
        return http;
    }

    public async Task<HttpClient> LoginAsync(string username, string password = Password)
    {
        var http = Factory.CreateClient();
        var r = await http.PostAsJsonAsync("/api/login", new { username, password });
        r.EnsureSuccessStatusCode();
        return http;
    }

    public async Task<Guid> NewUserAsync(HttpClient admin, string username, string role, params Guid[] clients)
    {
        var r = await admin.PostAsJsonAsync("/api/users", new { username, displayName = username, password = Password, role, clientIds = clients });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    public static async Task<Guid> PostIdAsync(HttpClient http, string url, object body)
    {
        var r = await http.PostAsJsonAsync(url, body);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Created>())!.Id;
    }

    /// <summary>customer → site → panel → device → item; returns ids.</summary>
    public static async Task<(Guid Client, Guid Item)> BuildAsync(HttpClient http, string name = "Customer A")
    {
        var c = await PostIdAsync(http, "/api/clients", new { name });
        var s = await PostIdAsync(http, $"/api/clients/{c}/sites", new { name = "Plant 1" });
        var p = await PostIdAsync(http, $"/api/sites/{s}/panels", new { name = "P1" });
        var e = await PostIdAsync(http, $"/api/panels/{p}/equipment", new { name = "PLC-01", type = "plc" });
        var i = await PostIdAsync(http, $"/api/equipment/{e}/items", new { name = "Line1.ACD" });
        return (c, i);
    }

    public static Task<HttpResponseMessage> UploadAsync(HttpClient http, Guid item, string content, string comment = "Initial backup", string file = "Line1.ACD")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item}/versions") { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content)) };
        req.Headers.Add("X-File-Name", file);
        req.Headers.Add("X-Comment", Uri.EscapeDataString(comment));
        return http.SendAsync(req);
    }
}

public sealed class ApiTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Requires_authentication_and_first_run_setup_happens_once()
    {
        var anon = _app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/tree")).StatusCode);
        Assert.True((await anon.GetFromJsonAsync<Dictionary<string, bool>>("/api/setup"))!["needsSetup"]);
        await _app.AdminAsync();
        Assert.False((await anon.GetFromJsonAsync<Dictionary<string, bool>>("/api/setup"))!["needsSetup"]);
        var again = await anon.PostAsJsonAsync("/api/setup", new { username = "x", displayName = "x", password = TestApp.Password });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Weak_passwords_are_refused()
    {
        var http = _app.Factory.CreateClient();
        var r = await http.PostAsJsonAsync("/api/setup", new { username = "admin", displayName = "A", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Upload_then_download_restores_original_name_and_bytes()
    {
        var admin = await _app.AdminAsync();
        var (_, item) = await TestApp.BuildAsync(admin);

        var noComment = new HttpRequestMessage(HttpMethod.Post, $"/api/items/{item}/versions") { Content = new StringContent("data") };
        noComment.Headers.Add("X-File-Name", "Line1.ACD");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(noComment)).StatusCode);

        var res = await TestApp.UploadAsync(admin, item, "binary-ish");
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var v = await res.Content.ReadFromJsonAsync<TestApp.Created>();
        var dl = await admin.GetAsync($"/api/versions/{v!.Id}/download");
        Assert.Equal("Line1.ACD", dl.Content.Headers.ContentDisposition!.FileNameStar ?? dl.Content.Headers.ContentDisposition.FileName);
        Assert.Equal("binary-ish", await dl.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Roles_are_enforced()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "viewer", "ReadOnly", client);
        await _app.NewUserAsync(admin, "tech", "Technician", client);
        await _app.NewUserAsync(admin, "eng", "Engineering", client);
        var up = await (await TestApp.UploadAsync(admin, item, "v1")).Content.ReadFromJsonAsync<TestApp.Created>();

        var viewer = await _app.LoginAsync("viewer");
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/tree")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await TestApp.UploadAsync(viewer, item, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/clients", new { name = "n" })).StatusCode);

        var tech = await _app.LoginAsync("tech");
        Assert.Equal(HttpStatusCode.Created, (await TestApp.UploadAsync(tech, item, "v2", "tech change")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await tech.PostAsJsonAsync($"/api/versions/{up!.Id}/state", new { state = "validated" })).StatusCode); // must be reviewed first
        Assert.Equal(HttpStatusCode.NoContent, (await tech.PostAsJsonAsync($"/api/versions/{up.Id}/state", new { state = "inreview" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync($"/api/versions/{up.Id}/state", new { state = "validated" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.GetAsync("/api/audit")).StatusCode);

        var eng = await _app.LoginAsync("eng");
        Assert.Equal(HttpStatusCode.NoContent, (await eng.PostAsJsonAsync($"/api/versions/{up.Id}/state", new { state = "validated" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await eng.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Access_is_limited_to_assigned_customers()
    {
        var admin = await _app.AdminAsync();
        var (a, itemA) = await TestApp.BuildAsync(admin, "Customer A");
        var (_, itemB) = await TestApp.BuildAsync(admin, "Customer B");
        await _app.NewUserAsync(admin, "tech", "Technician", a);
        var tech = await _app.LoginAsync("tech");

        var tree = await tech.GetFromJsonAsync<List<Dictionary<string, System.Text.Json.JsonElement>>>("/api/tree");
        Assert.Single(tree!);
        Assert.Equal("Customer A", tree![0]["name"].GetString());
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync($"/api/items/{itemA}/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await tech.GetAsync($"/api/items/{itemB}/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TestApp.UploadAsync(tech, itemB, "x")).StatusCode);
    }

    [Fact]
    public async Task Check_out_blocks_others_and_check_in_releases()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "t1", "Technician", client);
        await _app.NewUserAsync(admin, "t2", "Technician", client);
        var t1 = await _app.LoginAsync("t1");
        var t2 = await _app.LoginAsync("t2");

        Assert.Equal(HttpStatusCode.NoContent, (await t1.PostAsync($"/api/items/{item}/checkout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await t2.PostAsync($"/api/items/{item}/checkout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await TestApp.UploadAsync(t2, item, "nope")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t2.PostAsync($"/api/items/{item}/force-unlock", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await TestApp.UploadAsync(t1, item, "mine", "check-in")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await t2.PostAsync($"/api/items/{item}/checkout", null)).StatusCode);
    }

    [Fact]
    public async Task Forced_unlock_is_admin_only_and_audited()
    {
        var admin = await _app.AdminAsync();
        var (client, item) = await TestApp.BuildAsync(admin);
        await _app.NewUserAsync(admin, "t1", "Technician", client);
        var t1 = await _app.LoginAsync("t1");
        await t1.PostAsync($"/api/items/{item}/checkout", null);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/items/{item}/force-unlock", null)).StatusCode);
        var log = await admin.GetStringAsync($"/api/items/{item}/audit");
        Assert.Contains("item.force-unlock", log);
        Assert.Contains("lock held by t1", log);
        Assert.Equal(HttpStatusCode.NoContent, (await t1.PostAsync($"/api/items/{item}/checkout", null)).StatusCode);
    }

    [Fact]
    public async Task Repeated_bad_passwords_lock_the_account()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var http = _app.Factory.CreateClient();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/login", new { username = "tech", password = "wrong-password!" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password })).StatusCode);
    }

    [Fact]
    public async Task Deactivated_users_cannot_log_in()
    {
        var admin = await _app.AdminAsync();
        var id = await _app.NewUserAsync(admin, "gone", "Technician");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/users/{id}/active", new { active = false })).StatusCode);
        var r = await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "gone", password = TestApp.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Audit_chain_is_intact_and_tampering_is_detected()
    {
        var admin = await _app.AdminAsync();
        var (_, item) = await TestApp.BuildAsync(admin);
        await TestApp.UploadAsync(admin, item, "x");
        var ok = await admin.GetFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>("/api/audit/verify");
        Assert.True(ok!["intact"].GetBoolean());

        Assert.Equal(1, _app.ExecuteSql("UPDATE Audit SET Details = 'forged' WHERE Seq = 2", "UPDATE \"Audit\" SET \"Details\" = 'forged' WHERE \"Seq\" = 2"));
        var bad = await admin.GetFromJsonAsync<Dictionary<string, System.Text.Json.JsonElement>>("/api/audit/verify");
        Assert.False(bad!["intact"].GetBoolean());
        Assert.Equal(2, bad["firstBrokenSeq"].GetInt64());
    }
}
