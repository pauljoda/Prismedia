using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A new chat run's persisted identifiers.</summary>
public sealed record AssistantChatStart(Guid ConversationId, Guid UserMessageId, Guid AssistantMessageId, Guid RunId);

/// <summary>Input for persisting a new chat turn.</summary>
public sealed record NewAssistantChatTurn(
    Guid UserId,
    Guid? ConversationId,
    string Text,
    Guid? ContextEntityId,
    string? ContextRoute,
    double? ContextPositionSeconds,
    bool HideNsfw,
    AssistantAutonomyLevel Autonomy,
    AssistantRunBudget Budget,
    AssistantModelSelection? Selection = null,
    bool ChangeSelection = false, AssistantAttachmentBatch? Attachments = null, Guid[]? AdditionalContextEntityIds = null);

/// <summary>Input for answering a conversation's last message again.</summary>
/// <param name="Text">Replacement text for that message, or null to keep it.</param>
/// <param name="Selection">Model to use when <paramref name="ChangeSelection"/>; null is the default.</param>
public sealed record RetryAssistantTurn(
    Guid UserId,
    Guid ConversationId,
    string? Text,
    bool HideNsfw,
    AssistantAutonomyLevel Autonomy,
    AssistantRunBudget Budget,
    AssistantModelSelection? Selection,
    bool ChangeSelection);

/// <summary>A stored conversation with its model choice and messages.</summary>
public sealed record AssistantStoredConversation(string Title, AssistantModelSelection? Selection, IReadOnlyList<AssistantStoredMessage> Messages);

/// <summary>A message stored in a conversation, with the run that produced it.</summary>
public sealed record AssistantStoredMessage(Guid Id, string Role, string Text, Guid? RunId, AssistantRunStatus? RunStatus, DateTimeOffset CreatedAt);

/// <summary>Persistence of a person's private conversations.</summary>
public interface IAssistantConversationStore {
    /// <summary>
    /// Creates the conversation when needed, the user's message, an empty assistant message and a
    /// queued run, in one transaction. Returns null when the conversation is not the user's.
    /// </summary>
    Task<AssistantChatStart?> StartTurnAsync(NewAssistantChatTurn turn, CancellationToken cancellationToken);

    /// <summary>Lists the user's conversations, most recent first.</summary>
    Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(Guid userId, int limit, CancellationToken cancellationToken, bool showNsfw = false);

    /// <summary>Reads one of the user's conversations, or null when it is not theirs.</summary>
    Task<AssistantStoredConversation?> GetAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken, bool showNsfw = false);

    /// <summary>Checks replay and resume access without reading any event payloads.</summary>
    Task<bool> CanReadRunAsync(Guid userId, Guid runId, bool showNsfw, CancellationToken token);

    /// <summary>Checks proposal access before a decision can expose its summary or modify the library.</summary>
    Task<bool> CanReadProposalAsync(Guid userId, Guid proposalId, bool showNsfw, CancellationToken token);

    /// <summary>
    /// Replaces the reply to the conversation's last message with a new queued run, after removing
    /// that reply. Returns null when the conversation is not the user's; an error when it cannot retry.
    /// </summary>
    Task<(AssistantChatStart? Started, string? Error)?> RetryTurnAsync(RetryAssistantTurn turn, CancellationToken cancellationToken);

    /// <summary>Renames one of the user's conversations.</summary>
    Task<bool> RenameAsync(Guid userId, Guid conversationId, string title, CancellationToken cancellationToken);

    /// <summary>Deletes one of the user's conversations and its runs.</summary>
    Task<bool> DeleteAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken);

    /// <summary>Requests cancellation of one of the user's runs. Returns false when it is not theirs.</summary>
    Task<bool> RequestCancelAsync(Guid userId, Guid runId, CancellationToken cancellationToken);
}

/// <summary>Validation outcome for a chat message.</summary>
public sealed record AssistantSendResult(AssistantChatStart? Started, string? Error, bool NotFound = false);

