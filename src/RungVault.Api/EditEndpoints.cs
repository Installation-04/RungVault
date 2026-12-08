using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record SiteEditDto(string? Name, string? Address, string? Reason = null);

/// <summary>Renaming, editing a device sheet and (soft) deleting. Nothing is ever physically removed.</summary>
public static class EditEndpoints
{
    public static void MapEditEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        async Task<IResult> Delete<T>(Guid id, string? reasonText, Func<Guid, Task<Guid?>> clientOf, string type, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) where T : class, ISoftDeletable
        {
            var cid = await clientOf(id);
            if (await z.CheckAsync(Need.Approve, cid, true) is { } deny) return deny;
            var reason = Reasons.Clean(reasonText);
            if (Reasons.Missing(ro, reason) is { } noReason) return noReason;
            var row = await db.Set<T>().SingleOrDefaultAsync(x => EF.Property<Guid>(x, "Id") == id);
            if (row is null) return Results.NotFound();
            if (row is VersionedItem { LockedByUserId: not null })
                return Results.Json(new { code = "locked", message = "The item is checked out." }, statusCode: StatusCodes.Status409Conflict);
            row.DeletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            var user = (await z.UserAsync())!;
            await audit.LogAsync(user, $"{type}.delete", type, id, cid, Reasons.With(null, reason));
            if (reason is not null)
            {
                var affected = type switch
                {
                    "item" => [await db.Items.IgnoreQueryFilters().Where(i => i.Id == id).Select(i => i.CurrentVersionId).SingleOrDefaultAsync()],
                    "equipment" => await db.Items.IgnoreQueryFilters().Where(i => i.EquipmentId == id && i.CurrentVersionId != null).Select(i => i.CurrentVersionId).ToListAsync(),
                    _ => new List<Guid?>(),
                };
                await Reasons.NoteAsync(db, affected, user, $"The {type} was deleted (soft delete). Reason: {reason}");
            }
            return Results.NoContent();
        }

