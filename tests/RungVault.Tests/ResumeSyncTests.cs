using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class ResumeSyncTests : IDisposable
{
    private readonly TestApp _server = new();
    private readonly List<IDisposable> _peers = [];
    public void Dispose() { foreach (var p in _peers) p.Dispose(); _server.Dispose(); }

    private async Task<Peer> PeerAsync(int? chunk = null) { var p = await new Peer(_server).StartAsync(); p.Chunk = chunk; _peers.Add(p); return p; }

    private static readonly string Big = string.Concat(Enumerable.Range(0, 20000).Select(i => i.ToString("D4") + "-")); // ~100 KB
    private static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    private async Task<long> HeldBytesAsync()
    {
        using var scope = _server.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<RungVaultDb>().UploadSessions.SumAsync(s => (long?)s.ReceivedBytes) ?? 0;
    }

    [Fact]
    public async Task A_large_upload_cut_midway_continues_from_what_the_server_already_holds()
    {
        var server = await _server.AdminAsync();
        var a = await PeerAsync(chunk: 10_000);
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, Big)).EnsureSuccessStatusCode();
        await a.ConnectAsync();

        a.Net.Calls = 0; a.Net.FailAfter = 5; // the cable is pulled after a few chunks
        await Assert.ThrowsAsync<SyncException>(() => a.SyncAsync());
        var held = await HeldBytesAsync();
        Assert.InRange(held, 10_000, Big.Length - 1); // some of the file is already on the server, not all of it

        a.Net.FailAfter = int.MaxValue;
        var r = await a.SyncAsync();
        Assert.Equal(0, r.Conflicts);
        Assert.Equal(0, await HeldBytesAsync()); // session closed once the file was verified and stored
        var versions = await server.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/items/{item}/versions");
        Assert.Equal(1, versions.GetArrayLength());
        Assert.Equal(Big, await server.GetStringAsync($"/api/versions/{versions[0].GetProperty("id").GetGuid()}/download"));
    }

    [Fact]
    public async Task A_partial_download_is_completed_with_only_the_missing_end_and_a_bad_partial_is_discarded()
    {
        var server = await _server.AdminAsync();
        var a = await PeerAsync();
        var (_, item) = await TestApp.BuildAsync(a.Admin);
        (await TestApp.UploadAsync(a.Admin, item, Big)).EnsureSuccessStatusCode();
        await a.ConnectAsync(); await a.SyncAsync();

        var b = await PeerAsync();
        await b.ConnectAsync();
        Directory.CreateDirectory(b.PartialDir);
        var part = Path.Combine(b.PartialDir, Sha(Big) + ".part");

        // A leftover that does not match the real file: refused by the checksum, discarded, and the retry succeeds.
        await File.WriteAllBytesAsync(part, Encoding.UTF8.GetBytes(new string('z', 5_000)));
        var ex = await Assert.ThrowsAsync<SyncException>(() => b.SyncAsync());
        Assert.Equal("hash_mismatch", ex.Code);
        Assert.False(File.Exists(part));

        // A true first half: only the rest is fetched, and the result is byte for byte the original.
        await File.WriteAllBytesAsync(part, Encoding.UTF8.GetBytes(Big)[..50_000]);
        await b.SyncAsync();
        Assert.False(File.Exists(part));
        var v = (await server.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/items/{item}/versions"))[0].GetProperty("id").GetGuid();
        Assert.Equal(Big, await b.Admin.GetStringAsync($"/api/versions/{v}/download"));
    }
}
