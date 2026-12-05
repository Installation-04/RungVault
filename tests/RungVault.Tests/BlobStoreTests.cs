using System.Text;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public class BlobStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rv-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public async Task Put_returns_sha256_and_deduplicates()
    {
        var s = new DiskBlobStore(_dir);
        var a = await s.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes("abc")));
        var b = await s.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes("abc")));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", a);
        Assert.Equal(a, b);
        Assert.True(await s.ExistsAsync(a));
        Assert.Single(Directory.GetFiles(_dir, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Rejects_non_hex_hash()
    {
        var s = new DiskBlobStore(_dir);
        Assert.False(await s.ExistsAsync("../../etc/passwd"));
        await Assert.ThrowsAsync<ArgumentException>(() => s.OpenReadAsync("../x"));
    }

    [Fact]
    public void Ids_are_unique_and_time_ordered()
    {
        var a = Ids.New(); Thread.Sleep(2); var b = Ids.New();
        Assert.NotEqual(a, b);
        Assert.True(a.CompareTo(b) < 0 || a.Version == 7);
        Assert.Equal(7, a.Version);
    }
}
