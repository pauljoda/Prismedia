using Prismedia.Application.Entities;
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
    AssistantRunBudget Budget);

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
    Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(Guid userId, int limit, CancellationToken cancellationToken);

    /// <summary>Reads one of the user's conversations, or null when it is not theirs.</summary>
    Task<(string Title, IReadOnlyList<AssistantStoredMessage> Messages)?> GetAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken);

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
    IAssistantConversationStore conversations,
    IAssistantRunStore runs,
    IAssistantRunSignal signal,
    ICurrentUserContext currentUser,
    IEntityVisibilityChecker visibility) {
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
        var contextEntity = context?.EntityId is { } entityId && await visibility.IsVisibleAsync(entityId, cancellationToken) ? entityId : (Guid?)null;
        var route = context?.Route is { Length: > 0 and <= 300 } path && path.StartsWith('/') ? path : null;
        var position = context?.PositionSeconds is >= 0 and < 1e6 ? context.PositionSeconds : null;
        var started = await conversations.StartTurnAsync(new NewAssistantChatTurn(
            UserId, request.ConversationId, text, contextEntity, route, position,
            HideNsfw: !request.ShowNsfw || !currentUser.AllowNsfw,
            AssistantAutonomyLevel.Investigate,
            AssistantRunBudget.ChatTurn), cancellationToken);
        if (started is null) return new(null, null, NotFound: true);
        await signal.NotifyQueuedAsync(cancellationToken);
        return new(started, null);
    }

    /// <summary>Lists the caller's conversations.</summary>
    public Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(CancellationToken cancellationToken) =>
        conversations.ListAsync(UserId, 50, cancellationToken);

    /// <summary>Reads one of the caller's conversations with each assistant message's events.</summary>
    public async Task<(string Title, IReadOnlyList<(AssistantStoredMessage Message, IReadOnlyList<AssistantRunEvent> Events)> Messages)?> GetAsync(
        Guid conversationId, CancellationToken cancellationToken) {
        if (await conversations.GetAsync(UserId, conversationId, cancellationToken) is not { } conversation) return null;
        var messages = new List<(AssistantStoredMessage, IReadOnlyList<AssistantRunEvent>)>();
        foreach (var message in conversation.Messages) {
            var events = message.RunId is { } runId ? await runs.ReadEventsAsync(runId, 0, cancellationToken) : [];
            messages.Add((message, events));
        }
        return (conversation.Title, messages);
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
