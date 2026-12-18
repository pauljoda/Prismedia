using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Acquisition;

/// <summary>
/// One semantic release milestone for a monitored title or request. Calendar consumers can distinguish
/// informational dates from the profile-selected search gate and show when automatic searching unlocks.
/// MonitorId is absent for requests without active monitoring. HasSourceMedia reflects actual library
/// source files on the entity or a structural descendant, independent of release or acquisition dates.
/// </summary>
public sealed record ReleaseCalendarEvent(
    Guid EntityId,
    Guid? MonitorId,
    Guid? AcquisitionId,
    EntityKind Kind,
    string Title,
    Guid? ParentEntityId,
    EntityKind? ParentKind,
    string? ParentTitle,
    string? GrandparentTitle,
    EntityDateType DateType,
    string Value,
    DateOnly Date,
    DatePrecision Precision,
    AcquisitionStatus? AcquisitionStatus,
    bool IsSearchGate,
    DateOnly? SearchNotBefore,
    bool? IsSearchEligible,
    string? PosterUrl = null,
    bool HasSourceMedia = false);
