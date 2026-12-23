using System.Collections.Concurrent;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Application.Settings;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Collections;
using Prismedia.Application.Entities;
using Prismedia.Application.Files;
using Prismedia.Contracts.Requests;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Collections;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Runs an approved title through the interactive request pipeline with the current visibility restrictions.</summary>
public delegate Task<RequestCommitResponse?> AssistantTitleRequest(Guid id, bool hideNsfw, CancellationToken cancellationToken);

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
/// <param name="Undo">What applying it replaced, kept so the person can reverse it.</param>
public sealed record AssistantProposal(
    Guid Id,
    Guid RunId,
    Guid UserId,
    AssistantActionKind Action,
    string Summary,
    IReadOnlyList<AssistantProposalTarget> Targets,
    AssistantProposalValues Values,
    AssistantProposalStatus Status,
    string? Result,
    AssistantProposalUndo? Undo = null) {
    /// <summary>True when it was applied and can be reversed.</summary>
    public bool CanUndo => Status == AssistantProposalStatus.Applied && Undo is not null;

    /// <summary>The client view of this proposal.</summary>
    public AssistantProposalView ToView() => new(Id, RunId, Action.ToCode(), Summary, Targets, Values, Status.ToCode(), Result, CanUndo);
}

/// <summary>One person's state on one title, as it was before a proposal changed it.</summary>
/// <param name="EntityId">The title.</param>
/// <param name="IsFavorite">Whether it was a favorite.</param>
/// <param name="Rating">Its rating, if any.</param>
/// <param name="Completed">Whether it was finished.</param>
/// <param name="ResumeSeconds">Where playback would have resumed.</param>
public sealed record AssistantTitleState(Guid EntityId, bool IsFavorite, int? Rating, bool Completed, double ResumeSeconds);

/// <summary>What an applied proposal replaced.</summary>
/// <param name="Before">Each target's state before the change, for watched, favorite and rating changes.</param>
/// <param name="CollectionId">For collection changes: the collection the titles went into.</param>
/// <param name="CreatedCollection">True when the proposal created that collection.</param>
/// <param name="Addition">The exact memberships created by the add operation.</param>
/// <param name="Removal">What a removal took out of a collection.</param>
/// <param name="Details">Each item's details before a correction.</param>
public sealed record AssistantProposalUndo(
    IReadOnlyList<AssistantTitleState>? Before = null,
    Guid? CollectionId = null,
    bool CreatedCollection = false,
    CollectionAddition? Addition = null,
    AssistantCollectionRemoval? Removal = null,
    IReadOnlyList<AssistantStoredDetails>? Details = null);

/// <summary>Titles taken out of a collection.</summary>
/// <param name="EntityIds">The titles that were removed.</param>
/// <param name="Order">Every title in the collection before the removal, in order, so they return to their places.</param>
public sealed record AssistantCollectionRemoval(IReadOnlyList<Guid> EntityIds, IReadOnlyList<Guid> Order);

/// <summary>Reads one person's own state on titles.</summary>
public interface IAssistantUserStateReader {
    /// <summary>Reads <paramref name="userId"/>'s state on each title. Titles with no state read as defaults.</summary>
    Task<IReadOnlyList<AssistantTitleState>> ReadAsync(Guid userId, IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken);
}

/// <summary>Result of running one app command.</summary>
/// <param name="Succeeded">True for a 2xx response.</param>
/// <param name="StatusCode">HTTP status.</param>
/// <param name="Message">Problem message or a short description of the response.</param>
public sealed record AssistantCommandResult(bool Succeeded, int StatusCode, string? Message);

/// <summary>
/// Runs an approved app command exactly as the app's own screens would, with the approving
/// person's credentials, so every permission check of that command applies.
/// </summary>
public interface IAssistantCommandExecutor {
    /// <summary>Runs <paramref name="command"/> as the person making the current request.</summary>
    Task<AssistantCommandResult> ExecuteAsync(AssistantAppCommand command, CancellationToken cancellationToken);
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
    /// <param name="id">Proposal id.</param>
    /// <param name="from">Status it must still have.</param>
    /// <param name="to">Status to set.</param>
    /// <param name="result">Outcome text.</param>
    /// <param name="undo">Undo data to keep; null leaves what is stored.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="targets">Titles the change created, to show on the card; null leaves what is stored.</param>
    Task<bool> TransitionAsync(
        Guid id,
        AssistantProposalStatus from,
        AssistantProposalStatus to,
        string? result,
        CancellationToken cancellationToken,
        AssistantProposalUndo? undo = null,
        IReadOnlyList<AssistantProposalTarget>? targets = null);
}

