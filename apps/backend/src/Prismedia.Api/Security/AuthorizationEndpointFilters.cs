using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Security;

/// <summary>
/// Endpoint-level authorization: <c>RequireAdmin()</c> on a route group or handler
/// rejects non-admin users with 403 <c>admin_required</c>. Authentication itself is
/// enforced earlier by the middleware; this filter only checks the resolved role.
/// </summary>
internal static class AuthorizationEndpointFilters {
    /// <summary>Restricts the endpoint(s) to admin users.</summary>
    internal static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(AdminOnlyEndpointMetadata.Instance).AddEndpointFilterFactory((_, next) => async context => {
            var user = context.HttpContext.GetCurrentUser();
            if (user is null) {
                return Results.Json(
                    new ApiProblem(ApiProblemCodes.AuthenticationRequired, "Authentication is required."),
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (user.Role != UserRole.Admin) {
                return Results.Json(
                    new ApiProblem(ApiProblemCodes.AdminRequired, "Administrator access is required."),
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(context);
        });

    /// <summary>Restricts the endpoint(s) to admins or members who may create libraries.</summary>
    internal static TBuilder RequireLibraryCreation<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilterFactory((_, next) => async context => {
            var user = context.HttpContext.GetCurrentUser();
            if (user is null) {
                return Results.Json(
                    new ApiProblem(ApiProblemCodes.AuthenticationRequired, "Authentication is required."),
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (user.Role != UserRole.Admin && !user.CanCreateLibraries) {
                return Results.Json(
                    new ApiProblem(ApiProblemCodes.AdminRequired, "You do not have permission to add to libraries."),
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(context);
        });

    /// <summary>Restricts the endpoint(s) to admins or members granted content-request access.</summary>
    internal static TBuilder RequireRequestPermission<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(RequestPermissionEndpointMetadata.Instance).AddEndpointFilterFactory((_, next) => async context => {
            var user = context.HttpContext.GetCurrentUser();
            if (user is null) {
                return Results.Json(
                    new ApiProblem(ApiProblemCodes.AuthenticationRequired, "Authentication is required."),
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (user.Role != UserRole.Admin && !user.CanRequestContent) {
                return Results.Json(
                    new ApiProblem(
                        ApiProblemCodes.RequestPermissionRequired,
                        "Content request access is required."),
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(context);
        });
}

/// <summary>Marks an endpoint that only administrators may call, so the assistant can tell before trying.</summary>
internal sealed class AdminOnlyEndpointMetadata {
    internal static readonly AdminOnlyEndpointMetadata Instance = new();
}

/// <summary>Marks an endpoint that needs permission to request content.</summary>
internal sealed class RequestPermissionEndpointMetadata {
    internal static readonly RequestPermissionEndpointMetadata Instance = new();
}

/// <summary>
/// Marks an endpoint that only looks something up although its HTTP method suggests a change, so the
/// assistant reads it directly instead of asking for approval. Never add it to an endpoint that saves,
/// starts or removes anything.
/// </summary>
internal sealed class LookupEndpointMetadata {
    internal static readonly LookupEndpointMetadata Instance = new();
}

/// <summary>These endpoints use dedicated tools or require private input outside chat.</summary>
internal sealed class ExcludeFromAssistantCatalog {
    internal static readonly ExcludeFromAssistantCatalog Instance = new();
}
