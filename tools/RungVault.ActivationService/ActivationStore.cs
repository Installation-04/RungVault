using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace RungVault.ActivationService;

public sealed record CodeRow(
    long Id, string CustomerRef, string Plan, string Tier, string Edition, string Kind, string Modules,
    int? Users, int? Clients, int? Devices, string? ExpiresOn, string? MaintenanceUntil, int MaxActivations,
    bool Revoked, string CreatedAt, string? OrderId, int Activations, int? Concurrent = null);

public sealed record ActivationRow(long Id, long CodeId, string InstallationId, string LicenseId, string Edition, string Version, string Ip, string At);

public enum ActivateOutcome { Ok, UnknownCode, Revoked, WrongEdition, TooManyInstallations }

/// <summary>
/// The codes sold and the activations made, in one SQLite file. Codes are stored only as SHA-256 hashes: a leaked database
/// does not reveal them, and the plain code is shown once, when it is created. One instance of the service owns the file.
/// </summary>
public sealed class ActivationStore
{
    private readonly string _cs;
    private readonly object _gate = new();

    public ActivationStore(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS codes (
              id INTEGER PRIMARY KEY, code_hash TEXT NOT NULL UNIQUE, customer_ref TEXT NOT NULL, plan TEXT NOT NULL,
              tier TEXT NOT NULL, edition TEXT NOT NULL, kind TEXT NOT NULL, modules TEXT NOT NULL,
              users INTEGER, clients INTEGER, devices INTEGER, expires_on TEXT, maintenance_until TEXT,
              max_activations INTEGER NOT NULL, revoked INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL, order_id TEXT UNIQUE);
            CREATE TABLE IF NOT EXISTS activations (
              id INTEGER PRIMARY KEY, code_id INTEGER NOT NULL REFERENCES codes(id), installation_id TEXT NOT NULL,
              license_id TEXT NOT NULL, edition TEXT NOT NULL, version TEXT NOT NULL, ip TEXT NOT NULL, at TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_act_code ON activations(code_id, installation_id);
            """);
        // Databases created before floating licenses have no "concurrent" column.
        using var info = c.CreateCommand();
        info.CommandText = "SELECT COUNT(*) FROM pragma_table_info('codes') WHERE name='concurrent'";
        if (Convert.ToInt64(info.ExecuteScalar()) == 0) Exec(c, "ALTER TABLE codes ADD COLUMN concurrent INTEGER");
    }

    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }

    private static void Exec(SqliteConnection c, string sql, params (string, object?)[] p)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Upper case, without spaces or dashes: what a person may type in any form.</summary>
    public static string Normalize(string code) => new string(code.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(code))));

    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no I, L, O, 0, 1

    /// <summary>A new random code such as 7KQ2-M9XD-4TRB-HC6W (about 79 bits).</summary>
    public static string NewCode()
    {
        var chars = new char[16];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var s = new string(chars);
        return $"{s[..4]}-{s[4..8]}-{s[8..12]}-{s[12..]}";
    }

    public sealed record NewCodeSpec(string CustomerRef, string Plan, Plan Terms, DateOnly Today, string? OrderId);

    /// <summary>Creates a code. With an order id, creating again for the same order returns null (the webhook is idempotent).</summary>
    public string? CreateCode(NewCodeSpec s)
    {
        lock (_gate)
        {
            using var c = Open();
            if (s.OrderId is not null)
            {
                using var q = c.CreateCommand();
                q.CommandText = "SELECT 1 FROM codes WHERE order_id=$o";
                q.Parameters.AddWithValue("$o", s.OrderId);
                if (q.ExecuteScalar() is not null) return null;
            }
            var code = NewCode();
            var t = s.Terms;
            string? expires = t.Kind == "subscription" && t.TermMonths is { } m ? s.Today.AddMonths(m).ToString("yyyy-MM-dd") : null;
            string? maint = t.Kind != "subscription" && t.MaintenanceMonths is { } mm ? s.Today.AddMonths(mm).ToString("yyyy-MM-dd") : null;
            Exec(c, """
                INSERT INTO codes(code_hash,customer_ref,plan,tier,edition,kind,modules,users,clients,devices,expires_on,maintenance_until,max_activations,created_at,order_id,concurrent)
                VALUES($h,$cr,$pl,$ti,$ed,$ki,$mo,$us,$cl,$de,$ex,$ma,$mx,$ca,$or,$co)
                """,
                ("$h", Hash(code)), ("$cr", s.CustomerRef), ("$pl", s.Plan), ("$ti", t.Tier), ("$ed", t.Edition), ("$ki", t.Kind),
                ("$mo", string.Join(',', t.Modules)), ("$us", t.Users), ("$cl", t.Clients), ("$de", t.Devices), ("$ex", expires),
                ("$ma", maint), ("$mx", t.MaxActivations), ("$ca", DateTimeOffset.UtcNow.ToString("O")), ("$or", s.OrderId), ("$co", t.Concurrent));
            return code;
        }
    }

    private static CodeRow Read(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6),
        r.IsDBNull(7) ? null : r.GetInt32(7), r.IsDBNull(8) ? null : r.GetInt32(8), r.IsDBNull(9) ? null : r.GetInt32(9),
        r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? null : r.GetString(11), r.GetInt32(12), r.GetInt32(13) != 0,
        r.GetString(14), r.IsDBNull(15) ? null : r.GetString(15), r.GetInt32(16), r.IsDBNull(17) ? null : r.GetInt32(17));

    private const string Select = """
        SELECT c.id,c.customer_ref,c.plan,c.tier,c.edition,c.kind,c.modules,c.users,c.clients,c.devices,c.expires_on,c.maintenance_until,
               c.max_activations,c.revoked,c.created_at,c.order_id,(SELECT COUNT(DISTINCT installation_id) FROM activations a WHERE a.code_id=c.id),c.concurrent
        FROM codes c
        """;

    public List<CodeRow> List()
    {
        lock (_gate)
        {
            using var c = Open();
            using var q = c.CreateCommand();
            q.CommandText = Select + " ORDER BY c.id DESC";
            using var r = q.ExecuteReader();
            var rows = new List<CodeRow>();
            while (r.Read()) rows.Add(Read(r));
            return rows;
        }
    }

    public CodeRow? Get(long id) => List().FirstOrDefault(x => x.Id == id);

    public bool SetRevoked(long id, bool revoked)
    {
        lock (_gate)
        {
            using var c = Open();
            using var q = c.CreateCommand();
            q.CommandText = "UPDATE codes SET revoked=$r WHERE id=$i";
            q.Parameters.AddWithValue("$r", revoked ? 1 : 0);
            q.Parameters.AddWithValue("$i", id);
            return q.ExecuteNonQuery() > 0;
        }
    }

    public List<ActivationRow> Activations(long codeId)
    {
        lock (_gate)
        {
            using var c = Open();
            using var q = c.CreateCommand();
            q.CommandText = "SELECT id,code_id,installation_id,license_id,edition,version,ip,at FROM activations WHERE code_id=$c ORDER BY id";
            q.Parameters.AddWithValue("$c", codeId);
            using var r = q.ExecuteReader();
            var rows = new List<ActivationRow>();
            while (r.Read()) rows.Add(new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7)));
            return rows;
        }
    }

    /// <summary>License ids ever issued under revoked codes: what a revocation list must carry.</summary>
    public List<string> RevokedLicenseIds()
    {
        lock (_gate)
        {
            using var c = Open();
            using var q = c.CreateCommand();
            q.CommandText = "SELECT DISTINCT a.license_id FROM activations a JOIN codes c ON c.id=a.code_id WHERE c.revoked=1 ORDER BY 1";
            using var r = q.ExecuteReader();
            var ids = new List<string>();
            while (r.Read()) ids.Add(r.GetString(0));
            return ids;
        }
    }

    /// <summary>
    /// Records an activation and returns the license id to sign. The same installation always gets the same license id back
    /// (re-activation is free); a new installation counts against the code's allowance.
    /// </summary>
    public (ActivateOutcome Outcome, CodeRow? Code, string? LicenseId) Activate(string code, string installationId, string edition, string version, string ip)
    {
        lock (_gate)
        {
            using var c = Open();
            using var q = c.CreateCommand();
            q.CommandText = Select + " WHERE c.code_hash=$h";
            q.Parameters.AddWithValue("$h", Hash(code));
            CodeRow? row;
            using (var r = q.ExecuteReader()) row = r.Read() ? Read(r) : null;
            if (row is null) return (ActivateOutcome.UnknownCode, null, null);
            if (row.Revoked) return (ActivateOutcome.Revoked, row, null);
            if (row.Edition != "any" && row.Edition != edition) return (ActivateOutcome.WrongEdition, row, null);

            string? licenseId = null;
            using (var f = c.CreateCommand())
            {
                f.CommandText = "SELECT license_id FROM activations WHERE code_id=$c AND installation_id=$i LIMIT 1";
                f.Parameters.AddWithValue("$c", row.Id);
                f.Parameters.AddWithValue("$i", installationId);
                licenseId = f.ExecuteScalar() as string;
            }
            if (licenseId is null && row.Activations >= row.MaxActivations) return (ActivateOutcome.TooManyInstallations, row, null);
            licenseId ??= Guid.CreateVersion7().ToString();
            Exec(c, "INSERT INTO activations(code_id,installation_id,license_id,edition,version,ip,at) VALUES($c,$i,$l,$e,$v,$p,$a)",
                ("$c", row.Id), ("$i", installationId), ("$l", licenseId), ("$e", edition), ("$v", version), ("$p", ip), ("$a", DateTimeOffset.UtcNow.ToString("O")));
            return (ActivateOutcome.Ok, row, licenseId);
        }
    }
}
