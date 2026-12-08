namespace RungVault.Domain.Licensing;

public enum LicenseState
{
    /// <summary>A valid license applies.</summary>
    Licensed,
    /// <summary>No license yet: everything works during the evaluation period.</summary>
    Trial,
    /// <summary>The subscription or license ended recently: nothing changes yet, renew now.</summary>
    Grace,
    /// <summary>The license ended, the evaluation is over, or none is valid: Community limits apply. Data stays fully readable.</summary>
    Community,
}

/// <summary>Why a license file in place does not apply. Null when it does (or when there is none).</summary>
public enum LicenseProblem { None, Revoked, WrongInstallation, WrongEdition, MaintenanceEnded, Invalid }

public sealed record EffectiveLimits(int? Users, int? Clients, int? Devices, int? Concurrent = null);

public sealed record LicenseStatus(
    LicenseState State,
    LicenseProblem Problem,
    LicensePayload? License,
    EffectiveLimits Limits,
    IReadOnlySet<string> Modules,
    /// <summary>Days left in the trial, the grace period or the subscription (null when not meaningful).</summary>
    int? DaysLeft,
    bool ExpiringSoon);

/// <summary>
/// Decides what a license allows, from facts only (no clock, no files). The rule that matters most: a missing, expired or
/// refused license never hides or deletes data. It only limits what can be created, to the Community ceilings.
/// </summary>
public static class LicensePolicy
{
    public const int TrialDays = 30, GraceDays = 30, RenewalNoticeDays = 60;

    /// <summary>Without a license (after the trial) the numbers are not limited: the code is free software. Only the paid modules stay closed.</summary>
    public static readonly EffectiveLimits Community = new(Users: null, Clients: null, Devices: null);

    public sealed record Context(
        DateOnly Today,
        string Edition,
        string InstallationId,
        DateOnly ReleaseDate,
        DateOnly? TrialStarted,
        bool IsRevoked);

    public static LicenseStatus Evaluate(LicensePayload? license, Context c)
    {
        var none = (IReadOnlySet<string>)new HashSet<string>();
        LicenseStatus Fallback(LicenseProblem problem)
        {
            if (c.TrialStarted is { } s)
            {
                var left = TrialDays - (c.Today.DayNumber - s.DayNumber);
                if (left > 0) return new(LicenseState.Trial, problem, null, new(null, null, null, null), All(), left, false);
            }
            return new(LicenseState.Community, problem, null, Community, none, null, false);
        }

        if (license is null) return Fallback(LicenseProblem.None);
        if (c.IsRevoked) return Fallback(LicenseProblem.Revoked) with { License = null };
        if (license.InstallationId is { Length: > 0 } iid && !string.Equals(iid, c.InstallationId, StringComparison.OrdinalIgnoreCase))
            return Fallback(LicenseProblem.WrongInstallation);
        if (license.Edition != Editions.Any && !string.Equals(license.Edition, c.Edition, StringComparison.OrdinalIgnoreCase))
            return Fallback(LicenseProblem.WrongEdition);
        if (license.MaintenanceUntil is { } m && c.ReleaseDate > m)
            return Fallback(LicenseProblem.MaintenanceEnded);

        var limits = new EffectiveLimits(license.Limits.Users, license.Limits.Clients, license.Limits.Devices, license.Limits.Concurrent);
        var modules = (IReadOnlySet<string>)license.Modules.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (license.Expires is not { } end)
            return new(LicenseState.Licensed, LicenseProblem.None, license, limits, modules, null, false);

        var daysLeft = end.DayNumber - c.Today.DayNumber;
        if (daysLeft >= 0)
            return new(LicenseState.Licensed, LicenseProblem.None, license, limits, modules, daysLeft, daysLeft <= RenewalNoticeDays);
        if (-daysLeft <= GraceDays)
            return new(LicenseState.Grace, LicenseProblem.None, license, limits, modules, GraceDays + daysLeft, true);
        return Fallback(LicenseProblem.None) with { License = license };
    }

    private static IReadOnlySet<string> All() => new HashSet<string>(LicenseModules.All, StringComparer.OrdinalIgnoreCase);
}

public enum LimitKind { Users, Clients, Devices }

public static class LicenseLimitsExtensions
{
    public static int? For(this EffectiveLimits l, LimitKind k) => k switch
    {
        LimitKind.Users => l.Users,
        LimitKind.Clients => l.Clients,
        _ => l.Devices,
    };
}
