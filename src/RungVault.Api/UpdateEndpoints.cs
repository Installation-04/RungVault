using System.Text.Json;
using System.Text.RegularExpressions;
using RungVault.Domain.Licensing;
using RungVault.Infrastructure;
using RungVault.Infrastructure.Licensing;

namespace RungVault.Api;

/// <summary>
/// Update check. <c>Url</c> is the "latest release" address of the project's releases (GitHub API format); an empty value turns
/// the check off (offline sites). <c>RequestFile</c> is set by the Linux installer: when it is present, the application can ask the
/// root-owned update service of the host to upgrade by writing the version into that file (the application itself never writes
/// to its program folder and never runs anything).
/// </summary>
public sealed class UpdateOptions
{
    public string Url { get; init; } = "";
    public string RequestFile { get; init; } = "";
}

public static class UpdateEndpoints
{
    public const string DefaultUrl = "https://api.github.com/repos/Installation-04/RungVault/releases/latest";
    private static readonly Regex Stable = new(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);

    /// <summary>Compares dotted versions ("0.5.0", optionally with a leading "v" and a pre-release suffix that is ignored).</summary>
    public static bool IsNewer(string latest, string current)
    {
        static Version? Parse(string s)
        {
            s = s.Trim().TrimStart('v', 'V');
            var cut = s.IndexOfAny(['-', '+']);
            if (cut >= 0) s = s[..cut];
            return Version.TryParse(s, out var v) ? v : null;
        }
        var a = Parse(latest); var b = Parse(current);
        return a is not null && b is not null && a > b;
    }

    private sealed record Latest(string Tag, string Version, string Url, string Notes, string? PublishedAt, List<(string Name, string Url)> Assets);

    private static async Task<(Latest? Latest, IResult? Error)> FetchAsync(UpdateOptions o, ISyncHttp http, IHostEnvironment env, CancellationToken ct)
    {
        if (o.Url.Length == 0)
            return (null, Results.Json(new { code = "update_disabled", message = "The update check is turned off on this installation." }, statusCode: 409));
        if (!Uri.TryCreate(o.Url, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && !env.IsDevelopment()))
            return (null, Results.Json(new { code = "update_disabled", message = "The update address must use HTTPS." }, statusCode: 409));
        try
        {
            using var client = http.Create(o.Url);
            client.Timeout = TimeSpan.FromSeconds(20);
            // Nothing identifying is sent: a generic agent name and the standard JSON accept header.
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("RungVault-update-check");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await client.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                return (null, Results.Json(new { code = "update_network", message = $"The release service answered {(int)res.StatusCode}." }, statusCode: 502));
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var r = doc.RootElement;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            var assets = new List<(string, string)>();
            if (r.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var a in arr.EnumerateArray())
                    assets.Add((a.GetProperty("name").GetString() ?? "", a.GetProperty("browser_download_url").GetString() ?? ""));
            var notes = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
            if (notes.Length > 6000) notes = notes[..6000] + "…";
            return (new Latest(tag, tag.TrimStart('v', 'V'), r.GetProperty("html_url").GetString() ?? "", notes,
                r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null, assets), null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return (null, Results.Json(new { code = "update_network", message = "The release service could not be reached or answered unexpectedly." }, statusCode: 502));
        }
    }

    public static void MapUpdateEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/update");

        // Looks for a newer release. Only when an administrator asks for it: nothing is sent in the background.
        api.MapGet("/check", async (Authz z, UpdateOptions o, ISyncHttp http, IHostEnvironment env, LicenseOptions lo, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            var (latest, error) = await FetchAsync(o, http, env, ct);
            if (error is not null) return error;
            return Results.Ok(new
            {
                current = ProductInfo.Version,
                latest = latest!.Version,
                available = IsNewer(latest.Version, ProductInfo.Version),
                url = latest.Url,
                notes = latest.Notes,
                publishedAt = latest.PublishedAt,
                edition = lo.Edition,
                applySupported = o.RequestFile.Length > 0,
                assets = latest.Assets.Select(a => new { name = a.Name, url = a.Url }),
            });
        });

        // Asks the host's update service to upgrade to the latest release. The version is looked up again here, never taken from the caller.
        api.MapPost("/apply", async (Authz z, UpdateOptions o, ISyncHttp http, IHostEnvironment env, AuditService audit, CancellationToken ct) =>
        {
            if (await z.CheckAsync(Need.Admin) is { } deny) return deny;
            if (o.RequestFile.Length == 0)
                return Results.Json(new { code = "update_unsupported", message = "This installation cannot update itself. Use the command shown in the update window." }, statusCode: 409);
            var (latest, error) = await FetchAsync(o, http, env, ct);
            if (error is not null) return error;
            if (!Stable.IsMatch(latest!.Version) || !IsNewer(latest.Version, ProductInfo.Version))
                return Results.Json(new { code = "update_none", message = "No newer stable version is available." }, statusCode: 409);
            var tmp = o.RequestFile + ".tmp";
            await File.WriteAllTextAsync(tmp, latest.Version + "\n", ct);
            File.Move(tmp, o.RequestFile, overwrite: true);
            await audit.LogAsync(await z.UserAsync(), "update.request", details: $"{ProductInfo.Version} -> {latest.Version}");
            return Results.Accepted(value: new { requested = latest.Version });
        });
    }
}
