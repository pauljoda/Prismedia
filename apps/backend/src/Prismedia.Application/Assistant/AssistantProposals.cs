using Microsoft.Extensions.Logging;
using Prismedia.Application.Collections;
using Prismedia.Application.Entities;
using Prismedia.Application.Requests;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>
/// A change the assistant proposed for one person. It is inert until that person decides it.
/// </summary>
/// <param name="Id">Proposal id.</param>
/// <param name="RunId">Run that proposed it.</param>
/// <param name="UserId">The person the run acted for; the only one who may decide it.</param>
/// <param name="Action">What it changes.</param>
/// <param name="Summary">One line describing the change.</param>
/// <param name="Targets">Titles it changes, resolved and visibility-checked when proposed.</param>
/// <param name="Values">What it sets.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="Result">Outcome text once decided.</param>
public sealed record AssistantProposal(
    Guid Id,
    Guid RunId,
    Guid UserId,
    AssistantActionKind Action,
    string Summary,
    IReadOnlyList<AssistantProposalTarget> Targets,
    AssistantProposalValues Values,
    AssistantProposalStatus Status,
    string? Result) {
    /// <summary>The client view of this proposal.</summary>
    public AssistantProposalView ToView() => new(Id, RunId, Action.ToCode(), Summary, Targets, Values, Status.ToCode(), Result);
}

/// <summary>Persistence for assistant proposals.</summary>
public interface IAssistantProposalStore {
    /// <summary>Saves a new pending proposal.</summary>
    Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken);

    /// <summary>Reads one proposal, or null.</summary>
    Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Moves a proposal from <paramref name="from"/> to <paramref name="to"/> atomically. Returns false
    /// when it was no longer in <paramref name="from"/>, so two decisions can never both apply.
    /// </summary>
    Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result, CancellationToken cancellationToken);
}

/// <summary>Outcome of deciding a proposal.</summary>
public enum AssistantDecisionOutcome {
    /// <summary>Decided now.</summary>
    Decided,

    /// <summary>No proposal of the caller's has that id.</summary>
    NotFound,

    /// <summary>It was already decided.</summary>
    AlreadyDecided,

    /// <summary>The caller may no longer make this change.</summary>
    Forbidden
}

