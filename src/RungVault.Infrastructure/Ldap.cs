using System.Text;
using System.Text.RegularExpressions;
using Novell.Directory.Ldap;

namespace RungVault.Infrastructure;

/// <summary>Directory sign-in (LDAP or Active Directory). Off unless <c>RungVault:Ldap:Host</c> is set. Nothing here ever writes to the directory.</summary>
public sealed class LdapOptions
{
    public string Host { get; init; } = "";
    public int Port { get; init; }
    /// <summary>"ldaps" (TLS from the start), "starttls" or "none" (clear text: only for a test network).</summary>
    public string Security { get; init; } = "ldaps";
    /// <summary>How the user's distinguished name is built from the typed name, for example <c>{0}@example.test</c> (Active Directory) or <c>uid={0},ou=people,dc=example,dc=test</c>.</summary>
    public string UserDnTemplate { get; init; } = "";
    /// <summary>Optional: where to look the person up after the bind, to read the display name, the e-mail and the groups.</summary>
    public string SearchBase { get; init; } = "";
    public string SearchFilter { get; init; } = "(|(sAMAccountName={0})(userPrincipalName={0})(uid={0}))";
    public string AdminGroup { get; init; } = "";
    public string EngineeringGroup { get; init; } = "";
    public string TechnicianGroup { get; init; } = "";
    /// <summary>Role of a person who belongs to none of the groups above; "None" refuses them.</summary>
    public string DefaultRole { get; init; } = "ReadOnly";
    public bool Enabled => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(UserDnTemplate);
}

public sealed record LdapIdentity(string Username, string DisplayName, string? Email, IReadOnlyList<string> Groups);

/// <summary>One line of the connection test: what was tried, whether it worked, and the server's own words when it did not.</summary>
public sealed record LdapTestStep(string Step, bool Ok, string? Detail = null);

public sealed record LdapTestResult(bool Enabled, bool Ok, IReadOnlyList<LdapTestStep> Steps, string? Role = null, IReadOnlyList<string>? Groups = null);

public interface ILdapDirectory
{
    bool Enabled { get; }
    /// <summary>Walks through connect, secure channel, bind, lookup and role mapping so an administrator can see which step fails. Read-only; the password is never returned or logged.</summary>
    Task<LdapTestResult> TestAsync(string? username, string? password, CancellationToken ct = default);
    /// <summary>The person when the directory accepts the password; null otherwise (unknown name, wrong password, directory unreachable).</summary>
    Task<LdapIdentity?> AuthenticateAsync(string username, string password, CancellationToken ct = default);
}

public sealed partial class LdapDirectory(LdapOptions o) : ILdapDirectory
{
    public bool Enabled => o.Enabled;

    [GeneratedRegex("^[A-Za-z0-9._@-]{1,64}$")]
    private static partial Regex Safe();

    public static string EscapeFilter(string v)
    {
        var sb = new StringBuilder();
        foreach (var c in v)
            sb.Append(c switch { '\\' => "\\5c", '*' => "\\2a", '(' => "\\28", ')' => "\\29", '\0' => "\\00", _ => c.ToString() });
        return sb.ToString();
    }

