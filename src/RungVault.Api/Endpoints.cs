using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Backup;

namespace RungVault.Api;

public static class Endpoints
{
    public static void MapVaultEndpoints(this WebApplication app)
    {
        var pub = app.MapGroup("/api");
        var api = app.MapGroup("/api");

        // ---------- Setup and session ----------
        pub.MapGet("/setup", async (AuthService auth) => Results.Ok(new { needsSetup = await auth.NeedsSetupAsync() }));
        pub.MapPost("/setup", async (SetupDto d, AuthService auth, HttpContext ctx) =>
        {
            if (!await auth.NeedsSetupAsync()) return Results.Conflict("Already set up.");
            try
            {
                var u = await auth.CreateUserAsync(d.Username, d.DisplayName, d.Password, Role.Admin, null);
                await SignIn(ctx, u);
                return Results.Ok(Me(u));
            }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
        });
        pub.MapPost("/login", async (LoginDto d, AuthService auth, HttpContext ctx) =>
        {
            var (res, u) = await auth.LoginAsync(d.Username ?? "", d.Password ?? "");
            if (res == LoginResult.LockedOut) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            if (res != LoginResult.Ok) return Results.Unauthorized();
            await SignIn(ctx, u!);
            return Results.Ok(Me(u!));
        });
        pub.MapPost("/logout", async (HttpContext ctx) => { await ctx.SignOutAsync(); return Results.NoContent(); });
        pub.MapGet("/me", async (Authz z) => await z.UserAsync() is { } u ? Results.Ok(Me(u)) : Results.Unauthorized());

        // ---------- Users (administrator) ----------
        api.MapGet("/users", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var access = await db.UserAccess.ToListAsync();
            var users = await db.Users.OrderBy(u => u.Username).ToListAsync();
            return Results.Ok(users.Select(u => new
            {
                u.Id,
                u.Username,
                u.DisplayName,
                u.Email,
                Role = u.Role.ToString(),
                u.IsActive,
                ClientIds = access.Where(a => a.UserId == u.Id).Select(a => a.ClientId),
            }));
        });
        api.MapPost("/users", async (NewUserDto d, Authz z, AuthService auth) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (!Enum.TryParse<Role>(d.Role, true, out var role)) return Results.BadRequest("invalid role");
            try
            {
                var u = await auth.CreateUserAsync(d.Username, d.DisplayName, d.Password, role, await z.UserAsync(), d.ClientIds);
                return Results.Created($"/api/users/{u.Id}", Me(u));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return Results.BadRequest(e.Message); }
        });
        api.MapPost("/users/{id:guid}/access", async (Guid id, AccessDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (!await db.Users.AnyAsync(u => u.Id == id)) return Results.NotFound();
            db.UserAccess.RemoveRange(db.UserAccess.Where(a => a.UserId == id));
            foreach (var c in d.ClientIds.Distinct()) db.UserAccess.Add(new UserClientAccess { UserId = id, ClientId = c });
            await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "user.access", "user", id, details: $"{d.ClientIds.Count} customers");
            return Results.NoContent();
        });
        api.MapPost("/users/{id:guid}/active", async (Guid id, ActiveDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var admin = await z.UserAsync();
            if (admin!.Id == id && !d.Active) return Results.BadRequest("You cannot deactivate yourself.");
            var u = await db.Users.FindAsync(id);
            if (u is null) return Results.NotFound();
            u.IsActive = d.Active; await db.SaveChangesAsync();
            await audit.LogAsync(admin, d.Active ? "user.activate" : "user.deactivate", "user", id, details: u.Username);
            return Results.NoContent();
        });

        // ---------- Backup and restore (administrator) ----------
        static IResult BackupFail(BackupException e) => e.Code switch
        {
            BackupError.NotFound => Results.NotFound(e.Message),
            BackupError.PasswordRequired => Results.Json(new { code = "password_required", message = e.Message }, statusCode: 422),
            BackupError.WrongPassword => Results.Json(new { code = "wrong_password", message = e.Message }, statusCode: 422),
            BackupError.TooNew => Results.Json(new { code = "too_new", message = e.Message }, statusCode: 422),
            _ => Results.Json(new { code = "invalid", message = e.Message }, statusCode: 422),
        };
        api.MapGet("/backups", async (Authz z, BackupService b) =>
            await z.CheckAsync(Need.Admin) is { } deny ? deny : Results.Ok(b.List()));
        api.MapPost("/backups", async (BackupCreateDto d, Authz z, BackupService b, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var info = await b.CreateAsync("manual", d.Password);
            await audit.LogAsync(await z.UserAsync(), "backup.create", details: $"{info.Name}{(info.Encrypted ? " (encrypted)" : "")}");
            return Results.Created($"/api/backups/{info.Name}", info);
        });
        api.MapGet("/backups/{name}/download", async (string name, Authz z, BackupService b) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (!BackupService.IsValidName(name) || !File.Exists(b.PathOf(name))) return Results.NotFound();
            return Results.File(File.OpenRead(b.PathOf(name)), "application/octet-stream", name);
        });
        // Raw-body upload of an archive made elsewhere; it is stored with the other backups, then inspected and restored by name.
        api.MapPost("/backups/upload", async (HttpRequest req, Authz z, BackupService b, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var name = $"uploaded-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}{BackupFormat.Extension}";
            Directory.CreateDirectory(Path.GetDirectoryName(b.PathOf(name))!);
            await using (var f = File.Create(b.PathOf(name))) await req.Body.CopyToAsync(f);
            await audit.LogAsync(await z.UserAsync(), "backup.upload", details: name);
            return Results.Created($"/api/backups/{name}", b.List().First(x => x.Name == name));
        }).DisableAntiforgery();
        api.MapPost("/backups/{name}/inspect", async (string name, BackupPasswordDto d, Authz z, BackupService b) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            try { return Results.Ok(await b.InspectAsync(name, d.Password)); }
            catch (BackupException e) { return BackupFail(e); }
        });
        api.MapPost("/backups/{name}/restore", async (string name, BackupRestoreDto d, Authz z, BackupService b, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (d.Confirm != "RESTORE") return Results.BadRequest("Confirmation required: send confirm = \"RESTORE\".");
            var admin = await z.UserAsync();
            try
            {
                var (summary, safety) = await b.RestoreAsync(name, d.Password);
                // The audit trail was replaced by the backup's; continue its chain with the restore itself.
                await audit.LogAsync(admin, "backup.restore", details: $"{name}; safety copy {safety.Name}");
                return Results.Ok(new { summary, safetyCopy = safety });
            }
            catch (BackupException e) { return BackupFail(e); }
        });

        // ---------- Audit ----------
        api.MapGet("/audit", async (Authz z, RungVaultDb db, int? take) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            return Results.Ok(await db.Audit.OrderByDescending(a => a.Seq).Take(Math.Clamp(take ?? 200, 1, 1000)).ToListAsync());
        });
        api.MapGet("/audit/verify", async (Authz z, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var broken = await audit.VerifyAsync();
            return Results.Ok(new { intact = broken is null, firstBrokenSeq = broken });
        });
        api.MapGet("/items/{id:guid}/audit", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfItem(id), true) is { } deny) return deny;
            return Results.Ok(await db.Audit.Where(a => a.EntityId == id).OrderByDescending(a => a.Seq).Take(200).ToListAsync());
        });

        // ---------- Hierarchy ----------
        api.MapGet("/tree", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var allowed = z.Allowed;
            var clients = await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync();
            var ids = clients.Select(c => c.Id).ToList();
            var sites = await db.Sites.Where(s => ids.Contains(s.ClientId)).OrderBy(s => s.Name).ToListAsync();
            var siteIds = sites.Select(s => s.Id).ToList();
            var panels = await db.Panels.Where(p => siteIds.Contains(p.SiteId)).OrderBy(p => p.Name).ToListAsync();
            var panelIds = panels.Select(p => p.Id).ToList();
            var eqs = await db.Equipment.Where(e => panelIds.Contains(e.PanelId)).OrderBy(e => e.Name).ToListAsync();
            return Results.Ok(clients.Select(c => new
            {
                c.Id,
                c.Name,
                Sites = sites.Where(s => s.ClientId == c.Id).Select(s => new
                {
                    s.Id,
                    s.Name,
                    Panels = panels.Where(p => p.SiteId == s.Id).Select(p => new
                    {
                        p.Id,
                        p.Name,
                        Equipment = eqs.Where(e => e.PanelId == p.Id).Select(e => new { e.Id, e.Name, e.Type }),
                    }),
                }),
            }));
        });

        api.MapGet("/clients", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            var allowed = z.Allowed;
            return Results.Ok(await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync());
        });
        api.MapPost("/clients", async (NameDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var u = (await z.UserAsync())!;
            var c = new Client { Name = d.Name.Trim() };
            db.Clients.Add(c);
            if (u.Role != Role.Admin) db.UserAccess.Add(new UserClientAccess { UserId = u.Id, ClientId = c.Id });
            await db.SaveChangesAsync();
            await audit.LogAsync(u, "client.create", "client", c.Id, c.Id, c.Name);
            return Results.Created($"/api/clients/{c.Id}", c);
        });

        api.MapGet("/clients/{id:guid}/sites", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfClient(id), true) is { } deny) return deny;
            return Results.Ok(await db.Sites.Where(s => s.ClientId == id).OrderBy(s => s.Name).ToListAsync());
        });
        api.MapPost("/clients/{id:guid}/sites", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Write, await z.ClientOfClient(id), true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var s = new Site { ClientId = id, Name = d.Name.Trim() };
            db.Sites.Add(s); await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "site.create", "site", s.Id, id, s.Name);
            return Results.Created($"/api/sites/{s.Id}", s);
        });

        api.MapPost("/sites/{id:guid}/zones", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfSite(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var zone = new Zone { SiteId = id, Name = d.Name.Trim() };
            db.Zones.Add(zone); await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "zone.create", "zone", zone.Id, cid, zone.Name);
            return Results.Created($"/api/zones/{zone.Id}", zone);
        });

        api.MapGet("/sites/{id:guid}/panels", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfSite(id), true) is { } deny) return deny;
            return Results.Ok(await db.Panels.Where(p => p.SiteId == id).OrderBy(p => p.Name).ToListAsync());
        });
        api.MapPost("/sites/{id:guid}/panels", async (Guid id, PanelDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfSite(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            if (d.ZoneId is { } zid && !await db.Zones.AnyAsync(x => x.Id == zid && x.SiteId == id)) return Results.BadRequest("zone not in site");
            var p = new Panel { SiteId = id, ZoneId = d.ZoneId, Name = d.Name.Trim() };
            db.Panels.Add(p); await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "panel.create", "panel", p.Id, cid, p.Name);
            return Results.Created($"/api/panels/{p.Id}", p);
        });

        api.MapGet("/panels/{id:guid}/equipment", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfPanel(id), true) is { } deny) return deny;
            return Results.Ok(await db.Equipment.Where(e => e.PanelId == id).OrderBy(e => e.Name).ToListAsync());
        });
        api.MapPost("/panels/{id:guid}/equipment", async (Guid id, EquipmentDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfPanel(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var e = new Equipment
            {
                PanelId = id,
                Name = d.Name.Trim(),
                Type = string.IsNullOrWhiteSpace(d.Type) ? "other" : d.Type,
                Manufacturer = d.Manufacturer,
                Model = d.Model,
                CatalogNumber = d.CatalogNumber,
                SerialNumber = d.SerialNumber,
                Firmware = d.Firmware,
                IpAddress = d.IpAddress,
                SubnetMask = d.SubnetMask,
                Gateway = d.Gateway,
                Vlan = d.Vlan,
                RequiredSoftware = d.RequiredSoftware,
                RequiredSoftwareVersion = d.RequiredSoftwareVersion,
                Notes = d.Notes,
            };
            db.Equipment.Add(e); await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "equipment.create", "equipment", e.Id, cid, e.Name);
            return Results.Created($"/api/equipment/{e.Id}", e);
        });
        api.MapGet("/equipment/{id:guid}", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfEquipment(id), true) is { } deny) return deny;
            return Results.Ok(await db.Equipment.SingleAsync(e => e.Id == id));
        });

        // ---------- Items, locks, versions ----------
        api.MapGet("/equipment/{id:guid}/items", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfEquipment(id), true) is { } deny) return deny;
            var items = await db.Items.Where(i => i.EquipmentId == id).OrderBy(i => i.Name).ToListAsync();
            var holders = items.Where(i => i.LockedByUserId != null).Select(i => i.LockedByUserId!.Value).Distinct().ToList();
            var names = await db.Users.Where(u => holders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return Results.Ok(items.Select(i => new
            {
                i.Id,
                i.Name,
                i.CurrentVersionId,
                i.LockedByUserId,
                i.LockedAt,
                i.LockConfirmed,
                LockedByName = i.LockedByUserId is { } h && names.TryGetValue(h, out var n) ? n : null,
            }));
        });
        api.MapPost("/equipment/{id:guid}/items", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfEquipment(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var i = new VersionedItem { EquipmentId = id, Name = d.Name.Trim() };
            db.Items.Add(i); await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "item.create", "item", i.Id, cid, i.Name);
            return Results.Created($"/api/items/{i.Id}", i);
        });

        api.MapPost("/items/{id:guid}/checkout", async (Guid id, Authz z, LockService locks) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            try { await locks.CheckOutAsync(id, (await z.UserAsync())!, cid); return Results.NoContent(); }
            catch (LockedByOtherException e) { return Results.Conflict(e.Message); }
        });
        api.MapPost("/items/{id:guid}/undo-checkout", async (Guid id, Authz z, LockService locks) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            try { await locks.UndoCheckOutAsync(id, (await z.UserAsync())!, cid); return Results.NoContent(); }
            catch (InvalidOperationException e) { return Results.Conflict(e.Message); }
        });
        api.MapPost("/items/{id:guid}/force-unlock", async (Guid id, Authz z, LockService locks) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Admin, cid, true) is { } deny) return deny;
            await locks.ForceUnlockAsync(id, (await z.UserAsync())!, cid);
            return Results.NoContent();
        });

        // Raw body upload (streamed). Headers: X-File-Name, X-Comment (URL-encoded, mandatory), X-Operation-Id (optional).
        // Check-in: if the caller holds the lock it is released by the new version. A lock held by someone else refuses the upload.
        api.MapPost("/items/{id:guid}/versions", async (Guid id, HttpRequest req, Authz z, VersionService svc, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            var user = (await z.UserAsync())!;
            var name = Uri.UnescapeDataString(req.Headers["X-File-Name"].ToString());
            var comment = Uri.UnescapeDataString(req.Headers["X-Comment"].ToString());
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("X-File-Name required");
            if (string.IsNullOrWhiteSpace(comment)) return Results.BadRequest("X-Comment required");
            var item = await db.Items.SingleAsync(i => i.Id == id);
            if (item.LockedByUserId is { } holder && holder != user.Id) return Results.Conflict("Item is checked out by another user.");
            var op = Guid.TryParse(req.Headers["X-Operation-Id"], out var g) ? g : Ids.New();
            var v = await svc.AddVersionAsync(id, req.Body, name, comment, user.Id, op);
            var wasLocked = item.LockedByUserId == user.Id;
            if (wasLocked) { LockService.Release(item); await db.SaveChangesAsync(); }
            await audit.LogAsync(user, wasLocked ? "item.checkin" : "version.create", "item", id, cid, $"v{v.Number} {v.OriginalName}: {v.Comment}");
            return Results.Created($"/api/versions/{v.Id}", v);
        }).DisableAntiforgery();
        api.MapGet("/items/{id:guid}/versions", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfItem(id), true) is { } deny) return deny;
            return Results.Ok(await db.Versions.Where(v => v.ItemId == id).OrderByDescending(v => v.Number).ToListAsync());
        });

        api.MapPost("/versions/{id:guid}/state", async (Guid id, StateDto d, Authz z, VersionService svc, AuditService audit, RungVaultDb db) =>
        {
            var cid = await z.ClientOfVersion(id);
            if (!Enum.TryParse<VersionState>(d.State, true, out var st)) return Results.BadRequest("invalid state");
            // Technicians may only keep versions in draft; validation and production need engineering.
            if (await z.CheckAsync(st == VersionState.Draft ? Need.Write : Need.Approve, cid, true) is { } deny) return deny;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            var old = v.State;
            await svc.SetStateAsync(id, st);
            await audit.LogAsync(await z.UserAsync(), "version.state", "item", v.ItemId, cid, $"v{v.Number}: {old} -> {st}");
            return Results.NoContent();
        });

        api.MapGet("/versions/{id:guid}/download", async (Guid id, Authz z, RungVaultDb db, IBlobStore blobs, AuditService audit) =>
        {
            var cid = await z.ClientOfVersion(id);
            if (await z.CheckAsync(Need.Read, cid, true) is { } deny) return deny;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            await audit.LogAsync(await z.UserAsync(), "version.download", "item", v.ItemId, cid, $"v{v.Number}");
            return Results.File(await blobs.OpenReadAsync(v.Sha256), "application/octet-stream", v.OriginalName);
        });

        api.MapGet("/formats/{fileName}", async (string fileName, Authz z) =>
        {
            if (await z.CheckAsync(Need.Read) is { } deny) return deny;
            return FormatRegistry.Find(fileName) is { } f ? Results.Ok(f) : Results.Ok(new { known = false });
        });
    }

    private static object Me(AppUser u) => new { u.Id, u.Username, u.DisplayName, Role = u.Role.ToString() };

    private static Task SignIn(HttpContext ctx, AppUser u) =>
        ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, u.Id.ToString())], CookieAuthenticationDefaults.AuthenticationScheme)));
}

public sealed record NameDto(string Name);
public sealed record PanelDto(string Name, Guid? ZoneId);
public sealed record StateDto(string State);
public sealed record SetupDto(string Username, string DisplayName, string Password);
public sealed record LoginDto(string? Username, string? Password);
public sealed record NewUserDto(string Username, string DisplayName, string Password, string Role, List<Guid>? ClientIds);
public sealed record AccessDto(List<Guid> ClientIds);
public sealed record ActiveDto(bool Active);
public sealed record BackupCreateDto(string? Password);
public sealed record BackupPasswordDto(string? Password);
public sealed record BackupRestoreDto(string? Password, string? Confirm);
public sealed record EquipmentDto(string Name, string? Type, string? Manufacturer, string? Model, string? CatalogNumber,
    string? SerialNumber, string? Firmware, string? IpAddress, string? SubnetMask, string? Gateway, int? Vlan,
    string? RequiredSoftware, string? RequiredSoftwareVersion, string? Notes);
