using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary><c>StaleDays</c> = 0 turns the reminders off. Nothing leaves the server unless SMTP is configured (the usual notification mail).</summary>
public sealed class ReminderOptions
{
    public int StaleDays { get; init; } = 30;
    public int EveryHours { get; init; } = 24;
}

/// <summary>
/// Tells the administrators and engineers of a customer when a device has programs but no new version for N days. Each device is
/// reported again only after another N days, so a forgotten machine does not flood the inbox.
/// </summary>
public sealed class StaleBackupReminder(IServiceScopeFactory scopes, ReminderOptions options, ILogger<StaleBackupReminder> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (options.StaleDays <= 0) return;
        try { await Task.Delay(TimeSpan.FromMinutes(5), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var n = await RunAsync(scope.ServiceProvider.GetRequiredService<RungVaultDb>(), scope.ServiceProvider.GetRequiredService<NotificationService>(), options.StaleDays, DateTimeOffset.UtcNow, ct);
                if (n > 0) log.LogInformation("{Count} stale-backup reminders sent", n);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Stale-backup reminder failed"); }
            try { await Task.Delay(TimeSpan.FromHours(Math.Max(1, options.EveryHours)), ct); } catch (OperationCanceledException) { return; }
        }
    }

    public static async Task<int> RunAsync(RungVaultDb db, NotificationService notes, int staleDays, DateTimeOffset now, CancellationToken ct = default)
    {
        var cutoff = now.AddDays(-staleDays);
        var items = await db.Items.Where(i => i.Kind == ItemKind.File).Select(i => new { i.Id, i.EquipmentId }).ToListAsync(ct);
        var stamps = await db.Versions.Select(v => new { v.ItemId, v.CreatedAt }).ToListAsync(ct); // aggregated here: SQLite cannot sort or aggregate dates
        var lastByItem = stamps.GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => g.Max(v => v.CreatedAt));
        var lastByDevice = items.Where(i => lastByItem.ContainsKey(i.Id)).GroupBy(i => i.EquipmentId).ToDictionary(g => g.Key, g => g.Max(i => lastByItem[i.Id]));
        var stale = lastByDevice.Where(x => x.Value < cutoff).Select(x => x.Key).ToList();
        if (stale.Count == 0) return 0;

        var devices = await db.Equipment.Where(e => stale.Contains(e.Id)).ToListAsync(ct);
        var panels = await db.Panels.ToDictionaryAsync(p => p.Id, p => p.SiteId, ct);
        var sites = await db.Sites.ToDictionaryAsync(s => s.Id, s => s.ClientId, ct);
        var people = await db.Users.Where(u => u.IsActive && (u.Role == Role.Admin || u.Role == Role.Engineering)).ToListAsync(ct);
        var access = (await db.UserAccess.ToListAsync(ct)).GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.Select(a => a.ClientId).ToHashSet());
        var siteRows = await db.UserSiteAccess.ToListAsync(ct);
        var sent = (await db.Notifications.Where(n => n.Kind == "backup.stale").Select(n => new { n.UserId, n.EntityId, n.CreatedAt }).ToListAsync(ct))
            .Where(n => n.CreatedAt >= DateTimeOffset.UtcNow.AddDays(-staleDays)).Select(n => (n.UserId, n.EntityId)).ToHashSet(); // notifications are stamped with the real clock

        var count = 0;
        foreach (var d in devices)
        {
            if (!panels.TryGetValue(d.PanelId, out var siteId) || !sites.TryGetValue(siteId, out var clientId)) continue;
            var days = (int)(now - lastByDevice[d.Id]).TotalDays;
            foreach (var u in people)
            {
                if (u.Role != Role.Admin && !(access.TryGetValue(u.Id, out var set) && set.Contains(clientId))) continue;
                var mine = siteRows.Where(r => r.UserId == u.Id && r.ClientId == clientId).ToList();
                if (u.Role != Role.Admin && mine.Count > 0 && mine.All(r => r.SiteId != siteId)) continue; // limited to other sites of this customer
                if (sent.Contains((u.Id, d.Id))) continue;
                await notes.NotifyAsync(u.Id, "backup.stale", new Dictionary<string, string> { ["item"] = d.Name, ["days"] = days.ToString() }, "equipment", d.Id, ct);
                count++;
            }
        }
        return count;
    }
}
