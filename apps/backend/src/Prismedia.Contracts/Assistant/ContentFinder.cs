namespace Prismedia.Contracts.Assistant;

/// <summary>Standing approval for assisted retries on already monitored, missing library items.</summary>
public sealed record ContentFinderRequest(bool Enabled);

/// <summary>Server-wide opt-in and the last attempt for each of the most recently checked titles.</summary>
public sealed record ContentFinderView(bool Enabled, bool Ready, int CallsToday, int DailyLimit,
    IReadOnlyList<ContentRetryView> Recent, IReadOnlyList<ContentInspectionView> Inspections);

/// <summary>Local evidence and reversible changes, separate from the paid search budget.</summary>
public sealed record ContentInspectionView(Guid EntityId, string Kind, string Title, DateTimeOffset At,
    string Result, bool CanRestore, Guid? ParentId);

/// <summary>An assisted indexer search result. A match still has to download and pass import checks.</summary>
public sealed record ContentRetryView(string Title, DateTimeOffset At, string Result, string? Query);

/// <summary>Null restores inheritance from the nearest configured ancestor.</summary>
public sealed record ContentScopeRequest(bool? Enabled);

/// <summary>Effective branch policy and the number of existing monitors ready to retry.</summary>
public sealed record ContentScopeView(bool GlobalEnabled, bool? LocalEnabled, bool Enabled, int Retryable, string? Finding);
