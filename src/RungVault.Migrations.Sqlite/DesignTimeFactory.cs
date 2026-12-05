using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RungVault.Infrastructure;

namespace RungVault.Migrations.Sqlite;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RungVaultDb>
{
    public RungVaultDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<RungVaultDb>()
        .UseSqlite("Data Source=design.db", b => b.MigrationsAssembly(typeof(DesignTimeFactory).Assembly.GetName().Name)).Options);
}
