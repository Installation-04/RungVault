using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RungVault.Application;
using RungVault.Infrastructure;
using RungVault.Domain.Licensing;
using RungVault.Infrastructure.Backup;
using RungVault.Infrastructure.Licensing;

namespace RungVault.Api;

/// <summary>Shared composition used by the Server edition and the Windows desktop host.</summary>
public static class Hosting
{
    /// <param name="edition">"server" or "local" (the Windows app). Licenses can be limited to one edition.</param>
    public static void AddRungVault(this WebApplicationBuilder builder, string? defaultDataDir = null, string edition = Editions.Server)
    {
        // Settings are read lazily (at service resolution) so host configuration overrides, e.g. in tests, apply.
        builder.Services.AddDbContext<RungVaultDb>((sp, o) =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var dir = DataDir(cfg, defaultDataDir);
            var conn = cfg["RungVault:ConnectionString"] ?? $"Data Source={Path.Combine(dir, "rungvault.db")}";
            if ((cfg["RungVault:Provider"] ?? "sqlite").Equals("postgres", StringComparison.OrdinalIgnoreCase))
                o.UseNpgsql(conn, b => b.MigrationsAssembly("RungVault.Migrations.Postgres"));
            else o.UseSqlite(conn, b => b.MigrationsAssembly("RungVault.Migrations.Sqlite"));
        });
        builder.Services.AddSingleton<IBlobStore>(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new DiskBlobStore(cfg["RungVault:BlobRoot"] ?? Path.Combine(DataDir(cfg, defaultDataDir), "blobs"));
        });
        // Backup archives and file uploads can be many gigabytes: do not cap request bodies.
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = null);
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new BackupOptions
            {
                Dir = cfg["RungVault:Backup:Dir"] ?? Path.Combine(DataDir(cfg, defaultDataDir), "backups"),
                Enabled = cfg.GetValue("RungVault:Backup:Enabled", false),
                TimeOfDay = cfg["RungVault:Backup:TimeOfDay"] ?? "02:00",
                Keep = cfg.GetValue("RungVault:Backup:Keep", 14),
                Password = cfg["RungVault:Backup:Password"],
                Provider = cfg["RungVault:Provider"] ?? "sqlite",
            };
        });
        builder.Services.AddSingleton<BackupScheduleStore>();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            var keys = ProductInfo.TrustedPublicKeys.ToDictionary(k => k.Key, k => Convert.FromBase64String(k.Value));
            // Extra trusted keys (for tests and development only): in production the keys inside the application are the only ones.
            if (sp.GetRequiredService<IHostEnvironment>().IsDevelopment())
                foreach (var k in cfg.GetSection("RungVault:License:PublicKeys").GetChildren().Where(c => !string.IsNullOrEmpty(c.Value)))
                    keys[k.Key] = Convert.FromBase64String(k.Value!);
            return new LicenseOptions
            {
                Dir = cfg["RungVault:License:Dir"] ?? Path.Combine(DataDir(cfg, defaultDataDir), "license"),
                Edition = cfg["RungVault:Edition"] ?? edition,
                Keys = keys,
                ActivationUrl = cfg["RungVault:License:ActivationUrl"] ?? ProductInfo.ActivationUrl,
            };
        });
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new UpdateOptions { Url = cfg["RungVault:Update:Url"] ?? UpdateEndpoints.DefaultUrl, RequestFile = cfg["RungVault:Update:RequestFile"] ?? "" };
        });
        builder.Services.AddSingleton(sp => new ReasonOptions { Required = !string.Equals(sp.GetRequiredService<IConfiguration>()["RungVault:Audit:RequireReason"], "false", StringComparison.OrdinalIgnoreCase) });
        builder.Services.AddSingleton<LicenseService>();
        builder.Services.AddSingleton<SeatTracker>();
        builder.Services.AddScoped<LicenseGate>();
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new UploadOptions { Dir = cfg["RungVault:UploadDir"] ?? Path.Combine(DataDir(cfg, defaultDataDir), "uploads") };
        });
        builder.Services.AddScoped<UploadService>();
        builder.Services.AddScoped<BackupService>();
        builder.Services.AddHostedService<BackupScheduler>();
        builder.Services.AddSingleton(sp =>
        {
            var c = sp.GetRequiredService<IConfiguration>();
            return new ReminderOptions { StaleDays = int.TryParse(c["RungVault:Reminders:StaleDays"], out var d) ? d : 30, EveryHours = int.TryParse(c["RungVault:Reminders:EveryHours"], out var h) ? h : 24 };
        });
        builder.Services.AddHostedService<StaleBackupReminder>();
        builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        builder.Services.AddSingleton<ISyncHttp, DefaultSyncHttp>();
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<IConfiguration>();
            return new SmtpOptions
            {
                Host = cfg["RungVault:Smtp:Host"],
                Port = cfg.GetValue("RungVault:Smtp:Port", 587),
                UseSsl = cfg.GetValue("RungVault:Smtp:UseSsl", true),
                User = cfg["RungVault:Smtp:User"],
                Password = cfg["RungVault:Smtp:Password"],
                From = cfg["RungVault:Smtp:From"] ?? "rungvault@localhost",
            };
        });
        builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
        builder.Services.AddScoped<NotificationService>();
        builder.Services.AddScoped<VersionService>();
        builder.Services.AddScoped<AuditService>();
        builder.Services.AddSingleton(sp =>
        {
            var c = sp.GetRequiredService<IConfiguration>().GetSection("RungVault:Ldap");
            return new LdapOptions
            {
                Host = c["Host"] ?? "",
                Port = int.TryParse(c["Port"], out var port) ? port : 0,
                Security = c["Security"] ?? "ldaps",
                UserDnTemplate = c["UserDnTemplate"] ?? "",
                SearchBase = c["SearchBase"] ?? "",
                SearchFilter = c["SearchFilter"] ?? new LdapOptions().SearchFilter,
                AdminGroup = c["AdminGroup"] ?? "",
                EngineeringGroup = c["EngineeringGroup"] ?? "",
                TechnicianGroup = c["TechnicianGroup"] ?? "",
                DefaultRole = c["DefaultRole"] ?? "ReadOnly",
            };
        });
        builder.Services.TryAddSingleton<ILdapDirectory>(sp => new LdapDirectory(sp.GetRequiredService<LdapOptions>()));
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<LockService>();
        builder.Services.AddScoped<Authz>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDataProtection().SetApplicationName("RungVault");
        builder.Services.AddOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>()
            .Configure<IConfiguration, ILoggerFactory>((o, cfg, lf) =>
                o.XmlRepository = new Microsoft.AspNetCore.DataProtection.Repositories.FileSystemXmlRepository(
                    new DirectoryInfo(Path.Combine(DataDir(cfg, defaultDataDir), "keys")), lf));
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "rungvault.session";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
                o.SlidingExpiration = true;
                o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            })
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, DeviceAuthHandler>(DeviceAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization();
    }

    private static string DataDir(IConfiguration cfg, string? fallback)
    {
        var dir = cfg["RungVault:DataDir"] ?? fallback ?? ".";
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void UseRungVault(this WebApplication app)
    {
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<RungVaultDb>().Database.Migrate();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseSeats();
        app.UseOfflineLock();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/api/version", (LicenseOptions lo) => Results.Ok(new { version = ProductInfo.Version, syncApi = SyncModel.Protocol, edition = lo.Edition }));
        app.MapVaultEndpoints();
        app.MapCollabEndpoints();
        app.MapEditEndpoints();
        app.MapPackEndpoints();
        app.MapSyncEndpoints();
        app.MapConnectionEndpoints();
        app.MapLicenseEndpoints();
        app.MapUpdateEndpoints();
        app.MapInventoryEndpoints();
        app.MapImportEndpoints();
        app.MapReportEndpoints();
        app.MapRestoreEndpoints();
        app.MapComplianceEndpoints();
        app.MapReferenceEndpoints();
        app.MapFallbackToFile("index.html");
    }
}
