namespace Prismedia.Domain.Entities;

/// <summary>Length of one step on an activity review's timeline.</summary>
public enum ActivityReviewSpan {
    [Code("day")]
    Day,

    [Code("week")]
    Week,

    [Code("month")]
    Month,

    [Code("year")]
    Year
}