    public async Task<LdapTestResult> TestAsync(string? username, string? password, CancellationToken ct = default)
    {
        var steps = new List<LdapTestStep>();
        if (!o.Enabled) return new LdapTestResult(false, false, steps);
        LdapConnection? c = null;
        try
        {
            var secure = o.Security.Equals("ldaps", StringComparison.OrdinalIgnoreCase);
            var port = o.Port > 0 ? o.Port : secure ? 636 : 389;
            var opts = new LdapConnectionOptions();
            if (secure) opts.UseSsl();
            c = new LdapConnection(opts);
            try { await c.ConnectAsync(o.Host, port, ct); steps.Add(new("connect", true, $"{o.Host}:{port}")); }
            catch (Exception e) when (e is not OperationCanceledException) { steps.Add(new("connect", false, e.Message)); return new(true, false, steps); }
            if (o.Security.Equals("starttls", StringComparison.OrdinalIgnoreCase))
            {
                try { await c.StartTlsAsync(ct); steps.Add(new("tls", true, "STARTTLS")); }
                catch (Exception e) when (e is not OperationCanceledException) { steps.Add(new("tls", false, e.Message)); return new(true, false, steps); }
            }
            else steps.Add(new("tls", secure, secure ? "LDAPS" : "none (clear text)"));
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                return new(true, steps.All(x => x.Ok || x.Step == "tls"), steps);
            if (!Safe().IsMatch(username)) { steps.Add(new("bind", false, "invalid user name")); return new(true, false, steps); }
            var dn = string.Format(o.UserDnTemplate, username);
            try { await c.BindAsync(dn, password, ct); steps.Add(new("bind", true, dn)); }
            catch (LdapException e) { steps.Add(new("bind", false, e.Message)); return new(true, false, steps); }
            var groups = new List<string>();
            if (string.IsNullOrWhiteSpace(o.SearchBase)) steps.Add(new("lookup", true, "no search base: groups not read"));
            else
            {
                try
                {
                    var rs = await c.SearchAsync(o.SearchBase, LdapConnection.ScopeSub, string.Format(o.SearchFilter, EscapeFilter(username)), ["displayName", "cn", "mail", "memberOf"], false, ct);
                    if (await rs.HasMoreAsync(ct))
                    {
                        var e = await rs.NextAsync(ct);
                        if (e.GetAttributeSet().TryGetValue("memberOf", out var g)) groups.AddRange(g.StringValueArray);
                        steps.Add(new("lookup", true, $"{groups.Count} group(s)"));
                    }
                    else { steps.Add(new("lookup", false, "no entry matches the search filter")); return new(true, false, steps); }
                }
                catch (LdapException e) { steps.Add(new("lookup", false, e.Message)); return new(true, false, steps); }
            }
            var role = LdapRoles.Map(o, groups);
            steps.Add(new("role", role is not null, role?.ToString() ?? "refused: no group matches and the default role is None"));
            return new(true, role is not null, steps, role?.ToString(), groups);
        }
        finally { c?.Dispose(); }
    }

    public async Task<LdapIdentity?> AuthenticateAsync(string username, string password, CancellationToken ct = default)
    {
        // An empty password makes many servers accept an anonymous bind: it must never count as a successful sign-in.
        if (!o.Enabled || string.IsNullOrEmpty(password) || !Safe().IsMatch(username)) return null;
        try
        {
            var secure = o.Security.Equals("ldaps", StringComparison.OrdinalIgnoreCase);
            var opts = new LdapConnectionOptions();
            if (secure) opts.UseSsl();
            using var c = new LdapConnection(opts);
            await c.ConnectAsync(o.Host, o.Port > 0 ? o.Port : secure ? 636 : 389, ct);
            if (o.Security.Equals("starttls", StringComparison.OrdinalIgnoreCase)) await c.StartTlsAsync(ct);
            await c.BindAsync(string.Format(o.UserDnTemplate, username), password, ct);
            var name = username; string? mail = null; var groups = new List<string>();
            if (!string.IsNullOrWhiteSpace(o.SearchBase))
            {
                var rs = await c.SearchAsync(o.SearchBase, LdapConnection.ScopeSub, string.Format(o.SearchFilter, EscapeFilter(username)), ["displayName", "cn", "mail", "memberOf"], false, ct);
                if (await rs.HasMoreAsync(ct))
                {
                    var e = await rs.NextAsync(ct);
                    var attrs = e.GetAttributeSet();
                    name = attrs.TryGetValue("displayName", out var d) ? d.StringValue : attrs.TryGetValue("cn", out var cn) ? cn.StringValue : username;
                    if (attrs.TryGetValue("mail", out var m)) mail = m.StringValue;
                    if (attrs.TryGetValue("memberOf", out var g)) groups.AddRange(g.StringValueArray);
                }
            }
            return new LdapIdentity(username, name, mail, groups);
        }
        catch (LdapException) { return null; }
        catch (Exception e) when (e is System.Net.Sockets.SocketException or IOException or TimeoutException) { return null; }
    }
}

public static class LdapRoles
{
    /// <summary>The role for a person, from their groups; null when the directory is configured to refuse people outside the groups.</summary>
    public static Domain.Role? Map(LdapOptions o, IReadOnlyList<string> groups)
    {
        bool In(string g) => !string.IsNullOrWhiteSpace(g) && groups.Any(x => x.Equals(g, StringComparison.OrdinalIgnoreCase));
        if (In(o.AdminGroup)) return Domain.Role.Admin;
        if (In(o.EngineeringGroup)) return Domain.Role.Engineering;
        if (In(o.TechnicianGroup)) return Domain.Role.Technician;
        return Enum.TryParse<Domain.Role>(o.DefaultRole, true, out var r) ? r : null;
    }
}
