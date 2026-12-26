using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Assistant;

/// <summary>Shared plan preview for series details, chat and scheduled reviews. Only reads visible catalog data.</summary>
public sealed class SeriesAssessmentService(IAssistantSeriesReader reader, AssistantSeriesReview review, ISeriesOptimizationStore store) {
    /// <summary>Reads an entire series, even when the request concerns a single episode.</summary>
    public async Task<SeriesAssessment?> ReadAsync(Guid id, bool hideNsfw, SeriesOptimizationRequest plan, CancellationToken token) {
        var series = await reader.ReadAsync(id, hideNsfw, true, token);
        if (series is null) return null;
        var report = review.Evaluate(series, new(id, null), true);
        return await AssessAsync(series, report, plan, token);
    }

    /// <summary>Uses a previously scoped catalog review, preserving its numbering and request exclusions.</summary>
    public async Task<SeriesAssessment> AssessAsync(AssistantSeriesSnapshot series, AssistantSeriesReport report,
        SeriesOptimizationRequest plan, CancellationToken token) {
        var facts = await store.InspectAsync(report.Scope.SeriesId, series.Episodes.Select(item => item.Id).ToArray(), token);
        return Evaluate(plan, series, report, facts);
    }

    /// <summary>Recheck target-tier permission before installation. The download itself now owns the busy slot.</summary>
    public async Task<bool> StillLowBitrateAsync(Guid id, Guid episode, bool hideNsfw, SeriesOptimizationRequest plan, CancellationToken token) {
        if (!plan.IncludeLowBitrate || plan.TargetHeight is null) return false;
        var series = await reader.ReadAsync(id, hideNsfw, false, token);
        if (series is null) return false;
        var facts = (await store.InspectAsync(id, series.Episodes.Select(item => item.Id).ToArray(), token)).ToDictionary();
        if (!facts.TryGetValue(episode, out var state)) return false;
        facts[episode] = state with { Busy = false };
        return Evaluate(plan, series, review.Evaluate(series, new(id, null), false), facts)
            .Episodes.Any(item => item.Episode.EpisodeId == episode && item.CanIncludeLowBitrate);
    }

