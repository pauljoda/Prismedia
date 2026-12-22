using System.Text.Json;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Everything the worker needs to execute a claimed run, fixed when the run was created.</summary>
/// <param name="RunId">Run identifier.</param>
/// <param name="ConversationId">Conversation the run answers in, if it is a chat run.</param>
/// <param name="AssistantMessageId">Assistant message the run fills.</param>
/// <param name="UserId">Person the run acts for.</param>
/// <param name="Origin">What started the run.</param>
/// <param name="Prompt">The person's message or the cycle's instruction.</param>
/// <param name="ContextEntityId">First Entity in the composer when the message was sent.</param>
/// <param name="ContextPositionSeconds">Playback position when the message was sent.</param>
/// <param name="HideNsfw">Whether adult content is excluded.</param>
/// <param name="ProviderId">Provider requested for the run, or null for the default.</param>
/// <param name="Autonomy">Autonomy granted to the run.</param>
/// <param name="Budget">Hard limits.</param>
public sealed record AssistantRunSnapshot(
    Guid RunId,
    Guid? ConversationId,
    Guid AssistantMessageId,
    Guid UserId,
    AssistantRunOrigin Origin,
    string Prompt,
    Guid? ContextEntityId,
    double? ContextPositionSeconds,
    bool HideNsfw,
    Guid? ProviderId,
    AssistantAutonomyLevel Autonomy,
    AssistantRunBudget Budget,
    string? Model = null,
    AssistantReasoningEffort? ReasoningEffort = null, AssistantCheckpoint? Checkpoint = null, AssistantAttachmentBatch? Attachments = null,
    Guid[]? AdditionalContextEntityIds = null) {
    /// <summary>The model chosen for this run, or null for the chat default.</summary>
    public AssistantModelSelection? Selection => ProviderId is { } providerId && Model is { } model
        ? new AssistantModelSelection(providerId, model, ReasoningEffort)
        : null;
}

/// <summary>An event to append to a run's ordered log.</summary>
public sealed record AssistantRunEventDraft(AssistantEventKind Kind, JsonElement Payload) {
    /// <summary>Creates a draft from a payload record.</summary>
    public static AssistantRunEventDraft Of<T>(AssistantEventKind kind, T payload) =>
        new(kind, JsonSerializer.SerializeToElement(payload, AssistantJson.Options));
}

/// <summary>A persisted run event.</summary>
/// <param name="RunId">Owning run.</param>
/// <param name="Sequence">Position in the run's log, starting at 1.</param>
/// <param name="Kind">Event kind.</param>
/// <param name="Payload">Kind-specific payload.</param>
/// <param name="CreatedAt">When it was recorded.</param>
public sealed record AssistantRunEvent(Guid RunId, long Sequence, AssistantEventKind Kind, JsonElement Payload, DateTimeOffset CreatedAt);

/// <summary>Current state of a run for readers and streams.</summary>
public sealed record AssistantRunState(Guid RunId, Guid UserId, Guid? ConversationId, Guid AssistantMessageId, AssistantRunStatus Status);

/// <summary>An earlier exchange replayed to the model for continuity.</summary>
public sealed record AssistantHistoryTurn(string UserText, string? AssistantText, Guid RunId, IReadOnlyList<AssistantCardState> Cards);

/// <summary>What later turns learn about a card. Command bodies and setting values never cross turns.</summary>
/// <param name="Action">What the card changes.</param>
/// <param name="Status">Where it stands.</param>
/// <param name="Detail">For requests only: what was requested and what happened. Contains provider text, so treat it as untrusted.</param>
public sealed record AssistantCardState(AssistantActionKind Action, AssistantProposalStatus Status, string? Detail = null);

/// <summary>Persistence of runs and their event logs.</summary>
public interface IAssistantRunStore {
    /// <summary>Claims the oldest queued run for this worker, or returns null when none is waiting.</summary>
    Task<AssistantRunSnapshot?> ClaimNextAsync(string workerId, CancellationToken cancellationToken);

    /// <summary>Marks runs whose worker stopped heartbeating as failed, so nothing stays running forever.</summary>
    Task<int> FailAbandonedAsync(TimeSpan heartbeatTimeout, CancellationToken cancellationToken);

    /// <summary>Records that the worker is still executing the run.</summary>
    Task HeartbeatAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Appends events in order and returns their sequences.</summary>
    Task AppendAsync(Guid runId, IReadOnlyList<AssistantRunEventDraft> events, CancellationToken cancellationToken);

    /// <summary>Sets a run's status, recording a terminal error when given.</summary>
    Task SetStatusAsync(Guid runId, AssistantRunStatus status, string? error, CancellationToken cancellationToken);

    /// <summary>Publish a worker transition together with its stream event before another worker can resume.</summary>
    async Task RecordStatusAsync(Guid runId, AssistantRunStatus status, string? message, CancellationToken token) {
        await SetStatusAsync(runId, status, status == AssistantRunStatus.Failed ? message : null, token);
        await AppendAsync(runId, [AssistantRunEventDraft.Of(AssistantEventKind.Status, new AssistantStatusEvent(status.ToCode(), message))], token);
    }

