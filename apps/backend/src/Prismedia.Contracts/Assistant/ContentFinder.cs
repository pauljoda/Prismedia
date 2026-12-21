namespace Prismedia.Contracts.Assistant;

/// <summary>Standing approval for assisted retries on already monitored, missing library items.</summary>
public sealed record ContentFinderRequest(bool Enabled);

/// <summary>Server-wide opt-in and the last attempt for each of the most recently checked titles.</summary>
public sealed record ContentFinderView(bool Enabled, bool Ready, int CallsToday, int DailyLimit,
    IReadOnlyList<ContentRetryView> Recent);

/// <summary>An assisted indexer search result. A match still has to download and pass import checks.</summary>
public sealed record ContentRetryView(string Title, DateTimeOffset At, string Result, string? Query);
