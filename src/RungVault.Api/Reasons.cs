using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary><c>Required</c> (default) makes the changes listed in <see cref="Reasons"/> refuse an empty reason; <c>RungVault:Audit:RequireReason=false</c> only relaxes that.</summary>
public sealed class ReasonOptions { public bool Required { get; init; } = true; }

public sealed record ReasonDto(string? Reason);

/// <summary>
/// Traceability of changes. A change (version state, device or name edit, deletion, forced unlock) comes with a reason. The reason goes into
/// the audit trail and is added as a note on the versions concerned, with the person who made it, so that the history of a program reads
/// like a logbook.
/// </summary>
public static class Reasons
{
    public const int MaxLength = 500;

    public static string? Clean(string? reason)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason)) return null;
        return reason.Length > MaxLength ? reason[..MaxLength] : reason;
    }

    /// <summary>An error result when a reason is required and missing; null otherwise.</summary>
    public static IResult? Missing(ReasonOptions o, string? cleaned) =>
        o.Required && cleaned is null
            ? Results.Json(new { code = "reason_required", message = "Give the reason for this change." }, statusCode: StatusCodes.Status422UnprocessableEntity)
            : null;

    public static string With(string? details, string? reason) => reason is null ? details ?? "" : $"{details} | reason: {reason}".TrimStart(' ', '|');

    /// <summary>Adds the same note to each version (the notes are never edited or deleted, like every review comment).</summary>
    public static async Task NoteAsync(RungVaultDb db, IEnumerable<Guid?> versionIds, AppUser user, string text)
    {
        foreach (var id in versionIds.Where(i => i is not null).Select(i => i!.Value).Distinct())
            db.ReviewComments.Add(new ReviewComment { VersionId = id, AuthorId = user.Id, Text = text });
        await db.SaveChangesAsync();
    }

    public static Task<List<Guid?>> CurrentVersionsOfEquipment(RungVaultDb db, Guid equipmentId) =>
        db.Items.Where(i => i.EquipmentId == equipmentId && i.CurrentVersionId != null).Select(i => i.CurrentVersionId).ToListAsync();
}