    /// <summary>Stores the final answer text on the run's assistant message for history and titles.</summary>
    Task CompleteMessageAsync(Guid runId, string text, AssistantRunUsage usage, CancellationToken cancellationToken);

    /// <summary>Whether a person asked to cancel the run.</summary>
    Task<bool> IsCancelRequestedAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Loads earlier exchanges in a conversation, oldest first, up to <paramref name="maxTurns"/>.</summary>
    Task<IReadOnlyList<AssistantHistoryTurn>> LoadHistoryAsync(Guid conversationId, Guid beforeRunId, int maxTurns, CancellationToken cancellationToken);

    /// <summary>Reads a run's state, or null when it does not exist.</summary>
    Task<AssistantRunState?> GetStateAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Reads events after <paramref name="afterSequence"/>, in order.</summary>
    Task<IReadOnlyList<AssistantRunEvent>> ReadEventsAsync(Guid runId, long afterSequence, CancellationToken cancellationToken);
}

/// <summary>Wakes listeners when runs are queued or their logs change, across processes.</summary>
public interface IAssistantRunSignal {
    /// <summary>Announces that a run was queued.</summary>
    Task NotifyQueuedAsync(CancellationToken cancellationToken);

    /// <summary>Announces that a run's log or status changed.</summary>
    Task NotifyChangedAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Waits until a run is queued or the timeout passes.</summary>
    Task WaitForQueuedAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Waits until the run changes or the timeout passes.</summary>
    Task WaitForChangeAsync(Guid runId, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>Payload of a <see cref="AssistantEventKind.Text"/> event: more text for one answer segment.</summary>
public sealed record AssistantTextEvent(string SegmentId, string Delta);

/// <summary>Payload of a <see cref="AssistantEventKind.ToolCall"/> event.</summary>
public sealed record AssistantToolCallEvent(string ToolCallId, string Tool, JsonElement Input);

/// <summary>Payload of a <see cref="AssistantEventKind.ToolResult"/> event.</summary>
public sealed record AssistantToolResultEvent(string ToolCallId, string Tool, JsonElement Output, string? Error,
    IReadOnlyList<Guid>? TitleIds = null);

/// <summary>Payload of a <see cref="AssistantEventKind.Evidence"/> event.</summary>
public sealed record AssistantEvidenceEvent(AssistantEvidenceView Evidence);

/// <summary>
/// Payload of <see cref="AssistantEventKind.Proposal"/> and <see cref="AssistantEventKind.Decision"/>
/// events: the proposal as it stood when the event was written. A later decision replaces the
/// earlier proposal wherever the run is shown.
/// </summary>
public sealed record AssistantProposalEvent(AssistantProposalView Proposal);

/// <summary>Payload of a <see cref="AssistantEventKind.Status"/> event.</summary>
public sealed record AssistantStatusEvent(string Status, string? Message);

/// <summary>Payload of a <see cref="AssistantEventKind.Error"/> event.</summary>
public sealed record AssistantErrorEvent(string Message);

/// <summary>Payload of a <see cref="AssistantEventKind.Usage"/> event, including the run's record of what left the server.</summary>
public sealed record AssistantUsageEvent(
    int ModelCalls,
    int ToolCalls,
    long InputTokens,
    long OutputTokens,
    string? Provider,
    string? Model,
    IReadOnlyList<string> EgressSent,
    decimal? EstimatedUsd = null, bool Incomplete = false, long ElapsedMs = 0, Guid? ProviderId = null, bool UsesChatGptPlan = false) {
    /// <summary>Counts a replaced reply once, including its earlier retries.</summary>
    public AssistantSpend AddTo(AssistantSpend prior) => new(prior.InputTokens + InputTokens, prior.OutputTokens + OutputTokens,
        prior.KnownUsd + (EstimatedUsd ?? 0), prior.Incomplete || Incomplete || (ModelCalls > 0 && EstimatedUsd is null && !UsesChatGptPlan),
        prior.UsesChatGptPlan || UsesChatGptPlan, prior.ModelCalls + ModelCalls,
        prior.PlanTokens + (UsesChatGptPlan ? InputTokens + OutputTokens : 0));
}

/// <summary>Only tool names and counts are passed back to the planner. Data must be read again under current permissions.</summary>
public sealed record AssistantCheckpoint(AssistantUsageEvent Usage, string Text, IReadOnlyList<string> CompletedTools,
    int EvidenceCount, bool HasProposals);

/// <summary>Owner-scoped task monitoring and conditional lifecycle transitions.</summary>
public interface IAssistantTaskStore {
    /// <summary>Lists open tasks and recent history, including tool timings and pending approvals.</summary>
    Task<IReadOnlyList<AssistantTaskView>> ListAsync(Guid userId, CancellationToken token, bool showNsfw = false);
    /// <summary>Pauses a queued run immediately or requests a checkpoint from the worker.</summary>
    Task<bool> PauseAsync(Guid userId, Guid runId, CancellationToken token);
    /// <summary>Queues a paused task again exactly once.</summary>
    Task<bool> ResumeAsync(Guid userId, Guid runId, CancellationToken token);
}
