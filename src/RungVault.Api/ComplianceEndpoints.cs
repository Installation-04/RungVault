using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>
/// Compliance overview: which devices lack something an audit would ask for (a recent backup, a reference version, a version in production,
/// a serial number, an IP address, a unique IP address, a program left checked out). Read only, scoped to the customers the caller can see.
/// A printable page (plain HTML, every value encoded) is meant to be printed or saved as PDF from the browser.
/// </summary>
public static class ComplianceEndpoints
{
    public static readonly string[] Codes = ["never", "stale", "noReference", "outOfReference", "noProduction", "duplicateIp", "noIp", "noSerial", "longLock"];

    public sealed record Device(Guid Id, string Name, string Client, string Site, string Panel, List<string> Issues);
    public sealed record Result(int Total, int Compliant, Dictionary<string, int> Counts, List<Device> Devices, int StaleDays, int LockDays);

    public static async Task<Result> BuildAsync(RungVaultDb db, Authz z, int staleDays, int lockDays)
    {
        var rows = await InventoryEndpoints.BuildAsync(db, z, staleDays);
        var ids = rows.Select(r => r.Id).ToList();
        var items = await db.Items.Where(i => ids.Contains(i.EquipmentId) && i.Kind == ItemKind.File)
            .Select(i => new { i.Id, i.EquipmentId, i.CurrentVersionId, i.ReferenceVersionId, i.LockedAt, i.LockedByUserId }).ToListAsync();
        var iIds = items.Select(i => i.Id).ToList();
        var versions = await db.Versions.Where(v => iIds.Contains(v.ItemId)).Select(v => new { v.ItemId, v.State }).ToListAsync();
        var withVersions = versions.Select(v => v.ItemId).ToHashSet();
        var inProduction = versions.Where(v => v.State == VersionState.Production).Select(v => v.ItemId).ToHashSet();
        var lockCutoff = DateTimeOffset.UtcNow.AddDays(-lockDays);

        var devices = new List<Device>();
        foreach (var r in rows)
        {
            var mine = items.Where(i => i.EquipmentId == r.Id && withVersions.Contains(i.Id)).ToList();
            var issues = new List<string>();
            if (r.Status == "never") issues.Add("never");
            if (r.Status == "stale") issues.Add("stale");
            if (mine.Any(i => i.ReferenceVersionId is null)) issues.Add("noReference");
            if (r.OutOfReference > 0) issues.Add("outOfReference");
            if (mine.Any(i => !inProduction.Contains(i.Id))) issues.Add("noProduction");
            if (r.DuplicateIp) issues.Add("duplicateIp");
            if (string.IsNullOrWhiteSpace(r.IpAddress)) issues.Add("noIp");
            if (string.IsNullOrWhiteSpace(r.SerialNumber)) issues.Add("noSerial");
            if (items.Any(i => i.EquipmentId == r.Id && i.LockedByUserId != null && i.LockedAt is { } at && at < lockCutoff)) issues.Add("longLock");
            if (issues.Count > 0) devices.Add(new Device(r.Id, r.Name, r.Client, r.Site, r.Panel, issues));
        }
        var counts = Codes.ToDictionary(c => c, c => devices.Count(d => d.Issues.Contains(c)));
        return new Result(rows.Count, rows.Count - devices.Count, counts, devices, staleDays, lockDays);
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Text = new()
    {
        ["en"] = new()
        {
            ["title"] = "Compliance report",
            ["summary"] = "{ok} of {total} devices have nothing to report.",
            ["issues"] = "Issues by kind",
            ["devices"] = "Devices to review",
            ["device"] = "Device",
            ["where"] = "Location",
            ["problems"] = "To review",
            ["none"] = "Every device is compliant.",
            ["print"] = "Print",
            ["generated"] = "Generated on",
            ["by"] = "by",
            ["rules"] = "Rules: no backup for {stale} days counts as stale; a program checked out for more than {lock} days is reported.",
            ["never"] = "Never backed up",
            ["stale"] = "Backup too old",
            ["noReference"] = "A program has no reference version",
            ["outOfReference"] = "Latest version differs from the reference",
            ["noProduction"] = "A program has no version in production",
            ["duplicateIp"] = "IP address used twice in the site",
            ["noIp"] = "No IP address",
            ["noSerial"] = "No serial number",
            ["longLock"] = "A program is checked out for too long",
        },
        ["fr-CA"] = new()
        {
            ["title"] = "Rapport de conformité",
            ["summary"] = "{ok} appareils sur {total} n’ont rien à signaler.",
            ["issues"] = "Problèmes par type",
            ["devices"] = "Appareils à revoir",
            ["device"] = "Appareil",
            ["where"] = "Emplacement",
            ["problems"] = "À revoir",
            ["none"] = "Tous les appareils sont conformes.",
            ["print"] = "Imprimer",
            ["generated"] = "Généré le",
            ["by"] = "par",
            ["rules"] = "Règles : sans sauvegarde depuis {stale} jours = périmée; un programme réservé depuis plus de {lock} jours est signalé.",
            ["never"] = "Jamais sauvegardé",
            ["stale"] = "Sauvegarde trop ancienne",
            ["noReference"] = "Un programme n’a pas de version de référence",
            ["outOfReference"] = "La dernière version diffère de la référence",
            ["noProduction"] = "Un programme n’a aucune version en production",
            ["duplicateIp"] = "Adresse IP utilisée deux fois dans le site",
            ["noIp"] = "Aucune adresse IP",
            ["noSerial"] = "Aucun numéro de série",
            ["longLock"] = "Un programme est réservé depuis trop longtemps",
        },
    };

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static void MapComplianceEndpoints(this WebApplication app)
    {
        app.MapGet("/api/compliance", async (Authz z, RungVaultDb db, int? staleDays, int? lockDays) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            return Results.Ok(await BuildAsync(db, z, Math.Clamp(staleDays ?? 30, 1, 3650), Math.Clamp(lockDays ?? 7, 1, 3650)));
        });

        app.MapGet("/api/compliance/report", async (string? lang, Authz z, RungVaultDb db, int? staleDays, int? lockDays) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var r = await BuildAsync(db, z, Math.Clamp(staleDays ?? 30, 1, 3650), Math.Clamp(lockDays ?? 7, 1, 3650));
            var t = Text[lang is not null && lang.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr-CA" : "en"];
            var user = (await z.UserAsync())!;
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"").Append(H(lang)).Append("\"><head><meta charset=\"utf-8\"><title>").Append(H(t["title"])).Append("</title>")
              .Append("<style>body{font:14px system-ui,sans-serif;margin:2rem;color:#111}h1{font-size:1.4rem}h2{font-size:1.1rem;margin-top:1.4rem;border-bottom:1px solid #999}table{border-collapse:collapse;width:100%}")
              .Append("th,td{border:1px solid #bbb;padding:3px 6px;text-align:left;vertical-align:top}.muted{color:#666}@media print{button{display:none}}</style></head><body>");
            sb.Append("<button onclick=\"print()\">").Append(H(t["print"])).Append("</button><h1>").Append(H(t["title"])).Append("</h1>");
            sb.Append("<p>").Append(H(t["summary"].Replace("{ok}", r.Compliant.ToString()).Replace("{total}", r.Total.ToString()))).Append("</p>");
            sb.Append("<p class=\"muted\">").Append(H(t["rules"].Replace("{stale}", r.StaleDays.ToString()).Replace("{lock}", r.LockDays.ToString()))).Append("</p>");
            sb.Append("<h2>").Append(H(t["issues"])).Append("</h2><table><tbody>");
            foreach (var c in Codes) sb.Append("<tr><td>").Append(H(t[c])).Append("</td><td>").Append(r.Counts[c]).Append("</td></tr>");
            sb.Append("</tbody></table><h2>").Append(H(t["devices"])).Append("</h2>");
            if (r.Devices.Count == 0) sb.Append("<p>").Append(H(t["none"])).Append("</p>");
            else
            {
                sb.Append("<table><thead><tr><th>").Append(H(t["device"])).Append("</th><th>").Append(H(t["where"])).Append("</th><th>").Append(H(t["problems"])).Append("</th></tr></thead><tbody>");
                foreach (var d in r.Devices)
                    sb.Append("<tr><td>").Append(H(d.Name)).Append("</td><td>").Append(H(d.Client)).Append(" / ").Append(H(d.Site)).Append(" / ").Append(H(d.Panel)).Append("</td><td>")
                      .Append(string.Join("<br>", d.Issues.Select(i => H(t[i])))).Append("</td></tr>");
                sb.Append("</tbody></table>");
            }
            sb.Append("<p class=\"muted\">").Append(H(t["generated"])).Append(' ').Append(H(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm"))).Append(" UTC ").Append(H(t["by"])).Append(' ').Append(H(user.DisplayName)).Append("</p></body></html>");
            return Results.Content(sb.ToString(), "text/html; charset=utf-8");
        });
    }
}
