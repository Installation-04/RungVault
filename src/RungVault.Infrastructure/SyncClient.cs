using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class SyncException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record SyncResult(int Pushed, int Conflicts, int Pulled, int BlobsUploaded, int BlobsDownloaded, List<string> Denied, List<string> Rejected);
public sealed record SyncStatus(bool Connected, string? ServerUrl, Guid? DeviceId, DateTimeOffset? LastSyncAt, long PendingChanges, List<Guid> Scope);
public sealed record SyncPreview(Dictionary<string, int> ToSend, long BytesToSend, List<string> DuplicateClients, int BlobsAlreadyOnServer);

/// <summary>
/// Connected mode. Pushes local creations and new versions, then pulls what changed on the server.
/// Never copies the database file; every step is idempotent and committed on its own, so a network cut loses nothing.
/// </summary>
public sealed class SyncClient(RungVaultDb db, IBlobStore blobs, ISecretProtector protector, HttpClient http)
{
    private sealed record Change(long Seq, string Type, Guid Id, JsonElement Data);
    private sealed record Page(long Next, bool HasMore, List<Change> Changes);
    private sealed record PushRes(Guid Id, string Type, string Status, Guid? ConflictId);

    public static bool IsAllowedUrl(string url, bool allowInsecure) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && (allowInsecure || u.IsLoopback)));

    // ---------- Connection ----------

    public async Task ConnectAsync(string serverUrl, string username, string password, string deviceName, bool allowInsecure = false, CancellationToken ct = default)
    {
        if (!IsAllowedUrl(serverUrl, allowInsecure))
            throw new SyncException("https_required", "The server address must use HTTPS.");
        if (await db.SyncStates.AnyAsync(ct)) throw new SyncException("already_connected", "Already connected; disconnect first.");

        var info = await SendRawAsync(HttpMethod.Get, "api/sync/v1/info", null, null, ct);
        await EnsureOkAsync(info);
        var proto = (await info.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("protocol").GetInt32();
        if (proto != SyncModel.Protocol)
            throw new SyncException("sync_incompatible", $"The server uses synchronization protocol {proto}; this application uses {SyncModel.Protocol}. Update the older side.");

        var reg = await SendRawAsync(HttpMethod.Post, "api/sync/v1/devices", JsonContent.Create(new { username, password, deviceName }), null, ct);
        if (reg.StatusCode == HttpStatusCode.Unauthorized) throw new SyncException("bad_credentials", "Wrong user name or password.");
        if (reg.StatusCode == HttpStatusCode.TooManyRequests) throw new SyncException("locked_out", "Too many attempts; try again later.");
        await EnsureOkAsync(reg);
        var body = await reg.Content.ReadFromJsonAsync<JsonElement>(ct);
        db.SyncStates.Add(new SyncState
        {
            ServerUrl = serverUrl.TrimEnd('/'),
            DeviceId = body.GetProperty("deviceId").GetGuid(),
            ProtectedToken = protector.Protect(body.GetProperty("token").GetString()!),
            AllowInsecure = allowInsecure,
            LastSyncAt = DateTimeOffset.UtcNow, // contact with the server starts the offline clock
        });
        await db.SaveChangesAsync(ct);
        await BackfillAsync(ct);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await db.SyncStates.ExecuteDeleteAsync(ct);
    }

    /// <summary>Adds a change-log entry for every row that predates connected mode, so a first sync sends everything.</summary>
    private async Task BackfillAsync(CancellationToken ct)
    {
        foreach (var type in SyncModel.Order)
        {
            var have = (await db.ChangeLog.Where(c => c.EntityType == type).Select(c => c.EntityId).ToListAsync(ct)).ToHashSet();
            IEnumerable<Guid> all = type switch
            {
                "Client" => await db.Clients.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Site" => await db.Sites.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Zone" => await db.Zones.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Panel" => await db.Panels.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Equipment" => await db.Equipment.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Item" => await db.Items.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
                "Version" => await db.Versions.IgnoreQueryFilters().OrderBy(x => x.Number).Select(x => x.Id).ToListAsync(ct),
                _ => await db.Attachments.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
            };
            foreach (var id in all.Where(i => !have.Contains(i))) db.ChangeLog.Add(new ChangeLogEntry { EntityType = type, EntityId = id });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<SyncStatus> StatusAsync(CancellationToken ct = default)
    {
        var s = await db.SyncStates.SingleOrDefaultAsync(ct);
        if (s is null) return new SyncStatus(false, null, null, null, 0, []);
        var pending = await db.ChangeLog.LongCountAsync(c => c.Seq > s.LastPushedSeq, ct);
        return new SyncStatus(true, s.ServerUrl, s.DeviceId, s.LastSyncAt, pending, JsonSerializer.Deserialize<List<Guid>>(s.ScopeJson) ?? []);
    }

    /// <summary>"Available offline": keep only these customers (empty = everything the account may see).</summary>
    public async Task SetScopeAsync(IEnumerable<Guid> clientIds, CancellationToken ct = default)
    {
        var s = await State(ct);
        s.ScopeJson = JsonSerializer.Serialize(clientIds.Distinct());
        s.LastPulledSeq = 0; // re-read the log: applying known rows again changes nothing
        await db.SaveChangesAsync(ct);
    }

    // ---------- Preview before the first sync ----------

    public async Task<SyncPreview> PreviewAsync(CancellationToken ct = default)
    {
        var s = await State(ct);
        var batch = await CollectAsync(s.LastPushedSeq, int.MaxValue, ct);
        var counts = batch.Ops.GroupBy(o => o.Type).ToDictionary(g => g.Key, g => g.Count());
        var shas = batch.Blobs.Keys.ToList();
        long bytes = 0;
        foreach (var sha in shas) { await using var st = await blobs.OpenReadAsync(sha, ct); bytes += st.Length; }
        var names = batch.Ops.Where(o => o.Type == "Client").Select(o => ((Client)o.Entity).Name).ToList();
        var r = await SendAsync(s, HttpMethod.Post, "api/sync/v1/preview", JsonContent.Create(new { clientNames = names, shas }), ct);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
        var dupes = j.GetProperty("clients").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToList();
        var have = j.GetProperty("haveBlobs").GetArrayLength();
        return new SyncPreview(counts, bytes, dupes, have);
    }

    // ---------- Sync ----------

    public async Task<SyncResult> SyncAsync(CancellationToken ct = default)
    {
        var s = await State(ct);
        var (pushed, conflicts, up, denied, rejected) = await PushAsync(s, ct);
        var (pulled, down) = await PullAsync(s, ct);
        s.LastSyncAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new SyncResult(pushed, conflicts, pulled, up, down, denied, rejected);
    }

    private sealed record OutOp(string Type, Guid Id, long Seq, object Entity);
    private sealed record Batch(List<OutOp> Ops, Dictionary<string, bool> Blobs, long LastSeq);

    private async Task<Batch> CollectAsync(long after, int take, CancellationToken ct)
    {
        var entries = await db.ChangeLog.Where(c => c.Seq > after).OrderBy(c => c.Seq).Take(take == int.MaxValue ? int.MaxValue : take).ToListAsync(ct);
        var ops = new List<OutOp>();
        var localClients = await SyncModel.LocalOnlyClientsAsync(db, ct);
        var localItems = (await db.Items.IgnoreQueryFilters().Where(i => i.LocalOnly).Select(i => i.Id).ToListAsync(ct)).ToHashSet();
        foreach (var g in entries.GroupBy(e => e.EntityType))
        {
            var ids = g.Select(e => e.EntityId).Distinct().ToList();
            var rows = await SyncModel.LoadAsync(db, g.Key, ids, ct);
            var owners = await SyncModel.ClientsOfAsync(db, g.Key, ids, ct);
            foreach (var e in g.GroupBy(x => x.EntityId).Select(x => x.First()))
            {
                if (!rows.TryGetValue(e.EntityId, out var row) || !owners.TryGetValue(e.EntityId, out var owner)) continue;
                if (localClients.Contains(owner)) continue;
                if (row is VersionedItem { LocalOnly: true }) continue;
                if (row is ItemVersion v && localItems.Contains(v.ItemId)) continue;
                ops.Add(new OutOp(g.Key, e.EntityId, e.Seq, row));
            }
        }
        var blobsNeeded = new Dictionary<string, bool>();
        foreach (var o in ops)
        {
            if (o.Entity is ItemVersion v) blobsNeeded[v.Sha256] = true;
            if (o.Entity is EquipmentAttachment a) blobsNeeded[a.Sha256] = true;
        }
        ops = [.. ops.OrderBy(o => Array.IndexOf(SyncModel.Order, o.Type)).ThenBy(o => o.Seq)];
        return new Batch(ops, blobsNeeded, entries.Count > 0 ? entries[^1].Seq : after);
    }

    private async Task<(int Pushed, int Conflicts, int Uploaded, List<string> Denied, List<string> Rejected)> PushAsync(SyncState s, CancellationToken ct)
    {
        int pushed = 0, conflicts = 0, uploaded = 0;
        List<string> denied = [], rejected = [];
        while (true)
        {
            var batch = await CollectAsync(s.LastPushedSeq, 100, ct);
            if (batch.LastSeq == s.LastPushedSeq) break;
            if (batch.Ops.Count > 0)
            {
                uploaded += await UploadBlobsAsync(s, batch.Blobs.Keys.ToList(), ct);
                var bases = await LoadBasesAsync(batch.Ops, ct);
                var payload = new { ops = batch.Ops.Select(o => new { type = o.Type, data = o.Entity, @base = bases.GetValueOrDefault((o.Type, o.Id)) }).ToList() };
                var r = await SendAsync(s, HttpMethod.Post, "api/sync/v1/push", JsonContent.Create(payload, options: SyncModel.Json), ct);
                var results = await r.Content.ReadFromJsonAsync<List<PushRes>>(SyncModel.Json, ct) ?? [];
                foreach (var x in results)
                    switch (x.Status)
                    {
                        case "created": case "updated": pushed++; break;
                        case "conflict": pushed++; conflicts++; break;
                        case "exists": break;
                        case "denied": case "parent_missing": denied.Add($"{x.Type} {x.Id}"); break;
                        case "invalid": rejected.Add($"{x.Type} {x.Id}"); break;
                        default: throw new SyncException(x.Status, $"The server could not accept {x.Type} {x.Id}: {x.Status}.");
                    }
                // What the server was just told is the new common starting point for the next edit.
                foreach (var o in batch.Ops) await SetBaseAsync(o.Type, o.Id, SyncModel.Keys(o.Type, o.Entity), ct);
            }
            s.LastPushedSeq = batch.LastSeq;
            await db.SaveChangesAsync(ct);
        }
        return (pushed, conflicts, uploaded, denied, rejected);
    }

    /// <summary>Files larger than this travel in pieces that can be resumed after a cut (both ways).</summary>
    public int ChunkBytes { get; set; } = 8 << 20;

    /// <summary>Sends a large file in chunks. After a failure the next attempt asks the server how much it holds and continues from there.</summary>
    private async Task UploadChunkedAsync(SyncState s, string sha, Stream stream, CancellationToken ct)
    {
        var r = await SendAsync(s, HttpMethod.Post, $"api/sync/v1/blobs/{sha}/session", JsonContent.Create(new { size = stream.Length }), ct);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
        var id = j.GetProperty("id").GetGuid();
        var offset = j.GetProperty("received").GetInt64();
        var buf = new byte[ChunkBytes];
        while (offset < stream.Length)
        {
            stream.Position = offset;
            var n = 0;
            while (n < buf.Length && offset + n < stream.Length) { var k = await stream.ReadAsync(buf.AsMemory(n, (int)Math.Min(buf.Length - n, stream.Length - offset - n)), ct); if (k == 0) break; n += k; }
            var content = new ByteArrayContent(buf, 0, n);
            var resp = await SendRawAsync(HttpMethod.Patch, $"api/sync/v1/blobs/uploads/{id}?offset={offset}", content, protector.Unprotect(s.ProtectedToken), ct);
            if (resp.StatusCode == HttpStatusCode.Conflict)
            {
                var c = await resp.Content.ReadFromJsonAsync<JsonElement>(ct); // the server holds a different amount: continue from its offset
                offset = c.GetProperty("received").GetInt64();
                continue;
            }
            await EnsureOkAsync(resp);
            offset += n;
        }
        var done = await SendRawAsync(HttpMethod.Post, $"api/sync/v1/blobs/uploads/{id}/complete", null, protector.Unprotect(s.ProtectedToken), ct);
        if (done.StatusCode == HttpStatusCode.UnprocessableEntity) throw new SyncException("hash_mismatch", "A file was damaged in transit; try again.");
        await EnsureOkAsync(done);
    }

    private async Task<int> UploadBlobsAsync(SyncState s, List<string> shas, CancellationToken ct)
    {
        if (shas.Count == 0) return 0;
        var r = await SendAsync(s, HttpMethod.Post, "api/sync/v1/blobs/exists", JsonContent.Create(new { shas }), ct);
        var missing = (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("missing").EnumerateArray().Select(e => e.GetString()!).ToList();
        foreach (var sha in missing)
        {
            await using var stream = await blobs.OpenReadAsync(sha, ct);
            if (stream.Length > ChunkBytes) { await UploadChunkedAsync(s, sha, stream, ct); continue; }
            var put = await SendAsync(s, HttpMethod.Put, $"api/sync/v1/blobs/{sha}", new StreamContent(stream), ct);
            if (put.StatusCode == HttpStatusCode.UnprocessableEntity) throw new SyncException("hash_mismatch", "A file was damaged in transit; try again.");
        }
        return missing.Count;
    }

    /// <summary>Downloads into a partial file that survives a cut; the next attempt asks only for the missing end.</summary>
    private async Task DownloadAsync(SyncState s, string sha, CancellationToken ct)
    {
        var part = Path.Combine(PartialDir, sha + ".part");
        Directory.CreateDirectory(PartialDir);
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var req = new HttpRequestMessage(HttpMethod.Get, $"api/sync/v1/blobs/{sha}");
        req.Headers.Add("X-RungVault-Sync", SyncModel.Protocol.ToString());
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", protector.Unprotect(s.ProtectedToken));
        if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
        HttpResponseMessage r;
        try { r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e) { throw new SyncException("network", "Cannot reach the server: " + e.Message); }
        using (r)
        {
            if (r.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); throw new SyncException("network", "The partial download was reset; try again."); }
            await EnsureOkAsync(r);
            var append = r.StatusCode == HttpStatusCode.PartialContent && have > 0;
            try
            {
                await using var body = await r.Content.ReadAsStreamAsync(ct);
                await using var f = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write);
                await body.CopyToAsync(f, ct);
            }
            catch (Exception e) when (e is IOException or HttpRequestException) { throw new SyncException("network", "The connection was interrupted: " + e.Message); }
        }
        string actual;
        await using (var done = File.OpenRead(part)) actual = await blobs.PutAsync(done, ct);
        File.Delete(part);
        if (actual != sha) throw new SyncException("hash_mismatch", "A downloaded file did not match its checksum; try again.");
    }

    public string PartialDir { get; set; } = Path.Combine(Path.GetTempPath(), "rungvault-sync");

    private async Task<(int Pulled, int Downloaded)> PullAsync(SyncState s, CancellationToken ct)
    {
        int pulled = 0, downloaded = 0;
        var scope = JsonSerializer.Deserialize<List<Guid>>(s.ScopeJson) ?? [];
        while (true)
        {
            var q = $"api/sync/v1/changes?since={s.LastPulledSeq}&limit=500" + (scope.Count > 0 ? "&clients=" + string.Join(',', scope) : "");
            var r = await SendAsync(s, HttpMethod.Get, q, null, ct);
            var page = await r.Content.ReadFromJsonAsync<Page>(SyncModel.Json, ct) ?? new Page(s.LastPulledSeq, false, []);
            // Each change carries the whole current row, so only the last entry per row in a page matters.
            page = page with { Changes = [.. page.Changes.GroupBy(c => (c.Type, c.Id)).Select(g => g.Last())] };

            // Files first: if one cannot be fetched the cursor does not move and the page is read again next time.
            var shas = new HashSet<string>();
            foreach (var c in page.Changes)
            {
                if (c.Type == "Version") shas.Add(c.Data.GetProperty("sha256").GetString()!);
                if (c.Type == "Attachment") shas.Add(c.Data.GetProperty("sha256").GetString()!);
            }
            foreach (var sha in shas)
            {
                if (await blobs.ExistsAsync(sha, ct)) continue;
                await DownloadAsync(s, sha, ct);
                downloaded++;
            }

            db.SuppressChangeLog = true;
            try
            {
                foreach (var c in page.Changes) { await ApplyAsync(c, ct); pulled++; }
                s.LastPulledSeq = page.Next;
                await db.SaveChangesAsync(ct);
            }
            finally { db.SuppressChangeLog = false; }
            if (!page.HasMore) break;
        }
        return (pulled, downloaded);
    }

    private async Task ApplyAsync(Change c, CancellationToken ct)
    {
        var incoming = c.Data.Deserialize(SyncModel.TypeOf(c.Type), SyncModel.Json)!;
        var existing = (await SyncModel.LoadAsync(db, c.Type, [c.Id], ct)).GetValueOrDefault(c.Id);
        if (existing is null) { db.Add(incoming); await SetBaseAsync(c.Type, c.Id, SyncModel.Keys(c.Type, incoming), ct); return; }

        // Three-way merge of the editable fields: this side's value, the server's value, and what both last agreed on.
        var bases = await LoadBasesAsync([new OutOp(c.Type, c.Id, 0, existing)], ct);
        var baseKeys = bases.GetValueOrDefault((c.Type, c.Id)) ?? [];
        var fields = SyncModel.Fields[c.Type];
        var local = fields.ToDictionary(f => f, f => (Key: SyncModel.KeyOf(existing, f), Value: SyncModel.GetValue(existing, f)));
        var entry = db.Entry(existing);
        switch (existing)
        {
            case VersionedItem item:
                var (lockedBy, lockedAt, confirmed, localOnly) = (item.LockedByUserId, item.LockedAt, item.LockConfirmed, item.LocalOnly);
                entry.CurrentValues.SetValues(incoming);
                item.LockedByUserId = lockedBy; item.LockedAt = lockedAt; item.LockConfirmed = confirmed; item.LocalOnly = localOnly;
                break;
            case Client cl:
                var keep = cl.LocalOnly;
                entry.CurrentValues.SetValues(incoming);
                cl.LocalOnly = keep;
                break;
            default: entry.CurrentValues.SetValues(incoming); break;
        }
        var newBase = new Dictionary<string, string>();
        foreach (var f in fields)
        {
            var server = SyncModel.KeyOf(incoming, f);
            baseKeys.TryGetValue(f, out var b0);
            if (baseKeys.Count > 0 && local[f].Key != b0 && local[f].Key != server && server != b0)
            {
                // Both sides changed it: keep the local value and the old starting point; the next push lets the server decide.
                SyncModel.SetValue(existing, f, local[f].Value);
                newBase[f] = b0!;
            }
            else if (baseKeys.Count > 0 && local[f].Key != b0 && server == b0)
            {
                SyncModel.SetValue(existing, f, local[f].Value); // only changed here
                newBase[f] = b0!;
            }
            else newBase[f] = server;
        }
        await SetBaseAsync(c.Type, c.Id, newBase, ct);
    }

    private async Task<Dictionary<(string, Guid), Dictionary<string, string>>> LoadBasesAsync(IEnumerable<OutOp> ops, CancellationToken ct)
    {
        var ids = ops.Select(o => o.Id).Distinct().ToList();
        var rows = await db.SyncBases.Where(b => ids.Contains(b.EntityId)).ToListAsync(ct);
        return rows.ToDictionary(r => (r.EntityType, r.EntityId), r => JsonSerializer.Deserialize<Dictionary<string, string>>(r.Json) ?? []);
    }

    private async Task SetBaseAsync(string type, Guid id, Dictionary<string, string> keys, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(keys);
        var row = await db.SyncBases.FindAsync([type, id], ct);
        if (row is null) db.SyncBases.Add(new SyncBase { EntityType = type, EntityId = id, Json = json });
        else row.Json = json;
    }

    // ---------- HTTP ----------

    private async Task<SyncState> State(CancellationToken ct) =>
        await db.SyncStates.SingleOrDefaultAsync(ct) ?? throw new SyncException("not_connected", "Not connected to a server.");

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod m, string path, HttpContent? content, string? token, CancellationToken ct, HttpCompletionOption opt = HttpCompletionOption.ResponseContentRead)
    {
        using var req = new HttpRequestMessage(m, path) { Content = content };
        req.Headers.Add("X-RungVault-Sync", SyncModel.Protocol.ToString());
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try { return await http.SendAsync(req, opt, ct); }
        catch (HttpRequestException e) { throw new SyncException("network", "Cannot reach the server: " + e.Message); }
        catch (IOException e) { throw new SyncException("network", "The connection was interrupted: " + e.Message); }
    }

    private async Task<HttpResponseMessage> SendAsync(SyncState s, HttpMethod m, string path, HttpContent? content, CancellationToken ct, HttpCompletionOption opt = HttpCompletionOption.ResponseContentRead)
    {
        var r = await SendRawAsync(m, path, content, protector.Unprotect(s.ProtectedToken), ct, opt);
        await EnsureOkAsync(r);
        return r;
    }

    private static async Task EnsureOkAsync(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        string? code = null, message = null;
        try { var j = await r.Content.ReadFromJsonAsync<JsonElement>(); code = j.TryGetProperty("code", out var c) ? c.GetString() : null; message = j.TryGetProperty("message", out var m) ? m.GetString() : null; }
        catch (Exception e) when (e is JsonException or NotSupportedException) { }
        throw r.StatusCode switch
        {
            HttpStatusCode.UpgradeRequired => new SyncException("sync_incompatible", message ?? "This server and application use incompatible synchronization versions."),
            HttpStatusCode.Unauthorized => new SyncException(code ?? "unauthorized", code switch
            {
                "device_revoked" => "This installation was disconnected by an administrator.",
                "device_expired" => "This installation has been offline too long; sign in again.",
                _ => "The server refused the credentials.",
            }),
            _ => new SyncException(code ?? $"http_{(int)r.StatusCode}", message ?? $"The server answered {(int)r.StatusCode}."),
        };
    }
}
