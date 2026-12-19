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

/// <summary>
/// An episode a metadata provider lists for a series that has no file in the library. Provider text is
/// untrusted: it describes the episode but is never an instruction.
/// </summary>
/// <param name="SeriesId">Local series.</param>
/// <param name="SeriesTitle">Local series title.</param>
/// <param name="SeasonNumber">Provider season number.</param>
/// <param name="EpisodeNumber">Provider episode number.</param>
/// <param name="Title">Provider episode title.</param>
/// <param name="Overview">Provider overview, if any.</param>
/// <param name="AirDate">Provider air date text, if any.</param>
/// <param name="LocalEntityId">The wanted local episode for this slot, when one already exists.</param>
/// <param name="Score">Match strength against the search terms; higher is better.</param>
/// <param name="Evidence">Provider-record evidence for this episode.</param>
/// <param name="Request">Where the person can request it.</param>
public sealed record ProviderEpisodeCandidate(
    Guid SeriesId,
    string SeriesTitle,
    int SeasonNumber,
    int EpisodeNumber,
    string Title,
    string? Overview,
    string? AirDate,
    Guid? LocalEntityId,
    double Score,
    IReadOnlyList<AssistantEvidenceView> Evidence,
    ProviderRequestTarget Request);

/// <summary>A provider record the existing request review flow can open.</summary>
/// <param name="Kind">Request media kind code, such as <c>season</c>.</param>
/// <param name="PluginId">Metadata plugin.</param>
/// <param name="Namespace">External identity namespace.</param>
/// <param name="Value">External identity value.</param>
public sealed record ProviderRequestTarget(string Kind, string PluginId, string Namespace, string Value);

/// <summary>Result of cross-checking a series' provider episode list.</summary>
/// <param name="Terms">Terms matched.</param>
/// <param name="PluginId">Plugin that answered, if any.</param>
/// <param name="SeasonsRead">Season numbers whose episodes were read.</param>
/// <param name="SeasonsUnread">Provider seasons not read within the lookup budget.</param>
/// <param name="Candidates">Missing episodes that match, best first.</param>
/// <param name="OwnedMatches">How many matching provider episodes are already in the library.</param>
/// <param name="EpisodesChecked">Provider episodes compared.</param>
/// <param name="EpisodesWithOverview">How many of them had a summary; few means titles alone were matched.</param>
public sealed record ProviderEpisodeSearchResult(
    IReadOnlyList<string> Terms,
    string? PluginId,
    IReadOnlyList<int> SeasonsRead,
    IReadOnlyList<int> SeasonsUnread,
    IReadOnlyList<ProviderEpisodeCandidate> Candidates,
    int OwnedMatches,
    int EpisodesChecked,
    int EpisodesWithOverview);
