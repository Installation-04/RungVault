namespace RungVault.Domain;

public sealed class Site : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid ClientId { get; init; }
    public required string Name { get; set; }
    public string? Address { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Optional level between Site and Panel.</summary>
public sealed class Zone : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid SiteId { get; init; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class Panel : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid SiteId { get; init; }
    public Guid? ZoneId { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>Extensible: built-in keys are plc, hmi, drive, instrument, managed_switch, other.</summary>
public static class EquipmentTypes
{
    public static readonly string[] BuiltIn = ["plc", "hmi", "drive", "instrument", "managed_switch", "other"];
}

public sealed class Equipment : ISoftDeletable
{
    public Guid Id { get; init; } = Ids.New();
    public required Guid PanelId { get; init; }
    public required string Name { get; set; }
    public string Type { get; set; } = "other";
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? CatalogNumber { get; set; }
    public string? SerialNumber { get; set; }
    public string? Firmware { get; set; }
    public string? IpAddress { get; set; }
    public string? SubnetMask { get; set; }
    public string? Gateway { get; set; }
    public int? Vlan { get; set; }
    public string? RequiredSoftware { get; set; }
    public string? RequiredSoftwareVersion { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
}
