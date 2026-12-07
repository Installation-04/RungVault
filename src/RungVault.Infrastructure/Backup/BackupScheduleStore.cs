using System.Text.Json;

namespace RungVault.Infrastructure.Backup;

public sealed record BackupScheduleSettings(bool Enabled, string TimeOfDay, int Keep);

/// <summary>
/// The daily-backup schedule an administrator edits in the application. It lives in <c>schedule.json</c> inside the backup
/// folder and overrides the <c>RungVault:Backup:*</c> configuration. It is not part of a backup, so a restore never changes it.
/// The encryption password is never stored here: it stays in configuration (environment variable or secret).
/// </summary>
public sealed class BackupScheduleStore(BackupOptions options)
{
    private readonly object _gate = new();
    private string FilePath => Path.Combine(options.Dir, "schedule.json");

    public bool PasswordConfigured => !string.IsNullOrEmpty(options.Password);

    public static bool IsValid(BackupScheduleSettings s) =>
        TimeOnly.TryParseExact(s.TimeOfDay, "HH:mm", out _) && s.Keep is >= 1 and <= 365;

    public BackupScheduleSettings Current()
    {
        var fallback = new BackupScheduleSettings(options.Enabled, options.TimeOfDay, options.Keep);
        lock (_gate)
        {
            try
            {
                if (!File.Exists(FilePath)) return fallback;
                var s = JsonSerializer.Deserialize<BackupScheduleSettings>(File.ReadAllText(FilePath));
                return s is not null && IsValid(s) ? s : fallback;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return fallback; }
        }
    }

    public void Save(BackupScheduleSettings s)
    {
        if (!IsValid(s)) throw new ArgumentException("Invalid backup schedule.");
        lock (_gate)
        {
            Directory.CreateDirectory(options.Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }
}
