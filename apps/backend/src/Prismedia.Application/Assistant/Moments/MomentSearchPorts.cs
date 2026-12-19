using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Moments;

/// <summary>Bounded inputs for one moment search. Visibility is applied by the reader for the current user.</summary>
/// <param name="Terms">Normalized terms; a term may be a phrase.</param>
/// <param name="ScopeEntityId">Restricts results to this series, season or Entity and its descendants.</param>
/// <param name="HideNsfw">Excludes adult content even when the account allows it.</param>
/// <param name="HitLimitPerTerm">Most raw matches read per term, to bound work on large libraries.</param>
public sealed record MomentSearchQuery(IReadOnlyList<string> Terms, Guid? ScopeEntityId, bool HideNsfw, int HitLimitPerTerm = 1500);

/// <summary>One timed subtitle cue matching one search term.</summary>
public sealed record MomentCueHit(
    Guid EntityId,
    Guid SubtitleId,
    string Term,
    double StartSeconds,
    double EndSeconds,
    string Text,
    string Language,
    string? TrackLabel);

/// <summary>An overview or title matching one search term.</summary>
public sealed record MomentTextHit(Guid EntityId, AssistantEvidenceKind Kind, string Term, string Text);

/// <summary>Display and ownership facts for a candidate Entity.</summary>
public sealed record MomentEntityInfo(
    Guid EntityId,
    string KindCode,
    string Title,
    Guid? SeriesId,
    string? SeriesTitle,
    int? SeasonNumber,
    int? EpisodeNumber,
    bool Owned);

/// <summary>Raw, visibility-filtered matches for the ranking service.</summary>
/// <param name="Cues">Matching cues.</param>
/// <param name="Texts">Matching overviews and titles.</param>
/// <param name="Entities">Facts for every Entity referenced by a hit.</param>
/// <param name="IndexedSubtitleTracks">Searchable subtitle tracks within the scope.</param>
/// <param name="RepeatedCueTexts">Normalized cue texts that recur across many Entities, such as theme-song lyrics.</param>
public sealed record MomentSearchHits(
    IReadOnlyList<MomentCueHit> Cues,
    IReadOnlyList<MomentTextHit> Texts,
    IReadOnlyDictionary<Guid, MomentEntityInfo> Entities,
    int IndexedSubtitleTracks,
    IReadOnlySet<string> RepeatedCueTexts);

/// <summary>Reads raw full-text matches for moment search, already filtered to what the caller may see.</summary>
public interface IMomentSearchReader {
    /// <summary>Returns matches for each term separately so the ranker can weigh rare terms higher.</summary>
    Task<MomentSearchHits> SearchAsync(MomentSearchQuery query, CancellationToken cancellationToken);
}
