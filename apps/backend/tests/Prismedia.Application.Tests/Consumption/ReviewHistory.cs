using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Consumption;

/// <summary>An invented viewer's history, held in memory and read through the real review service.</summary>
internal sealed class ReviewHistory(string now, string timeZone = "UTC") : TimeProvider, IActivityReviewStore {
    private readonly Dictionary<Guid, ActivityReviewEntity> _entities = [];
    private readonly List<ActivityReviewEvent> _events = [];
    private readonly List<ActivityReviewTime> _times = [];
    private readonly List<ActivityReviewLink> _cast = [];
    private readonly List<ActivityReviewLink> _tags = [];
    private int _nextId = 1;

    public ViewerCalendar Calendar { get; } = ViewerCalendar.For(timeZone);

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse(now);

    public Guid Add(EntityKind kind, string title, Guid? parent = null) {
        var id = new Guid(_nextId++, 0, 0, new byte[8]);
        _entities[id] = new ActivityReviewEntity(id, kind, title, parent);
        return id;
    }

    /// <summary>Opens something and spends some minutes on it.</summary>
    public void Play(Guid id, string at, double minutes, ConsumptionActivityKind kind = ConsumptionActivityKind.Viewing, bool finish = false) {
        var start = DateTimeOffset.Parse(at);
        Record(id, ConsumptionEventKind.Accessed, start);
        if (minutes > 0) _times.Add(new ActivityReviewTime(id, kind, Calendar.Day(start), minutes * 60));
        if (finish) Record(id, ConsumptionEventKind.Completed, start.AddMinutes(minutes));
    }

    public void Record(Guid id, ConsumptionEventKind kind, DateTimeOffset at) => _events.Add(new ActivityReviewEvent(id, kind, at));

    public void Cast(Guid entity, Guid person) => _cast.Add(new ActivityReviewLink(entity, person));

    public void Tag(Guid entity, Guid tag) => _tags.Add(new ActivityReviewLink(entity, tag));

    public Task<ActivityReviewResponse> Year(int year) => new ActivityReviewService(this, this)
        .ReviewYearAsync(year, Calendar, new ActivityReviewFilter(null, null, HideNsfw: false), default);

    public Task<ActivityReviewResponse> Between(string from, string to, ConsumptionEventKind? eventKind = null) => new ActivityReviewService(this, this)
        .ReviewAsync(DateTimeOffset.Parse(from), DateTimeOffset.Parse(to), Calendar, new ActivityReviewFilter(null, eventKind, HideNsfw: false), default);

    public Task<ActivityReviewYearsResponse> Years() => new ActivityReviewService(this, this).GetYearsAsync(Calendar, hideNsfw: false, default);

    Task<ActivityReviewHistory> IActivityReviewStore.LoadHistoryAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult(new ActivityReviewHistory(Events(period, filter).ToArray(), Times(period, filter).ToArray(), _entities));

    Task<double> IActivityReviewStore.LoadAmountAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, ActivityReviewMeasure measure, CancellationToken cancellationToken) =>
        Task.FromResult(measure.EventKind() is { } kind ? Events(period, filter).Count(row => row.Kind == kind) : Times(period, filter).Sum(row => row.Seconds));

    Task<bool> IActivityReviewStore.HasActivityAsync(ActivityReviewPeriod period, ActivityReviewFilter filter, CancellationToken cancellationToken) =>
        Task.FromResult(Events(period, filter).Any() || Times(period, filter).Any());

    Task<ActivityReviewBeginning> IActivityReviewStore.LoadBeginningAsync(ViewerCalendar calendar, CancellationToken cancellationToken) =>
        Task.FromResult(new ActivityReviewBeginning(
            _events.Select(row => (DateOnly?)calendar.Day(row.At)).Min(),
            _times.Select(row => (DateOnly?)row.Day).Min()));

    Task<IReadOnlySet<Guid>> IActivityReviewStore.LoadKnownBeforeAsync(ActivityReviewPeriod period, CancellationToken cancellationToken) {
        var known = _events.Where(row => row.At < period.From).Select(row => row.EntityId).ToHashSet();
        foreach (var id in known.ToArray()) {
            for (var parent = _entities[id].ParentId; parent is { } next; parent = _entities[next].ParentId) known.Add(next);
        }
        return Task.FromResult<IReadOnlySet<Guid>>(known);
    }

    Task<ActivityReviewLinks> IActivityReviewStore.LoadCastAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) =>
        Task.FromResult(new ActivityReviewLinks(_cast.Where(link => ids.Contains(link.EntityId)).ToArray(), _entities));

    Task<ActivityReviewLinks> IActivityReviewStore.LoadTagsAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) =>
        Task.FromResult(new ActivityReviewLinks(_tags.Where(link => ids.Contains(link.EntityId)).ToArray(), _entities));

    Task<IReadOnlyDictionary<Guid, string>> IActivityReviewStore.LoadCoversAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(ids.Where(id => _entities[id].Kind == EntityKind.AudioLibrary).ToDictionary(id => id, id => $"/assets/{id}.jpg"));

    private IEnumerable<ActivityReviewEvent> Events(ActivityReviewPeriod period, ActivityReviewFilter filter) =>
        _events.Where(row => row.At >= period.From && row.At < period.To && (filter.EventKind is null || row.Kind == filter.EventKind));

    private IEnumerable<ActivityReviewTime> Times(ActivityReviewPeriod period, ActivityReviewFilter filter) =>
        filter.EventKind is null ? _times.Where(row => row.Day >= period.FirstDay && row.Day <= period.LastDay) : [];
}
