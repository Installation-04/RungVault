using Microsoft.EntityFrameworkCore;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>
/// A connected installation that has not reached its server for too long locks itself: everything except signing in,
/// the connection screen and health checks answers 423 until a synchronization succeeds (or the admin disconnects).
/// Limit: RungVault:Sync:MaxOfflineDays (default 90, the same as the server's device limit; 0 turns it off).
/// Installations that are not connected are never affected.
/// </summary>
public static class OfflineLock
{
    private static readonly string[] Open = ["/api/setup", "/api/login", "/api/logout", "/api/me", "/api/health", "/api/version", "/api/connection"];

    public static void UseOfflineLock(this WebApplication app)
    {
        var days = app.Configuration.GetValue("RungVault:Sync:MaxOfflineDays", 90);
        if (days <= 0) return;
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (!path.StartsWith("/api/", StringComparison.Ordinal) || path.StartsWith("/api/sync/", StringComparison.Ordinal)
                || Open.Any(o => path.Equals(o, StringComparison.Ordinal) || path.StartsWith(o + "/", StringComparison.Ordinal)))
            { await next(ctx); return; }
            var last = (await ctx.RequestServices.GetRequiredService<RungVaultDb>().SyncStates.AsNoTracking().ToListAsync(ctx.RequestAborted)).FirstOrDefault()?.LastSyncAt;
            if (last is { } t && DateTimeOffset.UtcNow - t > TimeSpan.FromDays(days))
            {
                await Results.Json(new { code = "offline_expired", days, lastSyncAt = t, message = "This installation has been offline too long. Connect to the server and synchronize to unlock it." },
                    statusCode: StatusCodes.Status423Locked).ExecuteAsync(ctx);
                return;
            }
            await next(ctx);
        });
    }
}
