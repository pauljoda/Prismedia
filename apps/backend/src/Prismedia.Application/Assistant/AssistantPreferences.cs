using Prismedia.Domain.Entities;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Assistant;

/// <summary>Account-scoped assistant data. The authenticated principal comes from the request or worker scope.</summary>
public interface IAssistantPreferences {
    /// <summary>Reads only this account's explicit preferences.</summary>
    Task<AssistantPreferences> ReadAsync(CancellationToken token);
    /// <summary>Replaces the account's notes. Empty strings remove their stored contents.</summary>
    Task<bool> SaveAsync(AssistantPreferences preferences, CancellationToken token);
    /// <summary>Computes a visibility-filtered summary locally. Null if notifications are disabled.</summary>
    Task<AssistantActivity?> ActivityAsync(bool showNsfw, CancellationToken token);
    /// <summary>Reads the administrator's server-wide usage dashboard.</summary>
    Task<AssistantUsageReport> UsageAsync(CancellationToken token, AssistantUsagePeriod period = AssistantUsagePeriod.Month, bool showNsfw = false);
    /// <summary>Sets server limits for future calls without interrupting work in progress.</summary>
    Task<bool> SetLimitsAsync(AssistantLimits limits, CancellationToken token);
}

/// <summary>Rules applied before any provider call, including retries and tool continuations.</summary>
public static class AssistantUsagePolicy {
    /// <summary>Returns a reason to stop before contacting a model. Plan usage never contributes to API spend.</summary>
    public static string? StopReason(AssistantLimits limits, AssistantConsumption today, AssistantConsumption month,
        bool automation, bool plan, bool priced, int weeklyPlanAutomationCalls = 0) {
        if (today.Calls >= limits.DailyCalls) return "Daily assistant call limit reached.";
        if (month.Calls >= limits.MonthlyCalls) return "Monthly assistant call limit reached.";
        if (automation && today.AutomationCalls >= limits.DailyAutomationCalls) return "Daily automation call limit reached.";
        if (automation && today.AutomationTokens >= limits.DailyAutomationTokens) return "Daily automation token limit reached.";
        if (automation && plan && weeklyPlanAutomationCalls >= limits.WeeklyPlanAutomationCalls)
            return "Weekly ChatGPT automation call limit reached.";
        if (plan) return null;
        if (today.EstimatedUsd >= limits.DailyUsd) return "Daily estimated API spend limit reached.";
        if (month.EstimatedUsd >= limits.MonthlyUsd) return "Monthly estimated API spend limit reached.";
        if (!priced && (limits.DailyUsd.HasValue || limits.MonthlyUsd.HasValue))
            return "This API model has no known price. Choose a priced model or review spending limits in Assistant settings.";
        return null;
    }
}
