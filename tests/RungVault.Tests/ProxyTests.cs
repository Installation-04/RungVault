using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace RungVault.Tests;

public sealed class ProxyTests : IDisposable
{
    private readonly TestApp _app = new();
    public void Dispose() => _app.Dispose();

    private static async Task<string> CookieAsync(HttpClient http, bool forwardedHttps)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/login") { Content = JsonContent.Create(new { username = "admin", password = TestApp.Password }) };
        if (forwardedHttps) req.Headers.Add("X-Forwarded-Proto", "https");
        var r = await http.SendAsync(req);
        r.EnsureSuccessStatusCode();
        return string.Join(";", r.Headers.GetValues("Set-Cookie"));
    }

    [Fact]
    public async Task Behind_a_TLS_proxy_the_session_cookie_becomes_Secure_only_when_forwarded_headers_are_enabled()
    {
        await _app.AdminAsync(); // creates the administrator
        var plain = _app.Factory.CreateClient();
        Assert.DoesNotContain("secure", (await CookieAsync(plain, false)).ToLowerInvariant().Replace("samesite", ""));

        // The documented setting (also what ASPNETCORE_FORWARDEDHEADERS_ENABLED=true sets in Docker).
        var behind = _app.Factory.WithWebHostBuilder(b => b.UseSetting("ForwardedHeaders_Enabled", "true")).CreateClient();
        Assert.Contains("secure", (await CookieAsync(behind, true)).ToLowerInvariant().Replace("samesite", ""));
        Assert.DoesNotContain("secure", (await CookieAsync(behind, false)).ToLowerInvariant().Replace("samesite", "")); // no header, no claim of HTTPS

        // Without the setting the proxy header is ignored, so a stray header cannot mark the connection as secure.
        Assert.DoesNotContain("secure", (await CookieAsync(plain, true)).ToLowerInvariant().Replace("samesite", ""));
    }
}