    /// <summary>Separates observations from actions. Only requested, safe work enters the scheduler.</summary>
    public static SeriesAssessment Evaluate(SeriesOptimizationRequest plan, AssistantSeriesSnapshot snapshot,
        AssistantSeriesReport coverage, IReadOnlyDictionary<Guid, EpisodeState> facts, UpgradeSignals? signals = null) {
        var exceptions = coverage.Findings.ToDictionary(item => item.Id);
        var episodes = snapshot.Episodes.Where(item => coverage.Scope.SeasonNumber is null || item.Season == coverage.Scope.SeasonNumber)
            .OrderBy(item => item.Season).ThenBy(item => item.Episode).ThenBy(item => item.Id).ToArray();
        var results = new List<EpisodeAssessment>(episodes.Length);
        var gaps = 0;
        foreach (var season in episodes.GroupBy(item => item.Season)) {
            var peers = season.Where(item => item.Season > 0 && item.Sources == 1 && !exceptions.ContainsKey(item.Id))
                .Select(item => facts.GetValueOrDefault(item.Id)?.Media).OfType<EpisodeMediaFacts>().Where(media => media.VideoTracks == 1).ToArray();
            var runtime = Median(peers.Select(media => media.Duration));
            var languages = peers.SelectMany(media => media.Languages).GroupBy(language => language)
                .Where(group => peers.Length >= 4 && group.Count() >= .75 * peers.Length).Select(group => group.Key).ToArray();
            var rates = peers.Where(Comparable).GroupBy(PeerGroup)
                .ToDictionary(group => group.Key, group => Median(group.Select(media => (double?)media.VideoBitRate)));

            foreach (var episode in season) {
                var state = facts.GetValueOrDefault(episode.Id);
                var media = state?.Media;
                var missing = episode.Sources == 0;
                var exception = exceptions.GetValueOrDefault(episode.Id);
                var notes = exception?.Eligible == true ? new List<string>() : exception?.Notes.ToList() ?? [];
                if (episode.Season == 0) notes.Add("Special excluded from automatic work");
                if (state?.Held == true) notes.Add("Held in Downloads for review");
                if (state?.Busy == true) notes.Add("Existing work in progress");
                if (state?.Paused == true) notes.Add("Existing monitor paused or stopping");
                if (state?.Restored == true) notes.Add("Original restored and protected");
                if (!missing && state?.Tier is null) notes.Add("No unique measured source. Check file bindings or run a probe.");
                if (!missing && media is { VideoTracks: > 1 }) notes.Add("Multiple video streams require review");
                var safe = notes.Count == 0 && state != null;
                var eligibleGap = missing && safe && exception?.Eligible == true;
                if (eligibleGap) gaps++;
                var request = eligibleGap && plan.RequestMissing;
                // Keep safety exclusions independent of which observations the ranking model sees.
                var observations = new List<string>();
                var observationCount = 0;
                void Observe(bool include, string detail) {
                    observationCount++;
                    if (include) observations.Add(detail);
                }
                var low = false;
                if (!missing && media is not null) {
                    if (media.Duration is not > 0) Observe(signals?.Runtime != false, "Unknown runtime");
                    else if (runtime > 0 && Math.Abs(media.Duration.Value / runtime - 1) > .2)
                        Observe(signals?.Runtime != false, $"Unusual runtime vs {runtime / 60:0.#} min season median. Check the cut.");
                    if (media.AudioTracks == 0) Observe(true, "No audio track recorded. Check the source.");
                    else if (media.Languages.Length == 0) Observe(signals?.LanguageTags != false, "No recognized audio language tags");
                    else foreach (var language in languages.Except(media.Languages))
                        Observe(signals?.LanguageTags != false, $"No {language} tag, common in this season");
                    var medianRate = Comparable(media) ? rates.GetValueOrDefault(PeerGroup(media)) : 0;
                    if (medianRate > 0 && media.VideoBitRate < .45 * medianRate) {
                        low = true;
                        Observe(signals?.VideoBitrate != false, $"Low video bitrate vs {medianRate / 1e6:0.##} Mbps median for comparable episodes");
                    }
                }
                var atRisk = low && safe && state is { PreviouslyUpgraded: false, Tier: not null } && state.Tier == plan.TargetHeight
                    && media is { AudioTracks: > 0, Duration: > 0 } && observationCount == 1;
                var below = !missing && plan.TargetHeight.HasValue && (state?.Tier is null || state.Tier < plan.TargetHeight);
                var automatic = plan.Automatic && !missing && safe && state is { Tier: > 0, PreviouslyUpgraded: false }
                    && media is { VideoTracks: 1, Duration: > 0 };
                var search = automatic || safe && (below || atRisk && plan.IncludeLowBitrate);
                var outstanding = episode.Season != 0 && (missing ? plan.RequestMissing && state?.Restored != true : below && state?.Restored != true || search);
                var needsReview = episode.Season != 0 && state?.Restored != true && (observations.Count > 0 || notes.Count > 0);
                if (eligibleGap) notes.Add(request ? "Aired and wanted" : "Eligible gap. Missing requests are off.");
                if (below && state?.Tier != null) notes.Add($"Below the {plan.TargetHeight}p target");
                if (automatic) notes.Add("Compare with the current copy using your request");
                notes.AddRange(observations);
                if (notes.Count == 0) notes.Add(plan.TargetHeight is null ? "Keep existing copy" : "Meets the resolution target");
                var finding = new EpisodeOptimizationFinding(episode.Id, episode.Title, episode.Season, episode.Episode,
                    missing, request, search, state?.Source, notes);
                results.Add(new(finding, state?.Tier, outstanding, needsReview, atRisk, Describe(media, signals)));
            }
        }
        var waiting = facts.Values.Any(state => state.Busy);
        var recommendations = new List<string>();
        var belowCount = results.Count(item => item.Episode.CanSearch && item.Tier < plan.TargetHeight);
        var lowCount = results.Count(item => item.CanIncludeLowBitrate);
        if (plan.Automatic && results.Any(item => item.Episode.CanSearch))
            recommendations.Add("Prefer better sources that fit your request. Keep the original when the improvement is uncertain.");
        if (waiting) recommendations.Add("Wait for active transfers and imports before searching.");
        if (belowCount > 0) recommendations.Add($"Prioritize {belowCount} below {plan.TargetHeight}p.");
        if (lowCount > 0) recommendations.Add($"Compare {lowCount} unusually low-bitrate {(lowCount == 1 ? "copy" : "copies")} at {plan.TargetHeight}p.");
        if (gaps > 0) recommendations.Add($"{gaps} wanted {(gaps == 1 ? "gap is" : "gaps are")} eligible to request.");
        if (recommendations.Count == 0) recommendations.Add(episodes.Length == 0 ? "Waiting for local episode listings."
            : results.Any(item => item.NeedsReview) ? "Review the flagged episodes before changing your target."
            : "No changes suggested. Watch for new episodes.");
        return new(coverage.Total, coverage.Attached, gaps, waiting, string.Join(" ", recommendations), results);
    }

    // A low bitrate is only a lead. Compare like-for-like video tracks, never aggregate file sizes or different seasons.
    private static bool Comparable(EpisodeMediaFacts media) => media is { VideoBitRate: > 0, FrameRate: > 0, Width: > 0, Height: > 0 }
        && !string.IsNullOrWhiteSpace(media.Codec);
    private static (int?, int?, string?, double) PeerGroup(EpisodeMediaFacts media) =>
        (media.Width, media.Height, media.Codec, Math.Round(media.FrameRate!.Value, 1));

    internal static double Median(IEnumerable<double?> values) {
        var sorted = values.OfType<double>().Where(value => value > 0 && double.IsFinite(value)).Order().ToArray();
        return sorted.Length < 4 ? 0 : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static string? Describe(EpisodeMediaFacts? media, UpgradeSignals? signals) {
        if (media is null) return null;
        var details = new List<string>();
        if (signals?.Runtime != false && media.Duration > 0) details.Add($"{media.Duration / 60:0.#} min");
        if (media.FrameRate > 0) details.Add($"{media.FrameRate:0.##} fps");
        if (signals?.VideoBitrate != false && media.VideoBitRate > 0) details.Add($"{media.VideoBitRate / 1e6:0.##} Mbps video");
        else if (signals?.VideoBitrate != false && media.TotalBitRate > 0) details.Add($"{media.TotalBitRate / 1e6:0.##} Mbps total");
        if (signals?.LanguageTags != false && media.Languages.Length > 0) details.Add(string.Join(", ", media.Languages));
        if (media.Channels > 0) details.Add($"{media.Channels} ch");
        return string.Join(" · ", details);
    }
}
