using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Assistant.Moments;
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
        "Read one library item: kind, title, numbering, series, overview, air date, alternative titles, whether a file is owned, and child count.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(GetEntityArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var facts = await catalog.GetAsync(arguments.EntityId, context.HideNsfw, cancellationToken);
        if (facts is null) return AssistantToolOutcome.Failed("No visible item has that id.");
        var text = Describe(facts);
        if (facts.Overview is { Length: > 0 } overview) {
            var evidence = context.Record(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.Overview.ToCode(), facts.Id, overview,
                null, null, null, null, null));
            text += $"\nOverview [{evidence.Ref}]: {overview}";
        }
        return new AssistantToolOutcome(text, Output(facts), TitleIds: [facts.Id]);
    }

    internal static string Describe(AssistantEntityFacts facts) {
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{facts.Kind} \"{facts.Title}\" (id {facts.Id})");
        if (facts.SeriesTitle is not null) text.Append(CultureInfo.InvariantCulture, $", series \"{facts.SeriesTitle}\" (id {facts.SeriesId})");
        if (facts.SeasonNumber is not null) text.Append(CultureInfo.InvariantCulture, $", season {facts.SeasonNumber}");
        if (facts.EpisodeNumber is not null) text.Append(CultureInfo.InvariantCulture, $", episode {facts.EpisodeNumber}");
        if (facts.AbsoluteNumber is not null) text.Append(CultureInfo.InvariantCulture, $", absolute {facts.AbsoluteNumber}");
        if (facts.AirDate is not null) text.Append(CultureInfo.InvariantCulture, $", aired {facts.AirDate}");
        text.Append(facts.Owned ? ", file in library" : facts.IsWanted ? ", wanted (no file yet)" : ", no file");
        if (facts.ChildCount > 0) text.Append(CultureInfo.InvariantCulture, $", {facts.ChildCount} children");
        if (facts.AlternativeTitles.Count > 0) text.Append(CultureInfo.InvariantCulture, $", also titled {string.Join("; ", facts.AlternativeTitles.Take(5))}");
        return text.ToString();
    }
}

/// <summary>Arguments for <see cref="ListChildrenTool"/>.</summary>
public sealed record ListChildrenArgs([property: Description("Series or season id.")] Guid EntityId);

/// <summary>Lists a series' seasons or a season's episodes.</summary>
public sealed class ListChildrenTool(IAssistantCatalogReader catalog) : AssistantTool<ListChildrenArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ListChildren;

    /// <inheritdoc />
    protected override string Description =>
        "List the seasons of a series, or the episodes of a season, with numbering, titles and whether each file is owned.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ListChildrenArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (await catalog.GetAsync(arguments.EntityId, context.HideNsfw, cancellationToken) is null) {
            return AssistantToolOutcome.Failed("No visible item has that id.");
        }
        var children = await catalog.ListChildrenAsync(arguments.EntityId, context.HideNsfw, 400, cancellationToken);
        var text = children.Count == 0 ? "No children." : string.Join('\n', children.Select(GetEntityTool.Describe));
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

/// <summary>Arguments for <see cref="FindTitlesTool"/>.</summary>
public sealed record FindTitlesArgs([property: Description("Title or alternative title to look for.")] string Query);

/// <summary>Finds library items by title, to resolve "Pokémon" to a series id before searching within it.</summary>
public sealed class FindTitlesTool(IAssistantCatalogReader catalog) : AssistantTool<FindTitlesArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.FindTitles;

    /// <inheritdoc />
    protected override string Description =>
        "Find series, films and videos in the library by title or alternative title. Use it to get a series id for scoped searches.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(FindTitlesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var query = arguments.Query?.Trim() ?? string.Empty;
        if (query.Length is < 2 or > 200) return AssistantToolOutcome.Failed("Use a title of 2 to 200 characters.");
        var matches = await catalog.FindTitlesAsync(query, context.HideNsfw, 10, cancellationToken);
        var text = matches.Count == 0 ? "No matching titles." : string.Join('\n', matches.Select(GetEntityTool.Describe));
        return new AssistantToolOutcome(text, Output(matches), TitleIds: matches.Select(item => item.Id).ToArray());
    }
}
