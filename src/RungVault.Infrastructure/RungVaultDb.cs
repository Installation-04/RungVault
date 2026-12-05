using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

public sealed class RungVaultDb(DbContextOptions<RungVaultDb> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<Panel> Panels => Set<Panel>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<VersionedItem> Items => Set<VersionedItem>();
    public DbSet<ItemVersion> Versions => Set<ItemVersion>();
    public DbSet<AppliedOperation> Operations => Set<AppliedOperation>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Client>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
        b.Entity<Site>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(200); e.HasIndex(x => x.ClientId); e.HasQueryFilter(x => x.DeletedAt == null); });
        b.Entity<Zone>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(200); e.HasIndex(x => x.SiteId); e.HasQueryFilter(x => x.DeletedAt == null); });
        b.Entity<Panel>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(200); e.HasIndex(x => x.SiteId); e.HasQueryFilter(x => x.DeletedAt == null); });
        b.Entity<Equipment>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(200); e.Property(x => x.Type).IsRequired().HasMaxLength(50); e.HasIndex(x => x.PanelId); e.HasQueryFilter(x => x.DeletedAt == null); });
        b.Entity<VersionedItem>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(300); e.HasIndex(x => x.EquipmentId); e.HasQueryFilter(x => x.DeletedAt == null); });
        b.Entity<ItemVersion>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Comment).IsRequired();
            e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.OriginalName).IsRequired().HasMaxLength(500);
            e.HasIndex(x => new { x.ItemId, x.Number }).IsUnique();
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
        b.Entity<AppliedOperation>(e => e.HasKey(x => x.OperationId));
    }
}
