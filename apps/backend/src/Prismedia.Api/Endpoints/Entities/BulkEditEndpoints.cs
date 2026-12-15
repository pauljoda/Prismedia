using Prismedia.Api.Security;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Administrator-only bulk curation. Every item is individually previewed, applied and reversible.</summary>
internal static class BulkEditEndpoints {
    internal static void MapBulkEditEndpoints(this RouteGroupBuilder group) {
        var edits = group.MapGroup("/bulk-edit").RequireAdmin();
        edits.MapPost("/preview", async (PreviewBulkEditRequest request, bool? hideNsfw, HttpContext context,
            IBulkEditStore store, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            if (!BulkEditValidation.IsValid(request)) return Invalid();
            return Results.Ok(await store.PreviewAsync(request, NsfwVisibility.ShouldHide(hideNsfw, context), token));
        })
            .WithName("PreviewBulkEdit")
            .WithSummary("Preview tag and organization changes for up to 200 media items.")
            .Produces<BulkEditPreview>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);

        edits.MapPost("/apply", async (ApplyBulkEditRequest request, bool? hideNsfw, HttpContext context,
            IBulkEditStore store, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            if (!BulkEditValidation.IsValid(request)) return Invalid();
            return Results.Ok(await store.ApplyAsync(request, NsfwVisibility.ShouldHide(hideNsfw, context), token));
        })
            .WithName("ApplyBulkEdit")
            .WithSummary("Apply a previewed edit to one unchanged item.")
            .Produces<BulkEditResult>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);

        edits.MapPost("/undo", async (UndoBulkEditRequest request, bool? hideNsfw, HttpContext context,
            IBulkEditStore store, CancellationToken token) => {
            context.Response.Headers.CacheControl = "private, no-store";
            if (!BulkEditValidation.IsValid(request)) return Invalid();
            return Results.Ok(await store.UndoAsync(request, NsfwVisibility.ShouldHide(hideNsfw, context), token));
        })
            .WithName("UndoBulkEdit")
            .WithSummary("Undo my edit to an item that has not changed since.")
            .Produces<BulkEditResult>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);
    }

    private static IResult Invalid() => Results.BadRequest(
        new ApiProblem(ApiProblemCodes.RequestInvalid, "Supply a valid edit with at most 200 distinct items and 200 distinct tags."));
}
