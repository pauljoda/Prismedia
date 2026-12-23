using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Links each counted measure to the event it counts.</summary>
public static class ActivityReviewMeasureExtensions {
    private static readonly IReadOnlyDictionary<ConsumptionEventKind, ActivityReviewMeasure> Counted = new Dictionary<ConsumptionEventKind, ActivityReviewMeasure> {
        [ConsumptionEventKind.Accessed] = ActivityReviewMeasure.Opened,
        [ConsumptionEventKind.Completed] = ActivityReviewMeasure.Completed,
        [ConsumptionEventKind.Skipped] = ActivityReviewMeasure.Skipped
    };

    /// <summary>The event this measure counts, or null when it adds up time.</summary>
    public static ConsumptionEventKind? EventKind(this ActivityReviewMeasure measure) =>
        Counted.Where(pair => pair.Value == measure).Select(pair => (ConsumptionEventKind?)pair.Key).FirstOrDefault();

    /// <summary>The measure that counts this event.</summary>
    public static ActivityReviewMeasure Measure(this ConsumptionEventKind kind) => Counted[kind];
}
