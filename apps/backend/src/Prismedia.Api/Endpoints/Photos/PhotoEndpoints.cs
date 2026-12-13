using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Photos arranged by the day they were taken.</summary>
public static class PhotoEndpoints {
    private const int DefaultPageSize = 100;

    /// <summary>Two full calendar months, which is as many covers as a client shows at once.</summary>
    private const int MaximumCoverDays = 62;

    /// <summary>Maps the photo timeline routes.</summary>
    public static RouteGroupBuilder MapPhotoEndpoints(this IEndpointRouteBuilder routes) {
        var group = routes.MapGroup("/api/photos").WithTags("Photos");

        group.MapGet("/timeline", async (
            [AsParameters] PhotoParameters filters,
            HttpContext httpContext,
            IPhotoTimelineReader photos,
            CancellationToken cancellationToken) =>
            Results.Ok(await photos.GetTimelineAsync(filters.ToQuery(httpContext), cancellationToken)))
            .WithName("GetPhotoTimeline")
            .WithSummary("Gets the days that have photos, newest first, with the shape of each photo.")
            .Produces<PhotoTimelineResponse>();

        group.MapGet("/", async (
            [AsParameters] PhotoParameters filters,
            [FromQuery] int? offset,
            [FromQuery] int? limit,
            HttpContext httpContext,
            IPhotoTimelineReader photos,
            CancellationToken cancellationToken) =>
            Results.Ok(await photos.ListPhotosAsync(
                filters.ToQuery(httpContext),
                offset ?? 0,
                limit ?? DefaultPageSize,
                cancellationToken)))
            .WithName("ListPhotos")
            .WithSummary("Lists photos by their position in the timeline.")
            .Produces<PhotoPageResponse>();

        group.MapGet("/covers", async (
            [FromQuery] string days,
            [AsParameters] PhotoParameters filters,
            HttpContext httpContext,
            IPhotoTimelineReader photos,
            CancellationToken cancellationToken) =>
            TryGetDays(days, out var requested)
                ? Results.Ok(await photos.GetDayCoversAsync(filters.ToQuery(httpContext), requested, cancellationToken))
                : Results.BadRequest(new ApiProblem(
                    ApiProblemCodes.RequestInvalid,
                    $"List up to {MaximumCoverDays} days as yyyy-MM-dd, separated by commas.")))
            .WithName("ListPhotoDayCovers")
            .WithSummary("Picks one photo to represent each requested day.")
            .Produces<PhotoDayCoversResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        return group;
    }

    private static bool TryGetDays(string value, out IReadOnlyList<DateOnly> days) {
        var parsed = new List<DateOnly>();
        days = parsed;
        foreach (var token in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) {
            if (!DateOnly.TryParseExact(token, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) {
                return false;
            }
            parsed.Add(day);
        }
        return parsed.Count is > 0 and <= MaximumCoverDays;
    }
}

/// <summary>Filters shared by every photo route.</summary>
internal sealed record PhotoParameters {
    [FromQuery(Name = "query")]
    public string? Query { get; init; }

    [FromQuery(Name = "hideNsfw")]
    public bool? HideNsfw { get; init; }

    [FromQuery(Name = "favorite")]
    public bool? Favorite { get; init; }

    [FromQuery(Name = "organized")]
    public bool? Organized { get; init; }

    [FromQuery(Name = "ratingMin")]
    public int? RatingMin { get; init; }

    [FromQuery(Name = "ratingMax")]
    public int? RatingMax { get; init; }

    [FromQuery(Name = "unrated")]
    public bool? Unrated { get; init; }

    [FromQuery(Name = "nsfw")]
    public bool? Nsfw { get; init; }

    [FromQuery(Name = "libraryRootId")]
    public Guid? LibraryRootId { get; init; }

    public PhotoQuery ToQuery(HttpContext httpContext) => new() {
        Query = Query,
        HideNsfw = NsfwVisibility.ShouldHide(HideNsfw, httpContext),
        Favorite = Favorite,
        Organized = Organized,
        RatingMin = RatingMin,
        RatingMax = RatingMax,
        Unrated = Unrated,
        Nsfw = Nsfw,
        LibraryRootId = LibraryRootId
    };
}
