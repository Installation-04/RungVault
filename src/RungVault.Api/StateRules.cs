using RungVault.Domain;

namespace RungVault.Api;

/// <summary>The review flow, in one place: which transitions exist and what role each one needs.</summary>
public static class StateRules
{
    /// <summary>The permission a transition needs, or null when the transition does not exist.</summary>
    public static Need? NeedFor(VersionState from, VersionState to, bool actorIsAuthor) => (from, to) switch
    {
        (VersionState.Draft, VersionState.InReview) => Need.Write,
        (VersionState.InReview, VersionState.Draft) => actorIsAuthor ? Need.Write : Need.Approve,
        (VersionState.InReview, VersionState.Validated) => Need.Approve,
        (VersionState.Validated, VersionState.Production) => Need.Approve,
        (VersionState.Validated or VersionState.Production, VersionState.Draft) => Need.Approve,
        (VersionState.Production, VersionState.Validated) => Need.Approve,
        _ => null,
    };
}