/// <summary>Outcome of deciding or undoing a proposal.</summary>
public enum AssistantDecisionOutcome {
    /// <summary>Done now.</summary>
    Decided,

    /// <summary>No proposal of the caller's has that id.</summary>
    NotFound,

    /// <summary>It is no longer in a state that allows this.</summary>
    AlreadyDecided,

    /// <summary>The caller may no longer make this change.</summary>
    Forbidden,

    /// <summary>The proposal requires current administrator access.</summary>
    AdminRequired
}

/// <summary>
/// Applies, declines and undoes proposals. It runs in the person's own request, so every change
/// goes through the same Application services, endpoints and visibility checks as the rest of the
/// app. Authority is checked again here; what the run was allowed when it proposed does not count.
/// </summary>
public sealed class AssistantProposalService(
    IAssistantProposalStore proposals,
    IAssistantRunStore runs,
    IAssistantRunSignal signal,
    ICurrentUserContext user,
    EntityCapabilityService entities,
    ICollectionCommandService collections,
    AssistantTitleRequest requestTitle,
    IAssistantUserStateReader states,
    IAssistantCommandExecutor commands,
    IConditionalSettingWriter settings,
    AssistantSeriesReview series,
    ILogger<AssistantProposalService> logger, IAssistantAttachments? uploads = null,
    AssistantProviderTitleRequest? requestProviderTitle = null,
    ICollectionItemReadService? collectionItems = null,
    IAssistantDetailsReader? details = null,
    IEntityMetadataPatchService? metadata = null) {
    /// <summary>Approves (applies) or declines proposal <paramref name="id"/> for the current person.</summary>
    public async Task<(AssistantDecisionOutcome Outcome, AssistantProposalView? Proposal)> DecideAsync(
        Guid id, bool approve, CancellationToken cancellationToken) {
        var proposal = await proposals.GetAsync(id, cancellationToken);
        if (proposal is null || proposal.UserId != user.UserId) return (AssistantDecisionOutcome.NotFound, null);
        if (proposal.Status != AssistantProposalStatus.Pending) return (AssistantDecisionOutcome.AlreadyDecided, proposal.ToView());
        if (approve && proposal.Action == AssistantActionKind.Request && !user.CanRequestContent) {
            return (AssistantDecisionOutcome.Forbidden, proposal.ToView());
        }

        if (approve && (proposal.Action is AssistantActionKind.SetSetting or AssistantActionKind.ImportAttachment or AssistantActionKind.EditDetails || proposal.Values.Series is not null) && !user.IsAdmin)
            return (AssistantDecisionOutcome.AdminRequired, proposal.ToView());

        var claimed = approve ? AssistantProposalStatus.Applying : AssistantProposalStatus.Declined;
        if (!await proposals.TransitionAsync(id, AssistantProposalStatus.Pending, claimed, null, cancellationToken)) {
            return (AssistantDecisionOutcome.AlreadyDecided, (await proposals.GetAsync(id, cancellationToken))?.ToView());
        }

        var decided = proposal with { Status = claimed };
        if (approve) {
            Applied applied;
            try {
                applied = await ApplyAsync(proposal, cancellationToken);
            } catch (OperationCanceledException) {
                applied = Applied.Failed("Interrupted before completion could be confirmed. Check the current state before retrying.");
            } catch (Exception exception) when (exception is not OperationCanceledException) {
                logger.LogWarning(exception, "Applying assistant proposal {ProposalId} failed.", id);
                applied = Applied.Failed("Something went wrong while applying this.");
            }
            decided = applied.Failure is null
                ? decided with { Status = AssistantProposalStatus.Applied, Result = applied.Result, Undo = applied.Undo, Targets = applied.Targets ?? decided.Targets }
                : decided with { Status = AssistantProposalStatus.Failed, Result = applied.Failure };
            // The HTTP client can disconnect after a mutation. Persist its outcome even in that case.
            using var finish = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await proposals.TransitionAsync(id, claimed, decided.Status, decided.Result, finish.Token, decided.Undo, applied.Targets);
            return (AssistantDecisionOutcome.Decided, await RecordAsync(decided, finish.Token));
        }

        return (AssistantDecisionOutcome.Decided, await RecordAsync(decided, cancellationToken));
    }

    /// <summary>Reverses an applied proposal, restoring what it replaced.</summary>
    public async Task<(AssistantDecisionOutcome Outcome, AssistantProposalView? Proposal)> UndoAsync(Guid id, CancellationToken cancellationToken) {
        var proposal = await proposals.GetAsync(id, cancellationToken);
        if (proposal is null || proposal.UserId != user.UserId) return (AssistantDecisionOutcome.NotFound, null);
        if (proposal.Action is AssistantActionKind.SetSetting or AssistantActionKind.EditDetails && !user.IsAdmin)
            return (AssistantDecisionOutcome.AdminRequired, proposal.ToView());
        if (!proposal.CanUndo) return (AssistantDecisionOutcome.AlreadyDecided, proposal.ToView());
        if (!await proposals.TransitionAsync(id, AssistantProposalStatus.Applied, AssistantProposalStatus.Undone, "Undone.", cancellationToken)) {
            return (AssistantDecisionOutcome.AlreadyDecided, (await proposals.GetAsync(id, cancellationToken))?.ToView());
        }

        string? failure;
        try {
            failure = await RestoreAsync(proposal, proposal.Undo!, cancellationToken);
        } catch (Exception exception) when (exception is not OperationCanceledException) {
            logger.LogWarning(exception, "Undoing assistant proposal {ProposalId} failed.", id);
            failure = "Something went wrong while undoing this.";
        }
        var undone = proposal with { Status = AssistantProposalStatus.Undone, Result = "Undone." };
        if (failure is not null) {
            undone = proposal with { Result = failure };
            await proposals.TransitionAsync(id, AssistantProposalStatus.Undone, AssistantProposalStatus.Applied, failure, cancellationToken);
        }
        return (AssistantDecisionOutcome.Decided, await RecordAsync(undone, cancellationToken));
    }

    /// <summary>Records the proposal's new state on its run, so the conversation shows it after a reload.</summary>
    private async Task<AssistantProposalView> RecordAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
        var view = proposal.ToView();
        await runs.AppendAsync(proposal.RunId, [AssistantRunEventDraft.Of(AssistantEventKind.Decision, new AssistantProposalEvent(view))], cancellationToken);
        await signal.NotifyChangedAsync(proposal.RunId, cancellationToken);
        return view;
    }

    private sealed record Applied(
        string? Result, string? Failure, AssistantProposalUndo? Undo, IReadOnlyList<AssistantProposalTarget>? Targets = null) {
        public static Applied Failed(string failure) => new(null, failure, null);
    }

    /// <summary>Applies one approved proposal, keeping what it replaces when that can be restored.</summary>
    private async Task<Applied> ApplyAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
        var values = proposal.Values;
        var ids = proposal.Targets.Select(target => target.EntityId).ToArray();
        switch (proposal.Action) {
            case AssistantActionKind.SetWatched:
            case AssistantActionKind.SetFavorite:
            case AssistantActionKind.Rate:
                return await ApplyPersonalAsync(proposal, ids, cancellationToken);
            case AssistantActionKind.AddToCollection:
                return await AddToCollectionAsync(proposal, cancellationToken);
            case AssistantActionKind.RemoveFromCollection when values.CollectionId is { } collectionId && collectionItems is not null:
                return await RemoveFromCollectionAsync(collectionId, ids, collectionItems, cancellationToken);
            case AssistantActionKind.EditDetails when values.Details is { } edit && details is not null && metadata is not null:
                return await EditDetailsAsync(edit, ids, details, metadata, cancellationToken);
            case AssistantActionKind.Request when values.Series is { } scope: {
                if (!RequestingSeries.TryAdd(scope.SeriesId, 0))
                    return Applied.Failed("Another assistant request for this series is in progress. Check again when it finishes.");
                try {
                    return await RequestEpisodesAsync(scope, proposal, ids, cancellationToken);
                } finally {
                    RequestingSeries.TryRemove(scope.SeriesId, out _);
                }
            }
            case AssistantActionKind.Request when values.Provider is { } provider && requestProviderTitle is not null:
                return await RequestProviderTitleAsync(provider, requestProviderTitle, cancellationToken);
            case AssistantActionKind.Request: {
                var done = 0;
                foreach (var id in ids) {
                    if (await requestTitle(id, !user.AllowNsfw, cancellationToken) is not null) done++;
                }
                return done == 0
                    ? Applied.Failed("Nothing could be requested. The titles may be gone or have no provider to search.")
                    : new Applied(done == ids.Length ? "Requested." : $"Requested {done} of {ids.Length}.", null, null);
            }
            case AssistantActionKind.SetSetting when values.Setting is { } change: {
                var failure = await AssistantSettings.SaveAsync(settings, change, reverse: false, cancellationToken);
                return failure is null ? new Applied("Saved.", null, new AssistantProposalUndo()) : Applied.Failed(failure);
            }
            case AssistantActionKind.ImportAttachment when values.Import is { } file && uploads != null: {
                try {
                    await uploads.ImportAsync(file, cancellationToken);
                } catch (FileConflictException) {
                    return Applied.Failed("A file already exists there. Nothing was replaced. Choose another folder.");
                } catch (AssistantRunException error) {
                    return Applied.Failed(error.Message);
                }
                return new Applied($"Moved {file.Name} into {file.Library}.", null, null);
            }
            case AssistantActionKind.AppCommand when values.Command is { } command: {
                var result = await commands.ExecuteAsync(command, cancellationToken);
                return result.Succeeded
                    ? new Applied(result.Message ?? "Done.", null, null)
                    : Applied.Failed(result.Message ?? $"The app refused this ({result.StatusCode}).");
            }
            default:
                return Applied.Failed("This action is not supported.");
        }
    }

    /// <summary>Requests one provider title and reports what actually started.</summary>
    private async Task<Applied> RequestProviderTitleAsync(
        AssistantProviderRequest provider, AssistantProviderTitleRequest request, CancellationToken cancellationToken) {
        RequestCommitResponse? response;
        try {
            response = await request(provider, !user.AllowNsfw, cancellationToken);
        } catch (Exception exception) when (exception is RequestCommitValidationException or RequestProposalChangedException
            or ExternalIdentityAmbiguityException or PluginProviderUnavailableException) {
            return Applied.Failed(exception.Message);
        }
        if (response is null) return Applied.Failed($"{provider.Title.ProviderName} no longer lists this title. Nothing was requested.");

        var started = response.Items.Count(item => item.Outcome == RequestCommitOutcome.Requested);
        var active = response.Items.Count(item => item.Outcome == RequestCommitOutcome.AlreadyRequested);
        var owned = response.Items.Count(item => item.Outcome == RequestCommitOutcome.AlreadyOwned);
        var total = response.Items.Count;
        var result = total switch {
            0 => "Following for new releases. Nothing was requested now.",
            _ when started == total => total == 1 ? "Requested. Check Downloads for progress." : $"Requested {total} items. Check Downloads for progress.",
            _ when owned == total => "Already in your library. Nothing new was requested.",
            _ when active == total => "Already requested. Check Downloads for progress.",
            _ => $"Requested {started} of {total}. {active} already requested, {owned} already in your library."
        };
        var entityId = response.ContainerEntityId ?? (total == 1 ? response.Items[0].EntityId : null);
        return new Applied(result, null, null, entityId is { } id && Target(id, provider.Title) is { } target ? [target] : null);
    }

    private static AssistantProposalTarget? Target(Guid id, AssistantProviderTitle title) =>
        title.Request.Kind.TryDecodeAs<RequestMediaKind>(out var kind) && RequestKindRegistry.Find(kind) is { } descriptor
            ? new AssistantProposalTarget(id, descriptor.WantedEntityKind.ToCode(), title.Title, title.Creator)
            : null;

    // Approval is API-only. Reject overlapping batches in this API process and never queue stale approvals.
    private static readonly ConcurrentDictionary<Guid, byte> RequestingSeries = new();

    private async Task<Applied> RequestEpisodesAsync(AssistantSeriesScope scope, AssistantProposal proposal, Guid[] ids, CancellationToken cancellationToken) {
        if (!await series.StillEligibleAsync(scope, proposal.Targets, !user.AllowNsfw, cancellationToken))
            return Applied.Failed("The series or its requests changed. Check the series again. No requests were started.");
        var started = 0;
        foreach (var id in ids) {
            try {
                if (started > 0 && !await series.StillEligibleAsync(scope, [proposal.Targets[started]], !user.AllowNsfw, cancellationToken)) break;
                var response = await requestTitle(id, !user.AllowNsfw, cancellationToken);
                if (response?.Items.Any(item => item.EntityId == id && item.Outcome == RequestCommitOutcome.Requested
                    && (item.AcquisitionId != null || item.JobGraphId != null)) != true) break;
                started++;
            } catch (OperationCanceledException) {
                return Applied.Failed($"Interrupted after confirming {started} of {ids.Length} requests in order. Check Downloads before retrying.");
            } catch (Exception exception) {
                logger.LogWarning(exception, "Stopped episode requests for proposal {ProposalId}.", proposal.Id);
                break;
            }
        }
        return started == ids.Length
            ? new Applied($"Requested {started} of {ids.Length}. Check Downloads for progress.", null, null)
            : Applied.Failed($"Confirmed {started} of {ids.Length} requests in order. Stopped at the first unconfirmed request. Check Downloads before retrying.");
    }

    private async Task<Applied> ApplyPersonalAsync(AssistantProposal proposal, Guid[] ids, CancellationToken cancellationToken) {
        var before = await states.ReadAsync(user.UserId, ids, cancellationToken);
        var changed = new List<AssistantTitleState>();
        var unchanged = 0;
        foreach (var state in before) {
            if (HasProposedValue(proposal, state)) {
                unchanged++;
                continue;
            }
            if (await WritePersonalAsync(proposal, state.EntityId, restore: null, cancellationToken)) changed.Add(state);
        }
        var done = changed.Count + unchanged;
        if (done == 0) return Applied.Failed("None of these titles could be changed. They may be gone or hidden.");
        var message = done < ids.Length ? $"Updated {changed.Count} of {ids.Length}. {unchanged} already matched. The rest are gone or hidden."
            : changed.Count == 0 ? "These titles already matched." : "Done.";
        return new Applied(message, null, changed.Count == 0 ? null : new AssistantProposalUndo(changed));
    }

    private static bool HasProposedValue(AssistantProposal proposal, AssistantTitleState state) => proposal.Action switch {
        AssistantActionKind.SetWatched => state.Completed == (proposal.Values.Watched ?? true),
        AssistantActionKind.SetFavorite => state.IsFavorite == (proposal.Values.Favorite ?? true),
        AssistantActionKind.Rate => state.Rating == proposal.Values.Rating,
        _ => false
    };

    private async Task<bool> WritePersonalAsync(
        AssistantProposal proposal, Guid id, AssistantTitleState? restore, CancellationToken cancellationToken) =>
        proposal.Action switch {
            // The watched toggle preserves the playback cursor. Never replay an old position over newer progress.
            AssistantActionKind.SetWatched => await entities.UpdateConsumptionAsync(
                id, null, null, restore?.Completed ?? proposal.Values.Watched ?? true, cancellationToken) is not null,
            AssistantActionKind.SetFavorite => await entities.UpdateFlagsAsync(
                id, restore?.IsFavorite ?? proposal.Values.Favorite ?? true, null, null, cancellationToken) is not null,
            AssistantActionKind.Rate => await entities.RateAsync(
                id, restore is null ? proposal.Values.Rating : restore.Rating, cancellationToken) is not null,
            _ => false
        };

    private async Task<string?> RestorePersonalAsync(AssistantProposal proposal, AssistantProposalUndo undo, CancellationToken cancellationToken) {
        // Earlier cards also recorded titles whose value was already correct.
        var changed = (undo.Before ?? []).Where(state => !HasProposedValue(proposal, state)).ToArray();
        var current = (await states.ReadAsync(user.UserId, changed.Select(state => state.EntityId).ToArray(), cancellationToken))
            .ToDictionary(state => state.EntityId);
        foreach (var before in changed) {
            if (!current.TryGetValue(before.EntityId, out var now) || !HasProposedValue(proposal, now)
                || proposal.Action == AssistantActionKind.SetWatched && now.ResumeSeconds != before.ResumeSeconds)
                return "A title changed after approval. Your newer changes were kept.";
        }
        foreach (var before in changed) {
            if (!await WritePersonalAsync(proposal, before.EntityId, before, cancellationToken))
                return "Some titles could not be restored. Review the changes in your library.";
        }
        return null;
    }

    private async Task<Applied> AddToCollectionAsync(AssistantProposal proposal, CancellationToken cancellationToken) {
        var values = proposal.Values;
        var collectionId = values.CollectionId;
        var created = false;
        if (collectionId is null) {
            var made = await collections.CreateAsync(
                new CollectionWriteRequest(values.CollectionTitle ?? "Collection", null, null, null, null, null, null), cancellationToken);
            if (made.Status != CollectionCommandStatus.Succeeded || made.Collection is null) {
                return Applied.Failed(made.Message ?? "The collection could not be created.");
            }
            collectionId = made.Collection.Id;
            created = true;
        }
        var items = proposal.Targets
            .Select(target => new CollectionItemReference(target.Kind.DecodeAs<EntityKind>(), target.EntityId))
            .ToArray();
        var added = await collections.AddItemsAsync(collectionId.Value, new CollectionAddItemsRequest(items), cancellationToken);
        if (added.Status != CollectionCommandStatus.Succeeded) return Applied.Failed(added.Message ?? "The collection is no longer available.");
        if (added.Count == 0) return new Applied("These titles were already in the collection.", null, null);
        return new Applied($"Added to {values.CollectionTitle ?? "the collection"}.", null,
            added.Addition is null ? null : new AssistantProposalUndo(CollectionId: collectionId, CreatedCollection: created, Addition: added.Addition));
    }

    private async Task<Applied> RemoveFromCollectionAsync(
        Guid collectionId, Guid[] ids, ICollectionItemReadService items, CancellationToken cancellationToken) {
        var before = (await items.ListItemsAsync(collectionId, !user.AllowNsfw, cancellationToken)).Items.OrderBy(item => item.SortOrder).ToArray();
        var rows = before.Where(item => ids.Contains(item.EntityId) && item.Source == CollectionItemSource.Manual).ToArray();
        if (rows.Length == 0) return new Applied("These titles were not in the collection.", null, null);
        var removed = await collections.RemoveItemsAsync(collectionId, new CollectionRemoveItemsRequest(ItemIds: rows.Select(row => row.Id).ToArray()), cancellationToken);
        if (removed.Status != CollectionCommandStatus.Succeeded) return Applied.Failed(removed.Message ?? "The collection is no longer available.");
        return new Applied("Removed.", null, new AssistantProposalUndo(CollectionId: collectionId,
            Removal: new AssistantCollectionRemoval(rows.Select(row => row.EntityId).ToArray(), before.Select(item => item.EntityId).ToArray())));
    }

    private async Task<string?> ReturnToCollectionAsync(Guid collectionId, AssistantCollectionRemoval removal,
        IReadOnlyList<AssistantProposalTarget> targets, ICollectionItemReadService items, CancellationToken cancellationToken) {
        var returning = targets.Where(target => removal.EntityIds.Contains(target.EntityId))
            .Select(target => new CollectionItemReference(target.Kind.DecodeAs<EntityKind>(), target.EntityId)).ToArray();
        var added = await collections.AddItemsAsync(collectionId, new CollectionAddItemsRequest(returning), cancellationToken);
        if (added.Status != CollectionCommandStatus.Succeeded) return added.Message ?? "The collection is no longer available.";
        // Titles added since keep their places at the end.
        var places = removal.Order.Select((id, index) => (id, index)).DistinctBy(place => place.id).ToDictionary(place => place.id, place => place.index);
        var now = (await items.ListItemsAsync(collectionId, !user.AllowNsfw, cancellationToken)).Items;
        var order = now.OrderBy(item => places.GetValueOrDefault(item.EntityId, int.MaxValue)).ThenBy(item => item.SortOrder).Select(item => item.Id).ToArray();
        await collections.ReorderItemsAsync(collectionId, new CollectionReorderItemsRequest(order), cancellationToken);
        return null;
    }

    private static async Task<Applied> EditDetailsAsync(AssistantDetailsEdit edit, Guid[] ids, IAssistantDetailsReader details,
        IEntityMetadataPatchService metadata, CancellationToken cancellationToken) {
        var changed = new List<AssistantStoredDetails>();
        var current = await details.ReadAsync(ids, cancellationToken);
        foreach (var stored in current) {
            var next = AssistantDetails.After(stored, edit);
            if (AssistantDetails.Same(stored, next)) continue;
            if (await AssistantDetails.SaveAsync(metadata, stored, next, cancellationToken)) changed.Add(stored);
        }
        if (current.Count == 0) return Applied.Failed("These titles are gone. Nothing was changed.");
        if (changed.Count == 0) return new Applied("The details already matched.", null, null);
        return new Applied(changed.Count == ids.Length ? "Saved." : $"Changed {changed.Count} of {ids.Length}. The rest already matched or are gone.",
            null, new AssistantProposalUndo(Details: changed));
    }

    private static async Task<string?> RestoreDetailsAsync(IReadOnlyList<AssistantStoredDetails> before, AssistantDetailsEdit edit,
        IAssistantDetailsReader details, IEntityMetadataPatchService metadata, CancellationToken cancellationToken) {
        var current = (await details.ReadAsync(before.Select(item => item.EntityId).ToArray(), cancellationToken)).ToDictionary(item => item.EntityId);
        // Check everything first, so a newer edit is never half overwritten.
        foreach (var old in before) {
            if (!current.TryGetValue(old.EntityId, out var now) || !AssistantDetails.Same(now, AssistantDetails.After(old, edit)))
                return "Some details changed after approval. Your newer changes were kept.";
        }
        foreach (var old in before) {
            if (!await AssistantDetails.SaveAsync(metadata, current[old.EntityId], old, cancellationToken))
                return "Some details could not be restored. Review the changes in your library.";
        }
        return null;
    }

    /// <summary>Restores what an applied proposal replaced. Returns a failure reason, or null.</summary>
    private async Task<string?> RestoreAsync(AssistantProposal proposal, AssistantProposalUndo undo, CancellationToken cancellationToken) {
        switch (proposal.Action) {
            case AssistantActionKind.SetWatched:
            case AssistantActionKind.SetFavorite:
            case AssistantActionKind.Rate:
                return await RestorePersonalAsync(proposal, undo, cancellationToken);
            case AssistantActionKind.SetSetting when proposal.Values.Setting is { } change:
                return await AssistantSettings.SaveAsync(settings, change, reverse: true, cancellationToken);
            case AssistantActionKind.AddToCollection when undo.CollectionId is { } collectionId:
                if (undo.Addition is not { } addition) return "This older card cannot verify which entries it added. Review the collection instead.";
                if (undo.CreatedCollection) {
                    return await collections.DeleteUnchangedAsync(collectionId, addition, cancellationToken)
                        ? null : "The collection changed after approval. It was kept with all its titles.";
                }
                var removed = await collections.RemoveItemsAsync(collectionId, new CollectionRemoveItemsRequest(ItemIds: addition.ItemIds), cancellationToken);
                return removed.Status == CollectionCommandStatus.Succeeded ? null : removed.Message ?? "The titles could not be removed.";
            case AssistantActionKind.RemoveFromCollection when undo is { CollectionId: { } from, Removal: { } removal } && collectionItems is not null:
                return await ReturnToCollectionAsync(from, removal, proposal.Targets, collectionItems, cancellationToken);
            case AssistantActionKind.EditDetails when undo.Details is { } before && proposal.Values.Details is { } edit && details is not null && metadata is not null:
                return await RestoreDetailsAsync(before, edit, details, metadata, cancellationToken);
            default:
                return "This change cannot be undone.";
        }
    }
}
