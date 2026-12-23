namespace Prismedia.Domain.Entities;

/// <summary>What an amount in an activity review counts.</summary>
public enum ActivityReviewMeasure {
    /// <summary>Active seconds.</summary>
    [Code("time")]
    Time,

    /// <summary>Times something was opened or started.</summary>
    [Code("opened")]
    Opened,

    /// <summary>Times something was finished.</summary>
    [Code("completed")]
    Completed,

    /// <summary>Times something was skipped.</summary>
    [Code("skipped")]
    Skipped
}
