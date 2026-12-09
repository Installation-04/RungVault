using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class TotpUnitTests
{
    [Theory] // RFC 6238 appendix B (SHA-1, secret "12345678901234567890"), last six digits of the published eight-digit codes
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1234567890L, "005924")]
    public void It_matches_the_RFC_6238_test_vectors(long seconds, string expected)
    {
        var secret = Totp.Base32(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"));
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        Assert.Equal(expected, Totp.Code(secret, seconds / 30));
    }

    [Fact]
    public void A_code_is_accepted_once_within_one_step_of_drift()
    {
        var secret = Totp.NewSecret(); var now = DateTimeOffset.UtcNow; var step = Totp.StepOf(now);
        var code = Totp.Code(secret, step);
        Assert.Equal(step, Totp.Verify(secret, code, now, 0));
        Assert.Null(Totp.Verify(secret, code, now, step)); // the same code twice
        Assert.NotNull(Totp.Verify(secret, Totp.Code(secret, step - 1), now, 0)); // a phone clock a little behind
        Assert.Null(Totp.Verify(secret, Totp.Code(secret, step - 5), now, 0)); // too old
        Assert.Null(Totp.Verify(secret, "12345", now, 0));
        Assert.Null(Totp.Verify(secret, "abcdef", now, 0));
    }
}

