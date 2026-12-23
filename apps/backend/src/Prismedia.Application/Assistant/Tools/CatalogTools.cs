using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Collections;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for <see cref="SearchMomentsTool"/>.</summary>
public sealed record SearchMomentsArgs(
    [property: Description("Concrete search terms or short phrases: character names, key nouns, and synonyms likely in dialogue or an episode summary.")]
    IReadOnlyList<string>? Terms = null,
    [property: Description("The person's question, used for terms when none are given.")]
    string? Question = null,
    [property: Description("Optional series, season or Entity id to search within.")]
    Guid? ScopeEntityId = null,
    [property: Description("Most candidates to return, 1 to 10.")]
    int? Limit = null);

/// <summary>Searches dialogue, overviews and titles for a described moment.</summary>
public sealed class SearchMomentsTool(MomentSearchService moments) : AssistantTool<SearchMomentsArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.SearchMoments;

    /// <inheritdoc />
    protected override string Description =>
        "Find which episode, film or video contains a described moment. Searches indexed subtitle dialogue (with timestamps), " +
        "stored episode overviews and titles across the library the person can see. Returns ranked candidates with evidence references.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(SearchMomentsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var terms = arguments.Terms is { Count: > 0 } explicitTerms
            ? MomentSearchTerms.Normalize(explicitTerms)
            : MomentSearchTerms.FromQuestion(arguments.Question ?? string.Empty);
        if (terms.Count == 0) return AssistantToolOutcome.Failed("Provide at least one search term.");
        var result = await moments.SearchAsync(terms, arguments.ScopeEntityId, context.HideNsfw, Math.Clamp(arguments.Limit ?? 6, 1, 10), cancellationToken);

        var candidates = result.Candidates.Select(candidate => candidate with {
            Evidence = candidate.Evidence.Select(context.Record).ToArray()
        }).ToArray();
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Terms: {string.Join(", ", result.Terms)}. Searchable subtitle tracks: {result.IndexedSubtitleTracks}.\n");
        if (candidates.Length == 0) text.Append("No candidates matched.");
        for (var index = 0; index < candidates.Length; index++) {
            var candidate = candidates[index];
            text.Append(CultureInfo.InvariantCulture, $"\n{index + 1}. {Label(candidate)} — entity {candidate.EntityId}, confidence {candidate.Confidence}, ")
                .Append(candidate.Owned ? "in library" : "not in library");
            if (candidate.BestMomentSeconds is { } moment) text.Append(CultureInfo.InvariantCulture, $", moment at {Clock(moment)}");
            foreach (var evidence in candidate.Evidence) {
                text.Append(CultureInfo.InvariantCulture, $"\n   [{evidence.Ref}] {evidence.Kind}");
                if (evidence.StartSeconds is { } start) text.Append(CultureInfo.InvariantCulture, $" at {Clock(start)}");
                var body = evidence.Kind == AssistantEvidenceKind.SubtitleCue.ToCode() ? context.Excerpt(evidence.Text) : evidence.Text;
                text.Append(": ").Append(body);
            }
        }
        return new AssistantToolOutcome(text.ToString(), Output(result with { Candidates = candidates }), TitleIds: candidates.Select(item => item.EntityId).ToArray());
    }

    internal static string Label(MomentCandidate candidate) {
        var number = candidate.SeasonNumber is not null || candidate.EpisodeNumber is not null
            ? $" S{candidate.SeasonNumber?.ToString("00", CultureInfo.InvariantCulture) ?? "?"}E{candidate.EpisodeNumber?.ToString("00", CultureInfo.InvariantCulture) ?? "?"}"
            : string.Empty;
        return candidate.SeriesTitle is { } series ? $"{series}{number} \"{candidate.Title}\"" : $"\"{candidate.Title}\"";
    }

    internal static string Clock(double seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}

/// <summary>Arguments for <see cref="GetEntityTool"/>.</summary>
public sealed record GetEntityArgs([property: Description("Entity id.")] Guid EntityId);

