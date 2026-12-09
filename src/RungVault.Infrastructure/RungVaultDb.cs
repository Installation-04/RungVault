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
    public DbSet<UserSiteAccess> UserSiteAccess => Set<UserSiteAccess>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<EquipmentAttachment> Attachments => Set<EquipmentAttachment>();
    public DbSet<UploadSession> UploadSessions => Set<UploadSession>();
    public DbSet<ReviewComment> ReviewComments => Set<ReviewComment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Handover> Handovers => Set<Handover>();
    public DbSet<HandoverVersion> HandoverVersions => Set<HandoverVersion>();
    public DbSet<HandoverAttachment> HandoverAttachments => Set<HandoverAttachment>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<ChangeLogEntry> ChangeLog => Set<ChangeLogEntry>();
    public DbSet<SyncConflict> Conflicts => Set<SyncConflict>();
    public DbSet<MetadataConflict> MetadataConflicts => Set<MetadataConflict>();
    public DbSet<SyncBase> SyncBases => Set<SyncBase>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<AppliedOperation> Operations => Set<AppliedOperation>();

    /// <summary>The audit trail is append-only: updates and deletes are refused.</summary>
    private void GuardAudit()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("The audit trail is append-only.");
    }

    /// <summary>Set while applying changes received from a server, so they are not sent back.</summary>
    public bool SuppressChangeLog { get; set; }

    public static string? SyncTypeName(object e) => e switch
    {
        Client => "Client",
        Site => "Site",
        Zone => "Zone",
        Panel => "Panel",
        Domain.Equipment => "Equipment",
        VersionedItem => "Item",
        ItemVersion => "Version",
        EquipmentAttachment => "Attachment",
        ReviewComment => "Comment",
        _ => null,
    };

    private void RecordChanges()
    {
        GuardAudit();
        if (SuppressChangeLog) return;
        ChangeTracker.DetectChanges();
        var seen = new HashSet<(string, Guid)>();
        foreach (var e in ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToList())
        {
            if (SyncTypeName(e.Entity) is not { } type) continue;
            var id = (Guid)e.Property("Id").CurrentValue!;
            if (seen.Add((type, id))) ChangeLog.Add(new ChangeLogEntry { EntityType = type, EntityId = id });
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) { RecordChanges(); return base.SaveChanges(acceptAllChangesOnSuccess); }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    { RecordChanges(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }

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
            // Not unique: two branches created offline may briefly share a number until the server renumbers one.
            e.HasIndex(x => new { x.ItemId, x.Number });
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
            e.HasIndex(x => x.VersionId);
            e.HasQueryFilter(x => x.DeletedAt == null);
        });
        b.Entity<ReviewComment>(e => { e.HasKey(x => x.Id); e.Property(x => x.Text).IsRequired(); e.HasIndex(x => x.VersionId); });
        b.Entity<Notification>(e => { e.HasKey(x => x.Id); e.Property(x => x.Kind).IsRequired().HasMaxLength(50); e.HasIndex(x => x.UserId); });
        b.Entity<Handover>(e => { e.HasKey(x => x.Id); e.Property(x => x.Note).IsRequired(); e.HasIndex(x => x.ToUserId); e.HasIndex(x => x.FromUserId); });
        b.Entity<HandoverVersion>(e => e.HasKey(x => new { x.HandoverId, x.VersionId }));
        b.Entity<HandoverAttachment>(e => e.HasKey(x => new { x.HandoverId, x.AttachmentId }));
        b.Entity<Device>(e => { e.HasKey(x => x.Id); e.Property(x => x.Name).IsRequired().HasMaxLength(200); e.Property(x => x.TokenHash).IsRequired().HasMaxLength(64); });
        b.Entity<ChangeLogEntry>(e => { e.HasKey(x => x.Seq); e.Property(x => x.Seq).ValueGeneratedOnAdd(); e.Property(x => x.EntityType).IsRequired().HasMaxLength(20); e.HasIndex(x => x.EntityId); });
        b.Entity<SyncConflict>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.ItemId); });
        b.Entity<MetadataConflict>(e => { e.HasKey(x => x.Id); e.Property(x => x.EntityType).IsRequired().HasMaxLength(20); e.Property(x => x.Field).IsRequired().HasMaxLength(50); e.HasIndex(x => x.EntityId); });
        b.Entity<SyncBase>(e => { e.HasKey(x => new { x.EntityType, x.EntityId }); e.Property(x => x.EntityType).HasMaxLength(20); e.Property(x => x.Json).IsRequired(); });
        b.Entity<SyncState>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.ServerUrl).IsRequired().HasMaxLength(500); });
        b.Entity<UploadSession>(e => { e.HasKey(x => x.Id); e.Property(x => x.FileName).IsRequired().HasMaxLength(500); });
        b.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        });
        b.Entity<UserClientAccess>(e => e.HasKey(x => new { x.UserId, x.ClientId }));
        b.Entity<UserSiteAccess>(e => { e.HasKey(x => new { x.UserId, x.SiteId }); e.HasIndex(x => x.ClientId); });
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
