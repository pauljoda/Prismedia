using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>
/// One period's activity, credited to the titles, songs and creators it belongs to. Episodes count for their
/// series and songs for their album, so a card always names something a viewer would name. Every ordering ends
/// in the title and id, so the same history always tells the same story.
/// </summary>
public sealed class ActivityReviewLedger {
    #region Static Variables

    /// <summary>Less active time than this is a stray tap, not something to measure a period by.</summary>
    private const double LeastSeconds = 60;

    #endregion

    #region Variables

    private readonly IReadOnlyDictionary<Guid, ActivityReviewEntity> _entities;
    private readonly Dictionary<Guid, ActivityReviewSubject> _parts = [];
    private readonly Dictionary<Guid, ActivityReviewSubject> _titles = [];
    private readonly Dictionary<EntityKind, Dictionary<Guid, ActivityReviewSubject>> _ranked = [];

    /// <summary>Everything together.</summary>
    public ActivityReviewSubject Everything { get; } = new(new ActivityReviewEntity(Guid.Empty, default, string.Empty, null));

    /// <summary>What amounts count in this review.</summary>
    public ActivityReviewMeasure Measure { get; }

    /// <summary>Titles that were opened or have an amount, most active first.</summary>
    public IReadOnlyList<ActivityReviewSubject> Titles { get; }

    /// <summary>Exactly what was opened, before anything is credited upward: movies, episodes, songs, books.</summary>
    public IReadOnlyList<ActivityReviewSubject> Parts { get; }

    /// <summary>Kinds that can be ranked, most active first.</summary>
    public IReadOnlyList<EntityKind> RankedKinds { get; }

    /// <summary>Days with an amount, in order.</summary>
    public IReadOnlyList<(DateOnly Day, double Amount)> ActiveDays { get; }

    /// <summary>Everything recorded, oldest first.</summary>
    public IReadOnlyList<ActivityReviewEvent> Events { get; }

    /// <summary>The whole amount.</summary>
    public double Amount => Everything.Amount(Measure);

    #endregion

    #region Constructors

    /// <summary>Credits one period's history.</summary>
    /// <param name="only">Event kind the review was narrowed to, which then is what it measures.</param>
    public ActivityReviewLedger(ActivityReviewHistory history, ConsumptionEventKind? only, ViewerCalendar calendar) {
        _entities = history.Entities;
        Events = history.Events.Where(row => _entities.ContainsKey(row.EntityId)).OrderBy(row => row.At).ThenBy(row => row.EntityId).ToArray();
        foreach (var row in Events) {
            var day = calendar.Day(row.At);
            Credit(row.EntityId, day, tally => tally.Add(row.Kind));
        }
        foreach (var row in history.Times.Where(row => row.Seconds > 0 && _entities.ContainsKey(row.EntityId))) {
            Credit(row.EntityId, row.Day, tally => tally.Add(row.Kind, row.Seconds));
        }

        Measure = only?.Measure() ?? WhatCounts(Everything.Total);
        Parts = Order(_parts.Values, Measure);
        Titles = Order(_titles.Values.Where(title => title.Amount(Measure) > 0 || title.Amount(ActivityReviewMeasure.Opened) > 0), Measure);
        RankedKinds = _ranked
            .OrderByDescending(kind => kind.Value.Values.Sum(subject => subject.Amount(Measure)))
            .ThenBy(kind => kind.Key)
            .Select(kind => kind.Key)
            .ToArray();
        ActiveDays = Everything.Days
            .Select(day => (Day: day.Key, Amount: day.Value.Amount(Measure)))
            .Where(day => day.Amount > 0)
            .OrderBy(day => day.Day)
            .ToArray();
    }

    #endregion

    #region Actions - Crediting

    private static ActivityReviewMeasure WhatCounts(ActivityReviewTally total) {
        if (total.Seconds >= LeastSeconds) return ActivityReviewMeasure.Time;
        return new[] { ActivityReviewMeasure.Opened, ActivityReviewMeasure.Completed, ActivityReviewMeasure.Skipped }
            .FirstOrDefault(measure => total.Amount(measure) > 0, ActivityReviewMeasure.Time);
    }

