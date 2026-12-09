namespace RungVault.Infrastructure.Backup;

public static class BackupFormat
{
    public const string Name = "rungvault-backup";
    public const int FormatVersion = 1;
    /// <summary>Provider-independent schema version. Bump it with every model-changing migration (a test enforces it).</summary>
    public const int SchemaVersion = 10;
    public const string Extension = ".rvbackup";
}

public sealed record ManifestTable(string Name, long Rows, string Sha256);
public sealed record ManifestBlob(string Sha256, long Size);

public sealed record BackupManifest(
    string Format, int FormatVersion, int SchemaVersion, string AppVersion, string SourceProvider,
    DateTimeOffset CreatedAt, List<ManifestTable> Tables, List<ManifestBlob> Blobs, string? AuditLastHash);

public sealed record BackupSummary(
    DateTimeOffset CreatedAt, string SourceProvider, int SchemaVersion, string AppVersion,
    long TotalRows, int BlobCount, long BlobBytes, Dictionary<string, long> Rows);

public sealed record BackupInfo(string Name, long Size, DateTimeOffset CreatedAt, bool Encrypted);

public enum BackupError { PasswordRequired, WrongPassword, Invalid, TooNew, NotFound }

public sealed class BackupException(BackupError code, string message) : Exception(message)
{
    public BackupError Code { get; } = code;
}

public sealed class BackupOptions
{
    public required string Dir { get; init; }
    public bool Enabled { get; init; }
    public string TimeOfDay { get; init; } = "02:00";
    public int Keep { get; init; } = 14;
    public string? Password { get; init; }
    public string Provider { get; init; } = "sqlite";
}