/// <summary>Reads one Entity's facts.</summary>
public sealed class GetEntityTool(IAssistantCatalogReader catalog) : AssistantTool<GetEntityArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.GetEntity;

    /// <inheritdoc />
    protected override string Description =>
        "Read everything about one library item: overview, release date, length, genres, age rating, cast and makers with roles, studio, " +
        "numbering, whether it is in the library, and this person's watched state, progress, rating and favorite.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(GetEntityArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var facts = await catalog.GetAsync(arguments.EntityId, context.HideNsfw, cancellationToken);
        if (facts is null) return AssistantToolOutcome.Failed("No visible item has that id.");
        var text = Describe(facts) + DescribeMore(facts);
        if (facts.Overview is { Length: > 0 } overview) {
            var evidence = context.Record(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.Overview.ToCode(), facts.Id, overview,
                null, null, null, null, null));
            text += $"\nOverview [{evidence.Ref}]: {overview}";
        }
        return new AssistantToolOutcome(text, Output(facts), TitleIds: [facts.Id]);
    }

    /// <summary>One line about an item, leaving out whatever is unknown.</summary>
    internal static string Describe(AssistantEntityFacts facts) {
        var details = facts.Details;
        var parts = new List<string> { string.Create(CultureInfo.InvariantCulture, $"{facts.Kind} \"{facts.Title}\" (id {facts.Id})") };
        void Add(FormattableString text) => parts.Add(text.ToString(CultureInfo.InvariantCulture));
        if (facts.SeriesTitle is not null) Add($"series \"{facts.SeriesTitle}\" (id {facts.SeriesId})");
        else if (facts.ParentTitle is not null) Add($"by or in \"{facts.ParentTitle}\" (id {facts.ParentId})");
        if (facts.SeasonNumber is not null) Add($"season {facts.SeasonNumber}");
        if (facts.EpisodeNumber is not null) Add($"episode {facts.EpisodeNumber}");
        if (facts.AbsoluteNumber is not null) Add($"absolute {facts.AbsoluteNumber}");
        if (facts.AirDate is not null) Add($"aired {facts.AirDate}");
        else if (details?.Year is { } year) Add($"{year}");
        if (details?.Minutes is { } minutes) Add(details.EpisodesOwned is null ? (FormattableString)$"{minutes} min" : $"episodes about {minutes} min");
        if (details?.Pages is { } pages) Add($"{pages} pages");
        if (details?.Genres is { Count: > 0 } genres) parts.Add(string.Join("/", genres.Take(6)));
        if (details?.ContentRating is { } rating) Add($"rated {rating}");
        if (details?.Makers is { Count: > 0 } makers) parts.Add(string.Join(", ", makers.Select(maker => $"{maker.Role ?? "by"} {maker.Name}")));
        if (details is not null) AddHistory(details, parts);
        // Containers such as series, artists and people never hold a file themselves.
        if (facts.Owned) parts.Add("in library");
        else if (facts.IsWanted) parts.Add("wanted (no file yet)");
        else if (details?.EpisodesOwned is 0 || facts.ChildCount == 0 && details?.Status is not null) parts.Add("no file");
        // A series already says how many episodes it has, and a bare count of seasons reads like a second answer.
        if (facts.ChildCount > 0 && details?.EpisodesOwned is null) Add($"contains {facts.ChildCount} {(facts.ChildCount == 1 ? "item" : "items")}");
        if (facts.AlternativeTitles.Count > 0) parts.Add($"also titled {string.Join("; ", facts.AlternativeTitles.Take(3))}");
        return string.Join(", ", parts);
    }

    private static void AddHistory(AssistantEntityDetails details, List<string> parts) {
        if (details.EpisodesOwned is { } owned) {
            parts.Add($"watched {details.EpisodesWatched} of {owned} episodes in library");
        } else if (details.Status == EntityListStatus.Watched.ToCode()) {
            parts.Add("finished");
        } else if (details.Status == EntityListStatus.InProgress.ToCode()) {
            parts.Add(details.Progress is { } progress ? $"in progress at {Math.Round(progress * 100)}%" : "in progress");
        } else if (details.Status is not null) {
            parts.Add("not started");
        }
        if (details.Stars is { } stars) parts.Add($"their rating {stars} of 5");
        if (details.IsFavorite) parts.Add("favorite");
    }

    /// <summary>The longer facts that only matter when one item is read on its own.</summary>
    private static string DescribeMore(AssistantEntityFacts facts) {
        var text = new StringBuilder();
        if (facts.Details is not { } details) return string.Empty;
        if (details.Released is { } released) text.Append($"\nReleased: {released}");
        if (details.Studio is { } studio) text.Append($"\nStudio: {studio}");
        if (details.Cast is { Count: > 0 } cast) {
            text.Append("\nCast: ").AppendJoin("; ", cast.Select(person => person.Character is { } character ? $"{person.Name} as {character}" : person.Name));
        }
        if (details.LastActive is { } active) text.Append(CultureInfo.InvariantCulture, $"\nLast played or read by this person: {active:yyyy-MM-dd}");
        return text.ToString();
    }
}

