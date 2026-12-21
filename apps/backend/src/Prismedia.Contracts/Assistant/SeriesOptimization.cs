namespace Prismedia.Contracts.Assistant;

/// <summary>Explicit opt-in for a daily review. Searching configured indexers is a separate choice.</summary>
public sealed record SeriesOptimizationRequest(bool Enabled, bool RequestMissing, int? TargetHeight,
    string? RequireReleaseText, string? ExcludeReleaseText, string? Tips, bool ShowNsfw = false, bool IncludeLowBitrate = false, bool Automatic = false);

/// <summary>Local evidence for the proposed plan. No searches, provider calls or changes are made.</summary>
public sealed record SeriesAssessment(int Total, int Attached, int EligibleGaps, bool WaitingForTransfers,
    string Recommendation, IReadOnlyList<EpisodeAssessment> Episodes);

/// <summary>One visible episode, including exclusions and observations outside the requested goal.</summary>
public sealed record EpisodeAssessment(EpisodeOptimizationFinding Episode, int? Tier, bool Outstanding, bool NeedsReview,
    bool CanIncludeLowBitrate, string? Measurements);

/// <summary>One episode-specific change, with a restore deadline only after installation.</summary>
public sealed record EpisodeUpgradeView(Guid Id, Guid EpisodeId, string Title, string Release, DateTimeOffset CreatedAt,
    DateTimeOffset? InstalledAt, DateTimeOffset? RestoredAt, DateTimeOffset? RestoreUntil, string? Status, string? PreviousQuality,
    EpisodeMediaReview? Review = null, bool CanCompare = false);

/// <summary>Bound to the exact original and incoming file hashes in the private recovery receipt.</summary>
public sealed record EpisodeMediaReview(bool Passed, string Summary, IReadOnlyList<EpisodeMediaCheck> Checks);

/// <summary>Local measurement or reason for holding an upgrade. No paths, media or transcripts leave the worker.</summary>
public sealed record EpisodeMediaCheck(string Label, string Detail, bool? Passed, double? Seconds = null);

/// <summary>A lead for a human review. No links or file paths leave the worker.</summary>
public sealed record EpisodeReleaseLead(string Title, string Indexer, long Bytes, int? Seeders);

/// <summary>Local evidence, including reasons to withhold an upgrade search.</summary>
public sealed record EpisodeOptimizationFinding(Guid EpisodeId, string Title, int? Season, int? Episode,
    bool Missing, bool CanRequest, bool CanSearch, string? Source, IReadOnlyList<string> Reasons);

/// <summary>What the worker could establish on a single pass. Suggestions never authorize a file change.</summary>
public sealed record SeriesOptimizationReport(int Total, int Attached, IReadOnlyList<EpisodeOptimizationFinding> Findings,
    Guid? SearchedEpisodeId, IReadOnlyList<EpisodeReleaseLead> Leads, string? SearchNote, string? Model, string? Summary);

/// <summary>One persisted event or completed background review.</summary>
public sealed record SeriesOptimizationEvent(Guid Id, DateTimeOffset At, string Description, SeriesOptimizationReport? Report);

/// <summary>Current schedule and the recent events for a visible series.</summary>
public sealed record SeriesOptimizationView(Guid SeriesId, string Title, SeriesOptimizationRequest? Preferences,
    bool Running, bool CaughtUp, DateTimeOffset? NextCheck, IReadOnlyList<SeriesOptimizationEvent> History,
    IReadOnlyList<EpisodeUpgradeView> Changes);

/// <summary>Navigation capabilities without exposing provider identities or credentials.</summary>
public sealed record AssistantAvailability(bool Enabled, bool UpgradeReady, bool HasChatModel = false);

/// <summary>On-demand comparisons decoded locally from both verified files. Payloads are base64 JPEGs or PCM WAVs.</summary>
public sealed record EpisodeEvidence(IReadOnlyList<EpisodeSample> Frames, IReadOnlyList<EpisodeSample> Audio);

/// <summary>The same measured moment in the original and the proposed replacement.</summary>
public sealed record EpisodeSample(double Seconds, string Detail, string Original, string Candidate);
