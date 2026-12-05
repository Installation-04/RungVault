using System.Security.Cryptography;
using RungVault.Application;

namespace RungVault.Infrastructure;

public sealed class DiskBlobStore(string root) : IBlobStore
{
    private string PathFor(string sha) => Path.Combine(root, sha[..2], sha[2..4], sha);

    public Task<bool> ExistsAsync(string sha256, CancellationToken ct = default) =>
        Task.FromResult(IsHex(sha256) && File.Exists(PathFor(sha256)));

    public Task<Stream> OpenReadAsync(string sha256, CancellationToken ct = default)
    {
        if (!IsHex(sha256)) throw new ArgumentException("Empreinte invalide.", nameof(sha256));
        return Task.FromResult<Stream>(File.OpenRead(PathFor(sha256)));
    }

    public Task DeleteAsync(string sha256, CancellationToken ct = default)
    {
        if (IsHex(sha256) && File.Exists(PathFor(sha256))) File.Delete(PathFor(sha256));
        return Task.CompletedTask;
    }

    public async Task<string> PutAsync(Stream content, CancellationToken ct = default)
    {
        Directory.CreateDirectory(root);
        var tmp = Path.Combine(root, $".tmp-{Guid.NewGuid():N}");
        string sha;
        try
        {
            using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var o = File.Create(tmp))
            {
                var buf = new byte[81920];
                int n;
                while ((n = await content.ReadAsync(buf, ct)) > 0)
                {
                    h.AppendData(buf, 0, n);
                    await o.WriteAsync(buf.AsMemory(0, n), ct);
                }
            }
            sha = Convert.ToHexStringLower(h.GetHashAndReset());
            var dest = PathFor(sha);
            if (File.Exists(dest)) return sha; // dédupliqué
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(tmp, dest);
            return sha;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    private static bool IsHex(string s) =>
        s.Length == 64 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