/// <summary>Arguments for <see cref="ListChildrenTool"/>.</summary>
public sealed record ListChildrenArgs([property: Description("Id of the series, season, artist, album, author, comic series or collection.")] Guid EntityId);

/// <summary>Lists what an item contains.</summary>
public sealed class ListChildrenTool(IAssistantCatalogReader catalog, ICollectionItemReadService collections) : AssistantTool<ListChildrenArgs> {
    private const int MaxListed = 200;

    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ListChildren;

    /// <inheritdoc />
    protected override string Description =>
        "List what an item contains: a series' seasons, a season's episodes, an artist's albums, an album's tracks, an author's books, " +
        "a comic series' issues or a collection's titles, each with its numbering and watched state.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ListChildrenArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (await catalog.GetAsync(arguments.EntityId, context.HideNsfw, cancellationToken) is not { } parent) {
            return AssistantToolOutcome.Failed("No visible item has that id.");
        }
        IReadOnlyList<AssistantEntityFacts> children;
        var total = parent.ChildCount;
        if (parent.Kind == EntityKind.Collection.ToCode()) {
            var items = (await collections.ListItemsAsync(parent.Id, context.HideNsfw, cancellationToken)).Items;
            total = items.Count;
            children = await catalog.ReadManyAsync(items.OrderBy(item => item.SortOrder).Select(item => item.EntityId).Take(MaxListed).ToArray(),
                context.HideNsfw, cancellationToken);
        } else {
            children = await catalog.ListChildrenAsync(parent.Id, context.HideNsfw, MaxListed, cancellationToken);
        }
        var text = children.Count == 0 ? $"\"{parent.Title}\" contains nothing this person can see." : string.Join('\n', children.Select(GetEntityTool.Describe));
        if (total > MaxListed) text += $"\nOnly {MaxListed} of {total} are listed.";
        return new AssistantToolOutcome(text, Output(children), TitleIds: children.Select(item => item.Id).ToArray());
    }
}

/// <summary>Arguments for <see cref="ReadTranscriptTool"/>.</summary>
public sealed record ReadTranscriptArgs(
    [property: Description("Video, episode or film id.")] Guid EntityId,
    [property: Description("Centre of the stretch to read, in seconds.")] double AroundSeconds,
    [property: Description("How many seconds either side to read, 10 to 180. Defaults to 60.")] double? SpanSeconds = null);

/// <summary>Reads timed dialogue around a moment.</summary>
public sealed class ReadTranscriptTool(IAssistantCatalogReader catalog, IAssistantScene? scenes = null) : AssistantTool<ReadTranscriptArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ReadTranscript;

    /// <inheritdoc />
    protected override string Description =>
        "Read timed dialogue around a specific moment. When allowed, gaps may use approximate local speech recognition. Each line is citable. Avoid blind scanning.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ReadTranscriptArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var span = Math.Clamp(arguments.SpanSeconds ?? 60, 10, 180);
        var from = Math.Max(0, arguments.AroundSeconds - span);
        var cues = await catalog.ReadCuesAsync(arguments.EntityId, from, arguments.AroundSeconds + span, context.HideNsfw, cancellationToken);
        var recognized = false;
        if (cues.Count == 0 && scenes != null && context.Egress.Contains(AssistantEgressCategory.TranscriptExcerpts)) {
            var speech = await scenes.ListenAsync(arguments.EntityId, arguments.AroundSeconds, span, context.HideNsfw, cancellationToken);
            recognized = speech.Count > 0;
            cues = speech.Select(cue => (cue, SubtitleLanguages.Undetermined, (string?)"Approximate local speech recognition")).ToArray();
        }
        if (cues.Count == 0) return AssistantToolOutcome.Failed("No indexed dialogue for that item and time. It may have no subtitles yet.");
        var text = new StringBuilder();
        var evidence = new List<AssistantEvidenceView>();
        if (recognized) text.AppendLine("Approximate local speech recognition, not verified subtitles. Flag possible transcription errors.");
        foreach (var (cue, language, track) in cues) {
            var recorded = context.Record(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.SubtitleCue.ToCode(), arguments.EntityId,
                cue.Text, cue.StartSeconds, cue.EndSeconds, language, track, null));
            evidence.Add(recorded);
            text.Append(CultureInfo.InvariantCulture, $"[{recorded.Ref}] {SearchMomentsTool.Clock(cue.StartSeconds)} {context.Excerpt(cue.Text)}\n");
        }
        return new AssistantToolOutcome(text.ToString().TrimEnd(), Output(evidence));
    }
}
