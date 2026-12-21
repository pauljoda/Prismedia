namespace Prismedia.Domain.Entities;

/// <summary>
/// Kind of one immutable entry in a run's ordered event log. Clients replay the log to rebuild a
/// conversation, so every visible change to a run is one of these.
/// </summary>
public enum AssistantEventKind {
    /// <summary>The run changed status.</summary>
    [Code("status")]
    Status,

    /// <summary>A completed segment of answer text.</summary>
    [Code("text")]
    Text,

    /// <summary>The model asked to call a tool.</summary>
    [Code("tool-call")]
    ToolCall,

    /// <summary>A tool finished and returned its observation.</summary>
    [Code("tool-result")]
    ToolResult,

    /// <summary>A piece of evidence was recorded in the run's ledger.</summary>
    [Code("evidence")]
    Evidence,

    /// <summary>An action was proposed and needs a decision.</summary>
    [Code("proposal")]
    Proposal,

    /// <summary>A person approved or rejected a proposal.</summary>
    [Code("decision")]
    Decision,

    /// <summary>Model or budget usage was recorded.</summary>
    [Code("usage")]
    Usage,

    /// <summary>The run reported an error.</summary>
    [Code("error")]
    Error,

    /// <summary>Accumulated usage of replies replaced by a retry, without their contents.</summary>
    [Code("prior-usage")]
    PriorUsage,

    /// <summary>Receipt for temporary files, with names only.</summary>
    [Code("attachment-receipt")]
    AttachmentReceipt
}
