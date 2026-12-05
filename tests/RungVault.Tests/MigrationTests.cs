using Microsoft.EntityFrameworkCore;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public class MigrationTests
{
    private static RungVaultDb Sqlite(string path) => new(new DbContextOptionsBuilder<RungVaultDb>()
        .UseSqlite($"Data Source={path}", b => b.MigrationsAssembly("RungVault.Migrations.Sqlite")).Options);

    private static RungVaultDb Postgres(string conn) => new(new DbContextOptionsBuilder<RungVaultDb>()
        .UseNpgsql(conn, b => b.MigrationsAssembly("RungVault.Migrations.Postgres")).Options);

    [Fact]
    public void Sqlite_migrations_apply_from_scratch_and_match_the_model()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rv-mig-{Guid.NewGuid():N}.db");
        try
        {
            using (var db = Sqlite(path))
            {
                db.Database.Migrate();
                Assert.False(db.Database.HasPendingModelChanges(), "Model changed: add a SQLite migration.");
                Assert.Empty(db.Database.GetPendingMigrations());
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }

    [Fact]
    public void Postgres_migrations_match_the_model()
    {
        using var db = Postgres("Host=unused;Database=unused");
        Assert.False(db.Database.HasPendingModelChanges(), "Model changed: add a PostgreSQL migration.");
    }

    /// <summary>Runs only when RV_TEST_POSTGRES points at a disposable server (CI provides one); uses its own throwaway database.</summary>
    [Fact]
    public async Task Postgres_migrations_apply_and_basic_writes_work()
    {
        var conn = Environment.GetEnvironmentVariable("RV_TEST_POSTGRES");
        if (string.IsNullOrEmpty(conn)) return;
        var b = new Npgsql.NpgsqlConnectionStringBuilder(conn) { Database = "rvmig_" + Guid.NewGuid().ToString("N") };
        using var db = Postgres(b.ConnectionString);
        await db.Database.MigrateAsync(); // creates the database
        try
        {
            var audit = new AuditService(db);
            await audit.LogAsync(null, "pg.one");
            await audit.LogAsync(null, "pg.two");
            Assert.Null(await audit.VerifyAsync());
            db.Clients.Add(new RungVault.Domain.Client { Name = "Customer A" });
            await db.SaveChangesAsync();
            Assert.Single(await db.Clients.ToListAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
