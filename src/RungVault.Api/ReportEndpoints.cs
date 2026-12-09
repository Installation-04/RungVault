using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>
/// Printable report of one device: its sheet, its programs with every version, the notes and the reasons recorded on them. The page is plain
/// HTML (no script) meant to be printed or saved as PDF from the browser; every value is encoded.
/// </summary>
public static class ReportEndpoints
{
    private static readonly Dictionary<string, Dictionary<string, string>> Text = new()
    {
        ["en"] = new()
        {
            ["title"] = "Device report",
            ["sheet"] = "Device sheet",
            ["programs"] = "Programs and versions",
            ["name"] = "Name",
            ["type"] = "Type",
            ["manufacturer"] = "Manufacturer",
            ["model"] = "Model",
            ["catalog"] = "Catalog number",
            ["serial"] = "Serial number",
            ["firmware"] = "Firmware",
            ["ip"] = "IP address",
            ["mask"] = "Subnet mask",
            ["gateway"] = "Gateway",
            ["vlan"] = "VLAN",
            ["software"] = "Required software",
            ["notes"] = "Notes",
            ["where"] = "Location",
            ["version"] = "Version",
            ["state"] = "State",
            ["author"] = "Author",
            ["date"] = "Date",
            ["comment"] = "Comment",
            ["file"] = "File",
            ["reference"] = "Reference version",
            ["none"] = "No program yet.",
            ["generated"] = "Generated on",
            ["by"] = "by",
            ["print"] = "Print",
            ["note"] = "Note",
            ["locked"] = "Checked out by",
        },
        ["fr-CA"] = new()
        {
            ["title"] = "Rapport d’appareil",
            ["sheet"] = "Fiche de l’appareil",
            ["programs"] = "Programmes et versions",
            ["name"] = "Nom",
            ["type"] = "Type",
            ["manufacturer"] = "Fabricant",
            ["model"] = "Modèle",
            ["catalog"] = "Numéro de catalogue",
            ["serial"] = "Numéro de série",
            ["firmware"] = "Firmware",
            ["ip"] = "Adresse IP",
            ["mask"] = "Masque de sous-réseau",
            ["gateway"] = "Passerelle",
            ["vlan"] = "VLAN",
            ["software"] = "Logiciel requis",
            ["notes"] = "Notes",
            ["where"] = "Emplacement",
            ["version"] = "Version",
            ["state"] = "État",
            ["author"] = "Auteur",
            ["date"] = "Date",
            ["comment"] = "Commentaire",
            ["file"] = "Fichier",
            ["reference"] = "Version de référence",
            ["none"] = "Aucun programme pour l’instant.",
            ["generated"] = "Généré le",
            ["by"] = "par",
            ["print"] = "Imprimer",
            ["note"] = "Note",
            ["locked"] = "Réservé par",
        },
    };

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static void MapReportEndpoints(this WebApplication app)
    {
        app.MapGet("/api/equipment/{id:guid}/report", async (Guid id, string? lang, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfEquipment(id), true) is { } deny) return deny;
            var t = Text[lang is not null && lang.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr-CA" : "en"];
            var user = (await z.UserAsync())!;
            var e = await db.Equipment.SingleAsync(x => x.Id == id);
            var panel = await db.Panels.SingleAsync(p => p.Id == e.PanelId);
            var site = await db.Sites.SingleAsync(s => s.Id == panel.SiteId);
            var client = await db.Clients.SingleAsync(c => c.Id == site.ClientId);
            var items = await db.Items.Where(i => i.EquipmentId == id).OrderBy(i => i.Name).ToListAsync();
            var iIds = items.Select(i => i.Id).ToList();
            var versions = await db.Versions.Where(v => iIds.Contains(v.ItemId)).OrderBy(v => v.Number).ToListAsync();
            var vIds = versions.Select(v => v.Id).ToList();
            var notes = (await db.ReviewComments.Where(c => vIds.Contains(c.VersionId)).ToListAsync()).OrderBy(c => c.CreatedAt).ToList(); // ordered here: SQLite cannot sort dates
            var people = versions.Select(v => v.AuthorId).Concat(notes.Select(n => n.AuthorId)).Concat(items.Where(i => i.LockedByUserId != null).Select(i => i.LockedByUserId!.Value)).Distinct().ToList();
            var names = await db.Users.Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            string Who(Guid g) => names.GetValueOrDefault(g, "?");

            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"").Append(H(lang)).Append("\"><head><meta charset=\"utf-8\"><title>").Append(H(t["title"])).Append(" — ").Append(H(e.Name)).Append("</title>")
              .Append("<style>body{font:14px system-ui,sans-serif;margin:2rem;color:#111}h1{font-size:1.4rem}h2{font-size:1.1rem;margin-top:1.6rem;border-bottom:1px solid #999}h3{font-size:1rem;margin:1rem 0 .3rem}")
              .Append("table{border-collapse:collapse;width:100%}th,td{border:1px solid #bbb;padding:3px 6px;text-align:left;vertical-align:top}dl{display:grid;grid-template-columns:12rem 1fr;gap:2px 1rem}dt{color:#555}")
              .Append(".note{margin:.1rem 0 .1rem 1rem;color:#333}.muted{color:#666}@media print{button{display:none}}</style></head><body>");
            sb.Append("<button onclick=\"print()\">").Append(H(t["print"])).Append("</button>");
            sb.Append("<h1>").Append(H(t["title"])).Append(": ").Append(H(e.Name)).Append("</h1><p class=\"muted\">").Append(H(client.Name)).Append(" / ").Append(H(site.Name)).Append(" / ").Append(H(panel.Name)).Append("</p>");
            sb.Append("<h2>").Append(H(t["sheet"])).Append("</h2><dl>");
            void Row(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) sb.Append("<dt>").Append(H(t[k])).Append("</dt><dd>").Append(H(v)).Append("</dd>"); }
            Row("name", e.Name); Row("type", e.Type); Row("manufacturer", e.Manufacturer); Row("model", e.Model); Row("catalog", e.CatalogNumber); Row("serial", e.SerialNumber);
            Row("firmware", e.Firmware); Row("ip", e.IpAddress); Row("mask", e.SubnetMask); Row("gateway", e.Gateway); Row("vlan", e.Vlan?.ToString());
            Row("software", string.Join(' ', new[] { e.RequiredSoftware, e.RequiredSoftwareVersion }.Where(x => !string.IsNullOrWhiteSpace(x)))); Row("notes", e.Notes);
            sb.Append("</dl><h2>").Append(H(t["programs"])).Append("</h2>");
            if (items.Count == 0) sb.Append("<p class=\"muted\">").Append(H(t["none"])).Append("</p>");
            foreach (var i in items)
            {
                sb.Append("<h3>").Append(H(i.Name)).Append("</h3>");
                if (i.LockedByUserId is { } holder) sb.Append("<p class=\"muted\">🔒 ").Append(H(t["locked"])).Append(' ').Append(H(Who(holder))).Append("</p>");
                var mine = versions.Where(v => v.ItemId == i.Id).OrderByDescending(v => v.Number).ToList();
                sb.Append("<table><thead><tr><th>").Append(H(t["version"])).Append("</th><th>").Append(H(t["file"])).Append("</th><th>").Append(H(t["state"])).Append("</th><th>")
                  .Append(H(t["author"])).Append("</th><th>").Append(H(t["date"])).Append("</th><th>").Append(H(t["comment"])).Append("</th></tr></thead><tbody>");
                foreach (var v in mine)
                {
                    sb.Append("<tr><td>v").Append(v.Number).Append(v.Id == i.ReferenceVersionId ? " ★ " + H(t["reference"]) : "").Append("</td><td>").Append(H(v.OriginalName)).Append("</td><td>").Append(H(v.State.ToString()))
                      .Append("</td><td>").Append(H(Who(v.AuthorId))).Append("</td><td>").Append(H(v.CreatedAt.ToString("yyyy-MM-dd HH:mm"))).Append("</td><td>").Append(H(v.Comment));
                    foreach (var n in notes.Where(n => n.VersionId == v.Id))
                        sb.Append("<div class=\"note\">").Append(H(t["note"])).Append(" — ").Append(H(Who(n.AuthorId))).Append(", ").Append(H(n.CreatedAt.ToString("yyyy-MM-dd HH:mm"))).Append(": ").Append(H(n.Text)).Append("</div>");
                    sb.Append("</td></tr>");
                }
                sb.Append("</tbody></table>");
            }
            sb.Append("<p class=\"muted\">").Append(H(t["generated"])).Append(' ').Append(H(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm"))).Append(" UTC ").Append(H(t["by"])).Append(' ').Append(H(user.DisplayName)).Append("</p></body></html>");
            return Results.Content(sb.ToString(), "text/html; charset=utf-8");
        });
    }
}
