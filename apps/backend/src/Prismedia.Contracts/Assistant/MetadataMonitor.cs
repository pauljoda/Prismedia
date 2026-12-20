using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Assistant;

/// <summary>Additional fields explicitly approved by the administrator. Older approvals grant none.</summary>
public sealed record MetadataCoverage(bool Dates = false, bool Credits = false, bool Artwork = false, bool EpisodeIds = false);

/// <summary>Human-readable snapshot of an added value. Internal storage paths and remote URLs stay private.</summary>
public sealed record MetadataAddition(string Label, string Value);

/// <summary>Approval for automatic, missing-only metadata enrichment. Adult libraries require separate consent.</summary>
public sealed record MetadataMonitorRequest(bool Enabled, bool IncludeNsfw = false, MetadataCoverage? Coverage = null);

/// <summary>The library-wide setting, daily model budget and a page of visible reviews.</summary>
public sealed record MetadataMonitorView(bool Enabled, bool IncludeNsfw, string? Status, int Calls, int DailyLimit,
    IReadOnlyList<MetadataReview> Reviews, bool HasMore, MetadataCoverage Coverage);

/// <summary>Plugin evidence and the exact added values. A review without added values changed nothing.</summary>
public sealed record MetadataReview(Guid Id, Guid EntityId, EntityKind Kind, string Title, DateTimeOffset At,
    string? Provider, string? Model, string? Match, string Reason, string? Description, string? Classification,
    bool SentExcerpts, DateTimeOffset? UndoneAt, IReadOnlyList<MetadataAddition> Additions, string? ArtworkPath);
