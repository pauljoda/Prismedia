using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Assistant.ProviderEpisodes;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for <see cref="SearchProviderEpisodesTool"/>.</summary>
public sealed record SearchProviderEpisodesArgs(
    [property: Description("Series id, or a season or episode of it. Defaults to the item the person is viewing.")]
    Guid? SeriesId = null,
    [property: Description("Concrete terms likely in an episode title or summary: character names, key nouns, synonyms.")]
    IReadOnlyList<string>? Terms = null,
    [property: Description("The person's question, used for terms when none are given.")]
    string? Question = null,
    [property: Description("Season numbers to check. Leave empty to check seasons missing from the library first.")]
    IReadOnlyList<int>? SeasonNumbers = null,
    [property: Description("Most candidates to return, 1 to 10.")]
    int? Limit = null);

/// <summary>Finds episodes a series' metadata provider lists that are not in the library.</summary>
public sealed class SearchProviderEpisodesTool(ProviderEpisodeSearchService search) : AssistantTool<SearchProviderEpisodesArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.SearchProviderEpisodes;

    /// <inheritdoc />
    protected override string Description =>
        "Check a TV series' metadata provider for episodes that are NOT in the library and whose title or summary matches a described " +
        "moment. Use it after search_moments when the library has no convincing match. Results can be requested, not played.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.ReadExternal;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(SearchProviderEpisodesArgs arguments, AssistantToolContext context,
        CancellationToken cancellationToken) {
        if ((arguments.SeriesId ?? context.ContextEntityId) is not { } entityId) {
            return AssistantToolOutcome.Failed("Give a series id. Use find_titles to look one up.");
        }
        var terms = arguments.Terms is { Count: > 0 } explicitTerms
            ? MomentSearchTerms.Normalize(explicitTerms)
            : MomentSearchTerms.FromQuestion(arguments.Question ?? string.Empty);
        if (terms.Count == 0) return AssistantToolOutcome.Failed("Provide at least one search term.");
        var seasons = arguments.SeasonNumbers?.Where(number => number >= 0).Distinct().Take(ProviderEpisodeSearchService.MaxSeasons).ToArray();
        var found = await search.SearchAsync(entityId, terms, seasons, context.HideNsfw, Math.Clamp(arguments.Limit ?? 5, 1, 10), cancellationToken);
        if (found.Result is not { } result) return AssistantToolOutcome.Failed(found.Error ?? "The provider lookup failed.");

        var candidates = result.Candidates.Select(candidate => candidate with {
            Evidence = [context.Record(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.ProviderRecord.ToCode(), candidate.LocalEntityId,
                Summary(candidate), null, null, null, result.PluginId, null))]
        }).ToArray();
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"Provider episodes of \"{found.Series!.Title}\" (id {found.Series.Id}) matching {string.Join(", ", result.Terms)}. ")
            .Append(CultureInfo.InvariantCulture, $"Seasons checked: {Seasons(result.SeasonsRead)}.");
        text.Append(CultureInfo.InvariantCulture, $" Compared {result.EpisodesChecked} episodes, {result.EpisodesWithOverview} with summaries.");
        if (result.EpisodesChecked > 0 && result.EpisodesWithOverview * 4 < result.EpisodesChecked) {
            text.Append(" This provider has few summaries, so a missing match is weak evidence that no such episode exists.");
        }
        if (result.SeasonsUnread.Count > 0) text.Append(CultureInfo.InvariantCulture, $" Not checked: {Seasons(result.SeasonsUnread)}.");
        if (result.OwnedMatches > 0) text.Append(CultureInfo.InvariantCulture, $" {result.OwnedMatches} matching episodes are already in the library.");
        if (candidates.Length == 0) text.Append("\nNo missing episodes matched.");
        for (var index = 0; index < candidates.Length; index++) {
            var candidate = candidates[index];
            text.Append(CultureInfo.InvariantCulture, $"\n{index + 1}. [{candidate.Evidence[0].Ref}] NOT IN LIBRARY {candidate.Evidence[0].Text}");
        }
        return new AssistantToolOutcome(text.ToString(), Output(result with { Candidates = candidates }));
    }

    private static string Summary(ProviderEpisodeCandidate candidate) {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{candidate.SeriesTitle} S{candidate.SeasonNumber:00}E{candidate.EpisodeNumber:00} \"{candidate.Title}\"");
        if (candidate.AirDate is { Length: > 0 } aired) text += $", aired {aired}";
        return candidate.Overview is { Length: > 0 } overview ? $"{text}: {overview}" : text;
    }

    private static string Seasons(IReadOnlyList<int> seasons) => seasons.Count == 0 ? "none" : string.Join(", ", seasons);
}
