using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using RungVault.ActivationService;

/// <summary>Entry point. A named class, rather than top-level statements, so tests can host the service in memory.</summary>
public sealed class ActivationHost
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddOptions<ActivationOptions>().Bind(builder.Configuration.GetSection("Activation"));
        builder.Services.AddSingleton<LicenseSigner>();
        builder.Services.AddSingleton(sp => new ActivationStore(sp.GetRequiredService<IOptions<ActivationOptions>>().Value.DbPath));
        // Setting Activation:TrustProxy=true makes the client address come from X-Forwarded-For (Caddy, nginx, a platform router).
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("activate", ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
        });

        var app = builder.Build();
        // Fail at start, not at the first customer, when the key or the token is missing.
        _ = app.Services.GetRequiredService<LicenseSigner>();
        if (app.Services.GetRequiredService<IOptions<ActivationOptions>>().Value.AdminToken.Length < 16)
            throw new InvalidOperationException("Set Activation:AdminToken to a random value of at least 16 characters.");
        _ = app.Services.GetRequiredService<ActivationStore>();
        // Only when the service sits behind a reverse proxy that you control: otherwise anyone could forge their address.
        if (app.Configuration.GetValue<bool>("Activation:TrustProxy")) app.UseForwardedHeaders();
        app.UseRateLimiter();
        ActivationApi.Map(app);
        app.Run();
    }
}
