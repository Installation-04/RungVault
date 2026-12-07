using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;

namespace RungVault.Infrastructure;

/// <summary>What is synchronized, in dependency order, and how rows map to customers.</summary>
public static class SyncModel
{
    public static readonly string[] Order = ["Client", "Site", "Zone", "Panel", "Equipment", "Item", "Version", "Attachment", "Comment"];
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int Protocol = 2;

    /// <summary>Fields that can be edited after creation and are merged field by field. Everything else is fixed at creation.</summary>
    public static readonly Dictionary<string, string[]> Fields = new()
    {
        ["Client"] = ["Name", "DeletedAt"],
        ["Site"] = ["Name", "Address", "DeletedAt"],
        ["Zone"] = ["Name", "DeletedAt"],
        ["Panel"] = ["Name", "ZoneId", "DeletedAt"],
        ["Equipment"] = ["Name", "Type", "Manufacturer", "Model", "CatalogNumber", "SerialNumber", "Firmware", "IpAddress", "SubnetMask", "Gateway", "Vlan", "RequiredSoftware", "RequiredSoftwareVersion", "Notes", "DeletedAt"],
        ["Item"] = ["Name", "DeletedAt"],
        ["Version"] = ["State", "DeletedAt"],
        ["Attachment"] = ["DeletedAt"],
    };

    private static System.Reflection.PropertyInfo Prop(object e, string f) => e.GetType().GetProperty(f)!;
    public static string ValueJson(object e, string f) => JsonSerializer.Serialize(Prop(e, f).GetValue(e), Json);
    /// <summary>Comparison key: deletion times are not compared, only whether the row is deleted.</summary>
    public static string KeyOf(object e, string f) => f == "DeletedAt" ? (Prop(e, f).GetValue(e) is null ? "live" : "deleted") : ValueJson(e, f);
    public static object? GetValue(object e, string f) => Prop(e, f).GetValue(e);
    public static void SetValue(object e, string f, object? v) => Prop(e, f).SetValue(e, v);
    /// <summary>Editable fields of a type; append-only types (comments) have none.</summary>
    public static string[] FieldsOf(string type) => Fields.GetValueOrDefault(type) ?? [];
    public static Dictionary<string, string> Keys(string type, object e) => FieldsOf(type).ToDictionary(f => f, f => KeyOf(e, f));
    public static void CopyField(object from, object to, string f) => Prop(to, f).SetValue(to, Prop(from, f).GetValue(from));
    public static void SetFromJson(object e, string f, string? json) =>
        Prop(e, f).SetValue(e, json is null ? null : JsonSerializer.Deserialize(json, Prop(e, f).PropertyType, Json));

    /// <summary>True when any mergeable field differs between the two rows.</summary>
    public static bool DiffersInTracked(string type, object a, object b) => FieldsOf(type).Any(f => KeyOf(a, f) != KeyOf(b, f));

    public static Type TypeOf(string name) => name switch
    {
        "Client" => typeof(Client),
        "Site" => typeof(Site),
        "Zone" => typeof(Zone),
        "Panel" => typeof(Panel),
        "Equipment" => typeof(Equipment),
        "Item" => typeof(VersionedItem),
        "Version" => typeof(ItemVersion),
        "Attachment" => typeof(EquipmentAttachment),
        "Comment" => typeof(ReviewComment),
        _ => throw new ArgumentException($"Unknown sync type {name}"),
    };

