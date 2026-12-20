using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Assistant;

/// <summary>Approval for automatic, missing-only metadata enrichment. Adult libraries require separate consent.</summary>
public sealed record MetadataMonitorRequest(bool Enabled, bool IncludeNsfw = false);

/// <summary>The library-wide setting, daily model budget and a page of visible reviews.</summary>
public sealed record MetadataMonitorView(bool Enabled, bool IncludeNsfw, string? Status, int Calls, int DailyLimit,
    IReadOnlyList<MetadataReview> Reviews, bool HasMore);

/// <summary>Plugin evidence and the exact added values. A review without added values changed nothing.</summary>
public sealed record MetadataReview(Guid Id, Guid EntityId, EntityKind Kind, string Title, DateTimeOffset At,
    string? Provider, string? Model, string? Match, string Reason, string? Description, string? Classification,
    bool SentExcerpts, DateTimeOffset? UndoneAt);
