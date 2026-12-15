using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Manage the authenticated user's private searches on Home.</summary>
internal static class SearchPinEndpoints {
    internal static void MapSearchPinEndpoints(this IEndpointRouteBuilder routes) {
        var group = routes.MapGroup("/api/search-pins").WithTags("Search pins");

        group.MapGet("/", async (HttpContext context, SearchPinService pins, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await pins.ListAsync(token));
        })
            .WithName("ListSearchPins")
            .WithSummary("List my pinned searches in creation order.")
            .Produces<IReadOnlyList<SearchPin>>();

        group.MapPost("/", async (CreateSearchPinRequest request, SearchPinService pins, CancellationToken token) =>
            EditResult(await pins.CreateAsync(request, token), created: true))
            .WithName("CreateSearchPin")
            .WithSummary("Pin a live search to my Home page.")
            .Produces<SearchPin>(StatusCodes.Status201Created)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPatch("/{id:guid}", async (Guid id, RenameSearchPinRequest request, SearchPinService pins, CancellationToken token) =>
            EditResult(await pins.RenameAsync(id, request, token), created: false))
            .WithName("RenameSearchPin")
            .WithSummary("Rename one of my pinned searches.")
            .Produces<SearchPin>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}", async (Guid id, SearchPinService pins, CancellationToken token) =>
            await pins.DeleteAsync(id, token) ? Results.NoContent() : Missing())
            .WithName("DeleteSearchPin")
            .WithSummary("Remove a pinned search from my Home page.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
    }

    private static IResult EditResult(SearchPinEdit result, bool created) {
        if (result.Error is { } error) return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error));
        if (result.Pin is not { } pin) return Missing();
        return created ? Results.Created($"/api/search-pins/{pin.Id}", pin) : Results.Ok(pin);
    }

    private static IResult Missing() => Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "Pinned search not found."));
}
