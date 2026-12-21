namespace Prismedia.Contracts.Assistant;

/// <summary>Private notes supplied by this account. Upgrade guidance is separate from chat and applies only to plans it approved.</summary>
public sealed record AssistantPreferences(string? ChatNotes, string? UpgradeNotes, bool ShowActivity = true);

/// <summary>Household limits reset at UTC boundaries. Null disables an individual limit.</summary>
public sealed record AssistantLimits(int? DailyCalls, int? MonthlyCalls, int? DailyAutomationCalls, decimal? DailyUsd, decimal? MonthlyUsd);

/// <summary>Aggregates of model calls without conversation or media content. Cost is a subtotal of priced API calls.</summary>
public sealed record AssistantConsumption(int Calls, int AutomationCalls, int PlanCalls, int UnpricedCalls, long InputTokens, long OutputTokens, decimal EstimatedUsd);

/// <summary>Month-to-date use grouped by model, connection and kind of work.</summary>
public sealed record AssistantUsageGroup(string Connection, string Model, string Role, AssistantConsumption Usage);

/// <summary>Server usage and limits for administrators.</summary>
public sealed record AssistantUsageReport(AssistantLimits Limits, AssistantConsumption Today, AssistantConsumption Month, IReadOnlyList<AssistantUsageGroup> Groups);

/// <summary>Local activity for the last day, with current review counts. Contains no title names or prompts.</summary>
public sealed record AssistantActivity(DateTimeOffset? Latest, int FinishedTasks, int FailedTasks, int Approvals, int EpisodesUpgraded,
    int MetadataFilled, int Reviews, int CaughtUp);
