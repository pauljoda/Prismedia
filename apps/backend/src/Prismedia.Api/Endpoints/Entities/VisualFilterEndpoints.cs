using Prismedia.Api.Security;
using Prismedia.Application.Entities;
using Prismedia.Application.Videos;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Shared library picture settings and visibility-scoped preview sources.</summary>
internal static class VisualFilterEndpoints {
    internal static void MapVisualFilterEndpoints(this RouteGroupBuilder group) {
        var filters = group.MapGroup("/{entityId:guid}/visual-filters");
        filters.MapGet("/", async (Guid entityId, bool? hideNsfw, HttpContext context,
            IVisualFilterStore store, CancellationToken token) =>
            Result(context, await store.GetAsync(entityId, NsfwVisibility.ShouldHide(hideNsfw, context), token)))
            .WithName("GetVisualFilters")
            .WithSummary("Get local and inherited picture adjustments for this item.")
            .Produces<VisualFilterState>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        filters.MapPut("/", async (Guid entityId, VisualFilterAdjustments request, bool? hideNsfw,
            HttpContext context, VisualFilterService service, CancellationToken token) => {
            try {
                return Result(context, await service.SetAsync(entityId, request, NsfwVisibility.ShouldHide(hideNsfw, context), token));
            } catch (ArgumentOutOfRangeException) {
                return Invalid("Hue must be between -180 and 180. All other adjustments must be between -100 and 100.");
            }
        })
            .RequireAdmin()
            .WithName("PutVisualFilters")
            .WithSummary("Replace this item's picture adjustments. All zeroes explicitly select the original picture.")
            .Produces<VisualFilterState>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        filters.MapDelete("/", async (Guid entityId, bool? hideNsfw, HttpContext context,
            VisualFilterService service, CancellationToken token) =>
            Result(context, await service.SetAsync(entityId, null, NsfwVisibility.ShouldHide(hideNsfw, context), token)))
            .RequireAdmin()
            .WithName("DeleteVisualFilters")
            .WithSummary("Remove only this item's picture settings and restore inheritance.")
            .Produces<VisualFilterState>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        filters.MapGet("/frame", async (Guid entityId, double seconds, bool? hideNsfw,
            HttpContext context, IPictureFrameReader reader, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            if (!double.IsFinite(seconds) || seconds < 0) return Invalid("Choose a valid preview position.");
            var frame = await reader.ReadAsync(entityId, seconds, NsfwVisibility.ShouldHide(hideNsfw, context), token);
            return frame is null ? Results.NotFound() : Results.File(frame, "image/jpeg");
        })
            .RequireAdmin()
            .WithName("GetVisualFilterFrame")
            .WithSummary("Preview one video frame without starting playback or recording progress.")
            .Produces<byte[]>(StatusCodes.Status200OK, "image/jpeg")
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound);

        filters.MapGet("/sources", async (Guid entityId, string? search, int? offset, int? limit, bool? hideNsfw,
            HttpContext context, IVisualFilterStore store, CancellationToken token) => {
            if (offset < 0 || limit is < 1 or > 100 || search?.Length > 256 || search?.Contains('\0') == true)
                return Invalid("Use a non-negative offset, a limit of 1 to 100 and at most 256 characters of plain search text.");
            return Result(context, await store.SourcesAsync(entityId, NsfwVisibility.ShouldHide(hideNsfw, context),
                search?.Trim(), offset ?? 0, limit ?? 30, token));
        })
            .WithName("ListVisualFilterSources")
            .WithSummary("List visible episodes or images available for previewing a container's adjustments.")
            .Produces<VisualFilterSourcePage>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);
    }

    private static IResult Invalid(string message) => Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, message));

    private static IResult Result<T>(HttpContext context, T? value) where T : class {
        context.Response.Headers.CacheControl = "private, no-store";
        return value is null
            ? Results.NotFound(new ApiProblem(ApiProblemCodes.EntityNotFound, "No supported item found."))
            : Results.Ok(value);
    }
}
