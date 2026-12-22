using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Requests;
using Prismedia.Contracts.System;
using Prismedia.Api.Security;

namespace Prismedia.Api.Endpoints;

public static class RequestEndpoints {
    public static RouteGroupBuilder MapRequestEndpoints(this IEndpointRouteBuilder routes) {
        var group = routes.MapGroup("/api/requests")
            .WithTags("Requests")
            .RequireRequestPermission();

        group.MapPost("/search", async (
            RequestPluginSearchRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestPluginSearchService search,
            CancellationToken cancellationToken) => {
                try {
                    return Results.Ok(await search.SearchAsync(
                        request,
                        NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                        cancellationToken));
                } catch (RequestSearchValidationException ex) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, ex.Message));
                }
            })
            .WithName("SearchRequestsByPlugin").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Searches one selected metadata plugin using the fields declared by its manifest schema.")
            .Produces<RequestSearchResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapPost("/review", async (
            RequestReviewRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            IRequestReviewPreparationService reviews,
            CancellationToken cancellationToken) => {
                if (string.IsNullOrWhiteSpace(request.PluginId)
                    || request.ExternalIdentity is null
                    || RequestKindRegistry.Find(request.Kind) is null) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid,
                        "A known request kind and plugin id are required."));
                }

                var review = await reviews.StartAsync(
                    request,
                    NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    cancellationToken);
                return review is null
                    ? Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "Request review was not found."))
                    : Results.Ok(review);
            })
            .WithName("ReviewRequest").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Gets the core plugin proposal immediately and starts progressive child and relationship identification.")
            .Produces<RequestReviewResponse>()
            .Produces<ApiProblem>(StatusCodes.Status502BadGateway)
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapGet("/review/{reviewId:guid}", (
            Guid reviewId,
            IRequestReviewPreparationService reviews) =>
                reviews.Get(reviewId) is { } review
                    ? Results.Ok(review)
                    : Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "Request review was not found.")))
            .WithName("GetRequestReview")
            .WithSummary("Gets the latest progressively enriched request-review proposal snapshot.")
            .Produces<RequestReviewResponse>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/review-entity", async (
            RequestEntityReviewRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestEntityReviewService reviews,
            CancellationToken cancellationToken) => {
                if (request.EntityId == Guid.Empty || RequestKindRegistry.Find(request.Kind) is null) {
                    return Results.BadRequest(new ApiProblem(
                        ApiProblemCodes.RequestInvalid,
                        "A valid entity id and known request kind are required."));
                }

                var review = await reviews.ReviewAsync(
                    request,
                    NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                    cancellationToken);
                return review is null
                    ? Results.NotFound(new ApiProblem(
                        ApiProblemCodes.NotFound,
                        "No installed plugin could review this entity's persistent identities."))
                    : Results.Ok(review);
            })
            .WithName("ReviewEntityRequest").WithMetadata(LookupEndpointMetadata.Instance)
            .WithSummary("Gets a canonical request proposal for an existing entity by routing its persistent identities through capable plugins.")
            .Produces<RequestReviewResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/commit", async (
            RequestCommitRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                if (string.IsNullOrWhiteSpace(request.ExternalId)) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "A provider-qualified external id is required."));
                }

                var descriptor = RequestKindRegistry.Find(request.Kind);
                if (descriptor is null || !descriptor.Committable) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "This kind can't be requested yet."));
                }

                // A container commit needs either an explicit child selection or a monitoring preset that
                // derives one (Future/None legitimately select nothing now — the container watch handles
                // the rest). Only an empty selection with no preset is a mistake to reject.
                if (descriptor.IsContainer && request.SelectedChildIds.Count == 0 && request.Preset is null) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Select at least one item to request, or choose a monitoring preset."));
                }

                try {
                    var response = await commits.CommitAsync(request, NsfwVisibility.ShouldHide(hideNsfw, httpContext), cancellationToken);
                    return response is null
                        ? Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "The requested item could not be resolved from its provider."))
                        : Results.Ok(response);
                } catch (ExternalIdentityAmbiguityException ex) {
                    return ExternalIdentityConflict(ex);
                } catch (RequestCommitValidationException ex) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, ex.Message));
                }
            })
            .WithName("CommitRequest").WithMetadata(ExcludeFromAssistantCatalog.Instance)
            .WithSummary("Commits a reviewed request: creates the wanted library entities for the picked items up front and starts one acquisition per requested book.")
            .Produces<RequestCommitResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/commit-reviewed", async (
            ReviewedRequestCommitRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                try {
                    var response = await commits.CommitReviewedAsync(
                        request,
                        NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                        cancellationToken);
                    return response is null
                        ? Results.NotFound(new ApiProblem(
                            ApiProblemCodes.NotFound,
                            "The reviewed item could not be re-resolved through its selected plugin."))
                        : Results.Ok(response);
                } catch (RequestCommitValidationException ex) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, ex.Message));
                } catch (RequestProposalChangedException ex) {
                    return Results.Conflict(new ApiProblem(ApiProblemCodes.RequestProposalChanged, ex.Message));
                } catch (ExternalIdentityAmbiguityException ex) {
                    return ExternalIdentityConflict(ex);
                }
            })
            .WithName("CommitReviewedRequest").WithMetadata(ExcludeFromAssistantCatalog.Instance)
            .WithSummary("Commits the metadata selection and complete review confirmed by the client; legacy clients retain revision validation.")
            .Produces<RequestCommitResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/prepare-managed-movie", async (
            ReviewedRequestCommitRequest request, ReviewedWantedMovieService service, CancellationToken token) => {
                try { return Results.Ok(await service.PrepareAsync(request, token)); }
                catch (RequestCommitValidationException error) { return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error.Message)); }
                catch (ExternalIdentityAmbiguityException error) { return ExternalIdentityConflict(error); }
            })
            .RequireAdmin()
            .WithName("PrepareManagedMovie")
            .WithSummary("Saves a reviewed wanted movie without native acquisition, before a separate external-manager request.")
            .Produces<PreparedWantedMovieResponse>().Produces<ApiProblem>(400).Produces<ApiProblem>(409);

        group.MapPost("/prepare-managed-book", async (
            ReviewedRequestCommitRequest request, ReviewedWantedBookService service, CancellationToken token) => {
                try { return Results.Ok(await service.PrepareAsync(request, token)); }
                catch (RequestCommitValidationException error) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error.Message));
                }
                catch (ExternalIdentityAmbiguityException error) { return ExternalIdentityConflict(error); }
            })
            .RequireAdmin()
            .WithName("PrepareManagedBook")
            .WithSummary("Saves one reviewed Book work before a rendition-specific connected-manager choice.")
            .Produces<PreparedWantedBookResponse>().Produces<ApiProblem>(400).Produces<ApiProblem>(409);

        group.MapPost("/prepare-managed-series", async (
            ReviewedRequestCommitRequest request, ReviewedWantedSeriesService service, CancellationToken token) => {
                try { return Results.Ok(await service.PrepareAsync(request, token)); }
                catch (RequestCommitValidationException error) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, error.Message));
                }
                catch (ExternalIdentityAmbiguityException error) { return ExternalIdentityConflict(error); }
            })
            .RequireAdmin()
            .WithName("PrepareManagedSeries")
            .WithSummary("Saves a finite reviewed episode selection without native acquisition or monitoring, before a separate external-manager request.")
            .Produces<PreparedWantedSeriesResponse>().Produces<ApiProblem>(400).Produces<ApiProblem>(409);

        group.MapPost("/commit-entity", async (
            RequestEntityCommitRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                try {
                    var response = await commits.RequestEntityAsync(
                        request.EntityId,
                        NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                        cancellationToken,
                        new Prismedia.Application.Acquisition.AcquisitionTargeting(request.TargetLibraryRootId, request.ProfileId),
                        request.BookRendition);
                    return response is null
                        ? Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "The entity could not be requested — it may be gone, not a requestable kind, or unresolvable from its providers."))
                        : Results.Ok(response);
                } catch (ExternalIdentityAmbiguityException ex) {
                    return ExternalIdentityConflict(ex);
                }
            })
            .WithName("CommitEntityRequest")
            .WithSummary("Requests an existing library entity (a wanted placeholder's Search-for-release): the server resolves its provider identity and starts the auto-grabbing acquisition.")
            .Produces<RequestCommitResponse>()
            .Produces<ApiProblem>(StatusCodes.Status404NotFound)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/commit-book-renditions", async (
            RequestBookRenditionsCommitRequest request,
            bool? hideNsfw,
            HttpContext httpContext,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                try {
                    var response = await commits.RequestBookRenditionsAsync(
                        request,
                        NsfwVisibility.ShouldHide(hideNsfw, httpContext),
                        cancellationToken);
                    return response is null
                        ? Results.NotFound(new ApiProblem(ApiProblemCodes.NotFound, "The Book was not found."))
                        : Results.Ok(response);
                } catch (RequestCommitValidationException ex) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, ex.Message));
                }
            })
            .WithName("CommitBookRenditionsRequest")
            .WithSummary("Requests selected ebook and audiobook renditions of one Book with separate outcomes.")
            .Produces<RequestCommitResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        group.MapPost("/commit-missing-children", async (
            MissingChildrenCommitRequest request,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                try {
                    var (covered, missing) = await commits.RequestMissingChildrenAsync(request.EntityId, cancellationToken);
                    return Results.Ok(new MissingChildrenCommitResponse(covered, missing));
                } catch (ExternalIdentityAmbiguityException ex) {
                    return ExternalIdentityConflict(ex);
                }
            })
            .WithName("CommitMissingChildrenRequest")
            .WithSummary("Requests every still-wanted child under an entity — a season's missing episodes — each as its own monitored, auto-grabbing acquisition.")
            .Produces<MissingChildrenCommitResponse>()
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/remove-wanted", async (
            WantedRemovalRequest request,
            RequestCommitService commits,
            CancellationToken cancellationToken) => {
                if (request.EntityIds.Count == 0) {
                    return Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Select at least one wanted item to remove."));
                }

                var outcome = await commits.RemoveWantedAsync(request.EntityIds, cancellationToken);
                if (request.EntityIds.Distinct().Take(2).Count() == 1
                    && outcome.Failures.Count == 1) {
                    return Results.Conflict(new ApiProblem(
                        ApiProblemCodes.EntityDeletionConflict,
                        outcome.Failures[0].Message));
                }

                return Results.Ok(outcome);
            })
            .RequireAdmin()
            .WithName("RemoveWanted")
            .WithSummary("Removes wanted placeholders: deletes each (tearing down in-flight downloads) and blacklists it from discovery; requesting it again later clears the blacklist entry.")
            .Produces<WantedRemovalResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest)
            .Produces<ApiProblem>(StatusCodes.Status409Conflict);

        group.MapPost("/sync-container", async (
            RequestEntityCommitRequest request,
            MonitorService monitors,
            CancellationToken cancellationToken) => {
                // Queue the manual counterpart to the sequential background drainer. The exact Entity target keeps this
                // request fast and prevents an unrelated monitored item's metadata failure blocking it.
                if (!await monitors.ScheduleEntitySearchNowAsync(request.EntityId, cancellationToken)) {
                    return Results.NotFound(new ApiProblem(
                        ApiProblemCodes.NotFound,
                        "The container does not have an active monitor to check."));
                }

                return Results.NoContent();
            })
            .RequireAdmin()
            .WithName("SyncContainerRequest")
            .WithSummary("Queues an immediate provider re-sync for one monitored container Entity, surfacing newly discovered children as wanted placeholders.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiProblem>(StatusCodes.Status404NotFound);

        return group;
    }

    private static IResult ExternalIdentityConflict(ExternalIdentityAmbiguityException exception) =>
        Results.Conflict(new ApiProblem(ApiProblemCodes.ExternalIdentityAmbiguous, exception.Message));
}
