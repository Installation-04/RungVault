using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record CommentDto(string? Text);
public sealed record HandoverDto(Guid ToUserId, string? Note, List<Guid>? VersionIds, List<Guid>? AttachmentIds);

/// <summary>Review comments, handovers, notifications and version comparison.</summary>
public static class CollabEndpoints
{
    public static void MapCollabEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- Review comments ----------
        api.MapGet("/versions/{id:guid}/comments", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfVersion(id), true) is { } deny) return deny;
            var rows = await db.ReviewComments.Where(c => c.VersionId == id).OrderBy(c => c.Id).ToListAsync();
            var names = await db.Users.Where(u => rows.Select(r => r.AuthorId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return Results.Ok(rows.Select(c => new { c.Id, c.Text, c.CreatedAt, c.AuthorId, AuthorName = names.GetValueOrDefault(c.AuthorId) }));
        });
        api.MapPost("/versions/{id:guid}/comments", async (Guid id, CommentDto d, Authz z, RungVaultDb db, AuditService audit, NotificationService notes) =>
        {
            var cid = await z.ClientOfVersion(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Text) || d.Text.Length > 4000) return Results.BadRequest(new { code = "text_required" });
            var user = (await z.UserAsync())!;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            var c = new ReviewComment { VersionId = id, AuthorId = user.Id, Text = d.Text.Trim() };
            db.ReviewComments.Add(c);
            await db.SaveChangesAsync();
            await audit.LogAsync(user, "version.comment", "item", v.ItemId, cid, $"v{v.Number}");
            if (v.AuthorId != user.Id)
            {
                var item = await db.Items.Where(i => i.Id == v.ItemId).Select(i => i.Name).SingleAsync();
                await notes.NotifyAsync(v.AuthorId, "review.comment", new() { ["by"] = user.DisplayName, ["item"] = item, ["version"] = v.Number.ToString() }, "item", v.ItemId);
            }
            return Results.Created($"/api/versions/{id}/comments", new { c.Id, c.Text, c.CreatedAt });
        });

        // ---------- Handovers ----------
        api.MapPost("/equipment/{id:guid}/handovers", async (Guid id, HandoverDto d, Authz z, RungVaultDb db, AuthService auth, AuditService audit, NotificationService notes) =>
        {
            var cid = await z.ClientOfEquipment(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Note)) return Results.BadRequest(new { code = "note_required" });
            var user = (await z.UserAsync())!;
            var to = await db.Users.SingleOrDefaultAsync(u => u.Id == d.ToUserId && u.IsActive);
            if (to is null || to.Id == user.Id) return Results.BadRequest(new { code = "bad_recipient" });
            var allowed = await auth.AllowedClientsAsync(to);
            if (allowed is not null && !allowed.Contains(cid!.Value)) return Results.BadRequest(new { code = "recipient_has_no_access" });
            var siteOfDevice = await (from e in db.Equipment join p in db.Panels on e.PanelId equals p.Id where e.Id == id select p.SiteId).SingleAsync();
            if (!(await auth.SiteScopeAsync(to)).Sees(cid!.Value, siteOfDevice)) return Results.BadRequest(new { code = "recipient_has_no_access" });
            var versionIds = (d.VersionIds ?? []).Distinct().ToList();
            var attachmentIds = (d.AttachmentIds ?? []).Distinct().ToList();
            var okVersions = await (from v in db.Versions join i in db.Items on v.ItemId equals i.Id where i.EquipmentId == id && versionIds.Contains(v.Id) select v.Id).CountAsync();
            var okAttachments = await db.Attachments.CountAsync(a => a.EquipmentId == id && attachmentIds.Contains(a.Id));
            if (okVersions != versionIds.Count || okAttachments != attachmentIds.Count) return Results.BadRequest(new { code = "not_on_this_device" });
            var h = new Handover { EquipmentId = id, FromUserId = user.Id, ToUserId = to.Id, Note = d.Note.Trim() };
            db.Handovers.Add(h);
            foreach (var v in versionIds) db.HandoverVersions.Add(new HandoverVersion { HandoverId = h.Id, VersionId = v });
            foreach (var a in attachmentIds) db.HandoverAttachments.Add(new HandoverAttachment { HandoverId = h.Id, AttachmentId = a });
            await db.SaveChangesAsync();
            var name = await db.Equipment.Where(e => e.Id == id).Select(e => e.Name).SingleAsync();
            await audit.LogAsync(user, "handover.create", "equipment", id, cid, $"to {to.Username}");
            await notes.NotifyAsync(to.Id, "handover.received", new() { ["by"] = user.DisplayName, ["item"] = name }, "handover", h.Id);
            return Results.Created($"/api/handovers/{h.Id}", new { h.Id });
        });
        // Who can receive a handover on this device: active people who may see its customer.
        api.MapGet("/equipment/{id:guid}/recipients", async (Guid id, Authz z, RungVaultDb db) =>
        {
            var cid = await z.ClientOfEquipment(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            var me = (await z.UserAsync())!;
            var siteOfDevice = await (from e in db.Equipment join p in db.Panels on e.PanelId equals p.Id where e.Id == id select p.SiteId).SingleAsync();
            var access = await SiteScope.UsersWhoSeeAsync(db, cid!.Value, siteOfDevice);
            var users = await db.Users.Where(u => u.IsActive && u.Id != me.Id && (u.Role == Role.Admin || access.Contains(u.Id))).OrderBy(u => u.DisplayName).ToListAsync();
            return Results.Ok(users.Select(u => new { u.Id, u.DisplayName, Role = u.Role.ToString() }));
        });
        api.MapGet("/handovers", async (string? box, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var sent = string.Equals(box, "sent", StringComparison.OrdinalIgnoreCase);
            var rows = await db.Handovers.Where(h => sent ? h.FromUserId == u.Id : h.ToUserId == u.Id).OrderByDescending(h => h.Id).Take(200).ToListAsync();
            // Access can change after a handover was made: hide what the reader may no longer see.
            var visible = new List<Handover>();
            foreach (var h in rows)
                if (z.Reach is null || (await z.ClientOfEquipment(h.EquipmentId)) is { } c && z.Reach.Contains(c)) visible.Add(h);
            var ids = visible.Select(h => h.Id).ToList();
            var vers = await db.HandoverVersions.Where(x => ids.Contains(x.HandoverId)).ToListAsync();
            var atts = await db.HandoverAttachments.Where(x => ids.Contains(x.HandoverId)).ToListAsync();
            var userIds = visible.SelectMany(h => new[] { h.FromUserId, h.ToUserId }).Distinct().ToList();
            var names = await db.Users.Where(x => userIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName);
            var eq = await db.Equipment.Where(e => visible.Select(h => h.EquipmentId).Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name);
            return Results.Ok(visible.Select(h => new
            {
                h.Id,
                h.EquipmentId,
                EquipmentName = eq.GetValueOrDefault(h.EquipmentId),
                h.Note,
                h.CreatedAt,
                h.AcknowledgedAt,
                From = names.GetValueOrDefault(h.FromUserId),
                To = names.GetValueOrDefault(h.ToUserId),
                VersionIds = vers.Where(x => x.HandoverId == h.Id).Select(x => x.VersionId),
                AttachmentIds = atts.Where(x => x.HandoverId == h.Id).Select(x => x.AttachmentId),
            }));
        });
        api.MapPost("/handovers/{id:guid}/acknowledge", async (Guid id, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var h = await db.Handovers.SingleOrDefaultAsync(x => x.Id == id && x.ToUserId == u.Id);
            if (h is null) return Results.NotFound();
            h.AcknowledgedAt ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await audit.LogAsync(u, "handover.acknowledge", "equipment", h.EquipmentId, await z.ClientOfEquipment(h.EquipmentId));
            return Results.NoContent();
        });

        // ---------- Notifications (own only) ----------
        api.MapGet("/notifications", async (bool? unread, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var q = db.Notifications.Where(n => n.UserId == u.Id);
            if (unread == true) q = q.Where(n => n.ReadAt == null);
            var rows = await q.OrderByDescending(n => n.Id).Take(100).ToListAsync();
            return Results.Ok(rows.Select(n => new
            {
                n.Id,
                n.Kind,
                n.EntityType,
                n.EntityId,
                n.CreatedAt,
                n.ReadAt,
                Data = n.DataJson is null ? null : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(n.DataJson),
            }));
        });
        api.MapPost("/notifications/{id:guid}/read", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var n = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.UserId == u.Id);
            if (n is null) return Results.NotFound();
            n.ReadAt ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
        api.MapPost("/notifications/read-all", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            await db.Notifications.Where(n => n.UserId == u.Id && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, DateTimeOffset.UtcNow));
            return Results.NoContent();
        });

        // ---------- Text comparison of two versions of the same item ----------
        api.MapGet("/versions/{a:guid}/compare/{b:guid}", async (Guid a, Guid b, Authz z, RungVaultDb db, IBlobStore blobs, AuditService audit, CancellationToken ct) =>
        {
            var cid = await z.ClientOfVersion(a);
            if (await z.CheckAsync(Need.Read, cid, true) is { } deny) return deny;
            var va = await db.Versions.SingleAsync(v => v.Id == a, ct);
            var vb = await db.Versions.SingleOrDefaultAsync(v => v.Id == b && v.ItemId == va.ItemId, ct);
            if (vb is null) return Results.NotFound();
            // Project folders (ZIP): list the files that differ; each text file inside can then be compared on its own.
            var ma = ZipSafety.FromJson(va.ManifestJson); var mb = ZipSafety.FromJson(vb.ManifestJson);
            if (ma is not null && mb is not null)
            {
                var files = ArchiveDiff.Compare(ma, mb);
                await audit.LogAsync(await z.UserAsync(), "version.compare", "item", va.ItemId, cid, $"v{va.Number} vs v{vb.Number} (project)", ct: ct);
                return Results.Ok(new
                {
                    Kind = "archive",
                    A = new { va.Id, va.Number, va.OriginalName, va.Comment },
                    B = new { vb.Id, vb.Number, vb.OriginalName, vb.Comment },
                    Identical = files.Count == 0,
                    Added = files.Count(f => f.Status == "added"),
                    Removed = files.Count(f => f.Status == "removed"),
                    Changed = files.Count(f => f.Status == "changed"),
                    Unchanged = ma.Entries.Count(e => files.All(f => f.Path != e.Path)),
                    Files = files,
                });
            }
            try
            {
                string[] la, lb;
                await using (var sa = await blobs.OpenReadAsync(va.Sha256, ct)) la = TextDiff.ReadLines(sa);
                await using (var sb = await blobs.OpenReadAsync(vb.Sha256, ct)) lb = TextDiff.ReadLines(sb);
                var diff = TextDiff.Compare(la, lb);
                await audit.LogAsync(await z.UserAsync(), "version.compare", "item", va.ItemId, cid, $"v{va.Number} vs v{vb.Number}", ct: ct);
                return Results.Ok(new
                {
                    Kind = "text",
                    A = new { va.Id, va.Number, va.OriginalName, va.Comment },
                    B = new { vb.Id, vb.Number, vb.OriginalName, vb.Comment },
                    diff.Added,
                    diff.Removed,
                    diff.Unchanged,
                    diff.Identical,
                    diff.Hunks,
                });
            }
            catch (NotTextException) { return Results.Json(new { code = "not_text", message = "Only text files can be compared." }, statusCode: StatusCodes.Status422UnprocessableEntity); }
            catch (TooLargeException e) { return Results.Json(new { code = "too_large", message = e.Message }, statusCode: StatusCodes.Status413PayloadTooLarge); }
        });

        // One text file inside two project-folder versions.
        api.MapGet("/versions/{a:guid}/compare/{b:guid}/file", async (Guid a, Guid b, string path, Authz z, RungVaultDb db, IBlobStore blobs, CancellationToken ct) =>
        {
            var cid = await z.ClientOfVersion(a);
            if (await z.CheckAsync(Need.Read, cid, true) is { } deny) return deny;
            var va = await db.Versions.SingleAsync(v => v.Id == a, ct);
            var vb = await db.Versions.SingleOrDefaultAsync(v => v.Id == b && v.ItemId == va.ItemId, ct);
            if (vb is null || va.ManifestJson is null || vb.ManifestJson is null) return Results.NotFound();
            try
            {
                string[] la, lb;
                await using (var sa = await blobs.OpenReadAsync(va.Sha256, ct)) la = ArchiveDiff.ReadEntryLines(sa, path);
                await using (var sb = await blobs.OpenReadAsync(vb.Sha256, ct)) lb = ArchiveDiff.ReadEntryLines(sb, path);
                var diff = TextDiff.Compare(la, lb);
                return Results.Ok(new { Kind = "text", A = new { va.Id, va.Number }, B = new { vb.Id, vb.Number }, diff.Added, diff.Removed, diff.Unchanged, diff.Identical, diff.Hunks });
            }
            catch (NotTextException) { return Results.Json(new { code = "not_text", message = "Only text files can be compared." }, statusCode: StatusCodes.Status422UnprocessableEntity); }
            catch (TooLargeException e) { return Results.Json(new { code = "too_large", message = e.Message }, statusCode: StatusCodes.Status413PayloadTooLarge); }
        });
    }
}
