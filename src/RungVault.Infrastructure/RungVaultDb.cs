using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class RungVaultDb(DbContextOptions<RungVaultDb> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Client>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
    }
}
