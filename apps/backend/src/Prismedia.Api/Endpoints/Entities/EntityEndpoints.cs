namespace Prismedia.Api.Endpoints;

public static class EntityEndpoints {
    public static IEndpointRouteBuilder MapEntityEndpoints(this IEndpointRouteBuilder routes) {
        var group = routes.MapGroup("/api/entities")
            .WithTags("Entities");

        group.MapEntityListEndpoint();
        group.MapPersonalDiscoveryEndpoint();
        group.MapBulkEditEndpoints();
        group.MapEntityDetailEndpoint();
        group.MapVisualFilterEndpoints();
        group.MapEntityMetadataFieldsEndpoint();
        group.MapEntityThumbnailEndpoint();
        group.MapEntityHoverImagesEndpoint();
        group.MapEntityChildrenEndpoint();
        group.MapEntityImageAssetEndpoint();
        group.MapEntityRatingEndpoint();
        group.MapEntityFlagsEndpoint();
        group.MapEntityFileEndpoint();
        group.MapEntityReaderEndpoints();
        group.MapEntityConsumptionEndpoint();
        group.MapEntityProgressEndpoint();
        group.MapEntityMarkerEndpoints();
        group.MapEntityRefreshEndpoint();
        group.MapEntityDeleteEndpoint();

        return routes;
    }
}
