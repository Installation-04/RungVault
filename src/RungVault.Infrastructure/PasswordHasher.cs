using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace RungVault.Infrastructure;

/// <summary>Argon2id password hashing. Format: argon2id$m$t$p$salt$hash (base64).</summary>
public static class PasswordHasher
{
    private const int MemoryKb = 19456, Iterations = 2, Parallelism = 1, SaltLen = 16, HashLen = 32;

    public static string Hash(string password, int memoryKb = MemoryKb)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLen);
        var hash = Derive(password, salt, memoryKb, Iterations, Parallelism);
        return $"argon2id${memoryKb}${Iterations}${Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var p = stored.Split('$');
        if (p.Length != 6 || p[0] != "argon2id") return false;
        var expected = Convert.FromBase64String(p[5]);
        var actual = Derive(password, Convert.FromBase64String(p[4]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static byte[] Derive(string password, byte[] salt, int memoryKb, int iterations, int parallelism)
    {
        using var a = new Argon2id(Encoding.UTF8.GetBytes(password))
        { Salt = salt, MemorySize = memoryKb, Iterations = iterations, DegreeOfParallelism = parallelism };
        return a.GetBytes(HashLen);
    }
}
