using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>
/// Overview of the devices the caller may see: when each was last backed up (freshness), duplicate IP addresses within a site,
/// a CSV inventory and a global search. Read only, scoped to the customers the user can access.
/// </summary>
public static class InventoryEndpoints
{
    public sealed record Row(Guid Id, string Name, string Type, string? Manufacturer, string? Model, string? SerialNumber, string? Firmware, string? IpAddress,
        string Client, string Site, string Panel, int Items, DateTimeOffset? LastBackup, string Status, bool DuplicateIp, int OutOfReference);

    public static async Task<List<Row>> BuildAsync(RungVaultDb db, Authz z, int staleDays)
    {
        var allowed = z.Reach;
        var clients = await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).ToListAsync();
        var cIds = clients.Select(c => c.Id).ToList();
        var sites = (await db.Sites.Where(s => cIds.Contains(s.ClientId)).ToListAsync()).Where(s => z.Scope.Sees(s.ClientId, s.Id)).ToList();
        var sIds = sites.Select(s => s.Id).ToList();
        var panels = await db.Panels.Where(p => sIds.Contains(p.SiteId)).ToListAsync();
        var pIds = panels.Select(p => p.Id).ToList();
        var eqs = await db.Equipment.Where(e => pIds.Contains(e.PanelId)).ToListAsync();
        var eIds = eqs.Select(e => e.Id).ToList();
        var items = await db.Items.Where(i => eIds.Contains(i.EquipmentId) && i.Kind == ItemKind.File).Select(i => new { i.Id, i.EquipmentId, i.CurrentVersionId, i.ReferenceVersionId }).ToListAsync();
        var iIds = items.Select(i => i.Id).ToList();
        var stamps = await db.Versions.Where(v => iIds.Contains(v.ItemId)).Select(v => new { v.ItemId, v.CreatedAt }).ToListAsync(); // grouped here: SQLite cannot aggregate dates
        var lastByItem = stamps.GroupBy(v => v.ItemId).ToDictionary(g => g.Key, g => g.Max(v => v.CreatedAt));
        var siteOfPanel = panels.ToDictionary(p => p.Id, p => p.SiteId);
        var dupKeys = eqs.Where(e => !string.IsNullOrWhiteSpace(e.IpAddress))
            .GroupBy(e => (Site: siteOfPanel[e.PanelId], Ip: e.IpAddress!.Trim()))
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-staleDays);
        return eqs.Select(e =>
        {
            var p = panels.First(x => x.Id == e.PanelId); var s = sites.First(x => x.Id == p.SiteId); var c = clients.First(x => x.Id == s.ClientId);
            var mine = items.Where(i => i.EquipmentId == e.Id).ToList();
            DateTimeOffset? lb = mine.Select(i => lastByItem.TryGetValue(i.Id, out var at) ? (DateTimeOffset?)at : null).Where(a => a is not null).DefaultIfEmpty(null).Max();
            var status = lb is null ? "never" : lb < cutoff ? "stale" : "fresh";
            return new Row(e.Id, e.Name, e.Type, e.Manufacturer, e.Model, e.SerialNumber, e.Firmware, e.IpAddress, c.Name, s.Name, p.Name, mine.Count, lb, status,
                !string.IsNullOrWhiteSpace(e.IpAddress) && dupKeys.Contains((s.Id, e.IpAddress!.Trim())),
                mine.Count(i => i.ReferenceVersionId != null && i.ReferenceVersionId != i.CurrentVersionId));
        }).OrderBy(r => r.Client).ThenBy(r => r.Site).ThenBy(r => r.Panel).ThenBy(r => r.Name).ToList();
    }

    private static string Cell(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v; // spreadsheet formulas are neutralised
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }

    public static void MapInventoryEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/inventory", async (Authz z, RungVaultDb db, int? staleDays) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            return Results.Ok(await BuildAsync(db, z, Math.Clamp(staleDays ?? 30, 1, 3650)));
        });

        api.MapGet("/inventory.csv", async (Authz z, RungVaultDb db, int? staleDays) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var rows = await BuildAsync(db, z, Math.Clamp(staleDays ?? 30, 1, 3650));
            var sb = new StringBuilder("customer,site,panel,device,type,manufacturer,model,serial,firmware,ip,items,lastBackup,status,duplicateIp,outOfReference\r\n");
            foreach (var r in rows)
                sb.Append(string.Join(',', Cell(r.Client), Cell(r.Site), Cell(r.Panel), Cell(r.Name), Cell(r.Type), Cell(r.Manufacturer), Cell(r.Model), Cell(r.SerialNumber),
                    Cell(r.Firmware), Cell(r.IpAddress), r.Items, Cell(r.LastBackup?.ToString("O")), Cell(r.Status), r.DuplicateIp ? "yes" : "no", r.OutOfReference)).Append("\r\n");
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "rungvault-inventory.csv");
        });

        // Other devices of the same site already using this address (asked by the wizard before the device is saved).
        api.MapGet("/panels/{id:guid}/ip-check", async (Guid id, string? ip, Guid? exclude, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfPanel(id), true) is { } deny) return deny;
            ip = ip?.Trim();
            if (string.IsNullOrEmpty(ip)) return Results.Ok(Array.Empty<object>());
            var siteId = await db.Panels.Where(p => p.Id == id).Select(p => p.SiteId).SingleAsync();
            var panels = await db.Panels.Where(p => p.SiteId == siteId).ToListAsync();
            var pIds = panels.Select(p => p.Id).ToList();
            var same = await db.Equipment.Where(e => pIds.Contains(e.PanelId) && e.IpAddress == ip && e.Id != exclude).ToListAsync();
            return Results.Ok(same.Select(e => new { e.Id, e.Name, Panel = panels.First(p => p.Id == e.PanelId).Name }));
        });

        api.MapGet("/search", async (string? q, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            q = q?.Trim();
            if (string.IsNullOrEmpty(q) || q.Length < 2) return Results.Ok(new { devices = Array.Empty<Row>(), items = Array.Empty<object>() });
            var all = await BuildAsync(db, z, 30);
            bool Has(string? s) => s?.Contains(q, StringComparison.OrdinalIgnoreCase) == true;
            var devices = all.Where(r => Has(r.Name) || Has(r.IpAddress) || Has(r.SerialNumber) || Has(r.Model) || Has(r.Manufacturer) || Has(r.Firmware)).Take(100).ToList();
            var byId = all.ToDictionary(r => r.Id);
            var hit = await db.Items.Where(i => i.Name.ToLower().Contains(q.ToLower())).Select(i => new { i.Id, i.Name, i.EquipmentId }).Take(500).ToListAsync();
            var items = hit.Where(i => byId.ContainsKey(i.EquipmentId)).Take(100)
                .Select(i => new { i.Id, i.Name, i.EquipmentId, Device = byId[i.EquipmentId].Name, byId[i.EquipmentId].Client, byId[i.EquipmentId].Site }).ToList();
            return Results.Ok(new { devices, items });
        });
    }
}
