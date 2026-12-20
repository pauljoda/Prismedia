using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Assistant;

/// <summary>Additional fields explicitly approved by the administrator. Older approvals grant none.</summary>
public sealed record MetadataCoverage(bool Dates = false, bool Credits = false, bool Artwork = false, bool EpisodeIds = false,
    bool Genres = false, bool Studios = false, bool Collections = false, bool Vision = false, bool Frames = false);

/// <summary>Human-readable snapshot of an added value. Internal storage paths and remote URLs stay private.</summary>
public sealed record MetadataAddition(string Label, string Value);

/// <summary>Approval for automatic, missing-only metadata enrichment. Adult libraries require separate consent.</summary>
public sealed record MetadataMonitorRequest(bool Enabled, bool IncludeNsfw = false, MetadataCoverage? Coverage = null);

/// <summary>The library-wide setting, daily model budget and a page of visible reviews.</summary>
public sealed record MetadataMonitorView(bool Enabled, bool IncludeNsfw, string? Status, int Calls, int DailyLimit,
    IReadOnlyList<MetadataReview> Reviews, bool HasMore, MetadataCoverage Coverage, int PendingCount);

/// <summary>Plugin evidence and the exact added values. A review without added values changed nothing.</summary>
public sealed record MetadataReview(Guid Id, Guid EntityId, EntityKind Kind, string Title, DateTimeOffset At,
    string? Provider, string? Model, string? Match, string Reason, string? Description, string? Classification,
    bool SentExcerpts, DateTimeOffset? UndoneAt, IReadOnlyList<MetadataAddition> Additions, string? ArtworkPath,
    IReadOnlyList<MetadataOption> Options, DateTimeOffset? DismissedAt, bool IsCollection, bool Stale, DateTimeOffset? RetryAt,
    MetadataFrameCheck? FrameCheck = null);

/// <summary>One opt-in identification check. Times come from the local decoder, never the model.</summary>
public sealed record MetadataFrameCheck(string Status, string? Provider, string? Model, IReadOnlyList<MetadataFrame> Samples);

/// <summary>A timestamp and bounded visual observations. No image data or file paths are retained.</summary>
public sealed record MetadataFrame(int Seconds, string? Title, int? Year, int? Season, int? Episode,
    string[] Credits, string[] Details, bool Uncertain);

/// <summary>Evidence for one server-held choice. No provider URLs, private identifiers or dialogue are exposed.</summary>
public sealed record MetadataOption(Guid Id, string Title, int? Year, string? Overview, string Evidence, bool Conflict, string? ArtworkThumbnail = null);

/// <summary>The exact missing fields proposed by a fresh lookup. Confirmation must match this preview.</summary>
public sealed record MetadataPreview(string Revision, string? Match, IReadOnlyList<MetadataAddition> Fields, string? ArtworkPreview);

/// <summary>A selection from a stored review. Without a revision this only previews the choice.</summary>
public sealed record MetadataSelection(Guid OptionId, string? Revision = null);
