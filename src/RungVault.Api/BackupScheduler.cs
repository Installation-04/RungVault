using RungVault.Infrastructure;
using RungVault.Infrastructure.Backup;

namespace RungVault.Api;

/// <summary>Runs an automatic backup every day at the configured time, then applies the retention rule.</summary>
public sealed class BackupScheduler(IServiceScopeFactory scopes, BackupOptions options, ILogger<BackupScheduler> log) : BackgroundService
{
    public static DateTime NextRun(DateTime now, TimeOnly timeOfDay)
    {
        var today = now.Date + timeOfDay.ToTimeSpan();
        return today > now ? today : today.AddDays(1);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!options.Enabled) return;
        if (!TimeOnly.TryParse(options.TimeOfDay, out var tod)) { log.LogError("Invalid RungVault:Backup:TimeOfDay '{T}'", options.TimeOfDay); return; }
        while (!ct.IsCancellationRequested)
        {
            var wait = NextRun(DateTime.Now, tod) - DateTime.Now;
            try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { return; }
            try
            {
                using var scope = scopes.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<BackupService>();
                var info = await svc.CreateAsync("auto", options.Password, ct);
                var removed = svc.ApplyRetention(options.Keep);
                await scope.ServiceProvider.GetRequiredService<AuditService>().LogAsync(null, "backup.auto", details: $"{info.Name}; removed {removed} old", ct: ct);
                log.LogInformation("Automatic backup {Name} created; {Removed} old removed", info.Name, removed);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Automatic backup failed"); }
        }
    }
}
