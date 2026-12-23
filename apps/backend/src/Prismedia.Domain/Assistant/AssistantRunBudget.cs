namespace Prismedia.Domain.Assistant;

/// <summary>
/// Hard limits for one run. Near a limit the run must answer with what it has; it stops with an error rather than exceed one.
/// </summary>
/// <param name="MaxModelCalls">Most model requests the run may make.</param>
/// <param name="MaxToolCalls">Most tool calls the run may make.</param>
/// <param name="MaxTotalTokens">Most input plus output tokens the run may spend.</param>
/// <param name="MaxDuration">Longest wall-clock time the run may take.</param>
public sealed record AssistantRunBudget(int MaxModelCalls, int MaxToolCalls, long MaxTotalTokens, TimeSpan MaxDuration) {
    /// <summary>Default limits for one chat turn.</summary>
    public static AssistantRunBudget ChatTurn { get; } = new(12, 24, 200_000, TimeSpan.FromMinutes(5));

    /// <summary>Explicit opt-in for a longer investigation. The same limits apply across pauses.</summary>
    public static AssistantRunBudget Investigation { get; } = new(32, 64, 500_000, TimeSpan.FromMinutes(20));

    /// <summary>
    /// Whether the next model call has to be the answer because the run has no room for another round of lookups.
    /// The last call is kept back for this, so a run that looks up too much still tells the person what it found.
    /// </summary>
    /// <param name="usage">Usage so far.</param>
    public bool MustAnswer(AssistantRunUsage usage) =>
        usage.ModelCalls >= MaxModelCalls - 1
        || usage.ToolCalls >= MaxToolCalls
        || usage.InputTokens + usage.OutputTokens >= MaxTotalTokens * 0.85
        || usage.Elapsed >= MaxDuration * 0.85;

    /// <summary>Returns the first exhausted limit's description, or null while within budget.</summary>
    /// <param name="usage">Usage so far.</param>
    public string? Exceeded(AssistantRunUsage usage) {
        if (usage.ModelCalls >= MaxModelCalls) return "The run reached its limit of model calls.";
        if (usage.ToolCalls >= MaxToolCalls) return "The run reached its limit of tool calls.";
        if (usage.InputTokens + usage.OutputTokens >= MaxTotalTokens) return "The run reached its token limit.";
        if (usage.Elapsed >= MaxDuration) return "The run reached its time limit.";
        return null;
    }
}

/// <summary>Usage accumulated by a run so far.</summary>
public sealed record AssistantRunUsage(int ModelCalls, int ToolCalls, long InputTokens, long OutputTokens, TimeSpan Elapsed) {
    /// <summary>A run that has done nothing yet.</summary>
    public static AssistantRunUsage None { get; } = new(0, 0, 0, 0, TimeSpan.Zero);
}
