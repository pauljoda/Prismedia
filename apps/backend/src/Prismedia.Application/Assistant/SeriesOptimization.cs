using Prismedia.Application.Acquisition;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Assistant;

/// <summary>One short claim on a long-lived user instruction. Changing the plan invalidates outstanding work.</summary>
public sealed record SeriesReviewClaim(Guid SeriesId, Guid UserId, Guid Revision, Guid Lease, bool HideNsfw,
    SeriesOptimizationRequest Preferences, Guid? Cursor, bool Resting, Guid[] KnownEpisodes);

/// <summary>Measured stream tier and existing work observed for one episode.</summary>
public sealed record EpisodeState(int? Tier, string? Source, bool Busy, bool Restored, bool Paused = false, bool Held = false,
    EpisodeMediaFacts? Media = null, bool PreviouslyUpgraded = false);

/// <summary>Cached probe facts for one uniquely bound source. Track labels are not verified speech.</summary>
public sealed record EpisodeMediaFacts(int? Width, int? Height, string? Codec, double? FrameRate, double? Duration,
    int? VideoBitRate, int AudioTracks, string[] Languages, int? Channels, int VideoTracks, int? TotalBitRate = null);

/// <summary>Result of one bounded pass. A resting pass without a report consumes no history space.</summary>
public sealed record SeriesReviewResult(string Description, SeriesOptimizationReport? Report = null,
    Guid[]? Completed = null, Guid? Cursor = null, bool ContinueSoon = false, Guid? Reviewed = null);

/// <summary>Storage boundary for the scheduler and per-series dashboard.</summary>
public interface ISeriesOptimizationStore {
    /// <summary>Loads the dashboard or a single visible plan with recent history.</summary>
    Task<IReadOnlyList<SeriesOptimizationView>> ListAsync(Guid? id, bool hideNsfw, CancellationToken token);
    /// <summary>Replaces a plan and invalidates its earlier claims.</summary>
    Task<bool> ConfigureAsync(Guid id, SeriesOptimizationRequest preferences, CancellationToken token);
    /// <summary>Wake an enabled plan without releasing an active claim or changing its approval.</summary>
    Task<bool> CheckNowAsync(Guid id, bool hideNsfw, CancellationToken token);
    /// <summary>Claims a due plan or returns null if another worker won.</summary>
    Task<SeriesReviewClaim?> ClaimAsync(CancellationToken token);
    /// <summary>Checks lease, approval revision and account privileges before external work.</summary>
    Task<bool> CurrentAsync(SeriesReviewClaim claim, CancellationToken token);
    /// <summary>Persists one result if the lease still belongs to this pass.</summary>
    Task FinishAsync(SeriesReviewClaim claim, SeriesReviewResult result, CancellationToken token);
    /// <summary>Checks measured sources, outstanding transfers and previous restores.</summary>
    Task<IReadOnlyDictionary<Guid, EpisodeState>> InspectAsync(Guid seriesId, Guid[] ids, CancellationToken token);
}

/// <summary>Creates an automatic upgrade child with its recovery obligation in the same database transaction.</summary>
public interface IEpisodeUpgradeQueue {
    /// <summary>Returns the acquisition child id, or null if eligibility changed.</summary>
    Task<Guid?> PrepareAsync(SeriesReviewClaim claim, EpisodeOptimizationFinding episode, ReviewedReleaseCandidate candidate, CancellationToken token,
        bool requireDialogueImprovement = false);
}

/// <summary>Application policy for the setup approval and progress display.</summary>
public sealed class SeriesOptimizationService(ISeriesOptimizationStore store, IAssistantSeriesReader reader, IAssistantAvailability access) {
    /// <summary>Returns only visible plans. A single series also has a setup view before enrollment.</summary>
    public Task<IReadOnlyList<SeriesOptimizationView>> ListAsync(Guid? id, bool hideNsfw, CancellationToken token) =>
        store.ListAsync(id, hideNsfw, token);

    /// <summary>Operation name shared by the action catalog and the approval card.</summary>
    public const string ConfigureOperation = "ConfigureSeriesOptimization";

    /// <summary>Validates all recurring permissions before accepting the plan.</summary>
    public async Task<bool> ConfigureAsync(Guid id, SeriesOptimizationRequest plan, CancellationToken token) {
        if (plan.Enabled && !(await access.ReadAsync(token)).UpgradeReady) return false;
        if (plan.IncludeLowBitrate && plan.TargetHeight is null
            || plan.Automatic && plan.TargetHeight != null
            || plan.Enabled && !plan.RequestMissing && plan.TargetHeight is null && !plan.Automatic
            || plan.TargetHeight is not (null or 720 or 1080 or 2160)
            || plan.Tips?.Length > 2000 || plan.RequireReleaseText?.Length > 80 || plan.ExcludeReleaseText?.Length > 80
            || await reader.ReadAsync(id, !plan.ShowNsfw, true, token) is null) return false;
        return await store.ConfigureAsync(id, plan, token);
    }
}

/// <summary>Reads the live server switch and metadata permission without contacting a model.</summary>
public interface IAssistantAvailability {
    /// <summary>Checks the global AI permission.</summary>
    Task<bool> EnabledAsync(CancellationToken token);
    /// <summary>Reads capabilities for the signed-in account.</summary>
    Task<AssistantAvailability> ReadAsync(CancellationToken token);
}