/// <summary>
/// Applies or declines proposals. It runs in the person's own request, so every change goes
/// through the same Application services and visibility checks as the buttons elsewhere in the
/// app. Authority is checked again here; what the run was allowed when it proposed does not count.
/// </summary>
public sealed class AssistantProposalService(
    IAssistantProposalStore proposals,
    IAssistantRunStore runs,
    IAssistantRunSignal signal,
    ICurrentUserContext user,
    EntityCapabilityService entities,
    ICollectionCommandService collections,
    RequestCommitService requests,
    ILogger<AssistantProposalService> logger) {
    /// <summary>Approves (applies) or declines proposal <paramref name="id"/> for the current person.</summary>
    public async Task<(AssistantDecisionOutcome Outcome, AssistantProposalView? Proposal)> DecideAsync(
        Guid id, bool approve, CancellationToken cancellationToken) {
        var proposal = await proposals.GetAsync(id, cancellationToken);
        if (proposal is null || proposal.UserId != user.UserId) return (AssistantDecisionOutcome.NotFound, null);
        if (proposal.Status != AssistantProposalStatus.Pending) return (AssistantDecisionOutcome.AlreadyDecided, proposal.ToView());
        if (approve && proposal.Action == AssistantActionKind.Request && !user.CanRequestContent) {
            return (AssistantDecisionOutcome.Forbidden, proposal.ToView());
        }

        var claimed = approve ? AssistantProposalStatus.Applied : AssistantProposalStatus.Declined;
        if (!await proposals.TransitionAsync(id, AssistantProposalStatus.Pending, claimed, null, cancellationToken)) {
            return (AssistantDecisionOutcome.AlreadyDecided, (await proposals.GetAsync(id, cancellationToken))?.ToView());
        }

        var decided = proposal with { Status = claimed };
        if (approve) {
            string? failure;
            string? applied;
            try {
                (applied, failure) = await ApplyAsync(proposal, cancellationToken);
            } catch (Exception exception) when (exception is not OperationCanceledException) {
                logger.LogWarning(exception, "Applying assistant proposal {ProposalId} failed.", id);
                (applied, failure) = (null, "Something went wrong while applying this.");
            }
            decided = failure is null
                ? decided with { Result = applied }
                : decided with { Status = AssistantProposalStatus.Failed, Result = failure };
            await proposals.TransitionAsync(id, AssistantProposalStatus.Applied, decided.Status, decided.Result, cancellationToken);
        }

        var view = decided.ToView();
        await runs.AppendAsync(proposal.RunId, [AssistantRunEventDraft.Of(AssistantEventKind.Decision, new AssistantProposalEvent(view))], cancellationToken);
        await signal.NotifyChangedAsync(proposal.RunId, cancellationToken);
        return (AssistantDecisionOutcome.Decided, view);
    }

    /// <summary>Applies one approved proposal. Returns a result line, or a failure reason.</summary>
    private async Task<(string? Applied, string? Failure)> ApplyAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
        var values = proposal.Values;
        var ids = proposal.Targets.Select(target => target.EntityId).ToArray();
        switch (proposal.Action) {
            case AssistantActionKind.SetWatched: {
                var done = 0;
                foreach (var id in ids) {
                    if (await entities.UpdateConsumptionAsync(id, null, null, values.Watched ?? true, cancellationToken) is not null) done++;
                }
                return Counted(done, ids.Length);
            }
            case AssistantActionKind.SetFavorite: {
                var done = 0;
                foreach (var id in ids) {
                    if (await entities.UpdateFlagsAsync(id, values.Favorite ?? true, null, null, cancellationToken) is not null) done++;
                }
                return Counted(done, ids.Length);
            }
            case AssistantActionKind.Rate: {
                var done = 0;
                foreach (var id in ids) {
                    if (await entities.RateAsync(id, values.Rating, cancellationToken) is not null) done++;
                }
                return Counted(done, ids.Length);
            }
            case AssistantActionKind.AddToCollection: {
                var collectionId = values.CollectionId;
                if (collectionId is null) {
                    var created = await collections.CreateAsync(
                        new CollectionWriteRequest(values.CollectionTitle ?? "Collection", null, null, null, null, null, null), cancellationToken);
                    if (created.Status != CollectionCommandStatus.Succeeded || created.Collection is null) {
                        return (null, created.Message ?? "The collection could not be created.");
                    }
                    collectionId = created.Collection.Id;
                }
                var items = proposal.Targets
                    .Select(target => new CollectionItemReference(target.Kind.DecodeAs<EntityKind>(), target.EntityId))
                    .ToArray();
                var added = await collections.AddItemsAsync(collectionId.Value, new CollectionAddItemsRequest(items), cancellationToken);
                return added.Status == CollectionCommandStatus.Succeeded
                    ? ($"Added to {values.CollectionTitle ?? "the collection"}.", null)
                    : (null, added.Message ?? "The collection is no longer available.");
            }
            case AssistantActionKind.Request: {
                var done = 0;
                foreach (var id in ids) {
                    if (await requests.RequestEntityAsync(id, !user.AllowNsfw, cancellationToken) is not null) done++;
                }
                return done == 0
                    ? (null, "Nothing could be requested. The titles may be gone or have no provider to search.")
                    : (done == ids.Length ? "Requested." : $"Requested {done} of {ids.Length}.", null);
            }
            default:
                return (null, "This action is not supported.");
        }
    }

    private static (string? Applied, string? Failure) Counted(int done, int total) => done switch {
        0 => (null, "None of these titles could be changed. They may be gone or hidden."),
        _ when done == total => ("Done.", null),
        _ => ($"Changed {done} of {total}; the rest are gone or hidden.", null)
    };
}
