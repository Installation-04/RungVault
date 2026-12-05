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
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<UserClientAccess> UserAccess => Set<UserClientAccess>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<EquipmentAttachment> Attachments => Set<EquipmentAttachment>();
    public DbSet<UploadSession> UploadSessions => Set<UploadSession>();
    public DbSet<AppliedOperation> Operations => Set<AppliedOperation>();

    /// <summary>The audit trail is append-only: updates and deletes are refused.</summary>
    private void GuardAudit()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("The audit trail is append-only.");
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) { GuardAudit(); return base.SaveChanges(acceptAllChangesOnSuccess); }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    { GuardAudit(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }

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
        b.Entity<EquipmentAttachment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).IsRequired().HasMaxLength(20);
            e.Property(x => x.Sha256).IsRequired().HasMaxLength(64);
            e.Property(x => x.OriginalName).IsRequired().HasMaxLength(500);
            e.Property(x => x.MediaType).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.EquipmentId);
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
        b.Entity<UploadSession>(e => { e.HasKey(x => x.Id); e.Property(x => x.FileName).IsRequired().HasMaxLength(500); });
        b.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<UserClientAccess>(e => e.HasKey(x => new { x.UserId, x.ClientId }));
        b.Entity<AuditEntry>(e =>
        {
            e.HasKey(x => x.Seq);
            e.Property(x => x.Seq).ValueGeneratedOnAdd();
            e.Property(x => x.Hash).HasMaxLength(64);
            e.Property(x => x.PrevHash).HasMaxLength(64);
            e.HasIndex(x => x.EntityId);
        });
    }
}
