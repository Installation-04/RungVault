using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Domain;
using RungVault.Domain.Licensing;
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
        pub.MapPost("/setup", async (SetupDto d, AuthService auth, HttpContext ctx, SeatTracker seats) =>
        {
            if (!await auth.NeedsSetupAsync()) return Results.Conflict("Already set up.");
            try
            {
                var u = await auth.CreateUserAsync(d.Username, d.DisplayName, d.Password, Role.Admin, null);
                await SignIn(ctx, u, seats, null);
                return Results.Ok(Me(u));
            }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
        });
        pub.MapPost("/login", async (LoginDto d, AuthService auth, HttpContext ctx, SeatTracker seats, RungVault.Infrastructure.Licensing.LicenseService license) =>
        {
            var (res, u) = await auth.LoginAsync(d.Username ?? "", d.Password ?? "", d.Totp);
            if (res == LoginResult.LockedOut) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            if (res == LoginResult.TotpRequired) return Results.Json(new { code = "totp_required" }, statusCode: StatusCodes.Status401Unauthorized);
            if (res == LoginResult.TotpInvalid) return Results.Json(new { code = "totp_invalid" }, statusCode: StatusCodes.Status401Unauthorized);
            if (res != LoginResult.Ok) return Results.Unauthorized();
            // A floating license: refuse the sign-in (and leave no session behind) when every seat is taken.
            var max = license.Status().Limits.Concurrent;
            if (!await SignIn(ctx, u!, seats, max)) return Seats.Refusal(max!.Value);
            return Results.Ok(Me(u!));
        });
        pub.MapPost("/logout", async (HttpContext ctx, SeatTracker seats) =>
        {
            if (ctx.User.FindFirst("sid")?.Value is { } sid) seats.Release(sid);
            await ctx.SignOutAsync();
            return Results.NoContent();
        });
        pub.MapGet("/me", async (Authz z) => await z.UserAsync() is { } u ? Results.Ok(Me(u)) : Results.Unauthorized());

        pub.MapPost("/me/totp/setup", async (Authz z, AuthService auth) =>
        {
            if (await z.UserAsync() is not { } u) return Results.Unauthorized();
            if (u.TotpEnabled) return Results.Conflict(new { code = "totp_already_enabled" });
            var secret = await auth.BeginTotpAsync(u);
            return Results.Ok(new { secret, uri = Totp.Uri(u.Username, secret) });
        });
        pub.MapPost("/me/totp/enable", async (TotpCodeDto d, Authz z, AuthService auth) =>
        {
            if (await z.UserAsync() is not { } u) return Results.Unauthorized();
            return await auth.EnableTotpAsync(u, d.Code ?? "") ? Results.Ok(Me(u)) : Results.Json(new { code = "totp_invalid" }, statusCode: StatusCodes.Status403Forbidden);
        });
        pub.MapPost("/me/totp/disable", async (TotpCodeDto d, Authz z, AuthService auth) =>
        {
            if (await z.UserAsync() is not { } u) return Results.Unauthorized();
            return await auth.DisableTotpAsync(u, d.Password, d.Code ?? "") ? Results.Ok(Me(u)) : Results.Json(new { code = "totp_invalid" }, statusCode: StatusCodes.Status403Forbidden);
        });
        pub.MapPost("/me/password", async (ChangePasswordDto d, Authz z, AuthService auth, HttpContext ctx, SeatTracker seats) =>
        {
            if (await z.UserAsync() is not { } u) return Results.Unauthorized();
            switch (await auth.ChangePasswordAsync(u, d.Current ?? "", d.NewPassword ?? ""))
            {
                case AuthService.ChangeResult.LockedOut: return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                case AuthService.ChangeResult.WrongCurrent: return Results.Json(new { code = "wrong_password" }, statusCode: StatusCodes.Status403Forbidden);
                case AuthService.ChangeResult.TooShort: return Results.BadRequest(new { code = "password_too_short", min = AuthService.MinPasswordLength });
                case AuthService.ChangeResult.Same: return Results.BadRequest(new { code = "password_unchanged" });
            }
            await SignIn(ctx, u, seats, null, ctx.User.FindFirst("sid")?.Value); // this session continues (and keeps its seat); every other one ends
            return Results.Ok(Me(u));
        });

        // ---------- Users (administrator) ----------
        api.MapGet("/users", async (Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var access = await db.UserAccess.ToListAsync();
            var siteAccess = await db.UserSiteAccess.ToListAsync();
            var users = await db.Users.OrderBy(u => u.Username).ToListAsync();
            return Results.Ok(users.Select(u => new
            {
                u.Id,
                u.Username,
                u.DisplayName,
                u.Email,
                Role = u.Role.ToString(),
                u.IsActive,
                u.TotpEnabled,
                External = u.ExternalAuth,
                ClientIds = access.Where(a => a.UserId == u.Id).Select(a => a.ClientId),
                SiteIds = siteAccess.Where(a => a.UserId == u.Id).Select(a => a.SiteId),
            }));
        });
        api.MapPost("/users", async (NewUserDto d, Authz z, AuthService auth, LicenseGate gate) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (await gate.CheckAsync(LimitKind.Users) is { } over) return over;
            if (!Enum.TryParse<Role>(d.Role, true, out var role)) return Results.BadRequest("invalid role");
            try
            {
                var u = await auth.CreateUserAsync(d.Username, d.DisplayName, d.Password, role, await z.UserAsync(), d.ClientIds);
                return Results.Created($"/api/users/{u.Id}", Me(u));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return Results.BadRequest(e.Message); }
        });
        api.MapPost("/directory/test", async (DirectoryTestDto d, Authz z, ILdapDirectory dir, AuditService audit, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var r = await dir.TestAsync(d.Username, d.Password, ct);
            await audit.LogAsync(await z.UserAsync(), "directory.test", details: r.Enabled ? (r.Ok ? "ok" : "failed at " + (r.Steps.LastOrDefault(x => !x.Ok)?.Step ?? "?")) : "not configured", ct: ct);
            return Results.Ok(r);
        });
        api.MapPost("/users/{id:guid}/totp/reset", async (Guid id, Authz z, RungVaultDb db, AuthService auth) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var target = await db.Users.SingleOrDefaultAsync(u => u.Id == id);
            if (target is null) return Results.NotFound();
            await auth.ResetTotpAsync(target, (await z.UserAsync())!);
            return Results.NoContent();
        });
        api.MapPost("/users/{id:guid}/access", async (Guid id, AccessDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (!await db.Users.AnyAsync(u => u.Id == id)) return Results.NotFound();
            db.UserAccess.RemoveRange(db.UserAccess.Where(a => a.UserId == id));
            var existingSites = await db.UserSiteAccess.Where(a => a.UserId == id).Select(a => a.SiteId).ToListAsync();
            db.UserSiteAccess.RemoveRange(db.UserSiteAccess.Where(a => a.UserId == id));
            var clientIds = d.ClientIds.Distinct().ToList();
            foreach (var c in clientIds) db.UserAccess.Add(new UserClientAccess { UserId = id, ClientId = c });
            // Sites: only those of a customer the person is given, and only real ones. A customer with no site listed stays open to all its sites.
            var wanted = (d.SiteIds ?? existingSites).Distinct().ToList(); // a caller that does not mention sites leaves them as they were
            var real = await db.Sites.Where(s => wanted.Contains(s.Id) && clientIds.Contains(s.ClientId)).Select(s => new { s.Id, s.ClientId }).ToListAsync();
            foreach (var s in real) db.UserSiteAccess.Add(new UserSiteAccess { UserId = id, ClientId = s.ClientId, SiteId = s.Id });
            await db.SaveChangesAsync();
            await audit.LogAsync(await z.UserAsync(), "user.access", "user", id, details: $"{d.ClientIds.Count} customers");
            return Results.NoContent();
        });
        api.MapPost("/users/{id:guid}/password", async (Guid id, ResetPasswordDto d, Authz z, RungVaultDb db, AuthService auth) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var target = await db.Users.FindAsync(id);
            if (target is null) return Results.NotFound();
            try { await auth.ResetPasswordAsync(target, d.Password ?? "", (await z.UserAsync())!); }
            catch (ArgumentException) { return Results.BadRequest(new { code = "password_too_short", min = AuthService.MinPasswordLength }); }
            return Results.NoContent();
        });
        api.MapPost("/users/{id:guid}/active", async (Guid id, ActiveDto d, Authz z, RungVaultDb db, AuditService audit, LicenseGate gate) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var admin = await z.UserAsync();
            if (admin!.Id == id && !d.Active) return Results.BadRequest("You cannot deactivate yourself.");
            var u = await db.Users.FindAsync(id);
            if (u is null) return Results.NotFound();
            if (d.Active && !u.IsActive && await gate.CheckAsync(LimitKind.Users) is { } over) return over;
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
        api.MapGet("/backup-schedule", async (Authz z, BackupScheduleStore st, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var c = st.Current();
            var last = await db.Audit.Where(a => a.Action == "backup.auto" || a.Action == "backup.auto.failed").OrderByDescending(a => a.Seq).Select(a => new { a.Action, a.At, a.Details }).FirstOrDefaultAsync();
            return Results.Ok(new BackupScheduleDto(c.Enabled, c.TimeOfDay, c.Keep, st.PasswordConfigured, last is null ? null : new LastBackupRun(last.Action == "backup.auto", last.At, last.Details)));
        });
        api.MapPut("/backup-schedule", async (BackupScheduleDto d, Authz z, BackupScheduleStore st, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var s = new BackupScheduleSettings(d.Enabled, d.TimeOfDay, d.Keep);
            if (!BackupScheduleStore.IsValid(s)) return Results.BadRequest(new { code = "invalid", message = "Time must be HH:mm and keep between 1 and 365." });
            st.Save(s);
            await audit.LogAsync(await z.UserAsync(), "backup.schedule", details: $"{(s.Enabled ? "on" : "off")} {s.TimeOfDay} keep {s.Keep}");
            return Results.Ok(new BackupScheduleDto(s.Enabled, s.TimeOfDay, s.Keep, st.PasswordConfigured));
        });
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
        // Filters: action (contains), user (exact), entityType, from/to (dates), before (sequence cursor for the next page).
        // Dates are applied after reading, in blocks from the newest entry, because SQLite cannot compare them in a query;
        // entries are ordered by sequence, which follows time.
        static async Task<List<AuditEntry>> AuditQuery(RungVaultDb db, string? action, string? user, string? entityType, DateTimeOffset? from, DateTimeOffset? to, long? before, int take, bool newestFirst)
        {
            IQueryable<AuditEntry> q = db.Audit;
            if (!string.IsNullOrWhiteSpace(action)) { var a = action.Trim(); q = q.Where(x => x.Action.Contains(a)); }
            if (!string.IsNullOrWhiteSpace(user)) { var u = user.Trim().ToLowerInvariant(); q = q.Where(x => x.Username == u); }
            if (!string.IsNullOrWhiteSpace(entityType)) { var t = entityType.Trim(); q = q.Where(x => x.EntityType == t); }
            if (before is { } b) q = q.Where(x => x.Seq < b);
            var rows = new List<AuditEntry>();
            if (from is null && to is null) rows = await q.OrderByDescending(x => x.Seq).Take(take).ToListAsync();
            else
            {
                long? cursor = null;
                while (rows.Count < take)
                {
                    var chunk = await (cursor is { } c ? q.Where(x => x.Seq < c) : q).OrderByDescending(x => x.Seq).Take(1000).ToListAsync();
                    if (chunk.Count == 0) break;
                    cursor = chunk[^1].Seq;
                    rows.AddRange(chunk.Where(x => (from is null || x.At >= from) && (to is null || x.At < to)));
                    if (from is { } f && chunk[^1].At < f) break;
                }
                rows = rows.Take(take).ToList();
            }
            if (!newestFirst) rows.Reverse();
            return rows;
        }
        api.MapGet("/audit", async (Authz z, RungVaultDb db, int? take, string? action, string? user, string? entityType, DateTimeOffset? from, DateTimeOffset? to, long? before) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            return Results.Ok(await AuditQuery(db, action, user, entityType, from, to, before, Math.Clamp(take ?? 200, 1, 1000), true));
        });
        // The same filters as a spreadsheet file. Cells that start like a formula are neutralized.
        api.MapGet("/audit.csv", async (Authz z, RungVaultDb db, string? action, string? user, string? entityType, DateTimeOffset? from, DateTimeOffset? to) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var rows = await AuditQuery(db, action, user, entityType, from, to, null, 50_000, false);
            static string Cell(string? v)
            {
                v ??= "";
                if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
                return "\"" + v.Replace("\"", "\"\"") + "\"";
            }
            var sb = new System.Text.StringBuilder("seq,at,user,action,entityType,entityId,clientId,details\r\n");
            foreach (var a in rows)
                sb.Append(string.Join(',', a.Seq, Cell(a.At.ToString("O")), Cell(a.Username), Cell(a.Action), Cell(a.EntityType), Cell(a.EntityId?.ToString()), Cell(a.ClientId?.ToString()), Cell(a.Details))).Append("\r\n");
            return Results.File(System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", "rungvault-audit.csv");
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
            var allowed = z.Reach;
            var clients = await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync();
            var ids = clients.Select(c => c.Id).ToList();
            var sites = (await db.Sites.Where(s => ids.Contains(s.ClientId)).OrderBy(s => s.Name).ToListAsync()).Where(s => z.Scope.Sees(s.ClientId, s.Id)).ToList();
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
            var allowed = z.Reach;
            return Results.Ok(await db.Clients.Where(c => allowed == null || allowed.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync());
        });
        api.MapPost("/clients", async (NameDto d, Authz z, RungVaultDb db, AuditService audit, LicenseGate gate) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            if (await gate.CheckAsync(LimitKind.Clients) is { } over) return over;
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
            return Results.Ok((await db.Sites.Where(s => s.ClientId == id).OrderBy(s => s.Name).ToListAsync()).Where(s => z.Scope.Sees(id, s.Id)));
        });
        api.MapPost("/clients/{id:guid}/sites", async (Guid id, NameDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Write, await z.ClientOfClient(id), true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var s = new Site { ClientId = id, Name = d.Name.Trim() };
            db.Sites.Add(s);
            var creator = (await z.UserAsync())!;
            if (z.Scope.IsRestricted(id)) db.UserSiteAccess.Add(new UserSiteAccess { UserId = creator.Id, ClientId = id, SiteId = s.Id }); // a person limited to some sites keeps seeing what they create
            await db.SaveChangesAsync();
            await audit.LogAsync(creator, "site.create", "site", s.Id, id, s.Name);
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
        api.MapPost("/panels/{id:guid}/equipment", async (Guid id, EquipmentDto d, Authz z, RungVaultDb db, AuditService audit, LicenseGate gate) =>
        {
            var cid = await z.ClientOfPanel(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (await gate.CheckAsync(LimitKind.Devices) is { } over) return over;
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
                i.ReferenceVersionId,
                i.LockedByUserId,
                i.LockedAt,
                i.LockConfirmed,
                LockedByName = i.LockedByUserId is { } h && names.TryGetValue(h, out var n) ? n : null,
            }));
        });
        api.MapPost("/equipment/{id:guid}/items", async (Guid id, ItemDto d, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfEquipment(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            if (string.IsNullOrWhiteSpace(d.Name)) return Results.BadRequest("name required");
            var i = new VersionedItem { EquipmentId = id, Name = d.Name.Trim(), Kind = string.Equals(d.Kind, "folder", StringComparison.OrdinalIgnoreCase) ? ItemKind.ProjectFolder : ItemKind.File };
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
        api.MapPost("/items/{id:guid}/force-unlock", async (Guid id, ReasonDto? d, Authz z, LockService locks, RungVaultDb db, AuditService audit, ReasonOptions ro) =>
        {
            var cid = await z.ClientOfItem(id);
            if (await z.CheckAsync(Need.Admin, cid, true) is { } deny) return deny;
            var reason = Reasons.Clean(d?.Reason);
            if (Reasons.Missing(ro, reason) is { } noReason) return noReason;
            var user = (await z.UserAsync())!;
            await locks.ForceUnlockAsync(id, user, cid);
            if (reason is not null)
            {
                await audit.LogAsync(user, "item.unlock.reason", "item", id, cid, reason);
                await Reasons.NoteAsync(db, [await db.Items.Where(i => i.Id == id).Select(i => i.CurrentVersionId).SingleOrDefaultAsync()], user, $"Check-out forced open by an administrator. Reason: {reason}");
            }
            return Results.NoContent();
        });

        // Raw body upload (streamed). Headers: X-File-Name, X-Comment (URL-encoded, mandatory), X-Operation-Id (optional).
        // Check-in: if the caller holds the lock it is released by the new version. A lock held by someone else refuses the upload.
        // For very large files use the resumable endpoints below.
        api.MapPost("/items/{id:guid}/versions", async (Guid id, HttpRequest req, Authz z, VersionService svc, RungVaultDb db, AuditService audit) =>
        {
            var name = Uri.UnescapeDataString(req.Headers["X-File-Name"].ToString());
            var comment = Uri.UnescapeDataString(req.Headers["X-Comment"].ToString());
            var op = Guid.TryParse(req.Headers["X-Operation-Id"], out var g) ? g : Ids.New();
            return await AddVersionAsync(id, req.Body, name, comment, op, z, svc, db, audit);
        }).DisableAntiforgery();

        // ---------- Resumable uploads ----------
        api.MapPost("/uploads", async (UploadCreateDto d, Authz z, UploadService up) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            if (d.ItemId is { } item && await z.CheckAsync(Need.Write, await z.ClientOfItem(item), true) is { } deny2) return deny2;
            try
            {
                var s = await up.CreateAsync((await z.UserAsync())!.Id, d.FileName ?? "", d.TotalSize);
                return Results.Created($"/api/uploads/{s.Id}", new { s.Id, s.ReceivedBytes, s.TotalSize, s.FileName, s.ExpiresAt });
            }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
        });
        api.MapGet("/uploads/{id:guid}", async (Guid id, Authz z, UploadService up) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var s = await up.GetAsync(id, (await z.UserAsync())!.Id);
            return s is null ? Results.NotFound() : Results.Ok(new { s.Id, s.ReceivedBytes, s.TotalSize, s.FileName, s.ExpiresAt });
        });
        // Raw-body chunk at ?offset=N. 409 with the server's current offset when the client is out of step.
        api.MapPut("/uploads/{id:guid}", async (Guid id, long offset, HttpRequest req, Authz z, UploadService up) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var s = await up.GetAsync(id, (await z.UserAsync())!.Id);
            if (s is null) return Results.NotFound();
            try { return Results.Ok(new { receivedBytes = await up.AppendAsync(s, offset, req.Body, req.HttpContext.RequestAborted) }); }
            catch (UploadOffsetException e) { return Results.Json(new { code = "offset_mismatch", receivedBytes = e.Received }, statusCode: 409); }
            catch (ArgumentException e) { return Results.BadRequest(e.Message); }
        }).DisableAntiforgery();
        api.MapPost("/uploads/{id:guid}/complete", async (Guid id, UploadCompleteDto d, Authz z, UploadService up, VersionService svc, RungVaultDb db, AuditService audit) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var s = await up.GetAsync(id, (await z.UserAsync())!.Id);
            if (s is null) return Results.NotFound();
            if (s.ReceivedBytes != s.TotalSize)
                return Results.Json(new { code = "incomplete", receivedBytes = s.ReceivedBytes, s.TotalSize }, statusCode: 409);
            if (!string.IsNullOrEmpty(d.Sha256))
            {
                string actual;
                await using (var f = up.OpenComplete(s))
                    actual = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(f));
                if (!actual.Equals(d.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    await up.DiscardAsync(s);
                    return Results.Json(new { code = "hash_mismatch", message = "The received file does not match the expected SHA-256; upload it again." }, statusCode: 422);
                }
            }
            IResult result;
            await using (var f = up.OpenComplete(s))
                result = await AddVersionAsync(d.ItemId, f, s.FileName, d.Comment ?? "", d.OperationId ?? Ids.New(), z, svc, db, audit);
            // Keep the session on failure (e.g. locked by someone else) so the user does not have to re-send the data.
            if (result is IStatusCodeHttpResult { StatusCode: 201 }) await up.DiscardAsync(s);
            return result;
        });
        api.MapDelete("/uploads/{id:guid}", async (Guid id, Authz z, UploadService up) =>
        {
            if (await z.CheckAsync(Need.Write) is { } deny) return deny;
            var s = await up.GetAsync(id, (await z.UserAsync())!.Id);
            if (s is null) return Results.NotFound();
            await up.DiscardAsync(s);
            return Results.NoContent();
        });

        api.MapGet("/versions/{id:guid}/manifest", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfVersion(id), true) is { } deny) return deny;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            return v.ManifestJson is null ? Results.NotFound() : Results.Content(v.ManifestJson, "application/json");
        });

        // ---------- Device attachments (photos, documents) ----------
        api.MapGet("/equipment/{id:guid}/attachments", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfEquipment(id), true) is { } deny) return deny;
            var list = await db.Attachments.Where(a => a.EquipmentId == id).OrderByDescending(a => a.Id).ToListAsync();
            var vIds = list.Where(a => a.VersionId != null).Select(a => a.VersionId!.Value).Distinct().ToList();
            var labels = (await (from v in db.Versions join i in db.Items on v.ItemId equals i.Id where vIds.Contains(v.Id) select new { v.Id, v.Number, i.Name }).ToListAsync())
                .ToDictionary(x => x.Id, x => $"{x.Name} v{x.Number}");
            return Results.Ok(list.Select(a => new { a.Id, a.EquipmentId, a.Kind, a.OriginalName, a.MediaType, a.SizeBytes, a.AuthorId, a.VersionId, VersionLabel = a.VersionId is { } g ? labels.GetValueOrDefault(g) : null, a.CreatedAt }));
        });
        // Raw body. Headers: X-File-Name (URL-encoded). The kind (photo or document) is derived from the file type.
        api.MapPost("/equipment/{id:guid}/attachments", async (Guid id, HttpRequest req, Authz z, IBlobStore blobs, RungVaultDb db, AuditService audit) =>
        {
            var cid = await z.ClientOfEquipment(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            var name = Path.GetFileName(Uri.UnescapeDataString(req.Headers["X-File-Name"].ToString()).Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("X-File-Name required");
            var (kind, mediaType) = ClassifyAttachment(name);
            // X-Operation-Id makes a retry harmless (a phone that lost its connection after the upload went through sends it again).
            Guid? op = Guid.TryParse(req.Headers["X-Operation-Id"], out var og) ? og : null;
            if (op is { } known && await db.Operations.SingleOrDefaultAsync(o => o.OperationId == known) is { } done)
            {
                var again = await db.Attachments.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == done.ResultId && x.EquipmentId == id);
                if (again is not null) return Results.Ok(again);
            }
            // Optional link to a version of one of this device's programs; a version of anything else is refused.
            Guid? versionId = null;
            if (Guid.TryParse(req.Headers["X-Version-Id"].ToString(), out var vg))
            {
                var ok = await (from v in db.Versions join i in db.Items on v.ItemId equals i.Id where v.Id == vg && i.EquipmentId == id select v.Id).AnyAsync();
                if (!ok) return Results.NotFound();
                versionId = vg;
            }
            var sha = await blobs.PutAsync(req.Body);
            long size; await using (var st = await blobs.OpenReadAsync(sha)) size = st.Length;
            var user = (await z.UserAsync())!;
            var a = new EquipmentAttachment { EquipmentId = id, Kind = kind, Sha256 = sha, OriginalName = name, MediaType = mediaType, SizeBytes = size, AuthorId = user.Id, VersionId = versionId };
            db.Attachments.Add(a);
            if (op is { } opId) db.Operations.Add(new AppliedOperation { OperationId = opId, ResultId = a.Id });
            await db.SaveChangesAsync();
            await audit.LogAsync(user, "attachment.add", "equipment", id, cid, versionId is null ? $"{kind}: {name}" : $"{kind}: {name} (version {versionId})");
            return Results.Created($"/api/attachments/{a.Id}", a);
        }).DisableAntiforgery();
        // Photos in raster formats are shown inline; everything else is a download. Nothing is ever executed or rendered as HTML.
        api.MapGet("/attachments/{id:guid}/download", async (Guid id, bool? inline, Authz z, RungVaultDb db, IBlobStore blobs, HttpContext ctx) =>
        {
            var a = await db.Attachments.SingleOrDefaultAsync(x => x.Id == id);
            if (a is null) return Results.NotFound();
            if (await z.CheckAsync(Need.Read, await z.ClientOfEquipment(a.EquipmentId), true) is { } deny) return deny;
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            var show = inline == true && a.Kind == "photo";
            return Results.File(await blobs.OpenReadAsync(a.Sha256), show ? a.MediaType : "application/octet-stream", show ? null : a.OriginalName);
        });
        api.MapDelete("/attachments/{id:guid}", async (Guid id, Authz z, RungVaultDb db, AuditService audit) =>
        {
            var a = await db.Attachments.SingleOrDefaultAsync(x => x.Id == id);
            if (a is null) return Results.NotFound();
            var cid = await z.ClientOfEquipment(a.EquipmentId);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
            a.DeletedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); // soft delete: the stored file is kept
            await audit.LogAsync(await z.UserAsync(), "attachment.delete", "equipment", a.EquipmentId, cid, a.OriginalName);
            return Results.NoContent();
        });

        api.MapGet("/items/{id:guid}/versions", async (Guid id, Authz z, RungVaultDb db) =>
        {
            if (await z.CheckAsync(Need.Read, await z.ClientOfItem(id), true) is { } deny) return deny;
            var list = await db.Versions.Where(v => v.ItemId == id).OrderByDescending(v => v.Number).ToListAsync();
            var authors = list.Select(v => v.AuthorId).Distinct().ToList();
            var names = await db.Users.Where(u => authors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return Results.Ok(list.Select(v => new
            {
                v.Id,
                v.ItemId,
                v.Number,
                v.ParentVersionId,
                v.AuthorId,
                AuthorName = names.GetValueOrDefault(v.AuthorId),
                v.CreatedAt,
                v.Comment,
                v.Sha256,
                v.SizeBytes,
                v.OriginalName,
                v.State,
                v.ManifestJson,
                v.DeletedAt,
            }));
        });

        // Review flow: Draft -> InReview -> Approved (Validated) -> Production. Technicians submit and withdraw their own
        // submissions; approving, putting in production and moving back from those states need engineering.
        api.MapPost("/versions/{id:guid}/state", async (Guid id, StateDto d, Authz z, AuditService audit, RungVaultDb db, NotificationService notes, ReasonOptions ro) =>
        {
            var cid = await z.ClientOfVersion(id);
            if (await z.CheckAsync(Need.Write, cid, true) is { } deny0) return deny0;
            if (!Enum.TryParse<VersionState>(d.State, true, out var st)) return Results.BadRequest("invalid state");
            var user = (await z.UserAsync())!;
            var v = await db.Versions.SingleAsync(x => x.Id == id);
            var old = v.State;
            var need = StateRules.NeedFor(old, st, v.AuthorId == user.Id);
            if (need is null) return Results.Json(new { code = "invalid_transition", message = $"{old} -> {st} is not allowed." }, statusCode: StatusCodes.Status409Conflict);
            if (await z.CheckAsync(need.Value, cid, true) is { } deny) return deny;
            var reason = Reasons.Clean(d.Reason);
            if (Reasons.Missing(ro, reason) is { } noReason) return noReason;
            v.State = st;
            await db.SaveChangesAsync();
            await audit.LogAsync(user, "version.state", "item", v.ItemId, cid, Reasons.With($"v{v.Number}: {old} -> {st}", reason));
            if (reason is not null) await Reasons.NoteAsync(db, [v.Id], user, $"State changed: {old} -> {st}. Reason: {reason}");

            var itemName = await db.Items.Where(i => i.Id == v.ItemId).Select(i => i.Name).SingleAsync();
            var data = new Dictionary<string, string> { ["by"] = user.DisplayName, ["item"] = itemName, ["version"] = v.Number.ToString() };
            if (st == VersionState.InReview)
            {
                var engineers = await db.Users.Where(u => u.IsActive && u.Id != user.Id && (u.Role == Role.Engineering || u.Role == Role.Admin)).ToListAsync();
                var siteOfItem = await (from i in db.Items join e in db.Equipment on i.EquipmentId equals e.Id join p in db.Panels on e.PanelId equals p.Id where i.Id == v.ItemId select p.SiteId).SingleAsync();
                var access = await SiteScope.UsersWhoSeeAsync(db, cid!.Value, siteOfItem);
                foreach (var e in engineers.Where(e => e.Role == Role.Admin || access.Contains(e.Id)))
                    await notes.NotifyAsync(e.Id, "review.requested", data, "item", v.ItemId);
            }
            else if (v.AuthorId != user.Id)
            {
                var kind = (old, st) switch
                {
                    (VersionState.InReview, VersionState.Validated) => "review.approved",
                    (VersionState.InReview, VersionState.Draft) => "review.rejected",
                    (_, VersionState.Production) => "review.production",
                    _ => null,
                };
                if (kind is not null) await notes.NotifyAsync(v.AuthorId, kind, data, "item", v.ItemId);
            }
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

    private static readonly Dictionary<string, string> RasterImages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
    };

    internal static (string Kind, string MediaType) ClassifyAttachment(string name) =>
        RasterImages.TryGetValue(Path.GetExtension(name), out var mt) ? ("photo", mt) : ("document", "application/octet-stream");

    /// <summary>Shared by the direct and the resumable upload paths: access, lock, validation, audit.</summary>
    private static async Task<IResult> AddVersionAsync(Guid itemId, Stream body, string name, string comment, Guid operationId,
        Authz z, VersionService svc, RungVaultDb db, AuditService audit)
    {
        var cid = await z.ClientOfItem(itemId);
        if (await z.CheckAsync(Need.Write, cid, true) is { } deny) return deny;
        var user = (await z.UserAsync())!;
        if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest("X-File-Name required");
        if (string.IsNullOrWhiteSpace(comment)) return Results.BadRequest("X-Comment required");
        var item = await db.Items.SingleAsync(i => i.Id == itemId);
        if (item.LockedByUserId is { } holder && holder != user.Id) return Results.Conflict("Item is checked out by another user.");
        ItemVersion v;
        try { v = await svc.AddVersionAsync(itemId, body, name, comment, user.Id, operationId); }
        catch (UnsafeArchiveException e) { return Results.Json(new { code = "unsafe_archive", message = e.Message }, statusCode: 422); }
        var wasLocked = item.LockedByUserId == user.Id;
        if (wasLocked) { LockService.Release(item); await db.SaveChangesAsync(); }
        await audit.LogAsync(user, wasLocked ? "item.checkin" : "version.create", "item", itemId, cid, $"v{v.Number} {v.OriginalName}: {v.Comment}");
        return Results.Created($"/api/versions/{v.Id}", v);
    }

    private static object Me(AppUser u) => new { u.Id, u.Username, u.DisplayName, Role = u.Role.ToString(), u.MustChangePassword, u.TotpEnabled, External = u.ExternalAuth };

    /// <summary>Signs the person in and takes a seat. Returns false, without a session, when the license has no seat left.</summary>
    private static async Task<bool> SignIn(HttpContext ctx, AppUser u, SeatTracker seats, int? maxSeats, string? keepSession = null)
    {
        var sid = keepSession ?? Guid.NewGuid().ToString("N");
        if (!seats.TryAcquire(sid, u.Role == Role.Admin, maxSeats)) return false;
        await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()),
                new Claim(ClaimTypes.Role, u.Role.ToString()),
                new Claim("sid", sid),
                new Claim("pwd", AuthService.Stamp(u).ToString())], CookieAuthenticationDefaults.AuthenticationScheme)));
        return true;
    }
}

