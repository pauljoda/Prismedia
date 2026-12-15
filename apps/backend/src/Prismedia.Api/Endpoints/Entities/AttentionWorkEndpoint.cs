using Prismedia.Api.Security;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.System;

namespace Prismedia.Api.Endpoints;

/// <summary>Provides read-only queue summaries for the administrator overview.</summary>
internal static class AttentionWorkEndpoint {
    internal static void MapAttentionWorkEndpoint(this IEndpointRouteBuilder routes) {
        routes.MapGet("/api/attention/work", async (
            bool? hideNsfw, HttpContext context, IAttentionWorkReader reader, CancellationToken cancellationToken) => {
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await reader.ReadAsync(NsfwVisibility.ShouldHide(hideNsfw, context), cancellationToken));
        })
            .RequireAdmin()
            .WithTags("Attention")
            .WithName("GetAttentionWork")
            .WithSummary("Count metadata decisions, failed downloads and imports needing review.")
            .Produces<AttentionWork>()
            .Produces<ApiProblem>(StatusCodes.Status403Forbidden);
    }
}
