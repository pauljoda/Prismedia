using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;

namespace Prismedia.Api.Endpoints;

internal static class PersonalDiscoveryEndpoint {
    internal static RouteGroupBuilder MapPersonalDiscoveryEndpoint(this RouteGroupBuilder group) {
        group.MapGet("/personal-discovery", async (
            bool? hideNsfw, HttpContext context, IPersonalDiscoveryReader reader, CancellationToken cancellationToken) => {
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(await reader.DiscoverAsync(NsfwVisibility.ShouldHide(hideNsfw, context), cancellationToken));
            })
            .WithName("GetPersonalDiscovery")
            .WithSummary("Suggests titles from the current viewer's favorites and ratings.")
            .Produces<PersonalDiscovery>();
        return group;
    }
}
