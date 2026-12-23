using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>The words people and models use for each kind of library item.</summary>
internal static class AssistantKinds {
    /// <summary>Kinds a person would call a title, in the order results are most useful.</summary>
    public static readonly EntityKind[] Titles = [
        EntityKind.Movie, EntityKind.VideoSeries, EntityKind.Video, EntityKind.Book, EntityKind.ComicSeries, EntityKind.AudioLibrary
    ];

    /// <summary>Everything a name search covers.</summary>
    public static readonly EntityKind[] Named = [
        .. Titles, EntityKind.VideoEpisode, EntityKind.AudioTrack, EntityKind.MusicArtist, EntityKind.BookAuthor, EntityKind.Person,
        EntityKind.Studio, EntityKind.Collection
    ];

    /// <summary>Kinds that hold a person's or company's name.</summary>
    public static readonly EntityKind[] Creators = [EntityKind.Person, EntityKind.BookAuthor, EntityKind.MusicArtist, EntityKind.Studio];

    private static readonly Dictionary<string, EntityKind> Words = new(StringComparer.OrdinalIgnoreCase) {
        ["film"] = EntityKind.Movie, ["series"] = EntityKind.VideoSeries, ["show"] = EntityKind.VideoSeries, ["tv"] = EntityKind.VideoSeries,
        ["season"] = EntityKind.VideoSeason, ["episode"] = EntityKind.VideoEpisode, ["comic"] = EntityKind.ComicSeries, ["manga"] = EntityKind.ComicSeries,
        ["album"] = EntityKind.AudioLibrary, ["audiobook"] = EntityKind.Book, ["music"] = EntityKind.AudioLibrary, ["track"] = EntityKind.AudioTrack, ["song"] = EntityKind.AudioTrack,
        ["artist"] = EntityKind.MusicArtist, ["author"] = EntityKind.BookAuthor, ["actor"] = EntityKind.Person, ["director"] = EntityKind.Person,
        ["people"] = EntityKind.Person, ["genre"] = EntityKind.Tag, ["photo"] = EntityKind.Image
    };

    /// <summary>The words offered in tool descriptions.</summary>
    public const string Offered = "film, series, episode, video, book, comic, album, track, artist, author, person, studio, collection, tag, photo, gallery";

    /// <summary>Reads kind words or codes. Returns the first word that means nothing, if any.</summary>
    public static (EntityKind[] Kinds, string? Unknown) Read(IReadOnlyList<string>? words, EntityKind[] otherwise) {
        var kinds = new List<EntityKind>();
        foreach (var word in (words ?? []).SelectMany(word => word.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))) {
            if (Find(word) is not { } kind) return ([], word);
            if (!kinds.Contains(kind)) kinds.Add(kind);
        }
        return (kinds.Count == 0 ? otherwise : [.. kinds], null);
    }

    private static EntityKind? Find(string word) {
        foreach (var form in new[] { word, word.EndsWith('s') ? word[..^1] : word }) {
            if (form.TryDecodeAs<EntityKind>(out var kind)) return kind;
            if (Words.TryGetValue(form, out kind)) return kind;
        }
        return null;
    }

    /// <summary>Kinds as the list query takes them.</summary>
    public static string Codes(IEnumerable<EntityKind> kinds) => string.Join(',', kinds.Select(kind => kind.ToCode()));
}

/// <summary>Arguments for <see cref="FindTitlesTool"/>.</summary>
public sealed record FindTitlesArgs(
    [property: Description("The name to look for, without extra words such as \"film\" or a year.")] string Query,
    [property: Description($"Only these kinds: {AssistantKinds.Offered}. Omit to search all of them.")] IReadOnlyList<string>? Kinds = null);

/// <summary>Finds anything in the library by name.</summary>
public sealed class FindTitlesTool(IEntityReadService entities, IAssistantCatalogReader catalog) : AssistantTool<FindTitlesArgs> {
    private const int MaxMatches = 12;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.FindTitles;

