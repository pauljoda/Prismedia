using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Acquisition;

/// <summary>The release milestone and optional grace period that gate automatic searches for a profile.</summary>
public sealed record AcquisitionReleaseTimingPolicy(EntityDateType? SearchAfterDateType, int SearchDelayDays) {
    /// <summary>A profile with no automatic release gate.</summary>
    public static AcquisitionReleaseTimingPolicy Immediate { get; } = new(null, 0);
}

/// <summary>The current search eligibility of one acquisition under its resolved profile.</summary>
public sealed record AcquisitionReleaseTimingDecision(
    bool CanSearch,
    EntityDateType? DateType = null,
    EntityDate? Date = null,
    DateOnly? SearchNotBefore = null,
    string? Message = null,
    EntityDateType? ResolvedDateType = null,
    bool PreferChildAcquisitions = false) {
    /// <summary>An acquisition that is not release-gated.</summary>
    public static AcquisitionReleaseTimingDecision Ready { get; } = new(true);
}

/// <summary>Completeness and latest release milestone for one structural unit's direct children.</summary>
public sealed record EntityReleaseDateCoverage(
    int TotalChildren,
    int DatedChildren,
    EntityDate? LatestDate);

/// <summary>Reads one canonical release date from an Entity without exposing persistence to the use case.</summary>
public interface IEntityReleaseDateStore {
    Task<EntityDate?> GetAsync(Guid entityId, EntityDateType type, CancellationToken cancellationToken);

    /// <summary>Reads direct-child date coverage used to decide between whole-unit and per-child acquisition.</summary>
    Task<EntityReleaseDateCoverage> GetDirectChildCoverageAsync(
        Guid parentEntityId,
        EntityKind childKind,
        EntityDateType type,
        CancellationToken cancellationToken) =>
        Task.FromResult(new EntityReleaseDateCoverage(0, 0, LatestDate: null));
}

/// <summary>Evaluates whether automatic searching may begin for one requested Entity.</summary>
public interface IAcquisitionReleaseTimingService {
    Task<AcquisitionReleaseTimingDecision> EvaluateAsync(
        Guid? entityId,
        Guid? profileId,
        EntityKind kind,
        CancellationToken cancellationToken);
}

/// <summary>
/// Re-evaluates release-gated acquisitions after typed Entity dates change. Metadata apply paths call
/// this after releasing their Entity mutation lease so a provider or user-supplied milestone can resume
/// waiting work without a second request.
/// </summary>
public interface IAcquisitionReleaseDateChangeHandler {
    Task HandleAsync(Guid entityId, CancellationToken cancellationToken);
}

/// <summary>Refreshes waiting release gates when new date metadata satisfies them.</summary>
public sealed class AcquisitionReleaseDateChangeHandler(
    IAcquisitionStore acquisitions,
    IAcquisitionReleaseTimingService releaseTiming,
    IMonitorStore monitors,
    IAcquisitionRequestService? requests = null) : IAcquisitionReleaseDateChangeHandler {
    public async Task HandleAsync(Guid entityId, CancellationToken cancellationToken) {
        var details = await acquisitions.ListForEntityAsync(entityId, cancellationToken);
        foreach (var detail in details.Where(detail => detail.Summary.Status is
                     AcquisitionStatus.WaitingForRelease or AcquisitionStatus.ManualSearchRequired)) {
            var import = await acquisitions.GetImportContextAsync(detail.Summary.Id, cancellationToken);
            if (import is null) {
                continue;
            }

            var timing = await releaseTiming.EvaluateAsync(
                entityId,
                import.ProfileId,
                import.Kind,
                cancellationToken);
            await acquisitions.SetReleaseDateMetadataUnavailableAsync(
                detail.Summary.Id,
                unavailable: false,
                timing.Message,
                cancellationToken);

            if (timing.CanSearch) {
                await monitors.MarkSearchDueByAcquisitionAsync(detail.Summary.Id, cancellationToken);
                if (requests is not null) {
                    await requests.ResumeReleasedAsync(detail.Summary.Id, cancellationToken);
                }
            }
        }
    }
}

