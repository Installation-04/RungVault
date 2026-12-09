using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RungVault.Application;
using RungVault.Domain;

namespace RungVault.Infrastructure;

/// <summary>Creates in-app notifications and, when SMTP is configured and the user has an address, an e-mail.</summary>
public sealed class NotificationService(RungVaultDb db, IEmailSender mail, ILogger<NotificationService> log)
{
    private static readonly Dictionary<string, (string En, string Fr)> Texts = new()
    {
        ["review.requested"] = ("{by} asks for a review of {item} v{version}.", "{by} demande la révision de {item} v{version}."),
        ["review.approved"] = ("{item} v{version} was approved by {by}.", "{item} v{version} a été approuvée par {by}."),
        ["review.rejected"] = ("{item} v{version} was sent back to draft by {by}.", "{item} v{version} a été retournée en brouillon par {by}."),
        ["review.production"] = ("{item} v{version} is now in production ({by}).", "{item} v{version} est maintenant en production ({by})."),
        ["review.comment"] = ("{by} commented on {item} v{version}.", "{by} a commenté {item} v{version}."),
        ["backup.failed"] = ("The automatic backup of the vault failed: {reason}", "La sauvegarde automatique du coffre a échoué : {reason}"),
        ["backup.stale"] = ("{item} has no backup for {days} days.", "{item} n’a pas de sauvegarde depuis {days} jours."),
        ["handover.received"] = ("{by} handed over work on {item}.", "{by} vous a passé le travail sur {item}."),
    };

    public static string Render(string kind, string? dataJson, bool french)
    {
        var t = Texts.TryGetValue(kind, out var x) ? (french ? x.Fr : x.En) : kind;
        if (dataJson is null) return t;
        foreach (var p in JsonSerializer.Deserialize<Dictionary<string, string>>(dataJson) ?? [])
            t = t.Replace("{" + p.Key + "}", p.Value);
        return t;
    }

    public async Task NotifyAsync(Guid userId, string kind, Dictionary<string, string> data, string? entityType, Guid? entityId, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(data);
        db.Notifications.Add(new Notification { UserId = userId, Kind = kind, DataJson = json, EntityType = entityType, EntityId = entityId });
        await db.SaveChangesAsync(ct);
        if (!mail.Enabled) return;
        var email = await db.Users.Where(u => u.Id == userId && u.IsActive).Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(email)) return;
        try { await mail.SendAsync(email, "[RungVault] " + Render(kind, json, false), Render(kind, json, false) + "\n\n" + Render(kind, json, true), ct); }
        catch (Exception e) { log.LogWarning(e, "Could not send a notification e-mail"); } // never block the work for a mail problem
    }
}
