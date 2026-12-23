using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers.Capabilities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Consumption;

/// <summary>
/// Reads one viewer's recorded activity for a review. Rows are loaded lean, without names, and each entity and
/// ancestor is then read once, so a year of songs costs a few indexed queries.
/// </summary>
public sealed class EfActivityReviewStore(
    PrismediaDbContext db,
    ICurrentUserContext currentUser,
    EfEntityLibraryVisibilityFilter? libraryVisibility = null) : IActivityReviewStore {
    #region Static Variables

    private static readonly string CreditsCode = RelationshipKind.Credits.ToCode();
    private static readonly string CastCode = RelationshipKind.Cast.ToCode();
    private static readonly string TagsCode = RelationshipKind.Tags.ToCode();

    #endregion

    #region Variables

    private readonly ConsumptionEntityReader _entities = new(db, libraryVisibility ?? new EfEntityLibraryVisibilityFilter(db, currentUser));

    private IQueryable<EntityConsumptionEventRow> OwnEvents => db.EntityConsumptionEvents.AsNoTracking().Where(row => row.UserId == currentUser.UserId);

    private IQueryable<EntityConsumptionDayRow> OwnDays =>
        db.EntityConsumptionDays.AsNoTracking().Where(row => row.UserId == currentUser.UserId && row.DurationSeconds > 0);

    #endregion

    #region Actions - Activity

    /// <inheritdoc />
    public async Task<ActivityReviewHistory> LoadHistoryAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken) {
        var visible = await _entities.VisibleAsync(filter.HideNsfw, cancellationToken);
        var events = await Events(period, filter, visible)
            .Select(row => new ActivityReviewEvent(row.EntityId, row.Kind, row.OccurredAt))
            .ToArrayAsync(cancellationToken);
        var times = await Days(period, filter, visible)
            .Select(row => new ActivityReviewTime(row.EntityId, row.Kind, row.ActivityDate, row.DurationSeconds))
            .ToArrayAsync(cancellationToken);

        // An ancestor the viewer may not see stays out, so its name cannot appear through one of its parts.
        var entities = new Dictionary<Guid, ActivityReviewEntity>();
        var wanted = events.Select(row => row.EntityId).Concat(times.Select(row => row.EntityId)).Distinct().ToArray();
        while (wanted.Length > 0) {
            var found = await LoadEntitiesAsync(visible.Where(entity => wanted.Contains(entity.Id)), cancellationToken);
            foreach (var entity in found) entities[entity.Id] = entity;
            wanted = found.Select(entity => entity.ParentId).OfType<Guid>().Distinct().Where(id => !entities.ContainsKey(id)).ToArray();
        }
        return new ActivityReviewHistory(events, times, entities);
    }

    /// <inheritdoc />
    public async Task<double> LoadAmountAsync(
        ActivityReviewPeriod period,
        ActivityReviewFilter filter,
        ActivityReviewMeasure measure,
        CancellationToken cancellationToken) {
        var visible = await _entities.VisibleAsync(filter.HideNsfw, cancellationToken);
        return measure.EventKind() is { } kind
            ? await Events(period, filter with { EventKind = kind }, visible).CountAsync(cancellationToken)
            : await Days(period, filter, visible).SumAsync(row => row.DurationSeconds, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> HasActivityAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken) {
        var visible = await _entities.VisibleAsync(filter.HideNsfw, cancellationToken);
        return await Events(period, filter, visible).AnyAsync(cancellationToken) || await Days(period, filter, visible).AnyAsync(cancellationToken);
    }

    private IQueryable<EntityConsumptionEventRow> Events(ActivityReviewPeriod period, ActivityReviewFilter filter, IQueryable<EntityRow> visible) {
        var rows = OwnEvents.Where(row => row.OccurredAt >= period.From && row.OccurredAt < period.To);
        if (filter.EventKind is { } kind) rows = rows.Where(row => row.Kind == kind);
        var entities = Narrowed(visible, filter);
        return rows.Where(row => entities.Any(entity => entity.Id == row.EntityId));
    }

    private IQueryable<EntityConsumptionDayRow> Days(ActivityReviewPeriod period, ActivityReviewFilter filter, IQueryable<EntityRow> visible) {
        // Active time is not tied to one kind of event, so narrowing to one leaves it out.
        var rows = filter.EventKind is null
            ? OwnDays.Where(row => row.ActivityDate >= period.FirstDay && row.ActivityDate <= period.LastDay)
            : OwnDays.Where(_ => false);
        var entities = Narrowed(visible, filter);
        return rows.Where(row => entities.Any(entity => entity.Id == row.EntityId));
    }

    private static IQueryable<EntityRow> Narrowed(IQueryable<EntityRow> visible, ActivityReviewFilter filter) {
        if (filter.Kind is not { } kind) return visible;
        var code = kind.ToCode();
        return visible.Where(entity => entity.KindCode == code);
    }

    #endregion

    #region Actions - Earlier History

    /// <inheritdoc />
    public async Task<ActivityReviewBeginning> LoadBeginningAsync(ViewerCalendar calendar, CancellationToken cancellationToken) {
        var firstEvent = await OwnEvents.MinAsync(row => (DateTimeOffset?)row.OccurredAt, cancellationToken);
        var firstTime = await OwnDays.MinAsync(row => (DateOnly?)row.ActivityDate, cancellationToken);
        return new ActivityReviewBeginning(firstEvent is { } at ? calendar.Day(at) : null, firstTime);
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> LoadKnownBeforeAsync(ActivityReviewPeriod period, CancellationToken cancellationToken) {
        var known = await OwnEvents.Where(row => row.OccurredAt < period.From).Select(row => row.EntityId)
            .Union(OwnDays.Where(row => row.ActivityDate < period.FirstDay).Select(row => row.EntityId))
            .ToHashSetAsync(cancellationToken);
        var wanted = known.ToArray();
        while (wanted.Length > 0) {
            var parents = await db.Entities.AsNoTracking()
                .Where(entity => wanted.Contains(entity.Id) && entity.ParentEntityId != null)
                .Select(entity => entity.ParentEntityId!.Value)
                .Distinct()
                .ToArrayAsync(cancellationToken);
            wanted = parents.Where(known.Add).ToArray();
        }
        return known;
    }

    #endregion

    #region Actions - Connections

    /// <inheritdoc />
    public async Task<ActivityReviewLinks> LoadCastAsync(IReadOnlyCollection<Guid> entityIds, bool hideNsfw, CancellationToken cancellationToken) {
        var rows = await db.EntityRelationshipLinks.AsNoTracking()
            .Where(link => entityIds.Contains(link.EntityId) && (link.RelationshipCode == CreditsCode || link.RelationshipCode == CastCode))
            .Select(link => new { link.EntityId, link.TargetEntityId, link.RelationshipCode, link.MetadataJson })
            .ToArrayAsync(cancellationToken);
        return await ConnectAsync(
            rows.Where(link => link.RelationshipCode == CastCode
                    || CreditsCapabilityMapper.DecodeCreditRole(link.MetadataJson) is CreditRole.Actor or CreditRole.Person)
                .Select(link => new ActivityReviewLink(link.EntityId, link.TargetEntityId)),
            hideNsfw,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ActivityReviewLinks> LoadTagsAsync(IReadOnlyCollection<Guid> entityIds, bool hideNsfw, CancellationToken cancellationToken) =>
        await ConnectAsync(
            await db.EntityRelationshipLinks.AsNoTracking()
                .Where(link => entityIds.Contains(link.EntityId) && link.RelationshipCode == TagsCode)
                .Select(link => new ActivityReviewLink(link.EntityId, link.TargetEntityId))
                .ToArrayAsync(cancellationToken),
            hideNsfw,
            cancellationToken);

    private async Task<ActivityReviewLinks> ConnectAsync(IEnumerable<ActivityReviewLink> found, bool hideNsfw, CancellationToken cancellationToken) {
        var links = found.Distinct().ToArray();
        var ids = links.Select(link => link.TargetId).Distinct().ToArray();
        var targets = (await _entities.VisibleAsync(hideNsfw, cancellationToken)).Where(entity => ids.Contains(entity.Id));
        return new ActivityReviewLinks(links, (await LoadEntitiesAsync(targets, cancellationToken)).ToDictionary(entity => entity.Id));
    }

    #endregion

    #region Actions - Names

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadCoversAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        _entities.LoadCoverPathsAsync(ids, cancellationToken);

    private static async Task<IReadOnlyList<ActivityReviewEntity>> LoadEntitiesAsync(IQueryable<EntityRow> entities, CancellationToken cancellationToken) =>
        (await entities.Select(entity => new { entity.Id, entity.KindCode, entity.Title, entity.ParentEntityId }).ToArrayAsync(cancellationToken))
        .Select(entity => new ActivityReviewEntity(entity.Id, entity.KindCode.DecodeAs<EntityKind>(), entity.Title, entity.ParentEntityId))
        .ToArray();

    #endregion
}