/// <summary>
/// Applies a profile's selected release milestone to the typed dates supplied by metadata providers.
/// Manual release searches intentionally bypass this service; it gates automatic request and monitor work.
/// </summary>
public sealed class AcquisitionReleaseTimingService(
    IBookAcquisitionProfileStore profiles,
    IEntityReleaseDateStore dates,
    TimeProvider timeProvider) : IAcquisitionReleaseTimingService {
    public async Task<AcquisitionReleaseTimingDecision> EvaluateAsync(
        Guid? entityId,
        Guid? profileId,
        EntityKind kind,
        CancellationToken cancellationToken) {
        var policy = await profiles.GetReleaseTimingAsync(profileId, kind, cancellationToken);
        if (kind == EntityKind.VideoSeason && entityId is { } seasonId) {
            var structuralDecision = await EvaluateVideoSeasonAsync(seasonId, cancellationToken);
            if (!structuralDecision.CanSearch) {
                return structuralDecision;
            }
        }

        var defaultType = DefaultAutomaticDateType(kind);
        var isImplicitEpisodeGate = policy.SearchAfterDateType is null && defaultType is not null;
        if ((policy.SearchAfterDateType ?? defaultType) is not { } type || entityId is not { } id) {
            return AcquisitionReleaseTimingDecision.Ready;
        }

        EntityDate? date = null;
        EntityDateType? resolvedType = null;
        foreach (var candidateType in ResolutionOrder(type)) {
            var candidate = await dates.GetAsync(id, candidateType, cancellationToken);
            if (candidate?.SortableValue is null) {
                continue;
            }

            date = candidate;
            resolvedType = candidateType;
            break;
        }
        if (date?.SortableValue is not { } sortable) {
            // A provider omission says nothing about availability. Enrichment may still supply a
            // future date, which automatic jobs check again before contacting indexers.
            return AcquisitionReleaseTimingDecision.Ready;
        }

        var searchNotBefore = SearchStart(sortable, date.Precision, isImplicitEpisodeGate ? 0 : policy.SearchDelayDays);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return new AcquisitionReleaseTimingDecision(
            today >= searchNotBefore,
            type,
            date,
            searchNotBefore,
            Message: today >= searchNotBefore
                ? null
                : resolvedType == type
                    ? $"Waiting until {searchNotBefore:yyyy-MM-dd}, after the {DisplayName(type)} date."
                    : $"Waiting until {searchNotBefore:yyyy-MM-dd}, using the {DisplayName(resolvedType!.Value)} date for the {DisplayName(type)} preference.",
            ResolvedDateType: resolvedType);
    }

    /// <summary>Search individual episodes while a season or any known episode is still in the future.
    /// Partial coverage alone cannot establish that a season is unfinished.</summary>
    private async Task<AcquisitionReleaseTimingDecision> EvaluateVideoSeasonAsync(
        Guid seasonId,
        CancellationToken cancellationToken) {
        var coverage = await dates.GetDirectChildCoverageAsync(
            seasonId, EntityKind.VideoEpisode, EntityDateType.Air, cancellationToken);
        var season = await dates.GetAsync(seasonId, EntityDateType.Air, cancellationToken);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var episodeDate = coverage.LatestDate?.SortableValue;
        var seasonDate = season?.SortableValue;
        if (episodeDate > today && (seasonDate is null || episodeDate >= seasonDate)) {
            return new(false, EntityDateType.Air, coverage.LatestDate, episodeDate,
                Message: $"Waiting until {episodeDate:yyyy-MM-dd}, when the latest scheduled episode airs.",
                ResolvedDateType: EntityDateType.Air, PreferChildAcquisitions: true);
        }
        if (seasonDate > today) {
            return new(false, EntityDateType.Air, season, seasonDate,
                Message: $"Waiting until {seasonDate:yyyy-MM-dd}, when the season is scheduled to air.",
                ResolvedDateType: EntityDateType.Air, PreferChildAcquisitions: true);
        }
        return AcquisitionReleaseTimingDecision.Ready;
    }

    /// <summary>
    /// Safety milestone applied even when a profile otherwise searches immediately. Episodes with a
    /// known future air date must not spend indexer or worker resources before they can exist.
    /// </summary>
    public static EntityDateType? DefaultAutomaticDateType(EntityKind kind) =>
        kind == EntityKind.VideoEpisode ? EntityDateType.Air : null;

    /// <summary>
    /// Ordered milestones that can satisfy a configured gate. Subscription streaming and digital/VOD
    /// describe the same downloadable availability tier across providers, so either may supply the date;
    /// an exact provider milestone wins. A general release is the last fallback when the provider omits a specific date.
    /// </summary>
    public static IReadOnlyList<EntityDateType> ResolutionOrder(EntityDateType configuredType) => configuredType switch {
        EntityDateType.StreamingRelease => [EntityDateType.StreamingRelease, EntityDateType.DigitalRelease, EntityDateType.Release],
        EntityDateType.DigitalRelease => [EntityDateType.DigitalRelease, EntityDateType.StreamingRelease, EntityDateType.Release],
        EntityDateType.Release => [EntityDateType.Release],
        _ => [configuredType, EntityDateType.Release]
    };

    /// <summary>Whether a release milestone is meaningful for a profile kind.</summary>
    public static bool Supports(EntityKind kind, EntityDateType type) =>
        EntityKindRegistry.Describe(AcquisitionProfileKinds.For(kind))
            .AcquisitionProfile?
            .SupportedReleaseDateTypes
            .Contains(type) == true;

    /// <summary>Search as soon as the known period starts. An explicit grace period counts from
    /// the end of that period to honor the requested minimum delay after release.</summary>
    public static DateOnly SearchStart(DateOnly value, string? precision, int delayDays) =>
        delayDays > 0 ? EndOfPrecision(value, precision).AddDays(delayDays) : value;

    /// <summary>Last date represented by an imprecise year or month.</summary>
    public static DateOnly EndOfPrecision(DateOnly value, string? precision) {
        if (precision == DatePrecision.Year.ToCode()) {
            return new DateOnly(value.Year, 12, 31);
        }

        if (precision == DatePrecision.Month.ToCode()) {
            return new DateOnly(value.Year, value.Month, DateTime.DaysInMonth(value.Year, value.Month));
        }

        return value;
    }

    /// <summary>User-facing name used in lifecycle status messages.</summary>
    public static string DisplayName(EntityDateType type) => type switch {
        EntityDateType.Announcement => "announcement",
        EntityDateType.Premiere => "premiere",
        EntityDateType.TheatricalRelease => "theatrical release",
        EntityDateType.StreamingRelease => "streaming release",
        EntityDateType.DigitalRelease => "digital release",
        EntityDateType.PhysicalRelease => "physical release",
        EntityDateType.Air => "air",
        EntityDateType.FirstAir => "first air",
        EntityDateType.LastAir => "last air",
        EntityDateType.Publication => "publication",
        EntityDateType.Release => "release",
        EntityDateType.Birth => "birth",
        EntityDateType.Death => "death",
        EntityDateType.CareerStart => "career start",
        EntityDateType.CareerEnd => "career end",
        _ => type.ToCode()
    };
}
