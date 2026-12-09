using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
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
            using (var scope = scopes.CreateScope())
                await RunOnceAsync(scope.ServiceProvider, options, store, log, ct);
            if (!await Wait(TimeSpan.FromSeconds(61), ct)) return; // never run twice for the same minute
        }
    }

    /// <summary>
    /// One automatic backup: create it, read it back (every hash is checked, the same test as "Check" in the application), then apply the
    /// retention rule. Any failure is written to the audit trail and sent to the administrators, so a silent backup problem cannot go unseen.
    /// </summary>
    public static async Task<bool> RunOnceAsync(IServiceProvider sp, BackupOptions options, BackupScheduleStore store, ILogger log, CancellationToken ct)
    {
        string? name = null;
        try
        {
            var svc = sp.GetRequiredService<BackupService>();
            var info = await svc.CreateAsync("auto", options.Password, ct);
            name = info.Name;
            await svc.InspectAsync(name, options.Password, ct);
            var removed = svc.ApplyRetention(store.Current().Keep);
            await sp.GetRequiredService<AuditService>().LogAsync(null, "backup.auto", details: $"{name}; verified; removed {removed} old", ct: ct);
            log.LogInformation("Automatic backup {Name} created and verified; {Removed} old removed", name, removed);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Automatic backup failed");
            var why = e.Message.Length > 300 ? e.Message[..300] : e.Message;
            try
            {
                await sp.GetRequiredService<AuditService>().LogAsync(null, "backup.auto.failed", details: name is null ? why : $"{name}: {why}", ct: ct);
                var db = sp.GetRequiredService<RungVaultDb>();
                var notes = sp.GetRequiredService<NotificationService>();
                foreach (var admin in await db.Users.Where(u => u.IsActive && u.Role == Role.Admin).ToListAsync(ct))
                    await notes.NotifyAsync(admin.Id, "backup.failed", new() { ["reason"] = why }, null, null, ct);
            }
            catch (Exception inner) when (inner is not OperationCanceledException) { log.LogError(inner, "Could not report the failed backup"); }
            return false;
        }
    }

    private static async Task<bool> Wait(TimeSpan d, CancellationToken ct)
    {
        try { await Task.Delay(d < TimeSpan.Zero ? TimeSpan.Zero : d, ct); return true; }
        catch (OperationCanceledException) { return false; }
    }
}
