using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

#region Types

/// <summary>What a review is narrowed to.</summary>
public sealed record ActivityReviewFilter(EntityKind? Kind, ConsumptionEventKind? EventKind, bool HideNsfw);

/// <summary>One recorded open, finish or skip.</summary>
public sealed record ActivityReviewEvent(Guid EntityId, ConsumptionEventKind Kind, DateTimeOffset At);

/// <summary>Active time on one entity on one local day.</summary>
public sealed record ActivityReviewTime(Guid EntityId, ConsumptionActivityKind Kind, DateOnly Day, double Seconds);

/// <summary>An entity with activity, or one of its ancestors.</summary>
public sealed record ActivityReviewEntity(Guid Id, EntityKind Kind, string Title, Guid? ParentId);

/// <summary>Everything the viewer did in one period, with every entity involved and its ancestors.</summary>
public sealed record ActivityReviewHistory(
    IReadOnlyList<ActivityReviewEvent> Events,
    IReadOnlyList<ActivityReviewTime> Times,
    IReadOnlyDictionary<Guid, ActivityReviewEntity> Entities);

/// <summary>A person or tag attached to an entity.</summary>
public sealed record ActivityReviewLink(Guid EntityId, Guid TargetId);

/// <summary>Everyone, or every tag, attached to a set of entities.</summary>
public sealed record ActivityReviewLinks(
    IReadOnlyList<ActivityReviewLink> Links,
    IReadOnlyDictionary<Guid, ActivityReviewEntity> Targets);

/// <summary>When recording began. Active time and events were not always recorded together.</summary>
public sealed record ActivityReviewBeginning(DateOnly? FirstEventDay, DateOnly? FirstTimeDay) {
    #region Variables

    /// <summary>First day with anything recorded at all.</summary>
    public DateOnly? FirstDay => new[] { FirstEventDay, FirstTimeDay }.Min();

    #endregion

    #region Mutators

    /// <summary>First day a measure can speak for.</summary>
    public DateOnly? FirstDayOf(ActivityReviewMeasure measure) => measure.EventKind() is null ? FirstTimeDay : FirstEventDay;

    #endregion
}

#endregion

/// <summary>
/// Reads the signed-in viewer's own activity for a review. Every read leaves out what their library access
/// and the hidden-content setting leave out.
/// </summary>
public interface IActivityReviewStore {
    #region Abstract Methods

    /// <summary>Everything recorded in a period.</summary>
    Task<ActivityReviewHistory> LoadHistoryAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken);

    /// <summary>The amount recorded in a period, without its detail.</summary>
    Task<double> LoadAmountAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, ActivityReviewMeasure measure, CancellationToken cancellationToken);

    /// <summary>Whether anything was recorded in a period.</summary>
    Task<bool> HasActivityAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken);

    /// <summary>First local days with anything recorded.</summary>
    Task<ActivityReviewBeginning> LoadBeginningAsync(ViewerCalendar calendar, CancellationToken cancellationToken);

    /// <summary>Every entity with activity before a period, together with its ancestors.</summary>
    Task<IReadOnlySet<Guid>> LoadKnownBeforeAsync(ActivityReviewPeriod period, CancellationToken cancellationToken);

    /// <summary>People seen on screen in the given entities.</summary>
    Task<ActivityReviewLinks> LoadCastAsync(IReadOnlyCollection<Guid> entityIds, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Tags on the given entities.</summary>
    Task<ActivityReviewLinks> LoadTagsAsync(IReadOnlyCollection<Guid> entityIds, bool hideNsfw, CancellationToken cancellationToken);

    /// <summary>Cover asset paths of the given entities that have one.</summary>
    Task<IReadOnlyDictionary<Guid, string>> LoadCoversAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    #endregion
}
