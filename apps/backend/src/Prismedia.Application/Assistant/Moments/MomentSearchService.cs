using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Moments;

/// <summary>
/// Finds the episode or film where a described moment happens, from dialogue, overviews and titles.
/// Ranking is deterministic and needs no model: rare terms weigh more, terms that co-occur within
/// a short stretch of dialogue reinforce each other, and lines repeated across many episodes (theme
/// songs, recaps) are ignored. Confidence comes from the kinds of evidence, never from a model.
/// </summary>
public sealed class MomentSearchService(IMomentSearchReader reader) {
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(45);
    private const double OpeningPenaltySeconds = 90;
    private const int MaxCuesPerCandidate = 4;

    /// <summary>Searches with terms taken from a person's question.</summary>
    public Task<MomentSearchResult> SearchQuestionAsync(string question, Guid? scopeEntityId, bool hideNsfw, int limit, CancellationToken cancellationToken) =>
        SearchAsync(MomentSearchTerms.FromQuestion(question), scopeEntityId, hideNsfw, limit, cancellationToken);

    /// <summary>Searches with explicit terms, for example concepts a model expanded from the question.</summary>
    /// <param name="terms">Terms or short phrases.</param>
    /// <param name="scopeEntityId">Optional series, season or Entity to search within.</param>
    /// <param name="hideNsfw">Excludes adult content.</param>
    /// <param name="limit">Most candidates to return.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    public async Task<MomentSearchResult> SearchAsync(
        IReadOnlyList<string> terms,
        Guid? scopeEntityId,
        bool hideNsfw,
        int limit,
        CancellationToken cancellationToken) {
        var normalized = MomentSearchTerms.WithPhraseWords(MomentSearchTerms.Normalize(terms));
        if (normalized.Count == 0) return new MomentSearchResult([], [], 0);
        var hits = await reader.SearchAsync(new MomentSearchQuery(normalized, scopeEntityId, hideNsfw), cancellationToken);
        return Rank(normalized, hits, Math.Clamp(limit, 1, 25));
    }

    /// <summary>Ranks raw hits. Exposed for deterministic tests without a database.</summary>
    public static MomentSearchResult Rank(IReadOnlyList<string> terms, MomentSearchHits hits, int limit) {
        var cues = hits.Cues.Where(cue => !hits.RepeatedCueTexts.Contains(NormalizeCue(cue.Text))).ToArray();
        var entityIds = cues.Select(cue => cue.EntityId).Concat(hits.Texts.Select(text => text.EntityId))
            .Where(hits.Entities.ContainsKey).Distinct().ToArray();
        if (entityIds.Length == 0) return new MomentSearchResult(terms, [], hits.IndexedSubtitleTracks);

        var weights = TermWeights(terms, cues, hits.Texts, entityIds.Length);
        var totalWeight = weights.Values.Sum();
        var cuesByEntity = cues.GroupBy(cue => cue.EntityId).ToDictionary(group => group.Key, group => group.ToArray());
        var textsByEntity = hits.Texts.GroupBy(text => text.EntityId).ToDictionary(group => group.Key, group => group.ToArray());

        var scored = new List<(MomentCandidate Candidate, double Score)>();
        foreach (var entityId in entityIds) {
            var info = hits.Entities[entityId];
            var windows = cuesByEntity.TryGetValue(entityId, out var entityCues) ? Windows(entityCues, weights) : [];
            var best = windows.FirstOrDefault();
            var second = windows.Skip(1).FirstOrDefault();
            var texts = textsByEntity.GetValueOrDefault(entityId) ?? [];
            var overviewTerms = texts.Where(text => text.Kind == AssistantEvidenceKind.Overview).Select(text => text.Term).Distinct().ToArray();
            var titleTerms = texts.Where(text => text.Kind == AssistantEvidenceKind.Title).Select(text => text.Term).Distinct().ToArray();
            var overviewWeight = overviewTerms.Sum(term => weights.GetValueOrDefault(term));
            var titleWeight = titleTerms.Sum(term => weights.GetValueOrDefault(term));

            var score = (best?.Score ?? 0) + 0.3 * (second?.Score ?? 0) + 1.2 * overviewWeight + 1.5 * titleWeight;
            if (score <= 0) continue;

            var kinds = new List<AssistantEvidenceKind>();
            var directHits = 0;
            if (best is not null && best.Weight >= totalWeight * 0.5) { kinds.Add(AssistantEvidenceKind.SubtitleCue); directHits += best.Cues.Count; }
            if (overviewWeight >= totalWeight * 0.5) { kinds.Add(AssistantEvidenceKind.Overview); directHits++; }
            if (titleWeight >= totalWeight * 0.5) kinds.Add(AssistantEvidenceKind.Title);
            var confidence = AssistantEvidenceConfidencePolicy.For(kinds, directHits);

            var evidence = new List<AssistantEvidenceView>();
            if (best is not null) {
                evidence.AddRange(best.Cues.Take(MaxCuesPerCandidate).Select(cue => new AssistantEvidenceView(
                    string.Empty, AssistantEvidenceKind.SubtitleCue.ToCode(), entityId, cue.Text, cue.StartSeconds, cue.EndSeconds,
                    cue.Language, cue.TrackLabel, null)));
            }
            foreach (var text in texts.Where(text => text.Kind == AssistantEvidenceKind.Overview).Select(text => text.Text).Distinct()) {
                foreach (var sentence in MatchingSentences(text, overviewTerms).Take(2)) {
                    evidence.Add(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.Overview.ToCode(), entityId, sentence,
                        null, null, null, null, null));
                }
            }
            if (titleTerms.Length > 0) {
                evidence.Add(new AssistantEvidenceView(string.Empty, AssistantEvidenceKind.Title.ToCode(), entityId, info.Title,
                    null, null, null, null, null));
            }

            var moment = best?.Cues.Min(cue => cue.StartSeconds) is { } start ? Math.Max(0, start - 5) : (double?)null;
            scored.Add((new MomentCandidate(entityId, info.KindCode, info.Title, info.SeriesId, info.SeriesTitle,
                info.SeasonNumber, info.EpisodeNumber, info.Owned, confidence.ToCode(), Math.Round(score, 3), moment, evidence), score));
        }

        if (scored.Count == 0) return new MomentSearchResult(terms, [], hits.IndexedSubtitleTracks);
        var top = scored.Max(item => item.Score);
        var candidates = scored
            .Where(item => item.Score >= top * 0.25)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Candidate.SeriesTitle, StringComparer.Ordinal)
            .ThenBy(item => item.Candidate.SeasonNumber)
            .ThenBy(item => item.Candidate.EpisodeNumber)
            .ThenBy(item => item.Candidate.EntityId)
            .Take(limit)
            .Select(item => item.Candidate)
            .ToArray();
        return new MomentSearchResult(terms, candidates, hits.IndexedSubtitleTracks);
    }

    /// <summary>
    /// Weighs each term by how few candidate Entities contain it, so a character named in every
    /// episode adds little and a rare word such as "sick" decides the ranking.
    /// </summary>
    private static Dictionary<string, double> TermWeights(
        IReadOnlyList<string> terms,
        IReadOnlyList<MomentCueHit> cues,
        IReadOnlyList<MomentTextHit> texts,
        int entityCount) {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var term in terms) {
            var frequency = cues.Where(cue => cue.Term == term).Select(cue => cue.EntityId)
                .Concat(texts.Where(text => text.Term == term).Select(text => text.EntityId))
                .Distinct().Count();
            weights[term] = frequency == 0 ? 0 : Math.Log(1 + (double)entityCount / frequency);
        }
        return weights;
    }

    private sealed record CueWindow(IReadOnlyList<MomentCueHit> Cues, double Weight, double Score);

    /// <summary>Groups an Entity's cues into short stretches and scores each by the distinct terms it covers.</summary>
    private static List<CueWindow> Windows(IReadOnlyList<MomentCueHit> cues, IReadOnlyDictionary<string, double> weights) {
        var ordered = cues.OrderBy(cue => cue.StartSeconds).ToArray();
        var windows = new List<CueWindow>();
        var used = new HashSet<int>();
        // Seed windows from the rarest-term cues first so the best stretch is found before its cues are claimed.
        var seeds = Enumerable.Range(0, ordered.Length).OrderByDescending(index => weights.GetValueOrDefault(ordered[index].Term));
        foreach (var seed in seeds) {
            if (used.Contains(seed)) continue;
            var center = ordered[seed].StartSeconds;
            var members = Enumerable.Range(0, ordered.Length)
                .Where(index => !used.Contains(index) && Math.Abs(ordered[index].StartSeconds - center) <= Window.TotalSeconds)
                .ToArray();
            foreach (var index in members) used.Add(index);
            var windowCues = members.Select(index => ordered[index]).ToArray();
            var distinctTerms = windowCues.Select(cue => cue.Term).Distinct().ToArray();
            var weight = distinctTerms.Sum(term => weights.GetValueOrDefault(term));
            var repetition = 1 + 0.15 * Math.Min(3, windowCues.Length - distinctTerms.Length);
            var opening = windowCues.All(cue => cue.StartSeconds < OpeningPenaltySeconds) ? 0.6 : 1.0;
            var unique = windowCues
                .GroupBy(cue => (cue.SubtitleId, cue.StartSeconds))
                .Select(group => group.First())
                .OrderBy(cue => cue.StartSeconds)
                .ToArray();
            windows.Add(new CueWindow(unique, weight, weight * repetition * opening));
        }
        return windows.OrderByDescending(window => window.Score).ToList();
    }

    /// <summary>Picks overview sentences that contain a matched term, comparing word stems so "sick" finds "sickness".</summary>
    private static IEnumerable<string> MatchingSentences(string text, IReadOnlyCollection<string> terms) {
        var stems = terms.Select(term => term.Length <= 5 ? term : term[..Math.Max(4, term.Length - 3)]).ToArray();
        var sentences = text.Split(['.', '!', '?', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var sentence in sentences) {
            var lowered = sentence.ToLowerInvariant();
            if (stems.Any(stem => lowered.Contains(stem, StringComparison.Ordinal))) {
                yield return sentence.Length > 280 ? sentence[..277] + "…" : sentence;
            }
        }
    }

    /// <summary>Normalizes cue text for detecting lines repeated across many Entities.</summary>
    public static string NormalizeCue(string text) =>
        new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