    /// <inheritdoc />
    protected override string Description =>
        "Find anything in the library by name: films, series, episodes, books, comics, albums, tracks, artists, authors, people, studios and " +
        "collections. Ignores accents and punctuation and knows alternative titles. To list what a person made, use browse_library with people.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(FindTitlesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var query = arguments.Query?.Trim() ?? string.Empty;
        if (query.Length is < 2 or > 200) return AssistantToolOutcome.Failed("Use a name of 2 to 200 characters.");
        var (kinds, unknown) = AssistantKinds.Read(arguments.Kinds, AssistantKinds.Named);
        if (unknown is not null) return AssistantToolOutcome.Failed($"\"{unknown}\" is not a kind. Use {AssistantKinds.Offered}.");

        var found = await SearchAsync(query, kinds, context, cancellationToken);
        var text = new StringBuilder();
        if (found.Count == 0) {
            // A misremembered word should still lead somewhere, clearly labelled as a guess.
            foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 3).OrderByDescending(word => word.Length).Take(3)) {
                found = await SearchAsync(word, kinds, context, cancellationToken);
                if (found.Count == 0) continue;
                text.Append($"Nothing is called \"{query}\". These share the word \"{word}\" and may be something else:\n");
                break;
            }
        }
        if (found.Count == 0) {
            return new AssistantToolOutcome(
                $"Nothing this person can see is called \"{query}\" among: {string.Join(", ", kinds.Select(kind => kind.ToCode()))}.", Output(found));
        }
        text.AppendJoin('\n', found.Select(GetEntityTool.Describe));
        return new AssistantToolOutcome(text.ToString(), Output(found), TitleIds: found.Select(item => item.Id).ToArray());
    }

    private async Task<IReadOnlyList<AssistantEntityFacts>> SearchAsync(
        string query, EntityKind[] kinds, AssistantToolContext context, CancellationToken cancellationToken) {
        var page = await entities.ListAsync(new EntityListQuery {
            Kind = AssistantKinds.Codes(kinds), Query = query, Sort = EntityListSort.Relevance, HideNsfw = context.HideNsfw, Limit = MaxMatches
        }, cancellationToken);
        return await catalog.ReadManyAsync(page.Items.Select(item => item.Id).ToArray(), context.HideNsfw, cancellationToken);
    }
}

/// <summary>Arguments for <see cref="BrowseLibraryTool"/>.</summary>
public sealed record BrowseLibraryArgs(
    [property: Description($"Kinds to list: {AssistantKinds.Offered}. Omit for films, series, videos, books, comics and albums.")]
    IReadOnlyList<string>? Kinds = null,
    [property: Description("Genres or other tags each item must have, all of them, for example [\"Science Fiction\"].")]
    IReadOnlyList<string>? Tags = null,
    [property: Description("Genres or other tags to leave out.")]
    IReadOnlyList<string>? WithoutTags = null,
    [property: Description("Names of actors, directors, authors, artists or studios each item must be with or by, all of them.")]
    IReadOnlyList<string>? People = null,
    [property: Description("This person's state: \"unwatched\", \"in-progress\" or \"watched\". Also covers reading and listening.")]
    string? Status = null,
    [property: Description("True for only this person's favorites, false for only the rest.")]
    bool? Favorite = null,
    [property: Description("Lowest rating this person gave, 1 to 5.")]
    int? MinStars = null,
    [property: Description("Longest running time in minutes. For films, videos and episodes.")]
    int? MaxMinutes = null,
    [property: Description("Earliest release year.")]
    int? YearFrom = null,
    [property: Description("Latest release year.")]
    int? YearTo = null,
    [property: Description("False for only titles that are wanted but have no file yet. Defaults to titles in the library.")]
    bool? InLibrary = null,
    [property: Description("Order: \"title\", \"date-added\" (newest first), \"last-active\" (most recently played or read first), \"rating\" (highest first) or \"random\". Defaults to title.")]
    string? Sort = null,
    [property: Description("How many to list, 1 to 100. Defaults to 25. The total is always returned, so use 1 to count.")]
    int? Limit = null,
    [property: Description("nextPage from the previous result, to continue the same list.")]
    string? Page = null);

