using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using RungVault.Domain;
using RungVault.Infrastructure;

namespace RungVault.Api;

public enum Need { Read, Write, Approve, Admin }

/// <summary>Per-request authorization: role checks and per-customer access, enforced server-side.</summary>
public sealed class Authz(IHttpContextAccessor http, RungVaultDb db, AuthService auth)
{
    private AppUser? _user;
    private bool _loaded;
    private HashSet<Guid>? _reach;
    private HashSet<Guid>? _allowed;
    private SiteScope _scope = SiteScope.Open;

    public async Task<AppUser?> UserAsync()
    {
        if (_loaded) return _user;
        _loaded = true;
        var id = http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(id, out var g))
        {
            _user = await db.Users.SingleOrDefaultAsync(u => u.Id == g && u.IsActive);
            // A browser session ends when the password changes; device tokens have no such claim and are unaffected.
            var principal = http.HttpContext!.User;
            if (_user is not null && principal.FindFirstValue("device") is null && (principal.FindFirstValue("pwd") ?? "0") != AuthService.Stamp(_user).ToString()) _user = null;
            if (_user is not null)
            {
                _reach = await auth.AllowedClientsAsync(_user);
                _scope = await auth.SiteScopeAsync(_user);
                // Customers open only in part are left out of the whole-customer rules (sync, packs, merges): those never cover a partial customer.
                _allowed = _reach is null ? null : _reach.Where(c => !_scope.IsRestricted(c)).ToHashSet();
            }
        }
        return _user;
    }

    /// <summary>Customers the user may see in full; null means all. A customer limited to some sites is not in this set.</summary>
    public HashSet<Guid>? Allowed => _allowed;
    /// <summary>Every customer the user may see at least in part; null means all.</summary>
    public HashSet<Guid>? Reach => _reach;
    public SiteScope Scope => _scope;

    /// <summary>Returns an error result if the request must be refused; null when allowed. Unknown or out-of-scope customers read as 404.</summary>
    public async Task<IResult?> CheckAsync(Need need, Guid? clientId = null, bool clientRequired = false)
    {
        var u = await UserAsync();
        if (u is null) return Results.Unauthorized();
        if (u.MustChangePassword) return Results.Json(new { code = "password_change_required", message = "Choose a new password before continuing." }, statusCode: StatusCodes.Status403Forbidden);
        var ok = need switch
        {
            Need.Read => true,
            Need.Write => u.Role != Role.ReadOnly,
            Need.Approve => u.Role is Role.Admin or Role.Engineering,
            _ => u.Role == Role.Admin,
        };
        if (!ok) return Results.StatusCode(StatusCodes.Status403Forbidden);
        if (clientRequired && clientId is null) return Results.NotFound();
        if (clientId is { } c && _reach is not null && !_reach.Contains(c)) return Results.NotFound();
        return null;
    }

    /// <summary>The customer of a site, or null when it does not exist or the user may not see that site.</summary>
    public async Task<Guid?> ClientOfSite(Guid id)
    {
        await UserAsync();
        var s = await db.Sites.Where(x => x.Id == id).Select(x => new { x.ClientId, SiteId = x.Id }).FirstOrDefaultAsync();
        return s is not null && _scope.Sees(s.ClientId, s.SiteId) ? s.ClientId : null;
    }
    /// <summary>A class, not a tuple: EF Core cannot compare nullable value tuples on PostgreSQL.</summary>
    private sealed record SiteRef(Guid ClientId, Guid SiteId);
    private async Task<Guid?> Visible(IQueryable<SiteRef> q)
    {
        await UserAsync();
        var r = await q.FirstOrDefaultAsync();
        return r is not null && _scope.Sees(r.ClientId, r.SiteId) ? r.ClientId : null;
    }
    public Task<Guid?> ClientOfPanel(Guid id) =>
        Visible(from p in db.Panels join s in db.Sites on p.SiteId equals s.Id where p.Id == id select new SiteRef(s.ClientId, s.Id));
    public Task<Guid?> ClientOfEquipment(Guid id) =>
        Visible(from e in db.Equipment
                join p in db.Panels on e.PanelId equals p.Id
                join s in db.Sites on p.SiteId equals s.Id
                where e.Id == id
                select new SiteRef(s.ClientId, s.Id));
    public Task<Guid?> ClientOfItem(Guid id) =>
        Visible(from i in db.Items
                join e in db.Equipment on i.EquipmentId equals e.Id
                join p in db.Panels on e.PanelId equals p.Id
                join s in db.Sites on p.SiteId equals s.Id
                where i.Id == id
                select new SiteRef(s.ClientId, s.Id));
    public Task<Guid?> ClientOfVersion(Guid id) =>
        Visible(from v in db.Versions
                join i in db.Items on v.ItemId equals i.Id
                join e in db.Equipment on i.EquipmentId equals e.Id
                join p in db.Panels on e.PanelId equals p.Id
                join s in db.Sites on p.SiteId equals s.Id
                where v.Id == id
                select new SiteRef(s.ClientId, s.Id));
    public async Task<Guid?> ClientOfClient(Guid id) => await db.Clients.AnyAsync(c => c.Id == id) ? id : null;
}
