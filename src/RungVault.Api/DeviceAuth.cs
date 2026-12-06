using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>Bearer authentication for installations that synchronize: "Authorization: Bearer {deviceId}.{secret}".</summary>
public sealed class DeviceAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IConfiguration cfg)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Device";
    private const string CodeKey = "rv.auth.code";

    public static string HashToken(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var h = Request.Headers.Authorization.ToString();
        if (!h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var parts = h[7..].Trim().Split('.', 2);
        if (parts.Length != 2 || !Guid.TryParse(parts[0], out var id)) return Fail("unauthorized");
        var db = Context.RequestServices.GetRequiredService<RungVaultDb>();
        var d = await db.Devices.SingleOrDefaultAsync(x => x.Id == id);
        if (d is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HashToken(parts[1])), Encoding.ASCII.GetBytes(d.TokenHash)))
            return Fail("unauthorized");
        if (d.RevokedAt is not null) return Fail("device_revoked");
        var idleDays = cfg.GetValue("RungVault:Sync:DeviceIdleDays", 90);
        if (DateTimeOffset.UtcNow - (d.LastSeenAt ?? d.CreatedAt) > TimeSpan.FromDays(idleDays)) return Fail("device_expired");
        d.LastSeenAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, d.UserId.ToString()), new Claim("device", d.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    private AuthenticateResult Fail(string code) { Context.Items[CodeKey] = code; return AuthenticateResult.Fail(code); }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new { code = Context.Items[CodeKey] as string ?? "unauthorized" });
    }
}
