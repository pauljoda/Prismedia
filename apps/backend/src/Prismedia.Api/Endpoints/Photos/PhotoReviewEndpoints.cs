using Microsoft.AspNetCore.Mvc;
using Prismedia.Api.Security;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Api.Endpoints;

/// <summary>
/// Going through photos and deciding what to keep. Reviewing changes the library for everyone, so it is
/// limited to administrators. Reads take a body because the photos to leave out can be many.
/// </summary>
internal static class PhotoReviewEndpoints {
    /// <summary>Most photos one request may change.</summary>
    private const int MaximumPhotos = 1000;

    /// <summary>Most photos whose dates move together, which cannot be split over requests.</summary>
    private const int MaximumSelection = 100_000;

    internal static RouteGroupBuilder MapPhotoReviewEndpoints(this RouteGroupBuilder photos) {
        var group = photos.MapGroup("/review").RequireAdmin();

        group.MapPost("/lists", async (
            PhotoReviewRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoReviewReader review,
            CancellationToken cancellationToken) =>
            Results.Ok(await review.CountReviewListsAsync(Query(request.ExcludedPhotoIds, hideNsfw, httpContext), cancellationToken)))
            .WithName("ListPhotoReviewLists").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Counts the photos, or groups of photos, that each review list holds.")
            .Produces<PhotoReviewListsResponse>();

        group.MapPost("/photos", async (
            PhotoReviewListRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoTimelineReader timeline,
            CancellationToken cancellationToken) =>
            IsGrouped(request.List)
                ? Invalid("This list holds groups of photos.")
                : Results.Ok(await timeline.ListPhotosAsync(
                    Query(request.ExcludedPhotoIds, hideNsfw, httpContext) with { ReviewList = request.List },
                    0,
                    request.Limit,
                    cancellationToken)))
            .WithName("ListPhotosToReview").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Lists the next photos of a review list, newest first.")
            .Produces<PhotoPageResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/groups", async (
            PhotoReviewListRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoReviewReader review,
            CancellationToken cancellationToken) =>
            IsGrouped(request.List)
                ? Results.Ok(await review.ListPhotoGroupsAsync(
                    Query(request.ExcludedPhotoIds, hideNsfw, httpContext), request.List, request.Limit, cancellationToken))
                : Invalid("This list holds single photos."))
            .WithName("ListPhotoGroupsToReview").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Lists groups of copies or repeated shots, with the photo most worth keeping first in each.")
            .Produces<PhotoGroupsResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/kept", async (
            PhotosKeptRequest request,
            IPhotoReviewStore review,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= MaximumPhotos }
                ? Results.Ok(new PhotosUpdatedResponse(
                    await review.SetKeptAsync(request.PhotoIds, request.Kept, cancellationToken)))
                : Invalid($"List between 1 and {MaximumPhotos} photos."))
            .WithName("SetPhotosKept")
            .WithSummary("Records that photos were looked at and kept, or takes that back.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/compared", async (
            PhotosComparedRequest request,
            IPhotoReviewStore review,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= MaximumPhotos }
                ? Results.Ok(new PhotosUpdatedResponse(
                    await review.SetComparedAsync(request.PhotoIds, request.Compared, cancellationToken)))
                : Invalid($"List between 1 and {MaximumPhotos} photos."))
            .WithName("SetPhotosCompared")
            .WithSummary("Records that photos were compared with each other, or takes that back.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/organize-all", async (
            PhotoReviewRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            IPhotoReviewReader review,
            IPhotoReviewStore store,
            CancellationToken cancellationToken) => {
                var query = Query(request.ExcludedPhotoIds, hideNsfw, httpContext);
                var photoIds = await review.ListNewPhotoIdsAsync(query, cancellationToken);
                return Results.Ok(new PhotosUpdatedResponse(await store.OrganizeAsync(photoIds, cancellationToken)));
            })
            .WithName("OrganizeNewPhotos")
            .WithSummary("Marks every new photo as organized. Suggestions about photos nobody looked at stay.")
            .Produces<PhotosUpdatedResponse>();

        group.MapPost("/selection", async (
            PhotoSelectionRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            PhotoMapService map,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= MaximumSelection } && IsShift(request.ShiftMinutes)
                ? Results.Ok(await map.DescribeSelectionAsync(
                    request.PhotoIds,
                    TimeSpan.FromMinutes(request.ShiftMinutes),
                    NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    cancellationToken))
                : Invalid($"List between 1 and {MaximumSelection} photos, moved by at most a hundred years."))
            .WithName("DescribePhotoSelection")
            .WithSummary("Describes the dates and places of photos picked to be changed together.")
            .Produces<PhotoSelectionSummary>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/date/shift", async (
            PhotoDateShiftRequest request,
            IPhotoReviewStore review,
            CancellationToken cancellationToken) => {
                if (request.PhotoIds is not { Count: > 0 and <= MaximumSelection } || !IsShift(request.Minutes)) {
                    return Invalid($"List between 1 and {MaximumSelection} photos, moved by at most a hundred years.");
                }
                return await review.ShiftTakenAtAsync(
                        request.PhotoIds, request.FirstTakenAt, TimeSpan.FromMinutes(request.Minutes), cancellationToken)
                    is { } changed
                    ? Results.Ok(new PhotosUpdatedResponse(changed))
                    : Results.Conflict(new ApiProblem(
                        ApiProblemCodes.PhotoDatesChanged, "The dates of these photos changed in the meantime."));
            })
            .WithName("ShiftPhotoDates")
            .WithSummary("Moves the dates of photos by the same amount, without changing their files.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/date", async (
            PhotoDateUpdateRequest request,
            PhotoDetailEditor editor,
            CancellationToken cancellationToken) =>
            request.PhotoIds is { Count: > 0 and <= MaximumPhotos }
                ? Results.Ok(new PhotosUpdatedResponse(
                    await editor.SetTakenAtAsync(request.PhotoIds, request.TakenAt, cancellationToken)))
                : Invalid($"List between 1 and {MaximumPhotos} photos."))
            .WithName("SetPhotoDate")
            .WithSummary("Sets when photos were taken, without changing their files.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/place", async (
            PhotoPlaceUpdateRequest request,
            PhotoDetailEditor editor,
            CancellationToken cancellationToken) => {
                if (request.PhotoIds is not { Count: > 0 and <= MaximumPhotos }) {
                    return Invalid($"List between 1 and {MaximumPhotos} photos.");
                }
                var location = request is { Latitude: { } latitude, Longitude: { } longitude }
                    ? PhotoLocation.Recorded(latitude, longitude, null)
                    : null;
                return location is null && (request.Latitude is not null || request.Longitude is not null)
                    ? Invalid("Give a latitude between -90 and 90 and a longitude between -180 and 180.")
                    : Results.Ok(new PhotosUpdatedResponse(
                        await editor.SetLocationAsync(
                            request.PhotoIds, location, request.OnlyMissing && location is not null, cancellationToken)));
            })
            .WithName("SetPhotoPlace")
            .WithSummary("Sets where photos were taken, without changing their files.")
            .Produces<PhotosUpdatedResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapGet("/place-suggestion/{id:guid}", async (
            Guid id,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            PhotoMapService map,
            CancellationToken cancellationToken) =>
            Results.Ok(await map.SuggestPlaceAsync(id, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken)))
            .WithName("SuggestPhotoPlace")
            .WithSummary("Guesses where a photo was taken from the photo with a place taken closest in time.")
            .Produces<PhotoPlaceSuggestion>();

        return photos;
    }

    private static bool IsGrouped(PhotoReviewList list) => list is PhotoReviewList.Similar or PhotoReviewList.Duplicates;

    private static bool IsShift(int minutes) => TimeSpan.FromMinutes(minutes).Duration() <= PhotoDetailEditor.MaximumShift;

    private static PhotoQuery Query(IReadOnlyList<Guid>? excluded, bool? hideNsfw, HttpContext httpContext) => new() {
        HideNsfw = NsfwVisibility.ShouldHide(hideNsfw, httpContext),
        ExcludedPhotoIds = excluded ?? []
    };

    private static IResult Invalid(string message) =>
        Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, message));
}
