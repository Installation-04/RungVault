using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record RegisterDeviceDto(string? Username, string? Password, string? DeviceName, string? Totp = null);
public sealed record PushOp(string Type, JsonElement Data, Dictionary<string, string>? Base = null);
public sealed record PushRequest(List<PushOp> Ops);
public sealed record PushResult(Guid Id, string Type, string Status, Guid? ConflictId = null);
public sealed record ExistsRequest(List<string>? Shas);
public sealed record PreviewRequest(List<string>? ClientNames, List<string>? Shas);
public sealed record ResolveDto(Guid VersionId);
public sealed record SessionDto(long Size);

/// <summary>Synchronization API, version 1. Every call needs a device token and the X-RungVault-Sync header.</summary>
public static partial class SyncEndpoints
{
    public const string ProtocolHeader = "X-RungVault-Sync";

    [GeneratedRegex("^[0-9a-f]{64}$")] private static partial Regex Sha();

    public static void MapSyncEndpoints(this WebApplication app)
    {
        var sync = app.MapGroup("/api/sync/v1");
        sync.AddEndpointFilter(async (ctx, next) =>
        {
            if (ctx.HttpContext.Request.Path.Value!.EndsWith("/info", StringComparison.Ordinal)) return await next(ctx);
            if (ctx.HttpContext.Request.Headers[ProtocolHeader] != SyncModel.Protocol.ToString())
                return Results.Json(new
                {
                    code = "sync_incompatible",
                    serverProtocol = SyncModel.Protocol,
                    message = $"This server speaks synchronization protocol {SyncModel.Protocol}. Update the older side."
                }, statusCode: StatusCodes.Status426UpgradeRequired);
            return await next(ctx);
        });
        // Registering a device and every device call needs the "connected" module of the server's license.
        var licensed = sync.MapGroup("").RequireModule(RungVault.Domain.Licensing.LicenseModules.Connected);
        sync.MapGet("/info", () => Results.Ok(new { protocol = SyncModel.Protocol, minProtocol = SyncModel.Protocol }));
        licensed.MapPost("/devices", async (RegisterDeviceDto d, AuthService auth, RungVaultDb db, AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(d.DeviceName)) return Results.BadRequest(new { code = "name_required" });
            var (res, u) = await auth.LoginAsync(d.Username ?? "", d.Password ?? "", d.Totp);
            if (res == LoginResult.LockedOut) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            if (res == LoginResult.TotpRequired) return Results.Json(new { code = "totp_required" }, statusCode: StatusCodes.Status401Unauthorized);
            if (res != LoginResult.Ok) return Results.Unauthorized();
            var secret = DeviceAuthHandler.NewSecret();
            var dev = new Device { UserId = u!.Id, Name = d.DeviceName.Trim(), TokenHash = DeviceAuthHandler.HashToken(secret) };
            db.Devices.Add(dev);
            await db.SaveChangesAsync();
            await audit.LogAsync(u, "device.register", "device", dev.Id, details: dev.Name);
            return Results.Ok(new { deviceId = dev.Id, token = $"{dev.Id}.{secret}", userId = u.Id, role = u.Role.ToString() });
        });

