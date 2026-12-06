using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record MetaResolveDto(string Choice);

/// <summary>Field-level three-way merge for edits that come from another installation, and the screen that settles real clashes.</summary>
public static class MetadataMerge
{
    /// <summary>Why a change cannot be applied: null = it can, "denied" = the role is not enough, anything else = a clash a person should see.</summary>
    private static async Task<string?> CanApplyAsync(string type, string field, object row, object incoming, AppUser user, Guid owner, Authz z)
    {
        if (field == "Name" && string.IsNullOrWhiteSpace(SyncModel.GetValue(incoming, "Name") as string)) return "invalid";
        if (field == "DeletedAt")
        {
            if (await z.CheckAsync(Need.Approve, owner, true) is not null) return "denied";
            if (row is VersionedItem { LockedByUserId: not null } && SyncModel.GetValue(incoming, "DeletedAt") is not null) return "locked";
        }
        if (field == "State" && row is ItemVersion v)
        {
            var need = StateRules.NeedFor(v.State, ((ItemVersion)incoming).State, v.AuthorId == user.Id);
            if (need is null) return "invalid_transition";
            if (await z.CheckAsync(need.Value, owner, true) is not null) return "denied";
        }
        return null;
    }

    public static async Task<PushResult> PushAsync(string type, Guid id, object row, object incoming, Dictionary<string, string> baseKeys, AppUser user, Authz z, RungVaultDb db, CancellationToken ct)
    {
        if (!(await SyncModel.ClientsOfAsync(db, type, [id], ct)).TryGetValue(id, out var owner)) return new PushResult(id, type, "parent_missing");
        if (await z.CheckAsync(Need.Write, owner, true) is not null) return new PushResult(id, type, "denied");
        int applied = 0, denied = 0, clashes = 0, invalid = 0;
        foreach (var f in SyncModel.Fields[type])
        {
            var inc = SyncModel.KeyOf(incoming, f);
            baseKeys.TryGetValue(f, out var b);
            if (inc == b) continue;                       // this side did not touch the field
            var srv = SyncModel.KeyOf(row, f);
            if (srv == inc) continue;                     // both sides already agree
            if (srv == b)
            {
                var why = await CanApplyAsync(type, f, row, incoming, user, owner, z);
                if (why is null) { SyncModel.CopyField(incoming, row, f); applied++; continue; }
                if (why == "denied") { denied++; continue; }
                if (why == "invalid") { invalid++; continue; }
            }
            await RecordAsync(type, id, f, b, row, incoming, user, db, ct);
            clashes++;
        }
        if (applied + clashes > 0) await db.SaveChangesAsync(ct);
        var status = clashes > 0 ? "conflict" : applied > 0 ? "updated" : denied > 0 ? "denied" : invalid > 0 ? "invalid" : "exists";
        return new PushResult(id, type, status);
    }

    private static async Task RecordAsync(string type, Guid id, string field, string? baseKey, object row, object incoming, AppUser user, RungVaultDb db, CancellationToken ct)
    {
        var open = await db.MetadataConflicts.SingleOrDefaultAsync(c => c.ResolvedAt == null && c.EntityType == type && c.EntityId == id && c.Field == field, ct);
        var inc = SyncModel.ValueJson(incoming, field);
        if (open is not null) { open.IncomingValue = inc; return; }
        db.MetadataConflicts.Add(new MetadataConflict
        {
            EntityType = type,
            EntityId = id,
            Field = field,
            ByUserId = user.Id,
            BaseValue = baseKey,
            ServerValue = SyncModel.ValueJson(row, field),
            IncomingValue = inc,
        });
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/metadata-conflicts", async (Authz z, RungVaultDb db, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var open = (await db.MetadataConflicts.Where(c => c.ResolvedAt == null).ToListAsync(ct)).OrderBy(c => c.DetectedAt).ToList();
            var result = new List<object>();
            foreach (var g in open.GroupBy(c => c.EntityType))
            {
                var ids = g.Select(c => c.EntityId).Distinct().ToList();
                var rows = await SyncModel.LoadAsync(db, g.Key, ids, ct);
                var owners = await SyncModel.ClientsOfAsync(db, g.Key, ids, ct);
                foreach (var c in g)
                {
                    if (!owners.TryGetValue(c.EntityId, out var o) || (z.Allowed is not null && !z.Allowed.Contains(o))) continue;
                    var label = rows.TryGetValue(c.EntityId, out var r) ? r.GetType().GetProperty("Name")?.GetValue(r) as string : null;
                    result.Add(new { c.Id, c.EntityType, c.EntityId, Label = label, c.Field, c.BaseValue, c.ServerValue, c.IncomingValue, c.DetectedAt });
                }
            }
            return Results.Ok(result);
        });

        api.MapPost("/metadata-conflicts/{id:guid}/resolve", async (Guid id, MetaResolveDto d, Authz z, RungVaultDb db, AuditService audit, CancellationToken ct) =>
        {
            var c = await db.MetadataConflicts.SingleOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return Results.NotFound();
            var owner = (await SyncModel.ClientsOfAsync(db, c.EntityType, [c.EntityId], ct)).GetValueOrDefault(c.EntityId);
            if (owner == default) return Results.NotFound();
            var heavy = c.Field is "State" or "DeletedAt";
            if (await z.CheckAsync(heavy ? Need.Approve : Need.Write, owner, true) is { } deny) return deny;
            if (c.ResolvedAt is not null) return Results.Conflict(new { code = "already_resolved" });
            if (d.Choice is not ("server" or "incoming")) return Results.BadRequest(new { code = "bad_choice" });
            var user = (await z.UserAsync())!;
            if (d.Choice == "incoming")
            {
                var row = (await SyncModel.LoadAsync(db, c.EntityType, [c.EntityId], ct)).GetValueOrDefault(c.EntityId);
                if (row is null) return Results.NotFound();
                var probe = Activator.CreateInstance(row.GetType())!;
                SyncModel.SetFromJson(probe, c.Field, c.IncomingValue);
                if (c.Field == "Name" && string.IsNullOrWhiteSpace(SyncModel.GetValue(probe, "Name") as string)) return Results.BadRequest(new { code = "invalid" });
                if (c.Field == "State" && row is ItemVersion v)
                {
                    var target = (VersionState)SyncModel.GetValue(probe, "State")!;
                    var need = StateRules.NeedFor(v.State, target, v.AuthorId == user.Id);
                    if (need is null) return Results.Json(new { code = "invalid_transition", message = $"{v.State} -> {target} is not allowed." }, statusCode: StatusCodes.Status409Conflict);
                    if (await z.CheckAsync(need.Value, owner, true) is { } deny2) return deny2;
                }
                if (c.Field == "DeletedAt" && row is VersionedItem { LockedByUserId: not null } && SyncModel.GetValue(probe, "DeletedAt") is not null)
                    return Results.Json(new { code = "locked" }, statusCode: StatusCodes.Status409Conflict);
                SyncModel.SetFromJson(row, c.Field, c.IncomingValue);
            }
            c.ResolvedAt = DateTimeOffset.UtcNow; c.Choice = d.Choice; c.ResolvedByUserId = user.Id;
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(user, "sync.metadata.resolve", c.EntityType.ToLowerInvariant(), c.EntityId, owner, $"{c.Field}: kept {d.Choice}", ct: ct);
            return Results.NoContent();
        });
    }
}
