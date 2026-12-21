namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>Notes encrypted separately per user and purpose. A cleared field has no ciphertext.</summary>
internal sealed class AssistantPreferenceRow {
    public Guid UserId { get; set; }
    public string? Chat { get; set; }
    public string? Upgrade { get; set; }
    public bool ShowActivity { get; set; }
}

/// <summary>One server-wide policy. Missing limits are unlimited.</summary>
internal sealed class AssistantLimitRow {
    public int Id { get; set; } = 1;
    public int? DailyCalls { get; set; }
    public int? MonthlyCalls { get; set; }
    public int? DailyAutomationCalls { get; set; }
    public long? DailyAutomationTokens { get; set; }
    public int? WeeklyPlanAutomationCalls { get; set; }
    public decimal? DailyUsd { get; set; }
    public decimal? MonthlyUsd { get; set; }
}

/// <summary>Per-call receipt, independent of chat retention. No user text, account identifiers or media.</summary>
internal sealed class AssistantCallRow {
    public Guid Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string Connection { get; set; } = "";
    public string Model { get; set; } = "";
    public string Role { get; set; } = "";
    public string? Work { get; set; }
    public Guid? ConversationId { get; set; }
    public bool Automation { get; set; }
    public bool Plan { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public decimal? EstimatedUsd { get; set; }
}
