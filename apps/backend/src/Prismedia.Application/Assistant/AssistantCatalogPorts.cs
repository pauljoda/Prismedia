using Prismedia.Application.Assistant.Moments;

namespace Prismedia.Application.Assistant;

/// <summary>Facts about one Entity that the assistant may read. Already filtered to what the run's user can see.</summary>
/// <param name="Id">Entity identifier.</param>
/// <param name="Kind">Kind code.</param>
/// <param name="Title">Display title.</param>
/// <param name="ParentId">Parent Entity, if any.</param>
/// <param name="ParentTitle">Parent title.</param>
/// <param name="SeriesId">Owning series for seasons and episodes.</param>
/// <param name="SeriesTitle">Owning series title.</param>
/// <param name="SeasonNumber">Season number, if any.</param>
/// <param name="EpisodeNumber">Episode number, if any.</param>
/// <param name="AbsoluteNumber">Absolute episode number, if any.</param>
/// <param name="Overview">Stored overview, if any.</param>
/// <param name="AirDate">Air or release date text, if any.</param>
/// <param name="Owned">Whether a playable source file is attached.</param>
/// <param name="IsWanted">Whether the Entity is wanted but missing.</param>
/// <param name="ChildCount">Number of direct children.</param>
/// <param name="AlternativeTitles">Known alternative titles.</param>
public sealed record AssistantEntityFacts(
    Guid Id,
    string Kind,
    string Title,
    Guid? ParentId,
    string? ParentTitle,
    Guid? SeriesId,
    string? SeriesTitle,
    int? SeasonNumber,
    int? EpisodeNumber,
    int? AbsoluteNumber,
    string? Overview,
    string? AirDate,
    bool Owned,
    bool IsWanted,
    int ChildCount,
    IReadOnlyList<string> AlternativeTitles);

/// <summary>Read access to the catalog for assistant tools, scoped to the run's user.</summary>
public interface IAssistantCatalogReader {
    /// <summary>Reads one visible Entity, or null when it is missing or hidden.</summary>
    Task<AssistantEntityFacts?> GetAsync(Guid entityId, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Filter a batch of selected IDs to the user's current library and content visibility.</summary>
    Task<IReadOnlyList<Guid>> VisibleAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Resolve context in bulk at execution time, omitting missing and no longer visible items.</summary>
    Task<IReadOnlyList<AssistantEntityFacts>> ReadContextAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Lists an Entity's visible children in numbering order.</summary>
    Task<IReadOnlyList<AssistantEntityFacts>> ListChildrenAsync(Guid entityId, bool hideNsfw, int limit, CancellationToken cancellationToken);

    /// <summary>Reads indexed dialogue of one visible video between two times, from its default or first English track.</summary>
    Task<IReadOnlyList<(SubtitleCue Cue, string Language, string? Track)>> ReadCuesAsync(
        Guid entityId, double fromSeconds, double toSeconds, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Finds visible series, films or videos by title or alias, best match first.</summary>
    Task<IReadOnlyList<AssistantEntityFacts>> FindTitlesAsync(string query, bool hideNsfw, int limit, CancellationToken cancellationToken);
}

/// <summary>One ordered result list. Missing entries retain their position without revealing any old metadata.</summary>
public sealed record AssistantRecalledList(string Tool, IReadOnlyList<AssistantEntityFacts?> Items);

/// <summary>Resolves only title references recorded by trusted tools, with today's catalog permissions.</summary>
public interface IAssistantTitleRecall {
    /// <summary>Reads one earlier run of the caller. Does not return raw tool results, transcripts or commands.</summary>
    Task<IReadOnlyList<AssistantRecalledList>> RecallAsync(Guid runId, Guid userId, bool hideNsfw, CancellationToken cancellationToken);
}
