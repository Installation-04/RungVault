using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RungVault.Tests;

public sealed class PasswordTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();
    private const string New1 = "a brand new password 1", New2 = "another fresh password 2";

    [Fact]
    public async Task A_person_changes_their_own_password_and_other_sessions_end()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var here = await _app.LoginAsync("tech");
        var elsewhere = await _app.LoginAsync("tech");

        Assert.Equal(HttpStatusCode.Forbidden, (await here.PostAsJsonAsync("/api/me/password", new { current = "wrong-password!", newPassword = New1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await here.PostAsJsonAsync("/api/me/password", new { current = TestApp.Password, newPassword = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await here.PostAsJsonAsync("/api/me/password", new { current = TestApp.Password, newPassword = TestApp.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await here.PostAsJsonAsync("/api/me/password", new { current = TestApp.Password, newPassword = New1 })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/api/tree")).StatusCode);          // the session that changed it goes on
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync("/api/tree")).StatusCode); // the others end
        var http = _app.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/login", new { username = "tech", password = TestApp.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/login", new { username = "tech", password = New1 })).StatusCode);
        Assert.Contains("password.change", await admin.GetStringAsync("/api/audit"));
    }

    [Fact]
    public async Task Guessing_the_current_password_is_limited_like_signing_in()
    {
        var admin = await _app.AdminAsync();
        await _app.NewUserAsync(admin, "tech", "Technician");
        var tech = await _app.LoginAsync("tech");
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync("/api/me/password", new { current = "wrong-password!", newPassword = New1 })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await tech.PostAsJsonAsync("/api/me/password", new { current = TestApp.Password, newPassword = New1 })).StatusCode);
    }

    [Fact]
    public async Task An_administrator_reset_unlocks_the_account_forces_a_new_password_and_ends_old_sessions()
    {
        var admin = await _app.AdminAsync();
        var id = await _app.NewUserAsync(admin, "tech", "Technician");
        var old = await _app.LoginAsync("tech");
        var anon = _app.Factory.CreateClient();
        for (var i = 0; i < 5; i++) await anon.PostAsJsonAsync("/api/login", new { username = "tech", password = "wrong-password!" }); // locked out

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/users/{id}/password", new { password = "short" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/users/{id}/password", new { password = New1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/tree")).StatusCode);

        var tech = _app.Factory.CreateClient();
        var login = await tech.PostAsJsonAsync("/api/login", new { username = "tech", password = New1 });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mustChangePassword").GetBoolean());
        var blocked = await tech.GetAsync("/api/tree");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("password_change_required", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync("/api/me")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await tech.PostAsJsonAsync("/api/me/password", new { current = New1, newPassword = New2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await tech.GetAsync("/api/tree")).StatusCode);
        Assert.Contains("password.reset", await admin.GetStringAsync("/api/audit"));
    }

    [Fact]
    public async Task Only_administrators_can_reset_and_unknown_users_are_not_found()
    {
        var admin = await _app.AdminAsync();
        var a = await _app.NewUserAsync(admin, "tech", "Technician");
        var b = await _app.NewUserAsync(admin, "eng", "Engineering");
        var tech = await _app.LoginAsync("tech");
        Assert.Equal(HttpStatusCode.Forbidden, (await tech.PostAsJsonAsync($"/api/users/{b}/password", new { password = New1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/users/{Guid.NewGuid()}/password", new { password = New1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.Factory.CreateClient().PostAsJsonAsync("/api/me/password", new { current = "x", newPassword = New1 })).StatusCode);
        _ = a;
    }
}
