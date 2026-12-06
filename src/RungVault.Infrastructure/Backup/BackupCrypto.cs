using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace RungVault.Infrastructure.Backup;

/// <summary>
/// Streaming encryption for backup archives: Argon2id-derived key, AES-256-GCM in 1 MiB chunks.
/// Layout: "RVBK" | version(1) | salt(16) | memKb(4) | iterations(4) | parallelism(4) | noncePrefix(4) |
/// repeat { length(4) | ciphertext | tag(16) }. Each chunk authenticates its index and a final-chunk flag,
/// so reordering and truncation are detected.
/// </summary>
public static class BackupCrypto
{
    private static readonly byte[] Magic = "RVBK"u8.ToArray();
    private const int ChunkSize = 1 << 20, TagSize = 16, SaltSize = 16;
    public static int DefaultMemoryKb = 65536;

    public static bool IsEncrypted(string path)
    {
        using var f = File.OpenRead(path);
        var b = new byte[4];
        return f.Read(b, 0, 4) == 4 && b.AsSpan().SequenceEqual(Magic);
    }

    private static byte[] DeriveKey(string password, byte[] salt, int memKb, int iterations, int parallelism)
    {
        using var a = new Argon2id(Encoding.UTF8.GetBytes(password))
        { Salt = salt, MemorySize = memKb, Iterations = iterations, DegreeOfParallelism = parallelism };
        return a.GetBytes(32);
    }

    private static byte[] Nonce(byte[] prefix, long counter)
    {
        var n = new byte[12];
        prefix.CopyTo(n, 0);
        BinaryPrimitives.WriteInt64BigEndian(n.AsSpan(4), counter);
        return n;
    }

    private static byte[] Aad(long counter, bool final)
    {
        var a = new byte[9];
        BinaryPrimitives.WriteInt64BigEndian(a, counter);
        a[8] = (byte)(final ? 1 : 0);
        return a;
    }

    public static async Task EncryptAsync(Stream plain, Stream output, string password, CancellationToken ct = default)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var prefix = RandomNumberGenerator.GetBytes(4);
        int mem = DefaultMemoryKb, iter = 3, par = 1;
        var key = DeriveKey(password, salt, mem, iter, par);
        var header = new byte[4 + 1 + SaltSize + 12 + 4];
        Magic.CopyTo(header, 0); header[4] = 1; salt.CopyTo(header, 5);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(21), mem);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(25), iter);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(29), par);
        prefix.CopyTo(header, 33);
        await output.WriteAsync(header, ct);

        using var gcm = new AesGcm(key, TagSize);
        var cur = new byte[ChunkSize];
        var next = new byte[ChunkSize];
        var curLen = await ReadFullAsync(plain, cur, ct);
        long counter = 0;
        while (true)
        {
            var nextLen = curLen == ChunkSize ? await ReadFullAsync(plain, next, ct) : 0;
            var final = nextLen == 0;
            var ct1 = new byte[curLen];
            var tag = new byte[TagSize];
            gcm.Encrypt(Nonce(prefix, counter), cur.AsSpan(0, curLen), ct1, tag, Aad(counter, final));
            var len = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(len, curLen);
            await output.WriteAsync(len, ct); await output.WriteAsync(ct1, ct); await output.WriteAsync(tag, ct);
            if (final) break;
            (cur, next) = (next, cur); curLen = nextLen; counter++;
        }
        CryptographicOperations.ZeroMemory(key);
    }

    public static async Task DecryptAsync(Stream input, Stream plainOut, string password, CancellationToken ct = default)
    {
        var header = new byte[37];
        if (await ReadFullAsync(input, header, ct) != header.Length || !header.AsSpan(0, 4).SequenceEqual(Magic) || header[4] != 1)
            throw new BackupException(BackupError.Invalid, "Not a RungVault encrypted archive.");
        var salt = header.AsSpan(5, SaltSize).ToArray();
        var mem = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(21));
        var iter = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(25));
        var par = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(29));
        if (mem is < 8 or > 1_048_576 || iter is < 1 or > 50 || par is < 1 or > 16)
            throw new BackupException(BackupError.Invalid, "Unsupported encryption parameters.");
        var prefix = header.AsSpan(33, 4).ToArray();
        var key = DeriveKey(password, salt, mem, iter, par);
        using var gcm = new AesGcm(key, TagSize);
        var lenBuf = new byte[4];
        long counter = 0;
        try
        {
            while (true)
            {
                if (await ReadFullAsync(input, lenBuf, ct) != 4) throw new BackupException(BackupError.Invalid, "Truncated archive.");
                var len = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
                if (len < 0 || len > ChunkSize) throw new BackupException(BackupError.Invalid, "Corrupt archive.");
                var buf = new byte[len];
                var tag = new byte[TagSize];
                if (await ReadFullAsync(input, buf, ct) != len || await ReadFullAsync(input, tag, ct) != TagSize)
                    throw new BackupException(BackupError.Invalid, "Truncated archive.");
                var final = len < ChunkSize || input.Position == input.Length;
                var plain = new byte[len];
                try { gcm.Decrypt(Nonce(prefix, counter), buf, tag, plain, Aad(counter, final)); }
                catch (AuthenticationTagMismatchException)
                {
                    throw new BackupException(counter == 0 ? BackupError.WrongPassword : BackupError.Invalid,
                        counter == 0 ? "Wrong password or corrupted archive." : "The archive is corrupted or truncated.");
                }
                await plainOut.WriteAsync(plain, ct);
                if (final) break;
                counter++;
            }
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static async Task<int> ReadFullAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var total = 0;
        while (total < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}
