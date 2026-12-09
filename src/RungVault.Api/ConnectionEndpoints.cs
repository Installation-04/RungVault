using Microsoft.AspNetCore.DataProtection;
using RungVault.Application;
using RungVault.Infrastructure;

namespace RungVault.Api;

public sealed class DataProtectionSecretProtector(IDataProtectionProvider p) : ISecretProtector
{
    private readonly IDataProtector _p = p.CreateProtector("RungVault.SyncToken");
    public string Protect(string plain) => _p.Protect(plain);
    public string Unprotect(string protectedText) => _p.Unprotect(protectedText);
}

/// <summary>Creates the HTTP client used to reach the server; a test can replace it.</summary>
public interface ISyncHttp { HttpClient Create(string serverUrl); }

public sealed class DefaultSyncHttp(IConfiguration cfg) : ISyncHttp
{
    public HttpClient Create(string serverUrl) => CustomCa.CreateClient(serverUrl, cfg["RungVault:Sync:CaFile"]);
}

public sealed record ConnectDto(string? ServerUrl, string? Username, string? Password, string? DeviceName, bool AllowInsecure, string? Totp = null);
public sealed record ScopeDto(List<Guid>? ClientIds);

/// <summary>The local installation's own controls for connected mode (administrator only).</summary>
public static class ConnectionEndpoints
{
    public static void MapConnectionEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/connection");
        // Starting or running a synchronization needs the "connected" module; looking at the status and disconnecting never do.
        var gm = g.MapGroup("").RequireModule(RungVault.Domain.Licensing.LicenseModules.Connected);

        async Task<(IResult? Deny, SyncClient? Client)> Open(Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp factory, string? url = null)
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return (deny, null);
            url ??= (await db.SyncStates.Select(s => s.ServerUrl).FirstOrDefaultAsyncSafe());
            return (null, new SyncClient(db, blobs, prot, factory.Create(url ?? "https://invalid.invalid")));
        }
        static IResult Fail(SyncException e) => Results.Json(new { code = e.Code, message = e.Message }, statusCode: e.Code switch
        {
            "not_connected" => 409,
            "already_connected" => 409,
            "bad_credentials" => 401,
            "totp_required" => 401,
            "sync_incompatible" => 426,
            "network" => 502,
            _ => 400,
        });

        g.MapGet("/status", async (Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f);
            return deny ?? Results.Ok(await c!.StatusAsync());
        });
        gm.MapPost("/connect", async (ConnectDto d, Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f, AuditService audit) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f, d.ServerUrl ?? "");
            if (deny is not null) return deny;
            try { await c!.ConnectAsync(d.ServerUrl ?? "", d.Username ?? "", d.Password ?? "", d.DeviceName ?? Environment.MachineName, d.AllowInsecure, d.Totp); }
            catch (SyncException e) { return Fail(e); }
            await audit.LogAsync(await z.UserAsync(), "connection.connect", details: d.ServerUrl);
            return Results.Ok(await c.StatusAsync());
        });
        gm.MapPost("/preview", async (Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f);
            if (deny is not null) return deny;
            try { return Results.Ok(await c!.PreviewAsync()); } catch (SyncException e) { return Fail(e); }
        });
        gm.MapPost("/sync", async (Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f, AuditService audit) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f);
            if (deny is not null) return deny;
            try
            {
                var r = await c!.SyncAsync();
                await audit.LogAsync(await z.UserAsync(), "connection.sync", details: $"sent {r.Pushed}, received {r.Pulled}, conflicts {r.Conflicts}");
                return Results.Ok(r);
            }
            catch (SyncException e) { return Fail(e); }
        });
        g.MapPut("/scope", async (ScopeDto d, Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f);
            if (deny is not null) return deny;
            try { await c!.SetScopeAsync(d.ClientIds ?? []); return Results.Ok(await c.StatusAsync()); } catch (SyncException e) { return Fail(e); }
        });
        g.MapPost("/disconnect", async (Authz z, RungVaultDb db, IBlobStore blobs, ISecretProtector prot, ISyncHttp f, AuditService audit) =>
        {
            var (deny, c) = await Open(z, db, blobs, prot, f);
            if (deny is not null) return deny;
            await c!.DisconnectAsync();
            await audit.LogAsync(await z.UserAsync(), "connection.disconnect");
            return Results.NoContent();
        });
    }

    private static async Task<T?> FirstOrDefaultAsyncSafe<T>(this IQueryable<T> q) => await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(q);
}
