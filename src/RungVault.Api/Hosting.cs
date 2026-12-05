using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Infrastructure;

namespace RungVault.Api;

/// <summary>Shared composition used by the Server edition and the Windows desktop host.</summary>
public static class Hosting
{
    public static void AddRungVault(this WebApplicationBuilder builder, string? defaultDataDir = null)
    {
        var cfg = builder.Configuration;
        var dataDir = cfg["RungVault:DataDir"] ?? defaultDataDir ?? ".";
        Directory.CreateDirectory(dataDir);
        var provider = cfg["RungVault:Provider"] ?? "sqlite";
        var conn = cfg["RungVault:ConnectionString"] ?? $"Data Source={Path.Combine(dataDir, "rungvault.db")}";
        builder.Services.AddDbContext<RungVaultDb>(o =>
        {
            if (provider.Equals("postgres", StringComparison.OrdinalIgnoreCase)) o.UseNpgsql(conn);
            else o.UseSqlite(conn);
        });
        builder.Services.AddScoped<VersionService>();
        builder.Services.AddSingleton<IBlobStore>(new DiskBlobStore(cfg["RungVault:BlobRoot"] ?? Path.Combine(dataDir, "blobs")));
    }

    public static void UseRungVault(this WebApplication app)
    {
        // TODO: replace EnsureCreated with EF migrations.
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<RungVaultDb>().Database.EnsureCreated();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
        app.MapGet("/api/version", () => Results.Ok(new { version = "0.1.0", syncApi = 1 }));
        app.MapVaultEndpoints();
        app.MapFallbackToFile("index.html");
    }
}
