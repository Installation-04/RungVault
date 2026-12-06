using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class VersionService(RungVaultDb db, IBlobStore blobs)
{
    /// <summary>
    /// Adds an immutable version to an item. Idempotent on <paramref name="operationId"/>:
    /// replaying returns the originally created version.
    /// </summary>
    public async Task<ItemVersion> AddVersionAsync(
        Guid itemId, Stream content, string originalName, string comment,
        Guid authorId, Guid operationId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new ArgumentException("A comment is required.", nameof(comment));

        var prior = await db.Operations.FindAsync([operationId], ct);
        if (prior is not null)
            return await db.Versions.SingleAsync(v => v.Id == prior.ResultId, ct);

        var item = await db.Items.SingleAsync(i => i.Id == itemId, ct);
        var safeName = Path.GetFileName(originalName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName)) throw new ArgumentException("Invalid file name.", nameof(originalName));

        var sha = await blobs.PutAsync(content, ct);
        long sizeBytes;
        string? manifestJson = null;
        await using (var stored = await blobs.OpenReadAsync(sha, ct))
        {
            sizeBytes = stored.Length;
            if (item.Kind == ItemKind.ProjectFolder)
            {
                try { manifestJson = ZipSafety.ToJson(ZipSafety.BuildManifest(stored)); }
                catch (UnsafeArchiveException)
                {
                    stored.Close();
                    // Do not keep a rejected archive, unless another version or attachment already uses the same content.
                    if (!await db.Versions.IgnoreQueryFilters().AnyAsync(v => v.Sha256 == sha, ct)
                        && !await db.Attachments.IgnoreQueryFilters().AnyAsync(a => a.Sha256 == sha, ct))
                        await blobs.DeleteAsync(sha, ct);
                    throw;
                }
            }
        }

        var last = await db.Versions.IgnoreQueryFilters()
            .Where(v => v.ItemId == itemId).MaxAsync(v => (int?)v.Number, ct) ?? 0;
        var version = new ItemVersion
        {
            ItemId = itemId,
            Number = last + 1,
            ParentVersionId = item.CurrentVersionId,
            AuthorId = authorId,
            Comment = comment.Trim(),
            Sha256 = sha,
            SizeBytes = sizeBytes,
            ManifestJson = manifestJson,
            OriginalName = safeName,
        };
        db.Versions.Add(version);
        item.CurrentVersionId = version.Id;
        db.Operations.Add(new AppliedOperation { OperationId = operationId, ResultId = version.Id });
        await db.SaveChangesAsync(ct);
        return version;
    }

    public async Task SetStateAsync(Guid versionId, VersionState state, CancellationToken ct = default)
    {
        var v = await db.Versions.SingleAsync(x => x.Id == versionId, ct);
        v.State = state;
        await db.SaveChangesAsync(ct);
    }
}
