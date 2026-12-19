using Prismedia.Domain.Entities;

namespace Prismedia.Domain.Assistant;

/// <summary>Outcome of checking one tool call against the run's authority.</summary>
public enum AssistantToolDecision {
    /// <summary>The call may run now.</summary>
    Allow,

    /// <summary>The call must become a proposal that a person approves first.</summary>
    RequireApproval,

    /// <summary>The call is not permitted for this run at all.</summary>
    Refuse
}

/// <summary>
/// The authority a run carries. It is fixed when the run starts; nothing the model says can
/// raise it.
/// </summary>
/// <param name="Autonomy">Autonomy granted for this run.</param>
/// <param name="IsAdmin">Whether the person the run acts for is an administrator.</param>
/// <param name="CanRequestContent">Whether that person may look up and request content from providers.</param>
public sealed record AssistantRunAuthority(AssistantAutonomyLevel Autonomy, bool IsAdmin, bool CanRequestContent);

/// <summary>
/// Decides whether a tool call may run. Policy is enforced here, server-side, from the tool's
/// declared risk and the run's fixed authority; the model only ever asks.
/// </summary>
public static class AssistantToolPolicy {
    /// <summary>
    /// True for risks whose tools never change anything themselves: they only record a proposal
    /// the person later approves. Only these tools run when the decision is
    /// <see cref="AssistantToolDecision.RequireApproval"/>.
    /// </summary>
    public static bool OnlyProposes(AssistantToolRisk risk) => risk is AssistantToolRisk.Personal or AssistantToolRisk.RequestContent or AssistantToolRisk.Command;

    /// <summary>Decides how a call at <paramref name="risk"/> is handled for a run with <paramref name="authority"/>.</summary>
    /// <param name="risk">Declared risk of the tool being called.</param>
    /// <param name="adminOnly">Whether the tool is restricted to administrators.</param>
    /// <param name="authority">Authority fixed when the run started.</param>
    /// <param name="provenToAutoApply">
    /// True only when deterministic checks have proven a mutation unambiguous and reversible.
    /// Ignored for every risk except <see cref="AssistantToolRisk.Mutate"/>.
    /// </param>
    public static AssistantToolDecision Decide(
        AssistantToolRisk risk,
        bool adminOnly,
        AssistantRunAuthority authority,
        bool provenToAutoApply = false) {
        if (adminOnly && !authority.IsAdmin) return AssistantToolDecision.Refuse;
        return risk switch {
            AssistantToolRisk.Read => AssistantToolDecision.Allow,
            AssistantToolRisk.ReadExternal => authority.IsAdmin || authority.CanRequestContent
                ? AssistantToolDecision.Allow
                : AssistantToolDecision.Refuse,
            AssistantToolRisk.Compute => AssistantToolDecision.Allow,
            AssistantToolRisk.Stage => !authority.IsAdmin
                ? AssistantToolDecision.Refuse
                : authority.Autonomy == AssistantAutonomyLevel.Investigate
                    ? AssistantToolDecision.RequireApproval
                    : AssistantToolDecision.Allow,
            AssistantToolRisk.Mutate => !authority.IsAdmin
                ? AssistantToolDecision.Refuse
                : authority.Autonomy == AssistantAutonomyLevel.Maintain && provenToAutoApply
                    ? AssistantToolDecision.Allow
                    : AssistantToolDecision.RequireApproval,
            AssistantToolRisk.Destructive => authority.IsAdmin
                ? AssistantToolDecision.RequireApproval
                : AssistantToolDecision.Refuse,
            AssistantToolRisk.Personal => AssistantToolDecision.RequireApproval,
            AssistantToolRisk.Command => AssistantToolDecision.RequireApproval,
            AssistantToolRisk.RequestContent => authority.IsAdmin || authority.CanRequestContent
                ? AssistantToolDecision.RequireApproval
                : AssistantToolDecision.Refuse,
            _ => AssistantToolDecision.Refuse
        };
    }
}
