namespace Prismedia.Domain.Entities;

/// <summary>How much a reasoning model thinks before answering. Unset uses the model's default.</summary>
public enum AssistantReasoningEffort {
    /// <summary>Fastest and cheapest.</summary>
    [Code("low")]
    Low,

    /// <summary>Balanced.</summary>
    [Code("medium")]
    Medium,

    /// <summary>Most thorough.</summary>
    [Code("high")]
    High
}
