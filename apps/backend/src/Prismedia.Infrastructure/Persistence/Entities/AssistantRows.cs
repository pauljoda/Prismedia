using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>A configured model provider. Its API key is encrypted with the shared provider credential protector.</summary>
public sealed class AssistantProviderRow {
    /// <summary>Only personal connections have an owner. A personal connection is never shared.</summary>
    public Guid? OwnerUserId { get; set; }
    /// <summary>Separate consent for personal plan use outside interactive chat.</summary>
    public bool AllowAutomation { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AssistantProviderKind Kind { get; set; }
    public string? Endpoint { get; set; }
    public bool Enabled { get; set; }
    public string EgressJson { get; set; } = "[]";
    public string? ApiKeyEncrypted { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>The model chosen for one kind of assistant work.</summary>
public sealed class AssistantModelAssignmentRow {
    public AssistantModelRole Role { get; set; }
    public Guid ProviderId { get; set; }
    public string Model { get; set; } = string.Empty;
    public AssistantReasoningEffort? ReasoningEffort { get; set; }
    public int? MaxOutputTokens { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A model offered in the chat model menu besides the chat default.</summary>
public sealed class AssistantChatModelOptionRow {
    public Guid ProviderId { get; set; }
    public string Model { get; set; } = string.Empty;
    public int Sort { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A person's private conversation with the assistant.</summary>
public sealed class AssistantConversationRow {
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    /// <summary>Provider of the model the person chose for this conversation, if not the default.</summary>
    public Guid? ModelProviderId { get; set; }
    public string? Model { get; set; }
    public AssistantReasoningEffort? ReasoningEffort { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One message in a conversation. Assistant messages are filled by their run.</summary>
public sealed class AssistantMessageRow {
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public AssistantMessageRole Role { get; set; }
    public string Text { get; set; } = string.Empty;
    public Guid? RunId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One execution of the agent loop, with the authority and budget fixed when it was created.</summary>
public sealed class AssistantRunRow {
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ConversationId { get; set; }
    public Guid AssistantMessageId { get; set; }
    public AssistantRunOrigin Origin { get; set; }
    public AssistantRunStatus Status { get; set; }
    public string Prompt { get; set; } = string.Empty;
    public Guid? ContextEntityId { get; set; }
    /// <summary>Only server-validated attachment references. File contents stay in private staging.</summary>
    public string? AttachmentsJson { get; set; }
    public Guid[]? AdditionalContextEntityIds { get; set; }
    public string? ContextRoute { get; set; }
    public double? ContextPositionSeconds { get; set; }
    public bool HideNsfw { get; set; }
    public Guid? ProviderId { get; set; }
    /// <summary>Model chosen for this run; null uses the chat model at execution time.</summary>
    public string? Model { get; set; }
    public AssistantReasoningEffort? ReasoningEffort { get; set; }
    public AssistantAutonomyLevel Autonomy { get; set; }
    public string BudgetJson { get; set; } = "{}";
    public bool CancelRequested { get; set; }
    public string? ClaimedBy { get; set; }
    public DateTimeOffset? HeartbeatAt { get; set; }
    public string? Error { get; set; }
    public int ModelCalls { get; set; }
    public int ToolCalls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>One immutable entry in a run's ordered event log.</summary>
public sealed class AssistantRunEventRow {
    public Guid RunId { get; set; }
    public long Sequence { get; set; }
    public AssistantEventKind Kind { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A change the assistant proposed, waiting for or holding the person's decision.</summary>
public sealed class AssistantProposalRow {
    /// <summary>Proposal id.</summary>
    public Guid Id { get; set; }

    /// <summary>Run that proposed it.</summary>
    public Guid RunId { get; set; }

    /// <summary>The person who may decide it.</summary>
    public Guid UserId { get; set; }

    /// <summary>What it changes.</summary>
    public AssistantActionKind Action { get; set; }

    /// <summary>Where it stands.</summary>
    public AssistantProposalStatus Status { get; set; }

    /// <summary>One-line description.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Resolved targets as JSON.</summary>
    public string TargetsJson { get; set; } = "[]";

    /// <summary>Values to apply as JSON.</summary>
    public string ValuesJson { get; set; } = "{}";

    /// <summary>Outcome text once decided.</summary>
    public string? Result { get; set; }

    /// <summary>What applying it replaced, as JSON, when it can be undone.</summary>
    public string? UndoJson { get; set; }

    /// <summary>When it was proposed.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When it was decided.</summary>
    public DateTimeOffset? DecidedAt { get; set; }
}

/// <summary>One timed subtitle cue in the server-side search index.</summary>
public sealed class SubtitleCueRow {
    public Guid SubtitleId { get; set; }
    public int Ordinal { get; set; }
    public Guid EntityId { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
}

/// <summary>Which version of a subtitle file the cue index holds.</summary>
public sealed class SubtitleCueIndexRow {
    public Guid SubtitleId { get; set; }
    public Guid EntityId { get; set; }
    public long SourceLength { get; set; }
    public DateTimeOffset? SourceModifiedAt { get; set; }
    public int CueCount { get; set; }
    public bool Unreadable { get; set; }
    public DateTimeOffset IndexedAt { get; set; }
}
