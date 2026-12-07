using RungVault.Infrastructure;
using RungVault.Infrastructure.Backup;

namespace RungVault.Api;

/// <summary>Runs an automatic backup every day at the configured time, then applies the retention rule.</summary>
public sealed class BackupScheduler(IServiceScopeFactory scopes, BackupOptions options, BackupScheduleStore store, ILogger<BackupScheduler> log) : BackgroundService
{
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(30);

    public static DateTime NextRun(DateTime now, TimeOnly timeOfDay)
    {
        var today = now.Date + timeOfDay.ToTimeSpan();
        return today > now ? today : today.AddDays(1);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // The schedule is read again on every pass, so a change made in the application applies without a restart.
            var s = store.Current();
            if (!s.Enabled || !TimeOnly.TryParse(s.TimeOfDay, out var tod))
            {
                if (!await Wait(Poll, ct)) return;
                continue;
            }
            var wait = NextRun(DateTime.Now, tod) - DateTime.Now;
            if (wait > Poll) { if (!await Wait(Poll, ct)) return; continue; }
            if (!await Wait(wait, ct)) return;
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
                var info = await svc.CreateAsync("auto", options.Password, ct);
                var removed = svc.ApplyRetention(store.Current().Keep);
                await scope.ServiceProvider.GetRequiredService<AuditService>().LogAsync(null, "backup.auto", details: $"{info.Name}; removed {removed} old", ct: ct);
                log.LogInformation("Automatic backup {Name} created; {Removed} old removed", info.Name, removed);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Automatic backup failed"); }
            if (!await Wait(TimeSpan.FromSeconds(61), ct)) return; // never run twice for the same minute
        }
    }

    private static async Task<bool> Wait(TimeSpan d, CancellationToken ct)
    {
        try { await Task.Delay(d < TimeSpan.Zero ? TimeSpan.Zero : d, ct); return true; }
        catch (OperationCanceledException) { return false; }
    }
}
