using System.Globalization;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>One visible episode. Source identity comparisons stay inside persistence.</summary>
public sealed record AssistantEpisodeSnapshot(
    Guid Id, string Title, int? Season, int? Episode, bool NumberConflict, bool InheritedSeason, bool Wanted,
    int Sources, bool SharedSource, string? AirDate, IReadOnlyList<string> Activity);

/// <summary>A complete set of visible local episode records. No provider or filesystem call is involved.</summary>
public sealed record AssistantSeriesSnapshot(string Title, IReadOnlyList<AssistantEpisodeSnapshot> Episodes);

/// <summary>Reads one series with the same visibility constraints as the catalog.</summary>
public interface IAssistantSeriesReader {
    /// <summary>Returns null for missing or inaccessible series. Only administrators may inspect acquisition activity.</summary>
    Task<AssistantSeriesSnapshot?> ReadAsync(Guid seriesId, bool hideNsfw, bool includeActivity, CancellationToken cancellationToken);
}

/// <summary>Why an episode appears in a series check and whether it may be requested from this report.</summary>
public sealed record AssistantEpisodeFinding(
    Guid Id, string Title, int? Season, int? Episode, bool Attached, bool Eligible, IReadOnlyList<string> Notes);

/// <summary>Local coverage and exceptions. Unremarkable attached episodes are counted but omitted from the list.</summary>
public sealed record AssistantSeriesReport(AssistantSeriesScope Scope, string Title, int Total, int Attached,
    bool CheckedActivity, IReadOnlyList<AssistantEpisodeFinding> Findings) {
    /// <summary>Targets are derived by the server, never selected by a model-supplied catalog query.</summary>
    public IReadOnlyList<AssistantProposalTarget> Targets() => Findings.Where(item => item.Eligible)
        .Select(item => new AssistantProposalTarget(item.Id, EntityKind.VideoEpisode.ToCode(), item.Title,
            FormattableString.Invariant($"{Title} S{item.Season:00}E{item.Episode:00}"))).ToArray();
}

/// <summary>Builds the same evidence-based selection for investigation and for approval.</summary>
public sealed class AssistantSeriesReview(IAssistantSeriesReader reader, TimeProvider clock) {
    /// <summary>Checks the complete visible series before restricting findings to one season.</summary>
    public async Task<AssistantSeriesReport?> CheckAsync(AssistantSeriesScope scope, bool hideNsfw, bool includeActivity, CancellationToken cancellationToken) {
        var series = await reader.ReadAsync(scope.SeriesId, hideNsfw, includeActivity, cancellationToken);
        return series is null ? null : Evaluate(series, scope, includeActivity);
    }

    /// <summary>Applies the chat and scheduler's common numbering, ownership and request exclusions.</summary>
    public AssistantSeriesReport Evaluate(AssistantSeriesSnapshot series, AssistantSeriesScope scope, bool includeActivity) {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var duplicates = series.Episodes.Where(item => item.Season.HasValue && item.Episode.HasValue)
            .GroupBy(item => (item.Season, item.Episode)).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var selected = series.Episodes.Where(item => scope.SeasonNumber is null || item.Season == scope.SeasonNumber)
            .OrderBy(item => item.Season ?? int.MaxValue).ThenBy(item => item.Episode ?? int.MaxValue).ThenBy(item => item.Id).ToArray();
        var findings = new List<AssistantEpisodeFinding>();
        foreach (var item in selected) {
            var notes = new List<string>();
            var attached = item.Sources > 0;
            if (item.NumberConflict) notes.Add("Season numbering conflicts");
            if (item.InheritedSeason) notes.Add("Season only recorded on parent");
            if (item.Season is null or < 0 || item.Episode is null or <= 0) notes.Add("Incomplete numbering");
            if (duplicates.Contains((item.Season, item.Episode))) notes.Add("Duplicate episode number");
            if (item.SharedSource) notes.Add("Shared source, possibly a multi-episode file");
            if (item.Sources > 1) notes.Add($"{item.Sources} sources");
            if (attached && item.Wanted) notes.Add("Still marked wanted");
            if (!attached) {
                if (!item.Wanted) notes.Add("Not marked wanted");
                if (item.Season == 0 && scope.SeasonNumber != 0) notes.Add("Check specials separately");
                if (!DateOnly.TryParseExact(item.AirDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var airDate))
                    notes.Add("Air date unconfirmed");
                else if (airDate > today) notes.Add($"Airs {item.AirDate}");
                if (includeActivity) notes.AddRange(item.Activity);
            }
            if (attached && notes.Count == 0) continue;
            var eligible = includeActivity && !attached && notes.Count == 0;
            if (notes.Count == 0) notes.Add(eligible ? "Ready to request" : "No source attached");
            findings.Add(new AssistantEpisodeFinding(item.Id, item.Title, item.Season, item.Episode, attached, eligible, notes));
        }
        return new AssistantSeriesReport(scope, series.Title, selected.Length, selected.Count(item => item.Sources > 0), includeActivity, findings);
    }

    /// <summary>Rejects stale batches before issuing the first request, including renumbered or newly queued episodes.</summary>
    public async Task<bool> StillEligibleAsync(AssistantSeriesScope scope, IReadOnlyList<AssistantProposalTarget> targets,
        bool hideNsfw, CancellationToken cancellationToken) {
        var current = await CheckAsync(scope, hideNsfw, true, cancellationToken);
        var eligible = current?.Targets().ToHashSet();
        return eligible is not null && targets.Count > 0 && targets.All(eligible.Contains);
    }
}
