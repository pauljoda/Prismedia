namespace Prismedia.Domain.Entities;

/// <summary>How much a reasoning model thinks before answering. Unset uses the model's default.</summary>
public enum AssistantReasoningEffort {
    /// <summary>Explicitly disable reasoning on models that support it.</summary>
    [Code("none")]
    None,

    /// <summary>Low effort.</summary>
    [Code("low")]
    Low,

    /// <summary>Balanced.</summary>
    [Code("medium")]
    Medium,

    /// <summary>Most thorough.</summary>
    [Code("high")]
    High,

    /// <summary>Extended reasoning, when explicitly supported.</summary>
    [Code("xhigh")]
    ExtraHigh
}
