namespace Prismedia.Contracts.Assistant;

/// <summary>Private notes supplied by this account. Upgrade guidance is separate from chat and applies only to plans it approved.</summary>
public sealed record AssistantPreferences(string? ChatNotes, string? UpgradeNotes, bool ShowActivity = true);

/// <summary>Household limits reset at UTC boundaries. Null disables an individual limit.</summary>
public sealed record AssistantLimits(int? DailyCalls, int? MonthlyCalls, int? DailyAutomationCalls, decimal? DailyUsd, decimal? MonthlyUsd,
    long? DailyAutomationTokens = null, int? WeeklyPlanAutomationCalls = null);

/// <summary>Aggregates of model calls without conversation or media content. Cost is a subtotal of priced API calls.</summary>
public sealed record AssistantConsumption(int Calls, int AutomationCalls, int PlanCalls, int UnpricedCalls, long InputTokens, long OutputTokens, decimal EstimatedUsd,
    long AutomationTokens = 0, int PlanAutomationCalls = 0, int MissingUsageCalls = 0);

/// <summary>Selected period grouped by model, connection, billing and kind of work.</summary>
public sealed record AssistantUsageGroup(string Connection, string Model, string Role, AssistantConsumption Usage, string? Work);

/// <summary>Only the requesting administrator’s visible chats may supply a title.</summary>
public sealed record AssistantChatUsage(Guid ConversationId, string Title, long Tokens, int Calls, decimal EstimatedUsd);

/// <summary>A single background request, without media or prompt details.</summary>
public sealed record AssistantAutomationUsage(DateTimeOffset At, string? Work, string Model, long Tokens, bool Plan, decimal? EstimatedUsd);

/// <summary>Plan tokens compared at public API rates where available. No subscription balance is inferred.</summary>
public sealed record AssistantPlanComparison(long Tokens, long ComparedTokens, decimal EquivalentUsd);

/// <summary>Server usage and limits for administrators.</summary>
public sealed record AssistantUsageReport(AssistantLimits Limits, AssistantConsumption Today, AssistantConsumption Month,
    IReadOnlyList<AssistantUsageGroup> Groups, AssistantConsumption Week, IReadOnlyList<AssistantChatUsage> Chats,
    IReadOnlyList<AssistantAutomationUsage> Automation, AssistantPlanComparison Plan);

/// <summary>Local activity for the last day, with current review counts. Contains no title names or prompts.</summary>
public sealed record AssistantActivity(DateTimeOffset? Latest, int FinishedTasks, int FailedTasks, int Approvals, int EpisodesUpgraded,
    int MetadataFilled, int Reviews, int CaughtUp);
