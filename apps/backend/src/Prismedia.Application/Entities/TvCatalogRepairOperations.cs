namespace Prismedia.Application.Entities;

/// <summary>
/// Preview and confirm one reviewed TV catalog change. Each operation returns a blocker when
/// the current catalog or file bytes no longer support the operator's proposed change.
/// </summary>
public abstract class TvCatalogRepairOperations {
    /// <summary>Identifies the series, retained season, and optional fileless duplicate to reconcile.</summary>
    public sealed record Request(Guid SeriesId, Guid SeasonId, Guid? DuplicateSeasonId = null,
        SourceMove? MoveSource = null, bool KeepReviewWithSeason = false);

    /// <summary>Reassigns one explicitly reviewed source, backed by the checksum of its fully verified bytes.</summary>
    public sealed record SourceMove(Guid FileId, Guid FromEpisodeId, Guid ToEpisodeId, string Sha256);

    /// <summary>Moves a paused review to the surviving season with its existing acquisition and monitor IDs.</summary>
    public sealed record ReviewMove(Guid AcquisitionId, Guid MonitorId, Guid FromSeasonId, Guid ToSeasonId);

    /// <summary>Catalog state required to review a repair and record its original placement.</summary>
    public sealed record State(Guid Id, string Kind, string Title, int? Order, Guid? ParentId, bool Wanted,
        bool Archived, DateTimeOffset UpdatedAt);

    /// <summary>A proposed change to one catalog row.</summary>
    public sealed record Change(State Before, Guid? ParentId, bool Wanted, bool Archived);

    /// <summary>Changes, or an explanation of the condition that prevented a safe repair.</summary>
    public sealed record Result(string? Confirmation, IReadOnlyList<Change> Changes, string? Blocker = null,
        SourceMove? Source = null, ReviewMove? Review = null);

    /// <summary>Previews the catalog changes, or applies an unchanged preview under the Entity lifecycle lease.</summary>
    public abstract Task<Result> RunAsync(Request request, string? confirmation, CancellationToken token);

    /// <summary>Identifies one repaired episode file whose rename left a redundant technical probe.</summary>
    public sealed record ProbeRequest(Guid SeriesId, Guid FileId, string Sha256);

    /// <summary>Records which probe IDs can be consolidated without losing technical data.</summary>
    public sealed record ProbeResult(string? Confirmation, Guid? Retain, Guid? Redundant, string? Blocker = null);

    /// <summary>Consolidates two equivalent probes after verifying the file and its current catalog owner.</summary>
    public abstract Task<ProbeResult> ReconcileProbeAsync(ProbeRequest request, string? confirmation, CancellationToken token);

    /// <summary>Matches verified bytes to an exact episode, with explicit owners for any existing file.</summary>
    public sealed record ReviewedPlacement(Guid EpisodeId, int Number, string Title, string SourcePath, string Sha256,
        string TargetName, Guid? ExistingFileId, Guid? ArchiveOwnerId);

    /// <summary>Identifies a legacy source owner to archive without moving or deleting its file.</summary>
    public sealed record LegacyOwner(Guid EntityId, Guid FileId, string Path);

    /// <summary>Describes a completely reviewed season and its legacy files.</summary>
    public sealed record PlacementRequest(Guid SeriesId, Guid SeasonId, Guid AcquisitionId,
        IReadOnlyList<ReviewedPlacement> Episodes, IReadOnlyList<LegacyOwner> Archive);

    /// <summary>Reports an exact preview or why placement was refused.</summary>
    public sealed record PlacementResult(string? Confirmation, int Episodes, int LegacyOwners, string? Blocker = null);

    /// <summary>Places an explicitly mapped season while keeping every original path and acquisition record.</summary>
    public abstract Task<PlacementResult> PlaceReviewedSeasonAsync(PlacementRequest request, string? confirmation,
        CancellationToken token);

    /// <summary>Records the attached file and reviewed whole-file checksum for one covered episode.</summary>
    public sealed record ReviewedEpisode(Guid EntityId, string Sha256);

    /// <summary>An operator-reviewed alternate container covered by one of the attached episodes.</summary>
    public sealed record RetainedVideo(string RelativePath, string Sha256, Guid AttachedEpisodeId);

    /// <summary>Closes only the specified hold after the current catalog and exact reviewed bytes agree.</summary>
    public sealed record ReviewRequest(Guid SeriesId, Guid AcquisitionId, IReadOnlyList<ReviewedEpisode> Episodes,
        IReadOnlyList<RetainedVideo> Retained);

    /// <summary>Reports the exact review token or the reason the hold could not safely be closed.</summary>
    public sealed record ReviewResult(string? Confirmation, int Attached, int Retained, string? Blocker = null);

    /// <summary>Reconciles a hold without removing, resuming, or handing off its transfer.</summary>
    public abstract Task<ReviewResult> ResolveReviewAsync(ReviewRequest request, string? confirmation, CancellationToken token);
}

/// <summary>Another operation holds a required catalog or queue lock. Retry with a fresh preview.</summary>
public sealed class TvCatalogBusyException(Exception innerException)
    : Exception("The queue or catalog is busy.", innerException);
