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
/// <param name="Details">Release, length, genres, people and the person's own history with it.</param>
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
    IReadOnlyList<string> AlternativeTitles,
    AssistantEntityDetails? Details = null);

/// <summary>What people actually choose by: when it came out, how long it is, what it is about, who is in it, and their own history with it.</summary>
/// <param name="Year">Earliest release year.</param>
/// <param name="Released">Earliest release date as stored: a year, year and month, or full date.</param>
/// <param name="ContentRating">Age rating, such as PG-13.</param>
/// <param name="Minutes">Running time in minutes. For a series or season, how long one episode usually runs.</param>
/// <param name="Pages">Page count.</param>
/// <param name="Genres">Tag titles, in stored order.</param>
/// <param name="Studio">Studio, network, label or publisher.</param>
/// <param name="Makers">People other than the cast, with their roles.</param>
/// <param name="Cast">Cast in billing order. Only filled when one Entity is read on its own.</param>
/// <param name="Status">Code from <c>EntityListStatus</c> for the current person, or null when it has no such state.</param>
/// <param name="Progress">How far the person is through it, from 0 to 1, while in progress.</param>
/// <param name="LastActive">When the person last played or read it.</param>
/// <param name="Stars">The person's rating.</param>
/// <param name="IsFavorite">Whether it is one of the person's favorites.</param>
/// <param name="EpisodesWatched">Owned episodes below it the person has finished.</param>
/// <param name="EpisodesOwned">Owned episodes below it.</param>
public sealed record AssistantEntityDetails(
    int? Year = null,
    string? Released = null,
    string? ContentRating = null,
    int? Minutes = null,
    int? Pages = null,
    IReadOnlyList<string>? Genres = null,
    string? Studio = null,
    IReadOnlyList<AssistantCredit>? Makers = null,
    IReadOnlyList<AssistantCredit>? Cast = null,
    string? Status = null,
    double? Progress = null,
    DateTimeOffset? LastActive = null,
    int? Stars = null,
    bool IsFavorite = false,
    int? EpisodesWatched = null,
    int? EpisodesOwned = null);

/// <summary>One person's part in a title.</summary>
/// <param name="Id">Person Entity.</param>
/// <param name="Name">Name.</param>
/// <param name="Role">Role code, if known.</param>
/// <param name="Character">Character played, if known.</param>
public sealed record AssistantCredit(Guid Id, string Name, string? Role, string? Character);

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

    /// <summary>Reads visible Entities in the order given, omitting missing and hidden ones.</summary>
    async Task<IReadOnlyList<AssistantEntityFacts>> ReadManyAsync(IReadOnlyList<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) {
        var found = (await ReadContextAsync(ids, hideNsfw, cancellationToken)).ToDictionary(item => item.Id);
        return ids.Distinct().Select(id => found.GetValueOrDefault(id)).OfType<AssistantEntityFacts>().ToArray();
    }
}

/// <summary>One ordered result list. Missing entries retain their position without revealing any old metadata.</summary>
public sealed record AssistantRecalledList(string Tool, IReadOnlyList<AssistantEntityFacts?> Items);

/// <summary>Resolves only title references recorded by trusted tools, with today's catalog permissions.</summary>
public interface IAssistantTitleRecall {
    /// <summary>Reads one earlier run of the caller. Does not return raw tool results, transcripts or commands.</summary>
    Task<IReadOnlyList<AssistantRecalledList>> RecallAsync(Guid runId, Guid userId, bool hideNsfw, CancellationToken cancellationToken);
}
