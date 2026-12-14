using Microsoft.AspNetCore.Mvc;
using Prismedia.Api.Security;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.System;
using Prismedia.Domain.Media;

namespace Prismedia.Api.Endpoints;

/// <summary>Photos arranged by where they were taken, and the trips they tell of.</summary>
internal static class PhotoMapEndpoints {
    private const int MaximumTitleLength = 200;

    internal static RouteGroupBuilder MapPhotoMapEndpoints(this RouteGroupBuilder photos) {
        photos.MapGet("/map", async (
            [AsParameters] PhotoParameters filters,
            HttpContext httpContext,
            PhotoMapService map,
            CancellationToken cancellationToken) =>
            Results.Ok(await map.GetOverviewAsync(filters.ToQuery(httpContext), cancellationToken)))
            .WithName("GetPhotoMap")
            .WithSummary("Counts the photos that have a place, by day, and gets the area around them.")
            .Produces<PhotoMapOverview>();

        photos.MapGet("/map/places", async (
            [AsParameters] PhotoParameters filters,
            [FromQuery] int zoom,
            [FromQuery] string? view,
            HttpContext httpContext,
            PhotoMapService map,
            CancellationToken cancellationToken) =>
            Results.Ok(await map.GetPlacesAsync(
                filters.ToQuery(httpContext), zoom, GeoArea.Parse(view) ?? GeoArea.World, cancellationToken)))
            .WithName("ListPhotoMapPlaces")
            .WithSummary("Groups photos into one marker for each place that can be told apart at a zoom level.")
            .Produces<PhotoMapPlacesResponse>();

        photos.MapGet("/trips", async (
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            PhotoTripService trips,
            CancellationToken cancellationToken) =>
            Results.Ok(await trips.ListAsync(NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken)))
            .WithName("ListPhotoTrips")
            .WithSummary("Lists stays away from home, newest first.")
            .Produces<PhotoTripsResponse>();

        photos.MapPost("/trips/album", async (
            PhotoTripAlbumRequest request,
            [FromQuery] bool? hideNsfw,
            HttpContext httpContext,
            PhotoTripService trips,
            CancellationToken cancellationToken) => {
                if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > MaximumTitleLength) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid, $"Give a title of up to {MaximumTitleLength} characters."));
                }
                var album = await trips.MakeAlbumAsync(
                    request with { Title = request.Title.Trim() },
                    NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    cancellationToken);
                return album is { } id
                    ? Results.Ok(new PhotoTripAlbumResponse(id))
                    : Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "There is no trip on these days."));
            })
            .WithName("CreatePhotoTripAlbum")
            .WithSummary("Makes an album with the photos of a trip.")
            .Produces<PhotoTripAlbumResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        photos.MapPost("/trips/dismissal", async (
            PhotoTripDismissalRequest request,
            IPhotoTripStore trips,
            CancellationToken cancellationToken) => {
                if (request.FirstDay > request.LastDay) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid, "The first day must not come after the last."));
                }
                await trips.SetDismissedAsync(request.FirstDay, request.LastDay, request.Dismissed, cancellationToken);
                return Results.NoContent();
            })
            .WithName("SetPhotoTripDismissed")
            .WithSummary("Stops suggesting a trip as an album, or suggests it again.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        photos.MapPost("/trips/name", async (
            PhotoTripNameRequest request,
            IPhotoTripStore trips,
            CancellationToken cancellationToken) => {
                if (request.FirstDay > request.LastDay) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid, "The first day must not come after the last."));
                }
                var name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim();
                if (name?.Length > PlaceName.MaximumLength) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid, $"Give a name of up to {PlaceName.MaximumLength} characters."));
                }
                await trips.SetNameAsync(request.FirstDay, request.LastDay, name, cancellationToken);
                return Results.NoContent();
            })
            .WithName("RenamePhotoTrip")
            .WithSummary("Names a trip for the current user, or goes back to the name made from its places.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        return photos;
    }
}
