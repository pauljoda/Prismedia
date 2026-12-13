using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Prismedia.Application.Photos;
using Prismedia.Application.Places;
using Prismedia.Contracts.Places;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints;

/// <summary>The map and the names on it. Both ship with the server, so photo locations never leave it.</summary>
internal static class PlaceEndpoints {
    private const string TileContentType = "application/vnd.mapbox-vector-tile";

    /// <summary>Tiles only change with a new version of the server.</summary>
    private const string TileCaching = "private, max-age=604800";

    private const int DefaultResults = 8;
    private const int MaximumResults = 50;

    internal static IEndpointRouteBuilder MapPlaceEndpoints(this IEndpointRouteBuilder routes) {
        routes.MapGet("/api/places", (
            [FromQuery] string? query,
            [FromQuery] int? limit,
            PhotoMapService map) =>
            Results.Ok(map.SearchPlaces(query ?? string.Empty, Math.Clamp(limit ?? DefaultResults, 1, MaximumResults))))
            .WithTags("Places")
            .WithName("SearchPlaces")
            .WithSummary("Finds towns by name, optionally followed by a comma and their region or country.")
            .Produces<PlaceSearchResponse>();

        routes.MapGet("/api/map/{layer}/{zoom:int}/{column:int}/{row:int}", (
            string layer,
            int zoom,
            int column,
            int row,
            HttpContext httpContext,
            IMapTileStore tiles) => {
                if (!layer.TryDecodeAs<MapLayer>(out var requested)) {
                    return Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "The map has no such layer."));
                }
                httpContext.Response.Headers.CacheControl = TileCaching;
                // Most of the world is open sea, which has nothing to draw.
                if (tiles.Read(requested, zoom, column, row) is not { } tile) return Results.NoContent();
                httpContext.Response.Headers[HeaderNames.ContentEncoding] = "gzip";
                return Results.Bytes(tile, TileContentType);
            })
            .WithTags("Places")
            .WithName("GetMapTile")
            .WithSummary("Gets one vector tile of the map.")
            .Produces(StatusCodes.Status200OK, contentType: TileContentType)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        return routes;
    }
}