    private void Credit(Guid entityId, DateOnly day, Action<ActivityReviewTally> add) {
        var part = _entities[entityId];
        var subjects = new List<ActivityReviewSubject> { Everything, Subject(_parts, part), Subject(_titles, TitleOf(part)) };
        // The nearest of each kind: a disc inside an album belongs to that album, not to every folder above it.
        foreach (var entity in Lineage(part).Where(entity => Policy(entity).IsRanked).DistinctBy(entity => entity.Kind)) {
            if (!_ranked.TryGetValue(entity.Kind, out var kind)) _ranked[entity.Kind] = kind = [];
            subjects.Add(Subject(kind, entity));
        }
        foreach (var subject in subjects) {
            add(subject.Total);
            add(subject.On(day));
        }
    }

    private static ActivityReviewSubject Subject(Dictionary<Guid, ActivityReviewSubject> subjects, ActivityReviewEntity entity) {
        if (!subjects.TryGetValue(entity.Id, out var subject)) subjects[entity.Id] = subject = new ActivityReviewSubject(entity);
        return subject;
    }

    #endregion

    #region Mutators

    /// <summary>What a kind's activity means to a review.</summary>
    public static EntityReviewPolicy Policy(ActivityReviewEntity entity) => EntityKindRegistry.Describe(entity.Kind).Review;

    /// <summary>The entity followed by its ancestors, nearest first.</summary>
    public IEnumerable<ActivityReviewEntity> Lineage(ActivityReviewEntity entity) {
        var seen = new HashSet<Guid>();
        for (var next = entity; next is not null && seen.Add(next.Id); next = next.ParentId is { } id ? _entities.GetValueOrDefault(id) : null) {
            yield return next;
        }
    }

    /// <summary>The title a viewer would name for an entity, or the entity itself when nothing above it is one.</summary>
    public ActivityReviewEntity TitleOf(ActivityReviewEntity entity) =>
        Lineage(entity).FirstOrDefault(ancestor => Policy(ancestor).IsWork) ?? entity;

    /// <summary>The title a viewer would name for an entity id.</summary>
    public ActivityReviewEntity TitleOf(Guid entityId) => TitleOf(_entities[entityId]);

    /// <summary>An entity that took part, or null.</summary>
    public ActivityReviewEntity? Find(Guid id) => _entities.GetValueOrDefault(id);

    /// <summary>Everything of one kind with an amount, most active first.</summary>
    public IReadOnlyList<ActivityReviewSubject> Ranking(EntityKind kind, ActivityReviewMeasure measure) =>
        _ranked.TryGetValue(kind, out var subjects) ? Order(subjects.Values.Where(subject => subject.Amount(measure) > 0), measure) : [];

    /// <summary>The most active titles between two days, inclusive.</summary>
    public IReadOnlyList<ActivityReviewSubject> TitlesBetween(DateOnly first, DateOnly last) => _titles.Values
        .Select(title => (Title: title, Amount: title.Amount(Measure, first, last)))
        .Where(title => title.Amount > 0)
        .OrderByDescending(title => title.Amount)
        .ThenBy(title => title.Title.Entity.Title, StringComparer.Ordinal)
        .ThenBy(title => title.Title.Entity.Id)
        .Select(title => title.Title)
        .ToArray();

    private static IReadOnlyList<ActivityReviewSubject> Order(IEnumerable<ActivityReviewSubject> subjects, ActivityReviewMeasure measure) => subjects
        .OrderByDescending(subject => subject.Amount(measure))
        .ThenByDescending(subject => subject.DaysOf(measure))
        .ThenBy(subject => subject.Entity.Title, StringComparer.Ordinal)
        .ThenBy(subject => subject.Entity.Id)
        .ToArray();

    #endregion
}
