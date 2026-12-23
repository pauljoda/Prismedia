using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>One title, song or creator with all the activity that belongs to it.</summary>
public sealed class ActivityReviewSubject(ActivityReviewEntity entity) {
    #region Variables

    private readonly Dictionary<DateOnly, ActivityReviewTally> _days = [];

    /// <summary>What the activity belongs to.</summary>
    public ActivityReviewEntity Entity { get; } = entity;

    /// <summary>Its activity over the whole period.</summary>
    public ActivityReviewTally Total { get; } = new();

    /// <summary>Its activity on each local day that had any.</summary>
    public IReadOnlyDictionary<DateOnly, ActivityReviewTally> Days => _days;

    /// <summary>Distinct days it, or any part of it, was finished on.</summary>
    public int FinishedDays => DaysOf(ActivityReviewMeasure.Completed);

    #endregion

    #region Actions - Adding

    /// <summary>The tally of one day, started when it is the first activity that day.</summary>
    public ActivityReviewTally On(DateOnly day) {
        if (!_days.TryGetValue(day, out var tally)) _days[day] = tally = new ActivityReviewTally();
        return tally;
    }

    #endregion

    #region Mutators

    /// <summary>Its amount over the whole period.</summary>
    public double Amount(ActivityReviewMeasure measure) => Total.Amount(measure);

    /// <summary>Its amount between two days, inclusive.</summary>
    public double Amount(ActivityReviewMeasure measure, DateOnly first, DateOnly last) =>
        _days.Where(day => day.Key >= first && day.Key <= last).Sum(day => day.Value.Amount(measure));

    /// <summary>Distinct days with any of a measure.</summary>
    public int DaysOf(ActivityReviewMeasure measure) => _days.Values.Count(day => day.Amount(measure) > 0);

    /// <summary>The entry a ranked card shows for it.</summary>
    public ActivityReviewEntry Entry(ActivityReviewMeasure measure) => new(Entity.Id, Amount(measure), DaysOf(measure));

    #endregion
}
