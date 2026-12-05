using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public static class Endpoints
{
    // Placeholder author until users exist (phase 4).
    private static readonly Guid SystemUser = Guid.Empty;

    public static void MapVaultEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/tree", async (RungVaultDb db) =>
        {
            var clients = await db.Clients.OrderBy(c => c.Name).ToListAsync();
            var sites = await db.Sites.OrderBy(s => s.Name).ToListAsync();
            var panels = await db.Panels.OrderBy(p => p.Name).ToListAsync();
            var eqs = await db.Equipment.OrderBy(e => e.Name).ToListAsync();
            return clients.Select(c => new
            {
                c.Id,
                c.Name,
                Sites = sites.Where(s => s.ClientId == c.Id).Select(s => new
                {
                    s.Id,
                    s.Name,
                    Panels = panels.Where(p => p.SiteId == s.Id).Select(p => new
                    {
                        p.Id,
                        p.Name,
                        Equipment = eqs.Where(e => e.PanelId == p.Id).Select(e => new { e.Id, e.Name, e.Type }),
                    }),
                }),
            });
        });

        api.MapGet("/equipment/{id:guid}", async (Guid id, RungVaultDb db) =>
            await db.Equipment.SingleOrDefaultAsync(e => e.Id == id) is { } e ? Results.Ok(e) : Results.NotFound());

        api.MapPost("/clients", async (NameDto d, RungVaultDb db) =>
        {
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var c = new Client { Name = d.Name.Trim() };
            db.Clients.Add(c); await db.SaveChangesAsync();
            return Results.Created($"/api/clients/{c.Id}", c);
        });
        api.MapGet("/clients", async (RungVaultDb db) => await db.Clients.OrderBy(c => c.Name).ToListAsync());

        api.MapPost("/clients/{clientId:guid}/sites", async (Guid clientId, NameDto d, RungVaultDb db) =>
        {
            if (!await db.Clients.AnyAsync(c => c.Id == clientId)) return Results.NotFound();
            var s = new Site { ClientId = clientId, Name = d.Name.Trim() };
            db.Sites.Add(s); await db.SaveChangesAsync();
            return Results.Created($"/api/sites/{s.Id}", s);
        });
        api.MapGet("/clients/{clientId:guid}/sites", async (Guid clientId, RungVaultDb db) =>
            await db.Sites.Where(s => s.ClientId == clientId).OrderBy(s => s.Name).ToListAsync());

        api.MapPost("/sites/{siteId:guid}/zones", async (Guid siteId, NameDto d, RungVaultDb db) =>
        {
            if (!await db.Sites.AnyAsync(s => s.Id == siteId)) return Results.NotFound();
            var z = new Zone { SiteId = siteId, Name = d.Name.Trim() };
            db.Zones.Add(z); await db.SaveChangesAsync();
            return Results.Created($"/api/zones/{z.Id}", z);
        });

        api.MapPost("/sites/{siteId:guid}/panels", async (Guid siteId, PanelDto d, RungVaultDb db) =>
        {
            if (!await db.Sites.AnyAsync(s => s.Id == siteId)) return Results.NotFound();
            if (d.ZoneId is { } zid && !await db.Zones.AnyAsync(z => z.Id == zid && z.SiteId == siteId))
                return Results.BadRequest("zone not in site");
            var p = new Panel { SiteId = siteId, ZoneId = d.ZoneId, Name = d.Name.Trim() };
            db.Panels.Add(p); await db.SaveChangesAsync();
            return Results.Created($"/api/panels/{p.Id}", p);
        });
        api.MapGet("/sites/{siteId:guid}/panels", async (Guid siteId, RungVaultDb db) =>
            await db.Panels.Where(p => p.SiteId == siteId).OrderBy(p => p.Name).ToListAsync());

        api.MapPost("/panels/{panelId:guid}/equipment", async (Guid panelId, EquipmentDto d, RungVaultDb db) =>
        {
            if (!await db.Panels.AnyAsync(p => p.Id == panelId)) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var e = new Equipment
            {
                PanelId = panelId,
                Name = d.Name.Trim(),
                Type = string.IsNullOrWhiteSpace(d.Type) ? "other" : d.Type,
                Manufacturer = d.Manufacturer,
                Model = d.Model,
                CatalogNumber = d.CatalogNumber,
                SerialNumber = d.SerialNumber,
                Firmware = d.Firmware,
                IpAddress = d.IpAddress,
                SubnetMask = d.SubnetMask,
                Gateway = d.Gateway,
                Vlan = d.Vlan,
                RequiredSoftware = d.RequiredSoftware,
                RequiredSoftwareVersion = d.RequiredSoftwareVersion,
                Notes = d.Notes,
            };
            db.Equipment.Add(e); await db.SaveChangesAsync();
            return Results.Created($"/api/equipment/{e.Id}", e);
        });
        api.MapGet("/panels/{panelId:guid}/equipment", async (Guid panelId, RungVaultDb db) =>
            await db.Equipment.Where(e => e.PanelId == panelId).OrderBy(e => e.Name).ToListAsync());

        api.MapPost("/equipment/{equipmentId:guid}/items", async (Guid equipmentId, NameDto d, RungVaultDb db) =>
        {
            if (!await db.Equipment.AnyAsync(e => e.Id == equipmentId)) return Results.NotFound();
            var i = new VersionedItem { EquipmentId = equipmentId, Name = d.Name.Trim() };
            db.Items.Add(i); await db.SaveChangesAsync();
            return Results.Created($"/api/items/{i.Id}", i);
        });
        api.MapGet("/equipment/{equipmentId:guid}/items", async (Guid equipmentId, RungVaultDb db) =>
            await db.Items.Where(i => i.EquipmentId == equipmentId).OrderBy(i => i.Name).ToListAsync());

        // Raw body upload (streamed). Headers: X-File-Name, X-Comment (URL-encoded), X-Operation-Id (optional).
        api.MapPost("/items/{itemId:guid}/versions", async (Guid itemId, HttpRequest req, VersionService svc, RungVaultDb db) =>
        {
            if (!await db.Items.AnyAsync(i => i.Id == itemId)) return Results.NotFound();
            var name = Uri.UnescapeDataString(req.Headers["X-File-Name"].ToString());
            var comment = Uri.UnescapeDataString(req.Headers["X-Comment"].ToString());
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("X-File-Name required");
            if (string.IsNullOrWhiteSpace(comment)) return Results.BadRequest("X-Comment required");
            var op = Guid.TryParse(req.Headers["X-Operation-Id"], out var g) ? g : Ids.New();
            var v = await svc.AddVersionAsync(itemId, req.Body, name, comment, SystemUser, op);
            return Results.Created($"/api/versions/{v.Id}", v);
        }).DisableAntiforgery();
        api.MapGet("/items/{itemId:guid}/versions", async (Guid itemId, RungVaultDb db) =>
            await db.Versions.Where(v => v.ItemId == itemId).OrderByDescending(v => v.Number).ToListAsync());

        api.MapPost("/versions/{versionId:guid}/state", async (Guid versionId, StateDto d, VersionService svc) =>
        {
            if (!Enum.TryParse<VersionState>(d.State, true, out var st)) return Results.BadRequest("invalid state");
            await svc.SetStateAsync(versionId, st);
            return Results.NoContent();
        });

        api.MapGet("/versions/{versionId:guid}/download", async (Guid versionId, RungVaultDb db, IBlobStore blobs) =>
        {
            var v = await db.Versions.SingleOrDefaultAsync(x => x.Id == versionId);
            if (v is null) return Results.NotFound();
            return Results.File(await blobs.OpenReadAsync(v.Sha256), "application/octet-stream", v.OriginalName);
        });

        api.MapGet("/formats/{fileName}", (string fileName) =>
            FormatRegistry.Find(fileName) is { } f ? Results.Ok(f) : Results.Ok(new { known = false }));
    }
}

public sealed record NameDto(string Name);
public sealed record PanelDto(string Name, Guid? ZoneId);
public sealed record StateDto(string State);
public sealed record EquipmentDto(string Name, string? Type, string? Manufacturer, string? Model, string? CatalogNumber,
    string? SerialNumber, string? Firmware, string? IpAddress, string? SubnetMask, string? Gateway, int? Vlan,
    string? RequiredSoftware, string? RequiredSoftwareVersion, string? Notes);
