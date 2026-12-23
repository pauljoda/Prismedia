using Prismedia.Api.Security;
using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Contracts.Consumption;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Reviews of the signed-in person's own activity. Unlike statistics, not even an admin can ask for someone else's.</summary>
internal static class ActivityReviewEndpoints {
    private const int EarliestYear = 1970;

    internal static IEndpointRouteBuilder MapActivityReviewEndpoints(this IEndpointRouteBuilder routes) {
        routes.MapGet("/api/consumption/review", async (
            int? year,
            DateTimeOffset? from,
            DateTimeOffset? to,
            string? kind,
            string? eventKind,
            bool? hideNsfw,
            string? timeZone,
            int? utcOffsetMinutes,
            HttpContext httpContext,
            IActivityReviewService reviews,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) => {
                var error = ConsumptionStatisticsEndpoints.DecodeFilters(kind, eventKind, out var decodedKind, out var decodedEventKind);
                if (error is not null) return Results.BadRequest(error);

                var calendar = ViewerCalendar.For(timeZone, utcOffsetMinutes ?? 0);
                var filter = new ActivityReviewFilter(decodedKind, decodedEventKind, NsfwVisibility.ShouldHide(hideNsfw, httpContext));
                var now = timeProvider.GetUtcNow();
                if (year is { } calendarYear) {
                    return calendarYear < EarliestYear || calendarYear > calendar.Day(now).Year
                        ? Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidConsumptionStatisticsWindow, "That year cannot be reviewed yet."))
                        : Results.Ok(await reviews.ReviewYearAsync(calendarYear, calendar, filter, cancellationToken));
                }

                var upper = to is { } end && end < now ? end : now;
                var lower = from ?? upper.AddDays(-365);
                return lower >= upper || lower.Year < EarliestYear - 1
                    ? Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidConsumptionStatisticsWindow, "The review start time must be before the end time."))
                    : Results.Ok(await reviews.ReviewAsync(lower, upper, calendar, filter, cancellationToken));
            })
            .WithName("GetActivityReview")
            .WithSummary("Review your own activity over a year or any other period.")
            .Produces<ActivityReviewResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        routes.MapGet("/api/consumption/review/years", async (
            bool? hideNsfw,
            string? timeZone,
            int? utcOffsetMinutes,
            HttpContext httpContext,
            IActivityReviewService reviews,
            CancellationToken cancellationToken) => Results.Ok(await reviews.GetYearsAsync(
                ViewerCalendar.For(timeZone, utcOffsetMinutes ?? 0),
                NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                cancellationToken)))
            .WithName("GetActivityReviewYears")
            .WithSummary("List the calendar years of your activity that can be reviewed.")
            .Produces<ActivityReviewYearsResponse>();

        return routes;
    }
}
