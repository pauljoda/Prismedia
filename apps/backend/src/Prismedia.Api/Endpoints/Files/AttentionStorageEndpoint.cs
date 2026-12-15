using Prismedia.Api.Security;
using Prismedia.Application.Files;
using Prismedia.Contracts.Files;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Administrator overview of library folders that need a storage check.</summary>
internal static class AttentionStorageEndpoint {
    internal static void MapAttentionStorageEndpoint(this IEndpointRouteBuilder routes) {
        routes.MapGet("/api/attention/storage", async (
            bool? hideNsfw,
            HttpContext context,
            IAttentionStorageReader reader,
            CancellationToken cancellationToken) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await reader.ListAsync(NsfwVisibility.ShouldHide(hideNsfw, context), cancellationToken));
        })
            .RequireAdmin()
            .WithTags("Attention")
            .WithName("GetAttentionStorage")
            .WithSummary("List inaccessible roots and paused file removals.")
            .Produces<IReadOnlyList<AttentionStorageIssue>>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);

        routes.MapPost("/api/attention/storage/{rootId:guid}/retry", async (
            Guid rootId, bool? hideNsfw, HttpContext context, FilesService files, CancellationToken token) =>
            FilesEndpoints.ToResult(await FilesEndpoints.RunAsync(() => files.RetryStorageScanAsync(
                rootId, NsfwVisibility.ShouldHide(hideNsfw, context), token))))
            .RequireAdmin()
            .WithTags("Attention")
            .WithName("RetryAttentionStorage")
            .WithSummary("Queue ordinary scans of a library with paused removals, retaining storage checks.")
            .Produces<FileOperationResponse>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);
    }
}
