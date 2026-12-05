using Microsoft.EntityFrameworkCore;
using RungVault.Application;
using RungVault.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
var provider = builder.Configuration["RungVault:Provider"] ?? "sqlite";
var conn = builder.Configuration["RungVault:ConnectionString"] ?? "Data Source=rungvault.db";
builder.Services.AddDbContext<RungVaultDb>(o =>
{
    if (provider.Equals("postgres", StringComparison.OrdinalIgnoreCase)) o.UseNpgsql(conn);
    else o.UseSqlite(conn);
});
builder.Services.AddSingleton<IBlobStore>(
    new DiskBlobStore(builder.Configuration["RungVault:BlobRoot"] ?? "blobs"));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/version", () => Results.Ok(new { version = "0.0.1", syncApi = 1 }));
app.MapFallbackToFile("index.html");
app.Run();

public partial class Program;