    /// <summary>Loads rows (soft-deleted ones included) by id.</summary>
    public static async Task<Dictionary<Guid, object>> LoadAsync(RungVaultDb db, string type, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var r = new Dictionary<Guid, object>();
        switch (type)
        {
            case "Client": foreach (var x in await db.Clients.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Site": foreach (var x in await db.Sites.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Zone": foreach (var x in await db.Zones.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Panel": foreach (var x in await db.Panels.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Equipment": foreach (var x in await db.Equipment.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Item": foreach (var x in await db.Items.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Version": foreach (var x in await db.Versions.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Attachment": foreach (var x in await db.Attachments.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
            case "Comment": foreach (var x in await db.ReviewComments.Where(x => ids.Contains(x.Id)).ToListAsync(ct)) r[x.Id] = x; break;
        }
        return r;
    }

    public static async Task<List<Guid>> AllIdsAsync(RungVaultDb db, string type, CancellationToken ct) => type switch
    {
        "Client" => await db.Clients.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Site" => await db.Sites.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Zone" => await db.Zones.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Panel" => await db.Panels.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Equipment" => await db.Equipment.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Item" => await db.Items.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
        "Version" => await db.Versions.IgnoreQueryFilters().OrderBy(x => x.Number).Select(x => x.Id).ToListAsync(ct),
        "Comment" => await db.ReviewComments.Select(x => x.Id).ToListAsync(ct),
        _ => await db.Attachments.IgnoreQueryFilters().Select(x => x.Id).ToListAsync(ct),
    };

    /// <summary>Maps row ids to the customer they belong to (soft-deleted rows included).</summary>
    public static async Task<Dictionary<Guid, Guid>> ClientsOfAsync(RungVaultDb db, string type, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var sites = db.Sites.IgnoreQueryFilters();
        var panels = db.Panels.IgnoreQueryFilters();
        var equipment = db.Equipment.IgnoreQueryFilters();
        var items = db.Items.IgnoreQueryFilters();
        var q = type switch
        {
            "Client" => db.Clients.IgnoreQueryFilters().Where(c => ids.Contains(c.Id)).Select(c => new { Id = c.Id, Client = c.Id }),
            "Site" => sites.Where(s => ids.Contains(s.Id)).Select(s => new { Id = s.Id, Client = s.ClientId }),
            "Zone" => from z in db.Zones.IgnoreQueryFilters() join s in sites on z.SiteId equals s.Id where ids.Contains(z.Id) select new { Id = z.Id, Client = s.ClientId },
            "Panel" => from p in panels join s in sites on p.SiteId equals s.Id where ids.Contains(p.Id) select new { Id = p.Id, Client = s.ClientId },
            "Equipment" => from e in equipment join p in panels on e.PanelId equals p.Id join s in sites on p.SiteId equals s.Id where ids.Contains(e.Id) select new { Id = e.Id, Client = s.ClientId },
            "Item" => from i in items join e in equipment on i.EquipmentId equals e.Id join p in panels on e.PanelId equals p.Id join s in sites on p.SiteId equals s.Id where ids.Contains(i.Id) select new { Id = i.Id, Client = s.ClientId },
            "Version" => from v in db.Versions.IgnoreQueryFilters() join i in items on v.ItemId equals i.Id join e in equipment on i.EquipmentId equals e.Id join p in panels on e.PanelId equals p.Id join s in sites on p.SiteId equals s.Id where ids.Contains(v.Id) select new { Id = v.Id, Client = s.ClientId },
            "Attachment" => from a in db.Attachments.IgnoreQueryFilters() join e in equipment on a.EquipmentId equals e.Id join p in panels on e.PanelId equals p.Id join s in sites on p.SiteId equals s.Id where ids.Contains(a.Id) select new { Id = a.Id, Client = s.ClientId },
            "Comment" => from c in db.ReviewComments join v in db.Versions.IgnoreQueryFilters() on c.VersionId equals v.Id join i in items on v.ItemId equals i.Id join e in equipment on i.EquipmentId equals e.Id join p in panels on e.PanelId equals p.Id join s in sites on p.SiteId equals s.Id where ids.Contains(c.Id) select new { Id = c.Id, Client = s.ClientId },
            _ => throw new ArgumentException(type),
        };
        return (await q.ToListAsync(ct)).ToDictionary(x => x.Id, x => x.Client);
    }

    /// <summary>Items and customers flagged local-only never leave the machine.</summary>
    public static async Task<HashSet<Guid>> LocalOnlyClientsAsync(RungVaultDb db, CancellationToken ct) =>
        (await db.Clients.IgnoreQueryFilters().Where(c => c.LocalOnly).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
}