public sealed record NameDto(string Name, string? Reason = null);
public sealed record ItemDto(string Name, string? Kind);
public sealed record UploadCreateDto(string? FileName, long TotalSize, Guid? ItemId);
public sealed record UploadCompleteDto(Guid ItemId, string? Comment, string? Sha256, Guid? OperationId);
public sealed record PanelDto(string Name, Guid? ZoneId);
public sealed record StateDto(string State, string? Reason = null);
public sealed record SetupDto(string Username, string DisplayName, string Password);
public sealed record ChangePasswordDto(string? Current, string? NewPassword);
public sealed record ResetPasswordDto(string? Password);
public sealed record LoginDto(string? Username, string? Password, string? Totp = null);
public sealed record TotpCodeDto(string? Code, string? Password);
public sealed record NewUserDto(string Username, string DisplayName, string Password, string Role, List<Guid>? ClientIds);
public sealed record DirectoryTestDto(string? Username, string? Password);
public sealed record AccessDto(List<Guid> ClientIds, List<Guid>? SiteIds = null);
public sealed record ActiveDto(bool Active);
public sealed record BackupCreateDto(string? Password);
public sealed record LastBackupRun(bool Ok, DateTimeOffset At, string? Details);
public sealed record BackupScheduleDto(bool Enabled, string TimeOfDay, int Keep, bool PasswordConfigured = false, LastBackupRun? Last = null);
public sealed record BackupPasswordDto(string? Password);
public sealed record BackupRestoreDto(string? Password, string? Confirm);
public sealed record EquipmentDto(string Name, string? Type, string? Manufacturer, string? Model, string? CatalogNumber,
    string? SerialNumber, string? Firmware, string? IpAddress, string? SubnetMask, string? Gateway, int? Vlan,
    string? RequiredSoftware, string? RequiredSoftwareVersion, string? Notes, string? Reason = null);
