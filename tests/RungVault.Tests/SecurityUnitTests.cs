using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public class SecurityUnitTests
{
    [Fact]
    public void Password_hash_is_argon2id_salted_and_verifies()
    {
        var a = PasswordHasher.Hash("a-long-password", memoryKb: 1024);
        var b = PasswordHasher.Hash("a-long-password", memoryKb: 1024);
        Assert.StartsWith("argon2id$", a);
        Assert.NotEqual(a, b);
        Assert.True(PasswordHasher.Verify("a-long-password", a));
        Assert.False(PasswordHasher.Verify("wrong", a));
        Assert.False(PasswordHasher.Verify("x", "garbage"));
    }

    [Fact]
    public async Task Audit_entries_cannot_be_updated_or_deleted_through_the_context()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using var db = new RungVaultDb(new DbContextOptionsBuilder<RungVaultDb>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var audit = new AuditService(db);
        await audit.LogAsync(null, "test.one");
        await audit.LogAsync(null, "test.two");

        var first = await db.Audit.OrderBy(a => a.Seq).FirstAsync();
        db.Audit.Remove(first);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Null(await audit.VerifyAsync());
    }
}