/// <summary>Lists library items that fit what the person described.</summary>
public sealed class BrowseLibraryTool(IEntityReadService entities, IAssistantCatalogReader catalog, TimeProvider clock) : AssistantTool<BrowseLibraryArgs> {
    private const int OverviewsUpTo = 40;
    private const int OverviewLength = 160;
    private static readonly EntityListSort[] Sorts = [
        EntityListSort.Title, EntityListSort.DateAdded, EntityListSort.LastActive, EntityListSort.Rating, EntityListSort.Random
    ];

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.BrowseLibrary;

    /// <inheritdoc />
    protected override string Description =>
        "List or count library items by any mix of kind, genre, people, watched state, favorites, rating, length and year. Use it for " +
        "recommendations, \"what am I watching\" (status in-progress, sort last-active), \"what's new\" (sort date-added), \"what did I watch\" " +
        "(status watched, sort last-active), \"how many\" and \"everything by or with someone\". With kinds [\"tag\"] or [\"collection\"] it lists the " +
        "genres or collections that exist. Each result has its year, length, genres, watched state and a short description.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(BrowseLibraryArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var (kinds, unknown) = AssistantKinds.Read(arguments.Kinds, AssistantKinds.Titles);
        if (unknown is not null) return AssistantToolOutcome.Failed($"\"{unknown}\" is not a kind. Use {AssistantKinds.Offered}.");
        var status = EntityListQuery.ParseStatus(arguments.Status);
        if (!string.IsNullOrWhiteSpace(arguments.Status) && status is null) return AssistantToolOutcome.Failed("status is unwatched, in-progress or watched.");
        var sort = EntityListSort.Title;
        if (!string.IsNullOrWhiteSpace(arguments.Sort) && (!arguments.Sort.TryDecodeAs(out sort) || !Sorts.Contains(sort))) {
            return AssistantToolOutcome.Failed($"sort is {string.Join(", ", Sorts.Select(item => item.ToCode()))}.");
        }
        if (arguments.MinStars is < 1 or > 5) return AssistantToolOutcome.Failed("minStars is 1 to 5.");
        if (arguments.MaxMinutes is < 1) return AssistantToolOutcome.Failed("maxMinutes must be positive.");

        var tags = new List<Guid>();
        foreach (var name in arguments.Tags ?? []) {
            var (ids, problem) = await ResolveAsync(name, [EntityKind.Tag], context, cancellationToken);
            if (ids is null) return AssistantToolOutcome.Failed(problem!);
            tags.Add(ids[0]);
        }
        var without = new List<Guid>();
        foreach (var name in arguments.WithoutTags ?? []) {
            // Leaving out a tag nothing carries changes nothing.
            if ((await ResolveAsync(name, [EntityKind.Tag], context, cancellationToken)).Ids is { } ids) without.AddRange(ids);
        }
        var people = new List<IReadOnlyCollection<Guid>>();
        foreach (var name in arguments.People ?? []) {
            var (ids, problem) = await ResolveAsync(name, AssistantKinds.Creators, context, cancellationToken);
            if (ids is null) return AssistantToolOutcome.Failed(problem!);
            people.Add(ids);
        }

        var limit = Math.Clamp(arguments.Limit ?? 25, 1, 100);
        var query = new EntityListQuery {
            Kind = AssistantKinds.Codes(kinds),
            HideNsfw = context.HideNsfw,
            RelationIds = tags.Count == 0 ? null : tags.Distinct().ToArray(),
            ExcludedRelationIds = without.Count == 0 ? null : without,
            CreatorIds = people.Count == 0 ? null : people,
            Status = status?.ToCode(),
            Favorite = arguments.Favorite,
            RatingMin = arguments.MinStars,
            DurationMaxSeconds = arguments.MaxMinutes * 60,
            ReleasedFrom = arguments.YearFrom,
            ReleasedTo = arguments.YearTo,
            Wanted = arguments.InLibrary == false ? true : null,
            HasFile = arguments.InLibrary == false || !kinds.All(HoldsFiles) ? null : true,
            Sort = sort,
            SortDirection = sort == EntityListSort.Title ? EntitySortDirection.Ascending : EntitySortDirection.Descending,
            Seed = sort == EntityListSort.Random ? (int)(clock.GetUtcNow().ToUnixTimeSeconds() % int.MaxValue) : null,
            Limit = limit,
            Cursor = string.IsNullOrWhiteSpace(arguments.Page) ? null : arguments.Page
        };
        // Home's activity shelves leave out what the person dismissed. The same question here gets the same answer.
        IReadOnlyList<EntityThumbnail> items;
        string? next;
        int? total = null;
        if (sort == EntityListSort.LastActive && status is (EntityListStatus.InProgress or EntityListStatus.Watched)) {
            var shelf = await entities.ListShelfAsync(query, cancellationToken);
            (items, next) = (shelf.Items, shelf.NextCursor);
        } else {
            var page = await entities.ListAsync(query, cancellationToken);
            (items, next, total) = (page.Items, page.NextCursor, page.TotalCount);
        }
        var found = await catalog.ReadManyAsync(items.Select(item => item.Id).ToArray(), context.HideNsfw, cancellationToken);
        if (found.Count == 0) {
            return new AssistantToolOutcome("Nothing this person can see fits all of that. Loosen or drop a filter before saying it is missing.", Output(found));
        }

