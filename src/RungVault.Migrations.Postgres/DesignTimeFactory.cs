using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RungVault.Infrastructure;

namespace RungVault.Migrations.Postgres;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RungVaultDb>
{
    public RungVaultDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<RungVaultDb>()
        .UseNpgsql("Host=localhost;Database=design", b => b.MigrationsAssembly(typeof(DesignTimeFactory).Assembly.GetName().Name)).Options);
}
