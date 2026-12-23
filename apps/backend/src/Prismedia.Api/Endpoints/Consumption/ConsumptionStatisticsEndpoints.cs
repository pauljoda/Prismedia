using Prismedia.Api.Security;
using Prismedia.Application.Consumption;
using Prismedia.Contracts.Consumption;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints;

internal static class ConsumptionStatisticsEndpoints {
    internal static IEndpointRouteBuilder MapConsumptionStatisticsEndpoints(this IEndpointRouteBuilder routes) {
        routes.MapGet("/api/consumption/statistics", async (
            DateTimeOffset? from,
            DateTimeOffset? to,
            string? kind,
            string? eventKind,
            bool? hideNsfw,
            Guid? userId,
            bool? allUsers,
            int? utcOffsetMinutes,
            HttpContext httpContext,
            IConsumptionStatisticsService statistics,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) => {
                var error = DecodeFilters(kind, eventKind, out var decodedKind, out var decodedEventKind);
                if (error is not null) return Results.BadRequest(error);

                var upper = to ?? timeProvider.GetUtcNow();
                var lower = from ?? upper.AddDays(-365);
                if (lower >= upper) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidConsumptionStatisticsWindow, "The statistics start time must be before the end time."));
                }

                var caller = httpContext.GetCurrentUser()!;
                var includeAllUsers = allUsers == true && caller.Role == UserRole.Admin;
                Guid? statisticsUserId = includeAllUsers
                    ? null
                    : caller.Role == UserRole.Admin
                        ? userId ?? caller.Id
                        : caller.Id;

                var response = await statistics.GetAsync(
                    new ConsumptionStatisticsQuery(
                        lower,
                        upper,
                        decodedKind,
                        decodedEventKind,
                        NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                        UserId: statisticsUserId,
                        AllUsers: includeAllUsers,
                        UtcOffsetMinutes: utcOffsetMinutes ?? 0),
                    cancellationToken);

                return Results.Ok(response);
            })
            .WithName("GetConsumptionStatistics")
            .WithSummary("Get Consumption Statistics.")
            .Produces<ConsumptionStatisticsResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        routes.MapGet("/api/consumption/history", async (
            string? q,
            string? kind,
            string? eventKind,
            DateTimeOffset? from,
            DateTimeOffset? to,
            bool? hideNsfw,
            int? offset,
            int? limit,
            HttpContext httpContext,
            IPersonalActivityService activity,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) => {
                var error = DecodeFilters(kind, eventKind, out var decodedKind, out var decodedEventKind);
                if (error is not null) return Results.BadRequest(error);

                var upper = to ?? timeProvider.GetUtcNow();
                var lower = from ?? DateTimeOffset.MinValue;
                if (lower >= upper) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.InvalidConsumptionStatisticsWindow, "The statistics start time must be before the end time."));
                }

                var query = new ConsumptionHistoryQuery(
                    lower, upper, decodedKind, decodedEventKind, NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    q, offset ?? 0, limit ?? 40);
                return Results.Ok(await activity.GetHistoryAsync(query, cancellationToken));
            })
            .WithName("GetConsumptionHistory")
            .WithSummary("Search your viewing, reading and listening history.")
            .Produces<ConsumptionHistoryResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        routes.MapPut("/api/consumption/continue/{entityId:guid}", async (
            Guid entityId,
            ContinueDismissalRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            IPersonalActivityService activity,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) => {
                var updated = await activity.SetContinueDismissedAsync(
                    entityId, request.Dismissed ? timeProvider.GetUtcNow() : null,
                    NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken);
                return updated
                    ? Results.NoContent()
                    : Results.NotFound(new ApiProblem(ApiProblemCodes.EntityNotFound, "Title unavailable."));
            })
            .WithName("SetContinueDismissed")
            .WithSummary("Dismiss or restore a title on your Continue shelf.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        return routes;
    }

    internal static ApiProblem? DecodeFilters(
        string? kind, string? eventKind, out EntityKind? decodedKind, out ConsumptionEventKind? decodedEventKind) {
        decodedEventKind = null;
        if (!TryDecodeOptional(kind, out decodedKind)) {
            return new ApiProblem(ApiProblemCodes.InvalidEntityKind, $"Entity kind '{kind}' is not recognized.");
        }
        if (!TryDecodeOptional(eventKind, out decodedEventKind)) {
            return new ApiProblem(ApiProblemCodes.InvalidConsumptionEventKind, $"Consumption event kind '{eventKind}' is not recognized.");
        }
        return null;
    }

    private static bool TryDecodeOptional<TValue>(string? code, out TValue? value)
        where TValue : struct, Enum {
        value = null;
        if (string.IsNullOrWhiteSpace(code)) {
            return true;
        }

        if (code.Trim().TryDecodeAs<TValue>(out var decoded)) {
            value = decoded;
            return true;
        }

        return false;
    }
}
