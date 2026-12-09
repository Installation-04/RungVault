using System.Security.Cryptography;
using System.Text;

namespace RungVault.Infrastructure;

/// <summary>Time-based one-time passwords, RFC 6238 (HMAC-SHA1, 6 digits, 30 seconds), compatible with the usual authenticator apps.</summary>
public static class Totp
{
    public const int Digits = 6;
    public const int StepSeconds = 30;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder(); int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>(); int buffer = 0, bits = 0;
        foreach (var c in text.Trim().Replace(" ", "").TrimEnd('=').ToUpperInvariant())
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Not a base32 secret.");
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)((buffer >> (bits - 8)) & 255)); bits -= 8; }
        }
        return [.. bytes];
    }

    public static long StepOf(DateTimeOffset t) => t.ToUnixTimeSeconds() / StepSeconds;

    public static string Code(string secret, long step)
    {
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var h = HMACSHA1.HashData(FromBase32(secret), counter);
        var o = h[^1] & 0x0f;
        var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (bin % 1_000_000).ToString().PadLeft(Digits, '0');
    }

    /// <summary>The step of the accepted code (one step of clock drift either way), or null. A step at or before <paramref name="lastUsedStep"/> is refused.</summary>
    public static long? Verify(string secret, string? code, DateTimeOffset now, long lastUsedStep)
    {
        code = code?.Replace(" ", "").Trim();
        if (code is null || code.Length != Digits || !code.All(char.IsAsciiDigit)) return null;
        var current = StepOf(now);
        for (var s = current - 1; s <= current + 1; s++)
            if (s > lastUsedStep && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(code))) return s;
        return null;
    }

    public static string Uri(string account, string secret) =>
        $"otpauth://totp/RungVault:{System.Uri.EscapeDataString(account)}?secret={secret}&issuer=RungVault&digits={Digits}&period={StepSeconds}";
}