        var text = new StringBuilder();
        if (total is { } count) {
            text.Append(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "item fits" : "items fit")}; {(count > found.Count ? $"{found.Count} listed" : "all listed")}.\n");
        }
        foreach (var item in found) {
            text.Append(GetEntityTool.Describe(item));
            if (found.Count <= OverviewsUpTo && item.Overview is { Length: > 0 } overview) {
                text.Append(" — ").Append(overview.Length > OverviewLength ? overview[..OverviewLength].TrimEnd() + "…" : overview);
            }
            text.Append('\n');
        }
        if (next is not null) text.Append($"More follow. Narrow the filters, or pass page \"{next}\" with the same filters to continue.");
        return new AssistantToolOutcome(text.ToString().TrimEnd(), Output(found), TitleIds: found.Select(item => item.Id).ToArray());
    }

    /// <summary>People, tags and similar never own files, so asking for owned ones would hide them all.</summary>
    private static bool HoldsFiles(EntityKind kind) => kind is not (EntityKind.Person or EntityKind.BookAuthor or EntityKind.MusicArtist
        or EntityKind.Studio or EntityKind.Tag or EntityKind.Collection);

    /// <summary>
    /// Finds the Entities with one exact name, so "Horror" never widens to "Horror Comedy".
    /// A name nothing carries is reported with the closest ones that exist.
    /// </summary>
    private async Task<(IReadOnlyList<Guid>? Ids, string? Problem)> ResolveAsync(
        string name, EntityKind[] kinds, AssistantToolContext context, CancellationToken cancellationToken) {
        var isTag = kinds is [EntityKind.Tag];
        var hits = await SearchAsync(name);
        // One creator can be both a person and an author or artist, so every exact match counts.
        var exact = hits.Where(hit => CultureInfo.InvariantCulture.CompareInfo.Compare(hit.Title, name.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreSymbols) == 0).ToArray();
        if (exact.Length > 0) return (exact.Select(hit => hit.Id).ToArray(), null);
        if (hits.Count == 0) {
            foreach (var word in name.Split([' ', '-', '/'], StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 2)) {
                hits = await SearchAsync(word);
                if (hits.Count > 0) break;
            }
        }
        var close = hits.Count > 0 ? hits.Select(hit => hit.Title)
            : isTag ? (await entities.ListAsync(new EntityListQuery {
                Kind = AssistantKinds.Codes(kinds), HideNsfw = context.HideNsfw, Sort = EntityListSort.References,
                SortDirection = EntitySortDirection.Descending, Limit = 40
            }, cancellationToken)).Items.Select(item => item.Title) : [];
        var options = string.Join(", ", close.Distinct());
        var missing = $"The library has no {(isTag ? "tag" : "person, author, artist or studio")} called \"{name}\".";
        return (null, options.Length == 0 ? missing : $"{missing} {(hits.Count > 0 ? "Closest" : "Existing tags")}: {options}. Use one of these exactly.");

        async Task<IReadOnlyList<EntityThumbnail>> SearchAsync(string query) => (await entities.ListAsync(new EntityListQuery {
            Kind = AssistantKinds.Codes(kinds), Query = query, HideNsfw = context.HideNsfw, Sort = EntityListSort.Relevance, Limit = 10
        }, cancellationToken)).Items;
    }
}