        var dev = licensed.MapGroup("").RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = DeviceAuthHandler.SchemeName });

        // ---- Pull: changes since a cursor, limited to the customers this user may see ----
        dev.MapGet("/changes", async (long? since, int? limit, string? clients, Authz z, RungVaultDb db, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var take = Math.Clamp(limit ?? 500, 1, 2000);
            var wanted = (clients ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToHashSet();
            var page = await db.ChangeLog.Where(c => c.Seq > (since ?? 0)).OrderBy(c => c.Seq).Take(take + 1).ToListAsync(ct);
            var hasMore = page.Count > take;
            page = page.Take(take).ToList();
            var outList = new List<object>();
            foreach (var g in page.GroupBy(c => c.EntityType))
            {
                var ids = g.Select(c => c.EntityId).Distinct().ToList();
                var rows = await SyncModel.LoadAsync(db, g.Key, ids, ct);
                var owners = await SyncModel.ClientsOfAsync(db, g.Key, ids, ct);
                foreach (var c in g)
                {
                    if (!rows.TryGetValue(c.EntityId, out var row) || !owners.TryGetValue(c.EntityId, out var owner)) continue;
                    if (z.Allowed is not null && !z.Allowed.Contains(owner)) continue;
                    if (wanted.Count > 0 && !wanted.Contains(owner)) continue;
                    outList.Add(new { seq = c.Seq, type = c.EntityType, id = c.EntityId, data = row });
                }
            }
            // Ordered by sequence so a parent always precedes its children.
            var ordered = outList.OrderBy(o => (long)o.GetType().GetProperty("seq")!.GetValue(o)!)
                .GroupBy(o => (o.GetType().GetProperty("type")!.GetValue(o), o.GetType().GetProperty("id")!.GetValue(o))).Select(g => g.Last()).ToList();
            return Results.Json(new { next = page.Count > 0 ? page[^1].Seq : since ?? 0, hasMore, changes = ordered }, SyncModel.Json);
        });

        // ---- Push: creations and new versions; metadata edits are not synchronized in protocol 1 ----
        dev.MapPost("/push", async (PushRequest req, Authz z, RungVaultDb db, IBlobStore blobs, AuditService audit, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var user = (await z.UserAsync())!;
            var results = new List<PushResult>();
            foreach (var op in req.Ops.Take(500))
                results.Add(await ApplyAsync(op, user, z, db, blobs, ct));
            var made = results.Count(r => r.Status is "created" or "updated");
            var conflicts = results.Count(r => r.Status == "conflict");
            if (made + conflicts > 0) await audit.LogAsync(user, "sync.push", details: $"{made} created, {conflicts} conflicts", ct: ct);
            return Results.Ok(results);
        });

        // ---- Aperçu avant de passer en mode connecté: what already exists on the server ----
        dev.MapPost("/preview", async (PreviewRequest req, Authz z, RungVaultDb db, IBlobStore blobs, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var names = (req.ClientNames ?? []).Select(n => n.Trim().ToLowerInvariant()).ToList();
            var allowed = z.Allowed;
            var found = (await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).ToListAsync(ct))
                .Where(c => names.Contains(c.Name.Trim().ToLowerInvariant())).Select(c => new { c.Id, c.Name }).ToList();
            var have = new List<string>();
            foreach (var s in (req.Shas ?? []).Where(s => Sha().IsMatch(s)).Take(5000)) if (await blobs.ExistsAsync(s, ct)) have.Add(s);
            return Results.Ok(new { clients = found, haveBlobs = have });
        });

        // ---- Blobs ----
        dev.MapPost("/blobs/exists", async (ExistsRequest req, Authz z, IBlobStore blobs, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var missing = new List<string>();
            foreach (var s in (req.Shas ?? []).Where(s => Sha().IsMatch(s)).Take(5000)) if (!await blobs.ExistsAsync(s, ct)) missing.Add(s);
            return Results.Ok(new { missing });
        });
        dev.MapPut("/blobs/{sha}", async (string sha, HttpRequest req, Authz z, IBlobStore blobs, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            if (!Sha().IsMatch(sha)) return Results.BadRequest(new { code = "bad_hash" });
            var existed = await blobs.ExistsAsync(sha, ct);
            var actual = await blobs.PutAsync(req.Body, ct);
            if (actual != sha)
            {
                if (!await blobs.ExistsAsync(sha, ct) || !existed) { /* the bytes landed under their real hash */ }
                return Results.Json(new { code = "hash_mismatch" }, statusCode: StatusCodes.Status422UnprocessableEntity);
            }
            return Results.NoContent();
        }).DisableAntiforgery();
        dev.MapGet("/blobs/{sha}", async (string sha, Authz z, RungVaultDb db, IBlobStore blobs, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            if (!Sha().IsMatch(sha) || !await blobs.ExistsAsync(sha, ct)) return Results.NotFound();
            if (z.Allowed is not null)
            {
                var vs = await db.Versions.IgnoreQueryFilters().Where(v => v.Sha256 == sha).Select(v => v.Id).Take(50).ToListAsync(ct);
                var asx = await db.Attachments.IgnoreQueryFilters().Where(a => a.Sha256 == sha).Select(a => a.Id).Take(50).ToListAsync(ct);
                var owners = (await SyncModel.ClientsOfAsync(db, "Version", vs, ct)).Values.Concat((await SyncModel.ClientsOfAsync(db, "Attachment", asx, ct)).Values);
                if (!owners.Any(z.Allowed.Contains)) return Results.NotFound();
            }
            return Results.File(await blobs.OpenReadAsync(sha, ct), "application/octet-stream", enableRangeProcessing: true);
        });

        // ---- Resumable blob upload: a session per file, chunks at explicit offsets, verified when complete ----
        dev.MapPost("/blobs/{sha}/session", async (string sha, SessionDto d, Authz z, RungVaultDb db, UploadService uploads, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            if (!Sha().IsMatch(sha) || d.Size < 0) return Results.BadRequest(new { code = "bad_request" });
            var user = (await z.UserAsync())!;
            var now = DateTimeOffset.UtcNow;
            var open = (await db.UploadSessions.Where(x => x.UserId == user.Id && x.FileName == sha && x.TotalSize == d.Size).ToListAsync(ct))
                .FirstOrDefault(x => x.ExpiresAt > now);
            open ??= await uploads.CreateAsync(user.Id, sha, d.Size, ct);
            return Results.Ok(new { id = open.Id, received = open.ReceivedBytes });
        });
        dev.MapPatch("/blobs/uploads/{id:guid}", async (Guid id, long offset, HttpRequest req, Authz z, UploadService uploads, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var user = (await z.UserAsync())!;
            if (await uploads.GetAsync(id, user.Id, ct) is not { } s) return Results.NotFound();
            try { return Results.Ok(new { received = await uploads.AppendAsync(s, offset, req.Body, ct) }); }
            catch (UploadOffsetException e) { return Results.Json(new { code = "offset_mismatch", received = e.Received }, statusCode: StatusCodes.Status409Conflict); }
            catch (ArgumentException) { return Results.BadRequest(new { code = "too_much_data" }); }
        }).DisableAntiforgery();
        dev.MapPost("/blobs/uploads/{id:guid}/complete", async (Guid id, Authz z, UploadService uploads, IBlobStore blobs, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var user = (await z.UserAsync())!;
            if (await uploads.GetAsync(id, user.Id, ct) is not { } s) return Results.NotFound();
            if (s.ReceivedBytes != s.TotalSize) return Results.Json(new { code = "incomplete", received = s.ReceivedBytes }, statusCode: StatusCodes.Status409Conflict);
            string actual;
            await using (var f = uploads.OpenComplete(s)) actual = await blobs.PutAsync(f, ct);
            await uploads.DiscardAsync(s, ct);
            return actual == s.FileName ? Results.NoContent() : Results.Json(new { code = "hash_mismatch" }, statusCode: StatusCodes.Status422UnprocessableEntity);
        });

        // ---- Devices and conflicts, for people signed in to the web UI ----
        var api = app.MapGroup("/api");
        api.MapGet("/devices", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var q = db.Devices.AsQueryable();
            if (u.Role != Role.Admin) q = q.Where(d => d.UserId == u.Id);
            return Results.Ok((await q.ToListAsync()).OrderBy(d => d.CreatedAt).Select(d => new { d.Id, d.UserId, d.Name, d.CreatedAt, d.LastSeenAt, d.RevokedAt }));
        });
        api.MapDelete("/devices/{id:guid}", async (Guid id, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var u = (await z.UserAsync())!;
            var d = await db.Devices.SingleOrDefaultAsync(x => x.Id == id);
            if (d is null || (u.Role != Role.Admin && d.UserId != u.Id)) return Results.NotFound();
            d.RevokedAt ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await audit.LogAsync(u, "device.revoke", "device", id, details: d.Name);
            return Results.NoContent();
        });
        MetadataMerge.Map(api);
        api.MapGet("/conflicts", async (Authz z, RungVaultDb db, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var open = await db.Conflicts.Where(c => c.ResolvedAt == null).ToListAsync(ct);
            var owners = await SyncModel.ClientsOfAsync(db, "Item", open.Select(c => c.ItemId).Distinct().ToList(), ct);
            var vids = open.SelectMany(c => new[] { c.ServerVersionId, c.IncomingVersionId }).Distinct().ToList();
            var versions = await db.Versions.IgnoreQueryFilters().Where(v => vids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
            var items = await db.Items.IgnoreQueryFilters().Where(i => open.Select(c => c.ItemId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            object V(Guid id) => versions.TryGetValue(id, out var v) ? new { v.Id, v.Number, v.Comment, v.OriginalName, v.AuthorId, v.CreatedAt, v.SizeBytes, v.Sha256 } : new { Id = id, Number = 0, Comment = "", OriginalName = "", AuthorId = Guid.Empty, CreatedAt = default(DateTimeOffset), SizeBytes = 0L, Sha256 = "" };
            return Results.Ok(open.Where(c => owners.TryGetValue(c.ItemId, out var o) && (z.Allowed is null || z.Allowed.Contains(o)))
                .Select(c => new { c.Id, c.ItemId, ItemName = items.GetValueOrDefault(c.ItemId)?.Name, c.DetectedAt, Server = V(c.ServerVersionId), Incoming = V(c.IncomingVersionId), Current = items.GetValueOrDefault(c.ItemId)?.CurrentVersionId }));
        });
        api.MapPost("/conflicts/{id:guid}/resolve", async (Guid id, ResolveDto d, Authz z, RungVaultDb db, AuditService audit, CancellationToken ct) =>
        {
            var c = await db.Conflicts.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Results.NotFound();
            var cid = await z.ClientOfItem(c.ItemId);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (c.ResolvedAt is not null) return Results.Conflict(new { code = "already_resolved" });
            var v = await db.Versions.SingleOrDefaultAsync(x => x.Id == d.VersionId && x.ItemId == c.ItemId, ct);
            if (v is null || (v.Id != c.ServerVersionId && v.Id != c.IncomingVersionId)) return Results.BadRequest(new { code = "not_a_candidate" });
            var item = await db.Items.SingleAsync(i => i.Id == c.ItemId, ct);
            item.CurrentVersionId = v.Id;
            var user = (await z.UserAsync())!;
            c.ResolvedAt = DateTimeOffset.UtcNow; c.ResolvedVersionId = v.Id; c.ResolvedByUserId = user.Id;
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(user, "sync.conflict.resolve", "item", item.Id, cid, $"current = v{v.Number}", ct: ct);
            return Results.NoContent();
        });
    }

    internal static async Task<PushResult> ApplyAsync(PushOp op, AppUser user, Authz z, RungVaultDb db, IBlobStore blobs, CancellationToken ct)
    {
        object? entity;
        try { entity = JsonSerializer.Deserialize(op.Data, SyncModel.TypeOf(op.Type), SyncModel.Json); }
        catch (Exception e) when (e is JsonException or ArgumentException) { return new PushResult(Guid.Empty, op.Type, "invalid"); }
        if (entity is null) return new PushResult(Guid.Empty, op.Type, "invalid");
        var id = (Guid)entity.GetType().GetProperty("Id")!.GetValue(entity)!;
        PushResult R(string s, Guid? conflict = null) => new(id, op.Type, s, conflict);

        // Exists already: a replay is a no-op; an edit that carries its starting point is merged field by field.
        if ((await SyncModel.LoadAsync(db, op.Type, [id], ct)).TryGetValue(id, out var existing))
            return op.Base is null || !SyncModel.Fields.ContainsKey(op.Type) ? R("exists") : await MetadataMerge.PushAsync(op.Type, id, existing, entity, op.Base, user, z, db, ct);

        async Task<string?> Gate(Guid? clientId) => await z.CheckAsync(Need.Write, clientId, true) is null ? null : "denied";
        string? bad;
        switch (entity)
        {
            case Client c:
                if (await z.CheckAsync(Need.Write) is not null) return R("denied");
                if (string.IsNullOrWhiteSpace(c.Name)) return R("invalid");
                c.LocalOnly = false;
                db.Clients.Add(c);
                if (user.Role != Role.Admin) db.UserAccess.Add(new UserClientAccess { UserId = user.Id, ClientId = c.Id });
                break;
            case Site s:
                if (await z.ClientOfClient(s.ClientId) is not { } sc) return R("parent_missing");
                if ((bad = await Gate(sc)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(s.Name)) return R("invalid");
                db.Sites.Add(s); break;
            case Zone zn:
                if (await z.ClientOfSite(zn.SiteId) is not { } zc) return R("parent_missing");
                if ((bad = await Gate(zc)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(zn.Name)) return R("invalid");
                db.Zones.Add(zn); break;
            case Panel p:
                if (await z.ClientOfSite(p.SiteId) is not { } pc) return R("parent_missing");
                if ((bad = await Gate(pc)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(p.Name)) return R("invalid");
                db.Panels.Add(p); break;
            case Equipment e:
                if (await z.ClientOfPanel(e.PanelId) is not { } ec) return R("parent_missing");
                if ((bad = await Gate(ec)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(e.Name)) return R("invalid");
                db.Equipment.Add(e); break;
            case VersionedItem i:
                if (await z.ClientOfEquipment(i.EquipmentId) is not { } ic) return R("parent_missing");
                if ((bad = await Gate(ic)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(i.Name)) return R("invalid");
                // Current version, locks and local-only flag are decided by the server.
                i.CurrentVersionId = null; i.LockedByUserId = null; i.LockedAt = null; i.LockConfirmed = true; i.LocalOnly = false;
                db.Items.Add(i); break;
            case EquipmentAttachment a:
                if (await z.ClientOfEquipment(a.EquipmentId) is not { } ac) return R("parent_missing");
                if ((bad = await Gate(ac)) is not null) return R(bad);
                if (!await blobs.ExistsAsync(a.Sha256, ct)) return R("blob_missing");
                var name = Path.GetFileName(a.OriginalName.Replace('\\', '/'));
                if (string.IsNullOrWhiteSpace(name)) return R("invalid");
                var (kind, media) = Endpoints.ClassifyAttachment(name);
                long asize; await using (var st = await blobs.OpenReadAsync(a.Sha256, ct)) asize = st.Length;
                db.Attachments.Add(new EquipmentAttachment { Id = a.Id, EquipmentId = a.EquipmentId, Kind = kind, Sha256 = a.Sha256, OriginalName = name, MediaType = media, SizeBytes = asize, AuthorId = user.Id, VersionId = a.VersionId, CreatedAt = a.CreatedAt });
                break;
            case ReviewComment rc:
                if (await z.ClientOfVersion(rc.VersionId) is not { } rcc) return R("parent_missing");
                if ((bad = await Gate(rcc)) is not null) return R(bad);
                if (string.IsNullOrWhiteSpace(rc.Text) || rc.Text.Length > 4000) return R("invalid");
                db.ReviewComments.Add(new ReviewComment { Id = rc.Id, VersionId = rc.VersionId, AuthorId = user.Id, Text = rc.Text.Trim(), CreatedAt = rc.CreatedAt });
                break;
            case ItemVersion v:
                return await AddVersionAsync(v, user, z, db, blobs, ct);
            default: return R("invalid");
        }
        await db.SaveChangesAsync(ct);
        return R("created");
    }

    private static async Task<PushResult> AddVersionAsync(ItemVersion v, AppUser user, Authz z, RungVaultDb db, IBlobStore blobs, CancellationToken ct)
    {
        PushResult R(string s, Guid? conflict = null) => new(v.Id, "Version", s, conflict);
        var cid = await z.ClientOfItem(v.ItemId);
        if (cid is null) return R("parent_missing");
        if (await z.CheckAsync(Need.Write, cid, true) is not null) return R("denied");
        if (string.IsNullOrWhiteSpace(v.Comment)) return R("invalid");
        if (!await blobs.ExistsAsync(v.Sha256, ct)) return R("blob_missing");
        var item = await db.Items.SingleAsync(i => i.Id == v.ItemId, ct);
        var safeName = Path.GetFileName(v.OriginalName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName)) return R("invalid");
        long size; string? manifest = null;
        await using (var stored = await blobs.OpenReadAsync(v.Sha256, ct))
        {
            size = stored.Length;
            if (item.Kind == ItemKind.ProjectFolder)
            {
                try { manifest = ZipSafety.ToJson(ZipSafety.BuildManifest(stored)); }
                catch (UnsafeArchiveException) { return R("invalid"); }
            }
        }
        var last = await db.Versions.IgnoreQueryFilters().Where(x => x.ItemId == v.ItemId).MaxAsync(x => (int?)x.Number, ct) ?? 0;
        var nv = new ItemVersion
        {
            Id = v.Id,
            ItemId = v.ItemId,
            Number = last + 1,
            ParentVersionId = v.ParentVersionId,
            AuthorId = user.Id,
            CreatedAt = v.CreatedAt,
            Comment = v.Comment.Trim(),
            Sha256 = v.Sha256,
            SizeBytes = size,
            OriginalName = safeName,
            ManifestJson = manifest,
        };
        db.Versions.Add(nv);
        Guid? conflictId = null;
        if (item.CurrentVersionId is null || item.CurrentVersionId == v.ParentVersionId)
            item.CurrentVersionId = nv.Id; // fast-forward
        else
        {
            // Another version already follows this parent. Keep both; a person chooses. A second offline version on the
            // same branch extends its conflict instead of opening another.
            var open = await db.Conflicts.SingleOrDefaultAsync(c => c.ResolvedAt == null && c.ItemId == v.ItemId && c.IncomingVersionId == v.ParentVersionId, ct);
            if (open is not null) { open.IncomingVersionId = nv.Id; conflictId = open.Id; }
            else
            {
                var c = new SyncConflict { ItemId = v.ItemId, ServerVersionId = item.CurrentVersionId.Value, IncomingVersionId = nv.Id };
                db.Conflicts.Add(c); conflictId = c.Id;
            }
        }
        await db.SaveChangesAsync(ct);
        return R(conflictId is null ? "created" : "conflict", conflictId);
    }
}
