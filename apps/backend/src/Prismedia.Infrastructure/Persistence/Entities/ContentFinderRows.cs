namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>Server-wide opt-in. Revision serializes concurrent reservations against the daily allowance.</summary>
public sealed class ContentFinderRow {
    public int Id { get; set; } = 1;
    public Guid UserId { get; set; }
    public bool Enabled { get; set; }
    public Guid Revision { get; set; }
    public DateTimeOffset? Day { get; set; }
    public int Calls { get; set; }
}

/// <summary>One retry receipt in a rolling month of activity, including abstentions. Never stores prompts or provider replies.</summary>
public sealed class ContentRetryRow {
    public Guid EntityId { get; set; }
    public Guid AcquisitionId { get; set; }
    public Guid AttemptId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Result { get; set; } = "";
    public string? Query { get; set; }
    public int? NewReleases { get; set; }
    public bool? Found { get; set; }
    public DateTimeOffset? RetryAfter { get; set; }
}

/// <summary>Current local inspection of a monitored container. Restoring an archived stub
/// permanently opts that book out of further automatic archiving.</summary>
public sealed class ContentInspectionRow {
    public Guid EntityId { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public string? Finding { get; set; }
    public Guid? TrackId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
}

/// <summary>Opt a branch into or out of assisted search. An absent row inherits the parent setting.</summary>
public sealed class ContentScopeRow {
    public Guid EntityId { get; set; }
    public bool Enabled { get; set; }
}
