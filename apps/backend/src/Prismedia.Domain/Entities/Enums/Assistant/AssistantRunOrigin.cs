namespace Prismedia.Domain.Entities;

/// <summary>Who or what started an assistant run. Recorded for audit and permission scoping.</summary>
public enum AssistantRunOrigin {
    /// <summary>A person sent a chat message.</summary>
    [Code("chat")]
    Chat,

    /// <summary>A scheduled cycle for a series managed by the assistant.</summary>
    [Code("managed-series")]
    ManagedSeries,

    /// <summary>An external agent connected through the administrator MCP endpoint.</summary>
    [Code("external-agent")]
    ExternalAgent
}
