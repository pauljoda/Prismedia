namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>One administrator's standing approval and the current background lease for the library.</summary>
public sealed class MetadataMonitorRow {
    public int Id { get; set; } = 1;
    public Guid UserId { get; set; }
    public bool Enabled { get; set; }
    public bool IncludeNsfw { get; set; }
    public int Coverage { get; set; }
    public Guid Revision { get; set; }
    public Guid? Lease { get; set; }
    public DateTimeOffset Due { get; set; }
    public string? Status { get; set; }
    public DateTimeOffset? Day { get; set; }
    public int Calls { get; set; }
}

/// <summary>One completed library assessment. The recorded catalog version prevents paid repeats.</summary>
public sealed class MetadataReviewRow {
    public Guid Id { get; set; }
    public Guid EntityId { get; set; }
    public DateTimeOffset At { get; set; }
    public DateTimeOffset Version { get; set; }
    public int Coverage { get; set; }
    public string? FrameCheckJson { get; set; }
    public string? OptionsJson { get; set; }
    public DateTimeOffset? DismissedAt { get; set; }
    public Guid? CollectionOwnerId { get; set; }
    public string? AdditionsJson { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? Match { get; set; }
    public string Reason { get; set; } = "";
    public string? Description { get; set; }
    public string? Classification { get; set; }
    public bool SentExcerpts { get; set; }
    public DateTimeOffset? UndoneAt { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
}
