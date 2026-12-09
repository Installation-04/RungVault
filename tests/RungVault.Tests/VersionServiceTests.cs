using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Tests;

public sealed class VersionServiceTests : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rv-" + Guid.NewGuid().ToString("N"));
    private readonly RungVaultDb _db;
    private readonly VersionService _svc;

    public VersionServiceTests()
    {
        _conn.Open();
        _db = new RungVaultDb(new DbContextOptionsBuilder<RungVaultDb>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _svc = new VersionService(_db, new DiskBlobStore(_dir));
    }

    public void Dispose()
    {
        _db.Dispose(); _conn.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private async Task<VersionedItem> NewItem()
    {
        var c = new Client { Name = "Customer A" }; _db.Clients.Add(c);
        var s = new Site { ClientId = c.Id, Name = "Plant 1" }; _db.Sites.Add(s);
        var p = new Panel { SiteId = s.Id, Name = "P1" }; _db.Panels.Add(p);
        var e = new Equipment { PanelId = p.Id, Name = "PLC-01", Type = "plc" }; _db.Equipment.Add(e);
        var i = new VersionedItem { EquipmentId = e.Id, Name = "Line1.ACD" }; _db.Items.Add(i);
        await _db.SaveChangesAsync();
        return i;
    }

    private static MemoryStream Bytes(string s) => new(Encoding.UTF8.GetBytes(s));

    [Fact]
    public async Task Versions_are_numbered_and_chained()
    {
        var i = await NewItem();
        var v1 = await _svc.AddVersionAsync(i.Id, Bytes("one"), "Line1.ACD", "first", Guid.Empty, Ids.New());
        var v2 = await _svc.AddVersionAsync(i.Id, Bytes("two"), "Line1.ACD", "second", Guid.Empty, Ids.New());
        Assert.Equal(1, v1.Number);
        Assert.Equal(2, v2.Number);
        Assert.Equal(v1.Id, v2.ParentVersionId);
        Assert.Equal(v2.Id, (await _db.Items.SingleAsync(x => x.Id == i.Id)).CurrentVersionId);
    }

    [Fact]
    public async Task Comment_is_mandatory()
    {
        var i = await NewItem();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _svc.AddVersionAsync(i.Id, Bytes("x"), "a.cfg", "  ", Guid.Empty, Ids.New()));
    }

    [Fact]
    public async Task Replaying_an_operation_is_a_noop()
    {
        var i = await NewItem();
        var op = Ids.New();
        var a = await _svc.AddVersionAsync(i.Id, Bytes("x"), "a.cfg", "c", Guid.Empty, op);
        var b = await _svc.AddVersionAsync(i.Id, Bytes("x"), "a.cfg", "c", Guid.Empty, op);
        Assert.Equal(a.Id, b.Id);
        Assert.Equal(1, await _db.Versions.CountAsync());
    }

    [Fact]
    public async Task Identical_content_is_stored_once_and_original_name_kept()
    {
        var i = await NewItem();
        var a = await _svc.AddVersionAsync(i.Id, Bytes("same"), @"C:\x\..\evil\a.L5X", "c1", Guid.Empty, Ids.New());
        var b = await _svc.AddVersionAsync(i.Id, Bytes("same"), "b.L5X", "c2", Guid.Empty, Ids.New());
        Assert.Equal(a.Sha256, b.Sha256);
        Assert.Equal("a.L5X", a.OriginalName);
        Assert.Single(Directory.GetFiles(_dir, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Format_registry_knows_vendors_and_tolerates_unknown()
    {
        Assert.Equal("Rockwell", FormatRegistry.Find("x.ACD")!.Manufacturer);
        Assert.Equal("Siemens", FormatRegistry.Find("proj.zap18")!.Manufacturer);
        Assert.True(FormatRegistry.Find("a.L5X")!.IsText);
        Assert.Equal("ABB", FormatRegistry.Find("d.dcparamsbak")!.Manufacturer);
        Assert.False(FormatRegistry.Find("p.pwp")!.Verified);
        Assert.Contains("instrument", EquipmentTypes.BuiltIn);
        Assert.Null(FormatRegistry.Find("whatever.xyz"));
    }
}
