using Microsoft.EntityFrameworkCore;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed record ReferenceDto(Guid? VersionId, string? Reason);

/// <summary>The reference version of a program is the one known to run on the machine. Setting it needs the approval right and a reason.</summary>
public static class ReferenceEndpoints
{
    public static void MapReferenceEndpoints(this WebApplication app)
    {
        app.MapPost("/api/items/{id:guid}/reference", async (Guid id, ReferenceDto d, Authz z, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Approve, cid, true) is { } deny) return deny;
            var reason = Reasons.Clean(d.Reason);
            if (Reasons.Missing(ro, reason) is { } noReason) return noReason;
            var item = await db.Items.SingleAsync(i => i.Id == id);
            var user = (await z.UserAsync())!;
            if (d.VersionId is { } vid)
            {
                var v = await db.Versions.SingleOrDefaultAsync(x => x.Id == vid && x.ItemId == id);
                if (v is null) return Results.NotFound();
                item.ReferenceVersionId = vid;
                await db.SaveChangesAsync();
                await audit.LogAsync(user, "item.reference", "item", id, cid, Reasons.With($"v{v.Number}", reason));
                await Reasons.NoteAsync(db, [vid], user, $"Marked as the reference version (known to run on the machine). Reason: {reason}");
            }
            else
            {
                item.ReferenceVersionId = null;
                await db.SaveChangesAsync();
                await audit.LogAsync(user, "item.reference.clear", "item", id, cid, Reasons.With(null, reason));
            }
            return Results.NoContent();
        });
    }
}
