using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record RestoreSheetDto(string? Reason, string? Lang);

/// <summary>
/// Guided restore: prepares the sheet a technician follows to put a stored version back on a machine. RungVault never talks to the equipment
/// (no writes before 1.0): the sheet names the file, its SHA-256 to check after the download, the checks to make on the machine and a
/// sign-off. Preparing it needs the right to write and a reason, which goes to the audit trail and is added as a note on the version.
/// The page is plain HTML (no script besides the print button), every value is encoded.
/// </summary>
public static class RestoreEndpoints
{
    private static readonly Dictionary<string, Dictionary<string, string>> Text = new()
    {
        ["en"] = new()
        {
            ["title"] = "Restore sheet",
            ["device"] = "Device",
            ["where"] = "Location",
            ["program"] = "Program",
            ["version"] = "Version",
            ["file"] = "File",
            ["sha"] = "SHA-256",
            ["size"] = "Size",
            ["state"] = "State",
            ["author"] = "Author",
            ["date"] = "Date",
            ["comment"] = "Comment",
            ["reason"] = "Reason for the restore",
            ["serial"] = "Serial number",
            ["model"] = "Model",
            ["firmware"] = "Firmware",
            ["ip"] = "IP address",
            ["software"] = "Required software",
            ["warn"] = "Warnings",
            ["steps"] = "Steps",
            ["signoff"] = "Sign-off",
            ["name"] = "Name",
            ["signature"] = "Signature",
            ["when"] = "Date and time",
            ["result"] = "Result",
            ["print"] = "Print",
            ["generated"] = "Prepared on",
            ["by"] = "by",
            ["ref"] = "This is the reference version.",
            ["w.notref"] = "This is not the reference version of the program.",
            ["w.noref"] = "No reference version is set for this program.",
            ["w.notcurrent"] = "This is not the latest version of the program.",
            ["w.state"] = "The state of this version is {0}, not Production.",
            ["w.locked"] = "The program is checked out by {0}.",
            ["s1"] = "Check that the machine in front of you matches the device above (model, serial number, firmware, IP address).",
            ["s2"] = "Download the file from RungVault and check its SHA-256 against the value above (Windows: certutil -hashfile <file> SHA256; Linux: sha256sum <file>).",
            ["s3"] = "Tell the people concerned and put the process in a safe state before changing anything.",
            ["s4"] = "Save the program currently on the machine with the manufacturer's software first, and upload it to RungVault as a new version.",
            ["s5"] = "Load the downloaded file onto the machine with the manufacturer's software. RungVault does not write to equipment.",
            ["s6"] = "Check the machine runs correctly, then fill in the sign-off below and note the result in RungVault.",
        },
        ["fr-CA"] = new()
        {
            ["title"] = "Feuille de restauration",
            ["device"] = "Appareil",
            ["where"] = "Emplacement",
            ["program"] = "Programme",
            ["version"] = "Version",
            ["file"] = "Fichier",
            ["sha"] = "SHA-256",
            ["size"] = "Taille",
            ["state"] = "État",
            ["author"] = "Auteur",
            ["date"] = "Date",
            ["comment"] = "Commentaire",
            ["reason"] = "Raison de la restauration",
            ["serial"] = "Numéro de série",
            ["model"] = "Modèle",
            ["firmware"] = "Firmware",
            ["ip"] = "Adresse IP",
            ["software"] = "Logiciel requis",
            ["warn"] = "Avertissements",
            ["steps"] = "Étapes",
            ["signoff"] = "Validation",
            ["name"] = "Nom",
            ["signature"] = "Signature",
            ["when"] = "Date et heure",
            ["result"] = "Résultat",
            ["print"] = "Imprimer",
            ["generated"] = "Préparée le",
            ["by"] = "par",
            ["ref"] = "C’est la version de référence.",
            ["w.notref"] = "Ce n’est pas la version de référence du programme.",
            ["w.noref"] = "Aucune version de référence n’est définie pour ce programme.",
            ["w.notcurrent"] = "Ce n’est pas la dernière version du programme.",
            ["w.state"] = "L’état de cette version est {0}, pas Production.",
            ["w.locked"] = "Le programme est réservé par {0}.",
            ["s1"] = "Vérifier que la machine devant vous correspond à l’appareil ci-dessus (modèle, numéro de série, firmware, adresse IP).",
            ["s2"] = "Télécharger le fichier depuis RungVault et comparer son SHA-256 à la valeur ci-dessus (Windows : certutil -hashfile <fichier> SHA256; Linux : sha256sum <fichier>).",
            ["s3"] = "Prévenir les personnes concernées et mettre le procédé en état sécuritaire avant de modifier quoi que ce soit.",
            ["s4"] = "Sauvegarder d’abord le programme présent sur la machine avec le logiciel du fabricant, puis le téléverser dans RungVault comme nouvelle version.",
            ["s5"] = "Charger le fichier téléchargé dans la machine avec le logiciel du fabricant. RungVault n’écrit jamais dans les équipements.",
            ["s6"] = "Vérifier que la machine fonctionne correctement, puis remplir la validation ci-dessous et noter le résultat dans RungVault.",
        },
    };

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static void MapRestoreEndpoints(this WebApplication app)
    {
        app.MapPost("/api/versions/{id:guid}/restore-sheet", async (Guid id, RestoreSheetDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var cid = await z.ClientOfVersion(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            var reason = Reasons.Clean(d.Reason);
            if (Reasons.Missing(ro, reason) is { } noReason) return noReason;
            var user = (await z.UserAsync())!;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            var item = await db.Items.SingleAsync(i => i.Id == v.ItemId);
            var e = await db.Equipment.SingleAsync(x => x.Id == item.EquipmentId);
            var panel = await db.Panels.SingleAsync(p => p.Id == e.PanelId);
            var site = await db.Sites.SingleAsync(s => s.Id == panel.SiteId);
            var client = await db.Clients.SingleAsync(c => c.Id == site.ClientId);
            var author = await db.Users.Where(u => u.Id == v.AuthorId).Select(u => u.DisplayName).FirstOrDefaultAsync() ?? "?";
            var holder = item.LockedByUserId is { } h ? await db.Users.Where(u => u.Id == h).Select(u => u.DisplayName).FirstOrDefaultAsync() : null;
            var t = Text[d.Lang is not null && d.Lang.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr-CA" : "en"];

            await audit.LogAsync(user, "version.restore-sheet", "item", item.Id, cid, Reasons.With($"v{v.Number} {v.OriginalName}", reason));
            await Reasons.NoteAsync(db, [v.Id], user, $"Restore sheet prepared. Reason: {reason}");

            var warnings = new List<string>();
            if (item.ReferenceVersionId is null) warnings.Add(t["w.noref"]);
            else if (item.ReferenceVersionId != v.Id) warnings.Add(t["w.notref"]);
            if (item.CurrentVersionId is { } cur && cur != v.Id) warnings.Add(t["w.notcurrent"]);
            if (v.State != VersionState.Production) warnings.Add(string.Format(t["w.state"], v.State));
            if (holder is not null) warnings.Add(string.Format(t["w.locked"], holder));

            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"").Append(H(d.Lang)).Append("\"><head><meta charset=\"utf-8\"><title>").Append(H(t["title"])).Append(" — ").Append(H(e.Name)).Append("</title>")
              .Append("<style>body{font:14px system-ui,sans-serif;margin:2rem;color:#111}h1{font-size:1.4rem}h2{font-size:1.1rem;margin-top:1.4rem;border-bottom:1px solid #999}")
              .Append("dl{display:grid;grid-template-columns:12rem 1fr;gap:2px 1rem}dt{color:#555}code{word-break:break-all}.warn{background:#fff4d6;border:1px solid #d9a400;padding:.4rem .7rem;margin:.3rem 0}")
              .Append("ol li{margin:.4rem 0}.sign{display:grid;grid-template-columns:12rem 1fr;gap:.8rem 1rem;margin-top:1rem}.sign span{border-bottom:1px solid #333;min-height:1.6rem}.muted{color:#666}@media print{button{display:none}}</style></head><body>");
            sb.Append("<button onclick=\"print()\">").Append(H(t["print"])).Append("</button>");
            sb.Append("<h1>").Append(H(t["title"])).Append(": ").Append(H(e.Name)).Append("</h1><p class=\"muted\">").Append(H(client.Name)).Append(" / ").Append(H(site.Name)).Append(" / ").Append(H(panel.Name)).Append("</p>");
            if (warnings.Count > 0)
            {
                sb.Append("<h2>").Append(H(t["warn"])).Append("</h2>");
                foreach (var w in warnings) sb.Append("<div class=\"warn\">").Append(H(w)).Append("</div>");
            }
            else if (item.ReferenceVersionId == v.Id) sb.Append("<p>★ ").Append(H(t["ref"])).Append("</p>");
            sb.Append("<h2>").Append(H(t["program"])).Append("</h2><dl>");
            void Row(string k, string? val, bool code = false) { if (!string.IsNullOrWhiteSpace(val)) sb.Append("<dt>").Append(H(t[k])).Append("</dt><dd>").Append(code ? "<code>" : "").Append(H(val)).Append(code ? "</code>" : "").Append("</dd>"); }
            Row("program", item.Name); Row("version", $"v{v.Number}"); Row("file", v.OriginalName); Row("sha", v.Sha256, true); Row("size", $"{v.SizeBytes} B");
            Row("state", v.State.ToString()); Row("author", author); Row("date", v.CreatedAt.ToString("yyyy-MM-dd HH:mm")); Row("comment", v.Comment); Row("reason", reason);
            sb.Append("</dl><h2>").Append(H(t["device"])).Append("</h2><dl>");
            Row("device", e.Name); Row("model", e.Model); Row("serial", e.SerialNumber); Row("firmware", e.Firmware); Row("ip", e.IpAddress);
            Row("software", string.Join(' ', new[] { e.RequiredSoftware, e.RequiredSoftwareVersion }.Where(x => !string.IsNullOrWhiteSpace(x))));
            sb.Append("</dl><h2>").Append(H(t["steps"])).Append("</h2><ol>");
            for (var n = 1; n <= 6; n++) sb.Append("<li>☐ ").Append(H(t[$"s{n}"])).Append("</li>");
            sb.Append("</ol><h2>").Append(H(t["signoff"])).Append("</h2><div class=\"sign\">");
            foreach (var k in new[] { "name", "signature", "when", "result" }) sb.Append("<div>").Append(H(t[k])).Append("</div><span></span>");
            sb.Append("</div><p class=\"muted\">").Append(H(t["generated"])).Append(' ').Append(H(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm"))).Append(" UTC ").Append(H(t["by"])).Append(' ').Append(H(user.DisplayName)).Append("</p></body></html>");
            return Results.Content(sb.ToString(), "text/html; charset=utf-8");
        });
    }
}
