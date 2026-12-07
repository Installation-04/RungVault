using Microsoft.EntityFrameworkCore;
using RungVault.Domain.Licensing;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Licensing;

namespace RungVault.Api;

/// <summary>
/// Applies the license to requests. It only refuses to create or to start something new: reading, downloading, exporting and
/// backing up are never blocked, whatever the license state.
/// </summary>
public sealed class LicenseGate(LicenseService license, RungVaultDb db)
{
    public async Task<int> UsageAsync(LimitKind kind) => kind switch
    {
        LimitKind.Users => await db.Users.CountAsync(u => u.IsActive),
        LimitKind.Clients => await db.Clients.CountAsync(),
        _ => await db.Equipment.CountAsync(),
    };

    /// <summary>Null when one more of this kind may be created; otherwise the refusal (HTTP 402, code <c>license_limit</c>).</summary>
    public async Task<IResult?> CheckAsync(LimitKind kind)
    {
        var status = license.Status();
        if (status.Limits.For(kind) is not { } max) return null;
        if (await UsageAsync(kind) < max) return null;
        var name = kind.ToString().ToLowerInvariant();
        return Results.Json(new
        {
            code = "license_limit",
            limit = name,
            max,
            state = status.State.ToString().ToLowerInvariant(),
            message = $"The license allows {max} {name}. Open the License window to add a license or upgrade.",
        }, statusCode: StatusCodes.Status402PaymentRequired);
    }

    /// <summary>Null when the module is licensed; otherwise the refusal (HTTP 402, code <c>license_module</c>).</summary>
    public IResult? RequireModule(string module)
    {
        var status = license.Status();
        if (status.Modules.Contains(module)) return null;
        return Results.Json(new
        {
            code = "license_module",
            module,
            state = status.State.ToString().ToLowerInvariant(),
            message = $"The license does not include the '{module}' module.",
        }, statusCode: StatusCodes.Status402PaymentRequired);
    }
}

public static class LicenseFilters
{
    /// <summary>Refuses the request unless the license includes the module.</summary>
    public static TBuilder RequireModule<TBuilder>(this TBuilder b, string module) where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ctx, next) =>
            ctx.HttpContext.RequestServices.GetRequiredService<LicenseGate>().RequireModule(module) ?? await next(ctx));
}
