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
    private HashSet<Guid>? _allowed;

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
            if (_user is not null) _allowed = await auth.AllowedClientsAsync(_user);
        }
        return _user;
    }

    public HashSet<Guid>? Allowed => _allowed;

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
        if (clientId is { } c && _allowed is not null && !_allowed.Contains(c)) return Results.NotFound();
        return null;
    }

    public Task<Guid?> ClientOfSite(Guid id) => db.Sites.Where(s => s.Id == id).Select(s => (Guid?)s.ClientId).FirstOrDefaultAsync();
    public Task<Guid?> ClientOfPanel(Guid id) =>
        (from p in db.Panels join s in db.Sites on p.SiteId equals s.Id where p.Id == id select (Guid?)s.ClientId).FirstOrDefaultAsync();
    public Task<Guid?> ClientOfEquipment(Guid id) =>
        (from e in db.Equipment
         join p in db.Panels on e.PanelId equals p.Id
         join s in db.Sites on p.SiteId equals s.Id
         where e.Id == id
         select (Guid?)s.ClientId).FirstOrDefaultAsync();
    public Task<Guid?> ClientOfItem(Guid id) =>
        (from i in db.Items
         join e in db.Equipment on i.EquipmentId equals e.Id
         join p in db.Panels on e.PanelId equals p.Id
         join s in db.Sites on p.SiteId equals s.Id
         where i.Id == id
         select (Guid?)s.ClientId).FirstOrDefaultAsync();
    public Task<Guid?> ClientOfVersion(Guid id) =>
        (from v in db.Versions
         join i in db.Items on v.ItemId equals i.Id
         join e in db.Equipment on i.EquipmentId equals e.Id
         join p in db.Panels on e.PanelId equals p.Id
         join s in db.Sites on p.SiteId equals s.Id
         where v.Id == id
         select (Guid?)s.ClientId).FirstOrDefaultAsync();
    public async Task<Guid?> ClientOfClient(Guid id) => await db.Clients.AnyAsync(c => c.Id == id) ? id : null;
}
