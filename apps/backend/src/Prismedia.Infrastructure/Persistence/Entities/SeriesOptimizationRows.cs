namespace Prismedia.Infrastructure.Persistence.Entities;

/// <summary>One review schedule per series. Only the holder of the current lease may publish a report.</summary>
public sealed class SeriesOptimizationRow {
    public Guid SeriesId { get; set; }
    public Guid UserId { get; set; }
    public bool Enabled { get; set; }
    public string PreferencesJson { get; set; } = "{}";
    public Guid Revision { get; set; }
    public bool Resting { get; set; }
    public Guid[] KnownEpisodes { get; set; } = [];
    public bool HideNsfw { get; set; }
    public DateTimeOffset NextCheck { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid? Cursor { get; set; }
}

/// <summary>Durable optimization history, independent of whether the initiating chat is kept.</summary>
public sealed class SeriesOptimizationEventRow {
    public Guid Id { get; set; }
    public Guid SeriesId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Description { get; set; } = "";
    public string? ReportJson { get; set; }
}
