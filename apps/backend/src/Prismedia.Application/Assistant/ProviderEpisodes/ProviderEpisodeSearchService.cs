using Prismedia.Application.Assistant.Moments;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.ProviderEpisodes;

/// <summary>Outcome of a provider episode search: a result, or why there is none.</summary>
/// <param name="Series">The local series searched, when visible.</param>
/// <param name="Result">Matches, when the provider answered.</param>
/// <param name="Error">Why the search could not run.</param>
public sealed record ProviderEpisodeSearch(AssistantEntityFacts? Series, ProviderEpisodeSearchResult? Result, string? Error);

/// <summary>
/// Cross-checks a series' provider episode list against the library and ranks the missing episodes whose
/// titles or overviews match a described moment.
/// </summary>
public sealed class ProviderEpisodeSearchService(IProviderEpisodeReader reader, IAssistantCatalogReader catalog) {
    /// <summary>Most seasons one search reads from the provider.</summary>
    public const int MaxSeasons = 12;

    /// <summary>Searches the provider episodes of the series that owns <paramref name="entityId"/>.</summary>
    /// <param name="entityId">A series, or one of its seasons or episodes.</param>
    /// <param name="terms">Normalized search terms.</param>
    /// <param name="seasonNumbers">Seasons to read; null lets missing seasons go first.</param>
    /// <param name="hideNsfw">Whether adult content must be excluded.</param>
    /// <param name="limit">Most candidates to return.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<ProviderEpisodeSearch> SearchAsync(Guid entityId, IReadOnlyList<string> terms, IReadOnlyCollection<int>? seasonNumbers,
        bool hideNsfw, int limit, CancellationToken cancellationToken) {
        var facts = await catalog.GetAsync(entityId, hideNsfw, cancellationToken);
        if (facts is null) return new(null, null, "No visible item has that id.");
        if (facts.Kind != EntityKind.VideoSeries.ToCode() && facts.SeriesId is { } owner) {
            facts = await catalog.GetAsync(owner, hideNsfw, cancellationToken);
        }
        if (facts is null || facts.Kind != EntityKind.VideoSeries.ToCode()) return new(null, null, "That item is not part of a TV series.");

        var local = await LocalEpisodesAsync(facts.Id, hideNsfw, cancellationToken);
        var localSeasons = local.Values.GroupBy(item => item.SeasonNumber!.Value)
            .ToDictionary(group => group.Key, group => group.All(item => item.Owned));
        Func<int, int> priority = seasonNumbers is { Count: > 0 }
            ? number => seasonNumbers.Contains(number) ? 0 : int.MaxValue
            : number => !localSeasons.TryGetValue(number, out var complete) ? 0 : complete ? 2 : 1;
        var provider = await reader.ReadAsync(facts.Id, priority, MaxSeasons, hideNsfw, cancellationToken);
        if (provider is null) return new(facts, null, "No metadata plugin could list this series' episodes. It may not be identified with a provider.");

        var owned = 0;
        var candidates = new List<ProviderEpisodeCandidate>();
        foreach (var season in provider.Seasons) {
            foreach (var episode in season.Episodes) {
                var score = ProviderEpisodeMatcher.Score(terms, episode.Title, episode.Overview);
                if (score <= 0) continue;
                local.TryGetValue((episode.SeasonNumber, episode.EpisodeNumber), out var existing);
                if (existing?.Owned == true) {
                    owned++;
                    continue;
                }
                candidates.Add(new ProviderEpisodeCandidate(facts.Id, facts.Title, episode.SeasonNumber, episode.EpisodeNumber, episode.Title,
                    episode.Overview, episode.AirDate, existing?.Id, score, [],
                    new ProviderRequestTarget(RequestMediaKind.Season.ToCode(), provider.PluginId, season.Identity.Namespace, season.Identity.Value)));
            }
        }
        var ranked = candidates.OrderByDescending(item => item.Score).ThenBy(item => item.SeasonNumber).ThenBy(item => item.EpisodeNumber)
            .Take(limit).ToArray();
        return new(facts, new ProviderEpisodeSearchResult(terms, provider.PluginId, provider.Seasons.Select(item => item.Number).ToArray(),
            provider.Unread, ranked, owned, provider.Seasons.Sum(item => item.Episodes.Count),
            provider.Seasons.Sum(item => item.Episodes.Count(episode => episode.Overview is not null))), null);
    }

    private async Task<Dictionary<(int Season, int Episode), AssistantEntityFacts>> LocalEpisodesAsync(Guid seriesId, bool hideNsfw,
        CancellationToken cancellationToken) {
        var result = new Dictionary<(int, int), AssistantEntityFacts>();
        foreach (var season in await catalog.ListChildrenAsync(seriesId, hideNsfw, 200, cancellationToken)) {
            if (season.Kind != EntityKind.VideoSeason.ToCode()) continue;
            foreach (var episode in await catalog.ListChildrenAsync(season.Id, hideNsfw, 2000, cancellationToken)) {
                if (episode.EpisodeNumber is not { } number || (episode.SeasonNumber ?? season.SeasonNumber) is not { } seasonNumber) continue;
                var key = (seasonNumber, number);
                // Twins can share a slot; an owned twin decides that the slot is in the library.
                if (!result.TryGetValue(key, out var known) || (!known.Owned && episode.Owned)) {
                    result[key] = episode with { SeasonNumber = seasonNumber };
                }
            }
        }
        return result;
    }
}

/// <summary>Scores provider episode text against search terms with light suffix folding.</summary>
public static class ProviderEpisodeMatcher {
    /// <summary>
    /// Sums, per term, 2 when every word of the term appears in the title and 1 when it appears in the overview.
    /// Multi-word phrases count half again. Zero means no match.
    /// </summary>
    public static double Score(IReadOnlyList<string> terms, string title, string? overview) {
        var titleWords = Fold(title);
        var overviewWords = Fold(overview ?? string.Empty);
        var score = 0.0;
        foreach (var term in terms) {
            var words = MomentSearchTerms.Words(term).Select(Stem).ToArray();
            if (words.Length == 0) continue;
            var weight = words.Length > 1 ? 1.5 : 1.0;
            if (words.All(titleWords.Contains)) score += 2 * weight;
            else if (words.All(overviewWords.Contains)) score += weight;
        }
        return score;
    }

    private static HashSet<string> Fold(string text) => MomentSearchTerms.Words(text).Select(Stem).ToHashSet(StringComparer.Ordinal);

    /// <summary>Folds common English inflections so "fevers", "fevered" and "fever" compare equal.</summary>
    internal static string Stem(string word) {
        if (word.EndsWith("'s", StringComparison.Ordinal)) word = word[..^2];
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal)) return word[..^3] + "y";
        if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal)) return word[..^3];
        if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal)) return word[..^2];
        if (word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal) && word[..^2] is var root
            && (root.EndsWith('s') || root.EndsWith('x') || root.EndsWith('z') || root.EndsWith("ch", StringComparison.Ordinal)
                || root.EndsWith("sh", StringComparison.Ordinal))) return root;
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) return word[..^1];
        return word;
    }
}
