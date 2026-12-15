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
            .WithSummary("List unavailable or unexpectedly empty library folders.")
            .Produces<IReadOnlyList<AttentionStorageIssue>>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);
    }
}
