using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Prismedia.Api.Security;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.System;
using Prismedia.Domain.Media;

namespace Prismedia.Api.Endpoints;

/// <summary>Photos arranged by the day they were taken.</summary>
public static class PhotoEndpoints {
    private const int DefaultPageSize = 100;

    /// <summary>Two full calendar months, which is as many covers as a client shows at once.</summary>
    private const int MaximumCoverDays = 62;

    /// <summary>Most photos one request may rate.</summary>
    private const int MaximumRatedPhotos = 1000;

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

        group.MapGet("/albums", async (
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoAlbumReader albums,
            CancellationToken cancellationToken) =>
            Results.Ok(await albums.ListAlbumsAsync(
                NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken)))
            .WithName("ListPhotoAlbums")
            .WithSummary("Lists collections that hold photos and the folders devices back up to.")
            .Produces<PhotoAlbumsResponse>();

        group.MapGet("/albums/{id:guid}", async (
            Guid id,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoAlbumReader albums,
            CancellationToken cancellationToken) =>
            await albums.GetAlbumAsync(id, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken)
                is { } album
                ? Results.Ok(album)
                : Results.NotFound(new ApiProblem(ApiProblemCodes.CollectionNotFound, "The album was not found.")))
            .WithName("GetPhotoAlbum")
            .WithSummary("Gets one photo album.")
            .Produces<PhotoAlbum>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/tags", async (
            [AsParameters] PhotoParameters filters,
            HttpContext httpContext,
            IPhotoTagReader tags,
            CancellationToken cancellationToken) =>
            Results.Ok(await tags.GetTagsAsync(filters.ToQuery(httpContext), cancellationToken)))
            .WithName("ListPhotoTags")
            .WithSummary("Lists the tags of the matching photos, with the number of photos for each.")
            .Produces<PhotoTagsResponse>();

        group.MapPost("/tags/selection", async (
            PhotoTagsSelectionRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoTagReader tags,
            CancellationToken cancellationToken) =>
            Results.Ok(await tags.GetTagsAsync(
                new PhotoQuery {
                    HideNsfw = NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    PhotoIds = request.PhotoIds ?? []
                },
                cancellationToken)))
            .WithName("ListSelectedPhotoTags").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Lists the tags of individual photos, with the number of those photos for each.")
            .Produces<PhotoTagsResponse>();

        group.MapPost("/tags", async (
            PhotoTagsUpdateRequest request,
            PhotoTagEditor tags,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= PhotoTagEditor.MaximumPhotos } &&
            request.Add is not null && request.Remove is not null
                ? Results.Ok(new PhotoTagsUpdateResponse(await tags.ApplyAsync(request, cancellationToken)))
                : Results.BadRequest(new ApiProblem(
                    ApiProblemCodes.RequestInvalid,
                    $"List between 1 and {PhotoTagEditor.MaximumPhotos} photos, and the tags to add and remove.")))
            .RequireAdmin()
            .WithName("UpdatePhotoTags")
            .WithSummary("Adds tags to, and removes them from, several photos at once.")
            .Produces<PhotoTagsUpdateResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/rating", async (
            PhotoRatingUpdateRequest request,
            IPhotoRatingStore ratings,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= MaximumRatedPhotos } && request.Value is null or (>= 1 and <= 5)
                ? Results.Ok(new PhotosUpdatedResponse(
                    await ratings.SetAsync(request.PhotoIds, request.Value, cancellationToken)))
                : Results.BadRequest(new ApiProblem(
                    ApiProblemCodes.RequestInvalid,
                    $"List between 1 and {MaximumRatedPhotos} photos, and a rating from 1 to 5 or none.")))
            .WithName("RatePhotos")
            .WithSummary("Gives several photos the same rating from the current user.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        return group.MapPhotoMapEndpoints().MapPhotoReviewEndpoints();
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

    [FromQuery(Name = "albumId")]
    public Guid? AlbumId { get; init; }

    /// <summary>Tag identifiers separated by commas.</summary>
    [FromQuery(Name = "tagIds")]
    public string? TagIds { get; init; }

    [FromQuery(Name = "untagged")]
    public bool? Untagged { get; init; }

    /// <summary>First day to include, as yyyy-MM-dd.</summary>
    [FromQuery(Name = "takenFrom")]
    public DateOnly? TakenFrom { get; init; }

    /// <summary>Last day to include, as yyyy-MM-dd.</summary>
    [FromQuery(Name = "takenTo")]
    public DateOnly? TakenTo { get; init; }

    /// <summary>Area to include: west, south, east, and north edge in degrees, separated by commas.</summary>
    [FromQuery(Name = "area")]
    public string? Area { get; init; }

    private static readonly GeoArea Nowhere = new(0, 90, 0, -90);

    public PhotoQuery ToQuery(HttpContext httpContext) => new() {
        Query = Query,
        HideNsfw = NsfwVisibility.ShouldHide(HideNsfw, httpContext),
        Favorite = Favorite,
        Organized = Organized,
        RatingMin = RatingMin,
        RatingMax = RatingMax,
        Unrated = Unrated,
        Nsfw = Nsfw,
        LibraryRootId = LibraryRootId,
        AlbumId = AlbumId,
        // An identifier that cannot be read matches no photo, rather than widening the result.
        TagIds = (TagIds ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(id => Guid.TryParse(id, out var tagId) ? tagId : Guid.Empty)
            .ToArray(),
        Untagged = Untagged == true,
        TakenFrom = TakenFrom,
        TakenTo = TakenTo,
        // An area that cannot be read matches no photo either.
        Area = string.IsNullOrWhiteSpace(Area) ? null : GeoArea.Parse(Area) ?? Nowhere
    };
}