public sealed class SecondFactorTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private static HttpClient Anonymous(TestApp app) => app.Factory.CreateClient(new() { HandleCookies = true });

    [Fact]
    public async Task Enrolling_a_second_factor_makes_sign_in_ask_for_a_code_and_an_administrator_can_reset_it()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var me = await _app.LoginAsync("tech");
        var setup = await (await me.PostAsync("/api/me/totp/setup", null)).Content.ReadFromJsonAsync<JsonElement>();
        var secret = setup.GetProperty("secret").GetString()!;
        Assert.StartsWith("otpauth://totp/", setup.GetProperty("uri").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await me.PostAsJsonAsync("/api/me/totp/enable", new { code = "000000" })).StatusCode); // a wrong code does not enable it
        var step = Totp.StepOf(DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await me.PostAsJsonAsync("/api/me/totp/enable", new { code = Totp.Code(secret, step) })).StatusCode);

        var anon = Anonymous(_app);
        var noCode = await anon.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, noCode.StatusCode);
        Assert.Contains("totp_required", await noCode.Content.ReadAsStringAsync());
        var bad = await anon.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password, totp = "000000" });
        Assert.Contains("totp_invalid", await bad.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password, totp = Totp.Code(secret, step) })).StatusCode); // the code used to enrol is spent
        var ok = await anon.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password, totp = Totp.Code(secret, step + 1) });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True((await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("totpEnabled").GetBoolean());

        var users = await admin.GetFromJsonAsync<JsonElement>("/api/users");
        var id = users.EnumerateArray().Single(u => u.GetProperty("username").GetString() == "tech").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{id}/totp/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous(_app).PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password })).StatusCode);
        Assert.Contains("totp.reset", await admin.GetStringAsync("/api/audit"));
    }

    [Fact]
    public async Task A_second_factor_can_be_turned_off_by_its_owner_with_the_password_and_a_code()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var me = await _app.LoginAsync("tech");
        var secret = (await (await me.PostAsync("/api/me/totp/setup", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        var step = Totp.StepOf(DateTimeOffset.UtcNow);
        (await me.PostAsJsonAsync("/api/me/totp/enable", new { code = Totp.Code(secret, step) })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await me.PostAsJsonAsync("/api/me/totp/disable", new { password = "wrong-password-xx", code = Totp.Code(secret, step + 1) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await me.PostAsJsonAsync("/api/me/totp/disable", new { password = TestApp.Password, code = Totp.Code(secret, step + 1) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Anonymous(_app).PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password })).StatusCode);
    }
}

public sealed class FakeDirectory : ILdapDirectory
{
    public bool Enabled => true;
    public Task<LdapTestResult> TestAsync(string? username, string? password, CancellationToken ct = default) =>
        Task.FromResult(new LdapTestResult(true, true, [new("connect", true, "fake"), new("bind", username is not null, username)]));
    public Dictionary<string, (string Password, LdapIdentity Id)> People { get; } = [];
    public Task<LdapIdentity?> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
        Task.FromResult(People.TryGetValue(username, out var p) && p.Password == password && password.Length > 0 ? p.Id : null);
}

public sealed class DirectorySignInTests : IDisposable
{
    private readonly FakeDirectory _dir = new();
    private readonly TestApp _app;
    public DirectorySignInTests()
    {
        _dir.People["marie"] = ("directory-secret", new LdapIdentity("marie", "Marie Example", "marie@example.test", ["CN=Engineers,DC=example,DC=test"]));
        _dir.People["luc"] = ("other-secret", new LdapIdentity("luc", "Luc Example", null, []));
        _app = new(extraSettings: new Dictionary<string, string?> { ["RungVault:Ldap:Host"] = "ldap.example.test", ["RungVault:Ldap:UserDnTemplate"] = "{0}@example.test", ["RungVault:Ldap:EngineeringGroup"] = "CN=Engineers,DC=example,DC=test", ["RungVault:Ldap:DefaultRole"] = "ReadOnly" },
            services: s => { s.RemoveAll<ILdapDirectory>(); s.AddSingleton<ILdapDirectory>(_dir); });
    }
    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task A_person_of_the_directory_signs_in_gets_a_role_from_their_groups_and_local_accounts_keep_working()
    {
        var admin = await _app.AdminAsync(); // local break-glass account
        var anon = _app.Factory.CreateClient(new() { HandleCookies = true });
        var r = await anon.PostAsJsonAsync("/api/login", new { username = "Marie", password = "directory-secret" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var me = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Engineering", me.GetProperty("role").GetString());
        Assert.True(me.GetProperty("external").GetBoolean());
        Assert.Equal("Marie Example", me.GetProperty("displayName").GetString());

        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "marie", password = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "marie", password = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "ghost", password = "x" })).StatusCode);

        var luc = await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "luc", password = "other-secret" });
        Assert.Equal("ReadOnly", (await luc.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString()); // default role

        _dir.People["marie"] = ("directory-secret", new LdapIdentity("marie", "Marie Example", null, ["CN=Other,DC=example,DC=test"])); // moved out of the group
        var again = await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "marie", password = "directory-secret" });
        Assert.Equal("ReadOnly", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString());

        _dir.People.Remove("marie"); // removed from the directory: no local password to fall back on
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/login", new { username = "marie", password = "directory-secret" })).StatusCode);
        Assert.Contains("Marie", await admin.GetStringAsync("/api/users"));
    }

    [Fact]
    public async Task The_connection_test_is_for_administrators_and_never_echoes_the_password()
    {
        var admin = await _app.AdminAsync();
        var r = await admin.PostAsJsonAsync("/api/directory/test", new { username = "marie", password = "directory-secret" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("directory-secret", body);
        Assert.True(JsonDocument.Parse(body).RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/directory/test", new { })).StatusCode);
    }

    [Fact]
    public void The_filter_value_is_escaped_and_roles_follow_the_groups()
    {
        Assert.Equal("a\\2ab\\28c\\29\\5cd", LdapDirectory.EscapeFilter("a*b(c)\\d"));
        var o = new LdapOptions { AdminGroup = "CN=Admins", DefaultRole = "None" };
        Assert.Equal(RungVault.Domain.Role.Admin, LdapRoles.Map(o, ["cn=admins"]));
        Assert.Null(LdapRoles.Map(o, ["CN=Nobody"])); // refused: no default role
    }
}

/// <summary>
/// Runs the real directory client against a real OpenLDAP (see tests/ldap/start.sh). Only runs when RV_TEST_LDAP is set
/// (for example 127.0.0.1:3389); in an ordinary run there is no directory to talk to and each test returns at once.
/// </summary>
public sealed class RealDirectoryTests
{
    private static LdapDirectory? Make(string? search = "ou=people,dc=example,dc=test")
    {
        var hp = Environment.GetEnvironmentVariable("RV_TEST_LDAP");
        if (string.IsNullOrEmpty(hp)) return null;
        var parts = hp.Split(':');
        return new LdapDirectory(new LdapOptions
        {
            Host = parts[0],
            Port = parts.Length > 1 ? int.Parse(parts[1]) : 389,
            Security = "none",
            UserDnTemplate = "uid={0},ou=people,dc=example,dc=test",
            SearchBase = search ?? "",
            SearchFilter = "(uid={0})",
            AdminGroup = "cn=rv-admins,ou=groups,dc=example,dc=test",
            TechnicianGroup = "cn=rv-techs,ou=groups,dc=example,dc=test",
            DefaultRole = "None",
        });
    }

    [Fact]
    public async Task Good_password_returns_name_mail_and_groups()
    {
        var d = Make(); if (d is null) return;
        var id = await d.AuthenticateAsync("alice", "alicepw");
        Assert.NotNull(id);
        Assert.Equal("Alice Technician", id.DisplayName);
        Assert.Equal("alice@example.test", id.Email);
        Assert.Contains("cn=rv-techs,ou=groups,dc=example,dc=test", id.Groups);
    }

    [Fact]
    public async Task Wrong_password_unknown_user_and_empty_password_are_refused()
    {
        var d = Make(); if (d is null) return;
        Assert.Null(await d.AuthenticateAsync("alice", "nope"));
        Assert.Null(await d.AuthenticateAsync("nobody", "alicepw"));
        Assert.Null(await d.AuthenticateAsync("alice", ""));
        Assert.Null(await d.AuthenticateAsync("*", "alicepw"));
    }

    [Fact]
    public async Task Unreachable_server_is_refused_not_thrown()
    {
        if (Make() is null) return;
        var d = new LdapDirectory(new LdapOptions { Host = "127.0.0.1", Port = 1, Security = "none", UserDnTemplate = "uid={0},dc=x" });
        Assert.Null(await d.AuthenticateAsync("alice", "alicepw"));
    }

    [Fact]
    public async Task Connection_test_reports_each_step_and_the_mapped_role()
    {
        var d = Make(); if (d is null) return;
        var ok = await d.TestAsync("bob", "bobpw");
        Assert.True(ok.Ok);
        Assert.Equal("Admin", ok.Role);
        Assert.Equal(["connect", "tls", "bind", "lookup", "role"], ok.Steps.Select(s => s.Step));
        var bad = await d.TestAsync("bob", "wrong");
        Assert.False(bad.Ok);
        Assert.Equal("bind", bad.Steps[^1].Step);
        Assert.False(bad.Steps[^1].Ok);
        Assert.DoesNotContain("wrong", string.Join(' ', bad.Steps.Select(s => s.Detail)));
        var only = await d.TestAsync(null, null);
        Assert.True(only.Ok);
        Assert.Equal(["connect", "tls"], only.Steps.Select(s => s.Step));
    }
}
