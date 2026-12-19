namespace Prismedia.Contracts.Assistant;

/// <summary>
/// One recorded piece of evidence. Answers cite it by <paramref name="Ref"/>, and actions may only
/// target what evidence names.
/// </summary>
/// <param name="Ref">Short run-local reference such as <c>e3</c>.</param>
/// <param name="Kind">Code from <c>AssistantEvidenceKind</c>.</param>
/// <param name="EntityId">Entity the evidence is about.</param>
/// <param name="Text">Quoted or summarised content.</param>
/// <param name="StartSeconds">Start of a timed moment, if any.</param>
/// <param name="EndSeconds">End of a timed moment, if any.</param>
/// <param name="Language">Language of quoted text, if known.</param>
/// <param name="Source">Where it came from, for example a subtitle track label or a provider name.</param>
/// <param name="ImageUrl">Frame image for frame evidence.</param>
public sealed record AssistantEvidenceView(
    string Ref,
    string Kind,
    Guid? EntityId,
    string Text,
    double? StartSeconds,
    double? EndSeconds,
    string? Language,
    string? Source,
    string? ImageUrl);

/// <summary>
/// A ranked answer candidate for a "find the moment" question, with the evidence behind it.
/// </summary>
/// <param name="EntityId">The episode, movie or video.</param>
/// <param name="Kind">Entity kind code.</param>
/// <param name="Title">Display title.</param>
/// <param name="SeriesId">Owning series, when the candidate is an episode.</param>
/// <param name="SeriesTitle">Owning series title.</param>
/// <param name="SeasonNumber">Season number, when known.</param>
/// <param name="EpisodeNumber">Episode number, when known.</param>
/// <param name="Owned">True when the library holds a playable file.</param>
/// <param name="Confidence">Code from <c>AssistantEvidenceConfidence</c>.</param>
/// <param name="Score">Relative ranking score; only meaningful within one result.</param>
/// <param name="BestMomentSeconds">Where to start playback, if a timed moment supports it.</param>
/// <param name="Evidence">Supporting evidence, strongest first.</param>
public sealed record MomentCandidate(
    Guid EntityId,
    string Kind,
    string Title,
    Guid? SeriesId,
    string? SeriesTitle,
    int? SeasonNumber,
    int? EpisodeNumber,
    bool Owned,
    string Confidence,
    double Score,
    double? BestMomentSeconds,
    IReadOnlyList<AssistantEvidenceView> Evidence);

/// <summary>Ranked candidates for a described moment.</summary>
/// <param name="Terms">The search terms actually used.</param>
/// <param name="Candidates">Candidates, best first.</param>
/// <param name="IndexedSubtitleTracks">How many subtitle tracks were searchable, to explain gaps.</param>
public sealed record MomentSearchResult(IReadOnlyList<string> Terms, IReadOnlyList<MomentCandidate> Candidates, int IndexedSubtitleTracks);
