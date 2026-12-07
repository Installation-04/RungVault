namespace RungVault.Api;

/// <summary>
/// Counts the people signed in at the same time, for floating (concurrent-user) licenses. A seat is taken at sign-in, kept alive by
/// each request, and freed at sign-out or after <see cref="IdleMinutes"/> without a request. Administrators always get a seat, so the
/// license can always be fixed; they still count toward the total. Seats live in memory: after a restart, sessions take their seat
/// again with their next request. Synchronizing devices and the Windows app are not counted.
/// </summary>
public sealed class SeatTracker(TimeProvider clock)
{
    public const int IdleMinutes = 15;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _seen = new();

    private void Purge(DateTimeOffset now)
    {
        foreach (var k in _seen.Where(e => now - e.Value > TimeSpan.FromMinutes(IdleMinutes)).Select(e => e.Key).ToList()) _seen.Remove(k);
    }

    /// <summary>Takes or refreshes the seat of a session. False when none is free (and the person is not an administrator).</summary>
    public bool TryAcquire(string session, bool isAdmin, int? max)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            Purge(now);
            if (_seen.ContainsKey(session) || max is null || isAdmin || _seen.Count < max)
            {
                _seen[session] = now;
                return true;
            }
            return false;
        }
    }

    public void Release(string session) { lock (_gate) _seen.Remove(session); }

    public int Count() { lock (_gate) { Purge(clock.GetUtcNow()); return _seen.Count; } }
}

public static class SeatMiddleware
{
    private static readonly string[] Skip = ["/api/setup", "/api/login", "/api/logout", "/api/health", "/api/version", "/api/sync/"];

    /// <summary>Keeps the seat of a signed-in browser session alive, and refuses the request when the license has no seat for it.</summary>
    public static void UseSeats(this WebApplication app) =>
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            if (!path.StartsWith("/api/", StringComparison.Ordinal) || Skip.Any(s => path.StartsWith(s, StringComparison.Ordinal))
                || ctx.User.Identity?.IsAuthenticated != true || ctx.User.FindFirst("device") is not null)
            { await next(ctx); return; }
            var sid = ctx.User.FindFirst("sid")?.Value ?? "u:" + ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var admin = ctx.User.IsInRole("Admin");
            var max = ctx.RequestServices.GetRequiredService<RungVault.Infrastructure.Licensing.LicenseService>().Status().Limits.Concurrent;
            if (!ctx.RequestServices.GetRequiredService<SeatTracker>().TryAcquire(sid, admin, max))
            {
                await Seats.Refusal(max!.Value).ExecuteAsync(ctx);
                return;
            }
            await next(ctx);
        });
}

public static class Seats
{
    public static IResult Refusal(int max) => Results.Json(new
    {
        code = "license_seats",
        max,
        message = $"All {max} simultaneous seats of the license are in use. Try again when someone signs out.",
    }, statusCode: StatusCodes.Status402PaymentRequired);
}
