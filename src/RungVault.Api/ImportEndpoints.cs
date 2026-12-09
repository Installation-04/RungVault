using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Domain.Licensing;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>
/// Bulk creation of devices from a CSV file. The first call (<c>dryRun=true</c>) only checks the file and reports each line; the real call
/// creates everything or nothing, so a file with one bad line never leaves a half-imported panel behind.
/// </summary>
public static class ImportEndpoints
{
    public const int MaxRows = 1000;
    public const int MaxBytes = 2 * 1024 * 1024;

    public sealed record LineResult(int Line, string Name, List<string> Errors, List<string> Warnings);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = "name",
        ["device"] = "name",
        ["nom"] = "name",
        ["appareil"] = "name",
        ["type"] = "type",
        ["manufacturer"] = "manufacturer",
        ["maker"] = "manufacturer",
        ["fabricant"] = "manufacturer",
        ["model"] = "model",
        ["modele"] = "model",
        ["modèle"] = "model",
        ["catalog"] = "catalog",
        ["catalognumber"] = "catalog",
        ["catalogue"] = "catalog",
        ["serial"] = "serial",
        ["serialnumber"] = "serial",
        ["serie"] = "serial",
        ["série"] = "serial",
        ["firmware"] = "firmware",
        ["ip"] = "ip",
        ["ipaddress"] = "ip",
        ["mask"] = "mask",
        ["subnetmask"] = "mask",
        ["masque"] = "mask",
        ["gateway"] = "gateway",
        ["passerelle"] = "gateway",
        ["vlan"] = "vlan",
        ["software"] = "software",
        ["requiredsoftware"] = "software",
        ["logiciel"] = "software",
        ["softwareversion"] = "softwareVersion",
        ["requiredsoftwareversion"] = "softwareVersion",
        ["notes"] = "notes",
    };

    /// <summary>RFC 4180 reader: quoted fields, doubled quotes, line breaks inside quotes; the separator is a comma or a semicolon.</summary>
    public static List<List<string>> ParseCsv(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var first = text.Split('\n', 2)[0];
        var sep = first.Count(c => c == ';') > first.Count(c => c == ',') ? ';' : ',';
        var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n') { row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = []; }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(x => !string.IsNullOrWhiteSpace(x))).ToList();
    }

    private static bool IsIPv4(string s) => s.Count(c => c == '.') == 3 && IPAddress.TryParse(s, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    private static bool IsMask(string s)
    {
        if (!IsIPv4(s)) return false;
        var v = IPAddress.Parse(s).GetAddressBytes().Aggregate(0u, (acc, b) => (acc << 8) | b);
        return v != 0 && ((~v + 1) & ~v) == 0;
    }

    private static string? Clean(string? v) { v = v?.Trim(); return string.IsNullOrEmpty(v) ? null : v; }

    public static void MapImportEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapPost("/panels/{id:guid}/equipment/import", async (Guid id, bool? dryRun, HttpRequest req, Authz z, RungVaultDb db, AuditService audit, LicenseGate gate) =>
        {
            var cid = await z.ClientOfPanel(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (req.ContentLength > MaxBytes) return Results.Json(new { code = "file_too_large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            if (ms.Length > MaxBytes) return Results.Json(new { code = "file_too_large" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            var rows = ParseCsv(Encoding.UTF8.GetString(ms.ToArray()));
            if (rows.Count < 2) return Results.BadRequest(new { code = "csv_empty", message = "The file needs a header line and at least one device." });
            if (rows.Count - 1 > MaxRows) return Results.BadRequest(new { code = "csv_too_many_rows", message = $"At most {MaxRows} devices per file." });

            var cols = new Dictionary<string, int>();
            for (var i = 0; i < rows[0].Count; i++)
                if (Aliases.TryGetValue(rows[0][i].Trim(), out var key) && !cols.ContainsKey(key)) cols[key] = i;
            if (!cols.ContainsKey("name")) return Results.BadRequest(new { code = "csv_no_name_column", message = "The header needs a name column." });
            string? Get(List<string> r, string k) => cols.TryGetValue(k, out var i) && i < r.Count ? Clean(r[i]) : null;

            var siteId = await db.Panels.Where(p => p.Id == id).Select(p => p.SiteId).SingleAsync();
            var panelIds = await db.Panels.Where(p => p.SiteId == siteId).Select(p => p.Id).ToListAsync();
            var usedIps = (await db.Equipment.Where(e => panelIds.Contains(e.PanelId) && e.IpAddress != null).Select(e => e.IpAddress!).ToListAsync()).ToHashSet();
            var names = (await db.Equipment.Where(e => e.PanelId == id).Select(e => e.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var results = new List<LineResult>(); var toCreate = new List<Equipment>();
            for (var n = 1; n < rows.Count; n++)
            {
                var r = rows[n]; var errs = new List<string>(); var warns = new List<string>();
                var name = Get(r, "name");
                if (name is null) errs.Add("name_required");
                else if (name.Length > 200) errs.Add("name_too_long");
                else if (!names.Add(name)) warns.Add("name_exists");
                var type = (Get(r, "type") ?? "other").ToLowerInvariant();
                if (type.Length > 40) errs.Add("type_invalid");
                var ip = Get(r, "ip"); var mask = Get(r, "mask"); var gw = Get(r, "gateway"); var vlanText = Get(r, "vlan"); int? vlan = null;
                if (ip is not null && !IsIPv4(ip)) errs.Add("ip_invalid");
                if (mask is not null && !IsMask(mask)) errs.Add("mask_invalid");
                if (gw is not null && !IsIPv4(gw)) errs.Add("gateway_invalid");
                if (vlanText is not null) { if (int.TryParse(vlanText, out var v) && v is >= 1 and <= 4094) vlan = v; else errs.Add("vlan_invalid"); }
                if (ip is not null && IsIPv4(ip) && !usedIps.Add(ip)) warns.Add("ip_duplicate");
                results.Add(new LineResult(n + 1, name ?? "", errs, warns));
                if (errs.Count == 0)
                    toCreate.Add(new Equipment
                    {
                        PanelId = id,
                        Name = name!,
                        Type = type,
                        Manufacturer = Get(r, "manufacturer"),
                        Model = Get(r, "model"),
                        CatalogNumber = Get(r, "catalog"),
                        SerialNumber = Get(r, "serial"),
                        Firmware = Get(r, "firmware"),
                        IpAddress = ip,
                        SubnetMask = mask,
                        Gateway = gw,
                        Vlan = vlan,
                        RequiredSoftware = Get(r, "software"),
                        RequiredSoftwareVersion = Get(r, "softwareVersion"),
                        Notes = Get(r, "notes"),
                    });
            }
            var failed = results.Count(x => x.Errors.Count > 0);
            if (dryRun == true || failed > 0)
                return Results.Json(new { created = 0, failed, lines = results }, statusCode: failed > 0 && dryRun != true ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status200OK);
            if (await gate.CheckAsync(LimitKind.Devices) is { } over) return over;
            db.Equipment.AddRange(toCreate);
            await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "equipment.import", "panel", id, cid, $"{toCreate.Count} devices");
            return Results.Json(new { created = toCreate.Count, failed = 0, lines = results });
        });
    }
}
