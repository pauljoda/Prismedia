using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>The stretch of time one review covers, as instants for events and as local days for daily activity.</summary>
public sealed record ActivityReviewPeriod {
    #region Static Variables

    /// <summary>Longer periods than this open on their first active day, so "all time" does not begin in 1970.</summary>
    private const int LongestFixedDays = 731;

    /// <summary>Months in which one year is put first: the year itself at its end, and the last one in January.</summary>
    private static readonly IReadOnlyDictionary<int, int> PromotedYearOffsets = new Dictionary<int, int> { [11] = 0, [12] = 0, [1] = -1 };

    #endregion

    #region Variables

    /// <summary>Calendar year, when the period is one.</summary>
    public int? Year { get; private init; }

    /// <summary>Inclusive first instant, always in UTC because the database accepts nothing else.</summary>
    public DateTimeOffset From { get; private init; }

    /// <summary>Exclusive last instant, always in UTC.</summary>
    public DateTimeOffset To { get; private init; }

    /// <summary>First local day.</summary>
    public DateOnly FirstDay { get; private init; }

    /// <summary>Last local day, never in the future.</summary>
    public DateOnly LastDay { get; private init; }

    /// <summary>Calendar days covered.</summary>
    public int TotalDays => LastDay.DayNumber - FirstDay.DayNumber + 1;

    /// <summary>Length of a timeline step that keeps the whole period readable at once.</summary>
    public ActivityReviewSpan Span => TotalDays switch {
        > LongestFixedDays => ActivityReviewSpan.Year,
        >= 84 => ActivityReviewSpan.Month,
        >= 21 => ActivityReviewSpan.Week,
        _ => ActivityReviewSpan.Day
    };

    #endregion

    #region Actions - Creation

    /// <summary>One calendar year on the viewer's calendar, up to today when it is still running.</summary>
    public static ActivityReviewPeriod ForYear(int year, ViewerCalendar calendar, DateTimeOffset now) {
        var first = new DateOnly(year, 1, 1);
        var today = calendar.Day(now);
        var last = new DateOnly(year, 12, 31);
        return new ActivityReviewPeriod {
            Year = year,
            From = calendar.StartOf(first),
            To = calendar.StartOf(first.AddYears(1)),
            FirstDay = first,
            LastDay = last > today && first <= today ? today : last
        };
    }

    /// <summary>Exactly the window a viewer has open.</summary>
    public static ActivityReviewPeriod Between(DateTimeOffset from, DateTimeOffset to, ViewerCalendar calendar) => new() {
        From = from.ToUniversalTime(),
        To = to.ToUniversalTime(),
        FirstDay = calendar.Day(from),
        LastDay = calendar.Day(to.AddTicks(-1))
    };

    /// <summary>The year to put first on a day, or null when no year is.</summary>
    public static int? PromotedYear(DateOnly today) =>
        PromotedYearOffsets.TryGetValue(today.Month, out var offset) ? today.Year + offset : null;

    #endregion

    #region Actions - Neighbours

    /// <summary>The same period opened on its first active day when it reaches back further than anyone would count.</summary>
    public ActivityReviewPeriod OpenedOn(DateOnly firstActiveDay) =>
        Year is null && TotalDays > LongestFixedDays && firstActiveDay > FirstDay ? this with { FirstDay = firstActiveDay } : this;

    /// <summary>The equally long period before this one; for a year, the same dates a year earlier.</summary>
    public ActivityReviewPeriod Previous(ViewerCalendar calendar) {
        var first = Year is null ? FirstDay.AddDays(-TotalDays) : FirstDay.AddYears(-1);
        var last = Year is null ? FirstDay.AddDays(-1) : LastDay.AddYears(-1);
        return new ActivityReviewPeriod {
            Year = Year - 1,
            From = calendar.StartOf(first),
            To = calendar.StartOf(last.AddDays(1)),
            FirstDay = first,
            LastDay = last
        };
    }

    /// <summary>
    /// Whether recording had begun early enough to speak for this whole period. A gap of up to a twelfth at
    /// the start is ordinary quiet; more than that means the numbers would be missing their beginning.
    /// </summary>
    public bool IsCoveredSince(DateOnly? firstRecordedDay) =>
        firstRecordedDay is { } day && day <= FirstDay.AddDays(TotalDays / 12);

    #endregion

    #region Actions - Steps

    /// <summary>The period cut into timeline steps. Weeks are counted back from the last day.</summary>
    public IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)> Steps() {
        var steps = new List<(DateOnly, DateOnly)>();
        for (var last = LastDay; last >= FirstDay;) {
            var first = Span switch {
                ActivityReviewSpan.Year => new DateOnly(last.Year, 1, 1),
                ActivityReviewSpan.Month => new DateOnly(last.Year, last.Month, 1),
                ActivityReviewSpan.Week => last.AddDays(-6),
                _ => last
            };
            steps.Insert(0, (first < FirstDay ? FirstDay : first, last));
            last = first.AddDays(-1);
        }
        return steps;
    }

    #endregion
}
