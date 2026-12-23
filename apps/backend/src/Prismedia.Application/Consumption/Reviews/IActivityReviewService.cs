using Prismedia.Contracts.Consumption;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Tells the signed-in viewer's own activity as a story.</summary>
public interface IActivityReviewService {
    #region Abstract Methods

    /// <summary>The review of one calendar year.</summary>
    Task<ActivityReviewResponse> ReviewYearAsync(int year, ViewerCalendar calendar, ActivityReviewFilter filter, CancellationToken cancellationToken);

    /// <summary>The review of exactly the window a viewer has open.</summary>
    Task<ActivityReviewResponse> ReviewAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        ViewerCalendar calendar,
        ActivityReviewFilter filter,
        CancellationToken cancellationToken);

    /// <summary>The year to put first right now, and the earlier ones worth offering.</summary>
    Task<ActivityReviewYearsResponse> GetYearsAsync(ViewerCalendar calendar, bool hideNsfw, CancellationToken cancellationToken);

    #endregion
}