/// <summary>
/// Chat use cases for the API: send a message, read history, cancel. Runs execute in the worker;
/// this service only validates and records them.
/// </summary>
public sealed class AssistantConversationService(
    AssistantChatModelService chatModels,
    IAssistantConversationStore conversations,
    IAssistantRunStore runs,
    IAssistantRunSignal signal,
    ICurrentUserContext currentUser,
    IAssistantCatalogReader catalog, IAssistantAttachments? uploads = null) {
    /// <summary>Longest message accepted.</summary>
    public const int MaxMessageLength = 4000;

    private Guid UserId => currentUser.IsAuthenticated ? currentUser.UserId
        : throw new InvalidOperationException("The assistant requires a signed-in user.");

    /// <summary>Records the message and queues a run to answer it.</summary>
    public async Task<AssistantSendResult> SendAsync(SendAssistantMessageRequest request, CancellationToken cancellationToken) {
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length == 0 || text.Length > MaxMessageLength || text.Any(ch => char.IsControl(ch) && ch is not '\n' and not '\t')) {
            return new(null, $"Enter a message of 1 to {MaxMessageLength} characters.");
        }
        var context = request.Context;
        var hideNsfw = !request.ShowNsfw || !currentUser.AllowNsfw;
        var additional = context?.AdditionalEntityIds ?? [];
        if (additional.Length > 7 || additional.Length > 0 && context?.EntityId is null)
            return new(null, "Choose up to eight library items for context.");
        if (context?.EntityId is { } first) {
            Guid[] ids = [first, .. additional];
            if (ids.Distinct().Count() != ids.Length) return new(null, "Include each library item only once.");
            var visible = await catalog.VisibleAsync(ids, hideNsfw, cancellationToken);
            if (visible.Count != ids.Length) return new(null, "A selected library item is no longer available. Check the context and try again.");
        }
        var route = context?.Route is { Length: > 0 and <= 300 } path && path.StartsWith('/') ? path : null;
        var position = context?.EntityId != null && context.PositionSeconds is >= 0 and < 1e6 ? context.PositionSeconds : null;
        var choice = await chatModels.ChooseAsync(request.Model, cancellationToken);
        if (choice.Error is { } choiceError) return new(null, choiceError);
        AssistantChatStart? started;
        try {
            var attachments = request.Attachments is { Length: > 0 } items
                ? await (uploads ?? throw new AssistantRunException("Uploads are unavailable.")).PrepareTurnAsync(items, choice.Selection, cancellationToken)
                : null;
            if (attachments != null && (request.Model == null || attachments.ProviderId != request.Model.ProviderId ||
                attachments.Model != request.Model.Model))
                return new(null, "Choose the model that should receive these attachments.");
            started = await conversations.StartTurnAsync(new NewAssistantChatTurn(
                UserId, request.ConversationId, text, context?.EntityId, route, position,
                HideNsfw: hideNsfw,
                AssistantAutonomyLevel.Investigate,
                request.Extended ? AssistantRunBudget.Investigation : AssistantRunBudget.ChatTurn,
                choice.Selection,
                ChangeSelection: request.Model is not null, Attachments: attachments,
                AdditionalContextEntityIds: additional.Length == 0 ? null : additional), cancellationToken);
        } catch (AssistantRunException exception) {
            return new(null, exception.Message);
        }
        if (started is null) return new(null, null, NotFound: true);
        await signal.NotifyQueuedAsync(cancellationToken);
        return new(started, null);
    }

    /// <summary>Answers the conversation's last message again, optionally edited or with another model.</summary>
    public async Task<AssistantSendResult> RetryAsync(Guid conversationId, RetryAssistantMessageRequest request, CancellationToken cancellationToken) {
        string? text = null;
        if (request.Text is not null) {
            text = request.Text.Trim();
            if (text.Length == 0 || text.Length > MaxMessageLength || text.Any(ch => char.IsControl(ch) && ch is not '\n' and not '\t')) {
                return new(null, $"Enter a message of 1 to {MaxMessageLength} characters.");
            }
        }
        var choice = await chatModels.ChooseAsync(request.Model, cancellationToken);
        if (choice.Error is { } choiceError) return new(null, choiceError);
        var result = await conversations.RetryTurnAsync(new RetryAssistantTurn(
            UserId, conversationId, text, HideNsfw: !request.ShowNsfw || !currentUser.AllowNsfw,
            AssistantAutonomyLevel.Investigate, AssistantRunBudget.ChatTurn, choice.Selection, request.Model is not null), cancellationToken);
        if (result is not { } outcome) return new(null, null, NotFound: true);
        if (outcome.Error is { } error || outcome.Started is not { } started) return new(null, outcome.Error ?? "The message could not be answered again.");
        await signal.NotifyQueuedAsync(cancellationToken);
        return new(started, null);
    }

    /// <summary>Renames one of the caller's conversations. Returns an error, or null when renamed; false when not found.</summary>
    public async Task<(bool Found, string? Error)> RenameAsync(Guid conversationId, RenameAssistantConversationRequest request, CancellationToken cancellationToken) {
        var title = request.Title?.Trim() ?? string.Empty;
        if (title.Length is < 1 or > 120 || title.Any(char.IsControl)) return (true, "Enter a title of 1 to 120 characters.");
        return (await conversations.RenameAsync(UserId, conversationId, title, cancellationToken), null);
    }

    /// <summary>Lists the caller's conversations.</summary>
    public Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(CancellationToken cancellationToken, bool showNsfw = false) =>
        conversations.ListAsync(UserId, 50, cancellationToken, showNsfw && currentUser.AllowNsfw);

    /// <summary>Reads one of the caller's conversations with each assistant message's events.</summary>
    public async Task<(string Title, AssistantModelSelection? Selection, IReadOnlyList<(AssistantStoredMessage Message, IReadOnlyList<AssistantRunEvent> Events)> Messages)?> GetAsync(
        Guid conversationId, CancellationToken cancellationToken, bool showNsfw = false) {
        if (await conversations.GetAsync(UserId, conversationId, cancellationToken, showNsfw && currentUser.AllowNsfw) is not { } conversation) return null;
        var messages = new List<(AssistantStoredMessage, IReadOnlyList<AssistantRunEvent>)>();
        foreach (var message in conversation.Messages) {
            var events = new List<AssistantRunEvent>();
            if (message.RunId is { } runId) {
                while (true) {
                    var page = await runs.ReadEventsAsync(runId, events.LastOrDefault()?.Sequence ?? 0, cancellationToken);
                    events.AddRange(page);
                    if (page.Count < 1000) break;
                }
            }
            messages.Add((message, events));
        }
        return (conversation.Title, conversation.Selection, messages);
    }

    /// <summary>Deletes one of the caller's conversations.</summary>
    public Task<bool> DeleteAsync(Guid conversationId, CancellationToken cancellationToken) =>
        conversations.DeleteAsync(UserId, conversationId, cancellationToken);

    /// <summary>Asks the worker to stop one of the caller's runs.</summary>
    public async Task<bool> CancelAsync(Guid runId, CancellationToken cancellationToken) {
        if (!await conversations.RequestCancelAsync(UserId, runId, cancellationToken)) return false;
        await signal.NotifyChangedAsync(runId, cancellationToken);
        return true;
    }

    /// <summary>Returns the run when it belongs to the caller.</summary>
    public async Task<AssistantRunState?> GetOwnedRunAsync(Guid runId, CancellationToken cancellationToken) =>
        await runs.GetStateAsync(runId, cancellationToken) is { } state && state.UserId == UserId ? state : null;

    /// <summary>Reads events of one of the caller's runs after a sequence.</summary>
    public Task<IReadOnlyList<AssistantRunEvent>> ReadEventsAsync(Guid runId, long after, CancellationToken cancellationToken) =>
        runs.ReadEventsAsync(runId, after, cancellationToken);
}