        async Task<(IResult? Deny, Guid? Cid)> Gate(Func<Guid, Task<Guid?>> clientOf, Guid id, Authz z, string? name, ReasonOptions ro, string? reason)
        {
            var cid = await clientOf(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return (deny, null);
            if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return (Results.BadRequest(new { code = "name_required" }), null);
            if (Reasons.Missing(ro, Reasons.Clean(reason)) is { } noReason) return (noReason, null);
            return (null, cid);
        }

        api.MapPut("/clients/{id:guid}", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(z.ClientOfClient, id, z, d.Name, ro, d.Reason); if (deny is not null) return deny;
            var c = await db.Clients.SingleAsync(x => x.Id == id); var old = c.Name; c.Name = d.Name.Trim();
            await db.SaveChangesAsync(); await audit.LogAsync(await z.UserAsync(), "client.edit", "client", id, cid, Reasons.With($"{old} -> {c.Name}", Reasons.Clean(d.Reason)));
            return Results.Ok(c);
        });
        api.MapPut("/sites/{id:guid}", async (Guid id, SiteEditDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(z.ClientOfSite, id, z, d.Name, ro, d.Reason); if (deny is not null) return deny;
            var s = await db.Sites.SingleAsync(x => x.Id == id); var old = s.Name; s.Name = d.Name!.Trim(); if (d.Address is not null) s.Address = string.IsNullOrWhiteSpace(d.Address) ? null : d.Address.Trim(); // null = unchanged
            await db.SaveChangesAsync(); await audit.LogAsync(await z.UserAsync(), "site.edit", "site", id, cid, Reasons.With($"{old} -> {s.Name}", Reasons.Clean(d.Reason)));
            return Results.Ok(s);
        });
        api.MapPut("/zones/{id:guid}", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(async zid => (await db.Zones.Where(x => x.Id == zid).Select(x => (Guid?)x.SiteId).FirstOrDefaultAsync()) is { } sid ? await z.ClientOfSite(sid) : null, id, z, d.Name, ro, d.Reason);
            if (deny is not null) return deny;
            var zn = await db.Zones.SingleAsync(x => x.Id == id); var old = zn.Name; zn.Name = d.Name.Trim();
            await db.SaveChangesAsync(); await audit.LogAsync(await z.UserAsync(), "zone.edit", "zone", id, cid, Reasons.With($"{old} -> {zn.Name}", Reasons.Clean(d.Reason)));
            return Results.Ok(zn);
        });
        api.MapPut("/panels/{id:guid}", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(z.ClientOfPanel, id, z, d.Name, ro, d.Reason); if (deny is not null) return deny;
            var p = await db.Panels.SingleAsync(x => x.Id == id); var old = p.Name; p.Name = d.Name.Trim();
            await db.SaveChangesAsync(); await audit.LogAsync(await z.UserAsync(), "panel.edit", "panel", id, cid, Reasons.With($"{old} -> {p.Name}", Reasons.Clean(d.Reason)));
            return Results.Ok(p);
        });
        api.MapPut("/equipment/{id:guid}", async (Guid id, EquipmentDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(z.ClientOfEquipment, id, z, d.Name, ro, d.Reason); if (deny is not null) return deny;
            var e = await db.Equipment.SingleAsync(x => x.Id == id);
            var changed = new List<string>();
            void Set<T>(string field, T oldV, T newV, Action<T> apply) { if (!EqualityComparer<T>.Default.Equals(oldV, newV)) { changed.Add(field); apply(newV); } }
            string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            Set("name", e.Name, d.Name.Trim(), v => e.Name = v);
            Set("type", e.Type, string.IsNullOrWhiteSpace(d.Type) ? "other" : d.Type, v => e.Type = v);
            Set("manufacturer", e.Manufacturer, N(d.Manufacturer), v => e.Manufacturer = v);
            Set("model", e.Model, N(d.Model), v => e.Model = v);
            Set("catalogNumber", e.CatalogNumber, N(d.CatalogNumber), v => e.CatalogNumber = v);
            Set("serialNumber", e.SerialNumber, N(d.SerialNumber), v => e.SerialNumber = v);
            Set("firmware", e.Firmware, N(d.Firmware), v => e.Firmware = v);
            Set("ipAddress", e.IpAddress, N(d.IpAddress), v => e.IpAddress = v);
            Set("subnetMask", e.SubnetMask, N(d.SubnetMask), v => e.SubnetMask = v);
            Set("gateway", e.Gateway, N(d.Gateway), v => e.Gateway = v);
            Set("vlan", e.Vlan, d.Vlan, v => e.Vlan = v);
            Set("requiredSoftware", e.RequiredSoftware, N(d.RequiredSoftware), v => e.RequiredSoftware = v);
            Set("requiredSoftwareVersion", e.RequiredSoftwareVersion, N(d.RequiredSoftwareVersion), v => e.RequiredSoftwareVersion = v);
            Set("notes", e.Notes, N(d.Notes), v => e.Notes = v);
            if (changed.Count > 0)
            {
                await db.SaveChangesAsync();
                var reason = Reasons.Clean(d.Reason);
                var user = (await z.UserAsync())!;
                await audit.LogAsync(user, "equipment.edit", "equipment", id, cid, Reasons.With(string.Join(", ", changed), reason)); // field names only: values may be sensitive
                if (reason is not null)
                    await Reasons.NoteAsync(db, await Reasons.CurrentVersionsOfEquipment(db, id), user, $"The device sheet was edited ({string.Join(", ", changed)}). Reason: {reason}");
            }
            return Results.Ok(e);
        });
        api.MapPut("/items/{id:guid}", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var (deny, cid) = await Gate(z.ClientOfItem, id, z, d.Name, ro, d.Reason); if (deny is not null) return deny;
            var i = await db.Items.SingleAsync(x => x.Id == id); var old = i.Name; i.Name = d.Name.Trim();
            await db.SaveChangesAsync();
            var reason = Reasons.Clean(d.Reason);
            var user = (await z.UserAsync())!;
            await audit.LogAsync(user, "item.edit", "item", id, cid, Reasons.With($"{old} -> {i.Name}", reason));
            if (reason is not null) await Reasons.NoteAsync(db, [i.CurrentVersionId], user, $"The item was renamed: {old} -> {i.Name}. Reason: {reason}");
            return Results.Ok(new { i.Id, i.Name });
        });

        api.MapDelete("/clients/{id:guid}", (Guid id, string? reason, Authz z, RungVaultDb db, AuditService a, ReasonOptions ro) => Delete<Client>(id, reason, z.ClientOfClient, "client", z, db, a, ro));
        api.MapDelete("/sites/{id:guid}", (Guid id, string? reason, Authz z, RungVaultDb db, AuditService a, ReasonOptions ro) => Delete<Site>(id, reason, z.ClientOfSite, "site", z, db, a, ro));
        api.MapDelete("/panels/{id:guid}", (Guid id, string? reason, Authz z, RungVaultDb db, AuditService a, ReasonOptions ro) => Delete<Panel>(id, reason, z.ClientOfPanel, "panel", z, db, a, ro));
        api.MapDelete("/equipment/{id:guid}", (Guid id, string? reason, Authz z, RungVaultDb db, AuditService a, ReasonOptions ro) => Delete<Equipment>(id, reason, z.ClientOfEquipment, "equipment", z, db, a, ro));
        api.MapDelete("/items/{id:guid}", (Guid id, string? reason, Authz z, RungVaultDb db, AuditService a, ReasonOptions ro) => Delete<VersionedItem>(id, reason, z.ClientOfItem, "item", z, db, a, ro));
    }
}
