using Microsoft.AspNetCore.Mvc;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Endpoints;

internal static class EntityListEndpoint {
    internal static RouteGroupBuilder MapEntityListEndpoint(this RouteGroupBuilder group) {
        group.MapGet("/", async (
            [AsParameters] EntityListParameters request,
            HttpContext httpContext,
            IEntityReadService entities,
            CancellationToken cancellationToken) =>
            await ListAsync(request, httpContext, entities, cancellationToken))
            .WithName("ListEntities")
            .WithSummary("List Entities.")
            .Produces<EntityListResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        group.MapGet("/shelf", async (
            bool? dismissed,
            [AsParameters] EntityListParameters request,
            HttpContext httpContext,
            IEntityReadService entities,
            CancellationToken cancellationToken) =>
            await ShelfAsync(request, httpContext, entities, cancellationToken, dismissed))
            .WithName("ListEntityShelf")
            .WithSummary("List a compact, count-free Entity shelf.")
            .Produces<EntityShelfResponse>()
            .Produces<ApiProblem>(StatusCodes.Status400BadRequest);

        return group;
    }

    internal static async Task<IResult> ListAsync(
        EntityListParameters request,
        HttpContext httpContext,
        IEntityReadService entities,
        CancellationToken cancellationToken,
        string? requiredKind = null) {
        if (!TryBuildQuery(request, httpContext, requiredKind, out var query, out var error)) return error;
        return Results.Ok(await entities.ListAsync(query, cancellationToken));
    }

    internal static async Task<IResult> ShelfAsync(
        EntityListParameters request,
        HttpContext httpContext,
        IEntityReadService entities,
        CancellationToken cancellationToken,
        bool? dismissed = null) {
        if (!TryBuildQuery(request, httpContext, null, out var query, out var error)) return error;
        return Results.Ok(await entities.ListShelfAsync(query with { Dismissed = dismissed == true }, cancellationToken));
    }

    private static bool TryBuildQuery(
        EntityListParameters request,
        HttpContext httpContext,
        string? requiredKind,
        out EntityListQuery query,
        out IResult error) {
        query = new EntityListQuery();
        var kinds = requiredKind;
        if (kinds is null && !TryGetKinds(request.Kind, out kinds, out error)) return false;
        if (!TryGetKinds(request.LinkedSourceKinds, out var linkedSourceKinds, out error)) return false;
        if (request.LinkedSourceKinds is not null && linkedSourceKinds is null) {
            error = Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Specify at least one source kind."));
            return false;
        }
        if (!TryGetAcquisitionStatus(request.AcquisitionStatus, out var acquisitionStatus, out error) ||
            !TryGetOptionalCode(request.Sort, "sort", out EntityListSort? sort, out error) ||
            !TryGetOptionalCode(request.SortDirection, "sort direction", out EntitySortDirection? direction, out error)) {
            return false;
        }

        var status = EntityListQuery.ParseStatus(request.Status);
        if (request.Status is not null && status is null) {
            error = Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Unrecognized progress filter."));
            return false;
        }
        if (request.DurationMaxSeconds is <= 0) {
            error = Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Maximum duration must be positive."));
            return false;
        }

        HashSet<Guid>? relationIds = null;
        if (request.RelationIds is not null) {
            relationIds = [];
            foreach (var token in request.RelationIds.Split(',', StringSplitOptions.TrimEntries)) {
                if (!Guid.TryParse(token, out var id) || id == Guid.Empty) {
                    error = Results.BadRequest(new ApiProblem(ApiProblemCodes.RequestInvalid, "Invalid person or tag identifier."));
                    return false;
                }
                relationIds.Add(id);
            }
        }

        query = request.ToQuery(
            kinds, NsfwVisibility.ShouldHide(request.HideNsfw, httpContext), sort, direction,
            acquisitionStatus, status, relationIds) with { LinkedSourceKinds = linkedSourceKinds };
        return true;
    }

    private static bool TryGetKinds(string? value, out string? kinds, out IResult error) {
        kinds = null;
        error = Results.Empty;
        if (string.IsNullOrWhiteSpace(value)) {
            return true;
        }

        var resolvedKinds = new List<string>();
        foreach (var token in value.Split(',', StringSplitOptions.TrimEntries)) {
            if (!string.IsNullOrEmpty(token) && EntityKindRegistry.TryGet(token, out var resolved)) {
                var code = resolved.ToCode();
                if (!resolvedKinds.Contains(code, StringComparer.OrdinalIgnoreCase)) {
                    resolvedKinds.Add(code);
                }
                continue;
            }

            error = Results.BadRequest(new ApiProblem(
                ApiProblemCodes.InvalidEntityKind,
                $"Entity kind '{token}' is not recognized."));
            return false;
        }

        kinds = string.Join(',', resolvedKinds);
        return true;
    }

    private static bool TryGetAcquisitionStatus(
        string? value,
        out AcquisitionStatus? status,
        out IResult error) {
        status = null;
        error = Results.Empty;
        if (string.IsNullOrWhiteSpace(value)) {
            return true;
        }

        if (value.TryDecodeAs<AcquisitionStatus>(out var decoded)) {
            status = decoded;
            return true;
        }

        error = Results.BadRequest(new ApiProblem(
            ApiProblemCodes.RequestInvalid,
            $"Acquisition status '{value}' is not recognized."));
        return false;
    }

    private static bool TryGetOptionalCode<TValue>(
        string? value,
        string label,
        out TValue? decoded,
        out IResult error)
        where TValue : struct, Enum {
        decoded = null;
        error = Results.Empty;
        if (string.IsNullOrWhiteSpace(value)) {
            return true;
        }
        if (value.Trim().TryDecodeAs<TValue>(out var result)) {
            decoded = result;
            return true;
        }

        error = Results.BadRequest(new ApiProblem(
            ApiProblemCodes.RequestInvalid,
            $"Entity {label} '{value}' is not recognized."));
        return false;
    }
}

internal sealed record EntityListParameters {
    [FromQuery(Name = "kind")]
    public string? Kind { get; init; }

    [FromQuery(Name = "query")]
    public string? Query { get; init; }

    [FromQuery(Name = "cursor")]
    public string? Cursor { get; init; }

    [FromQuery(Name = "hideNsfw")]
    public bool? HideNsfw { get; init; }

    [FromQuery(Name = "limit")]
    public int? Limit { get; init; }

    [FromQuery(Name = "referencedBy")]
    public Guid? ReferencedBy { get; init; }

    [FromQuery(Name = "relationshipCode")]
    public string? RelationshipCode { get; init; }

    [FromQuery(Name = "sort")]
    public string? Sort { get; init; }

    [FromQuery(Name = "sortDirection")]
    public string? SortDirection { get; init; }

    [FromQuery(Name = "seed")]
    public int? Seed { get; init; }

    [FromQuery(Name = "favorite")]
    public bool? Favorite { get; init; }

    [FromQuery(Name = "organized")]
    public bool? Organized { get; init; }

    [FromQuery(Name = "ratingMin")]
    public int? RatingMin { get; init; }

    [FromQuery(Name = "ratingMax")]
    public int? RatingMax { get; init; }

    [FromQuery(Name = "unrated")]
    public bool? Unrated { get; init; }

    [FromQuery(Name = "status")]
    public string? Status { get; init; }

    [FromQuery(Name = "bookType")]
    public string? BookType { get; init; }

    [FromQuery(Name = "bookFormat")]
    public string? BookFormat { get; init; }

    [FromQuery(Name = "nsfw")]
    public bool? Nsfw { get; init; }

    [FromQuery(Name = "hasFile")]
    public bool? HasFile { get; init; }

    [FromQuery(Name = "engaged")]
    public bool? Engaged { get; init; }

    [FromQuery(Name = "orphaned")]
    public bool? Orphaned { get; init; }

    [FromQuery(Name = "wanted")]
    public bool? Wanted { get; init; }

    [FromQuery(Name = "acquisitionStatus")]
    public string? AcquisitionStatus { get; init; }

    [FromQuery(Name = "libraryRootId")]
    public Guid? LibraryRootId { get; init; }

    [FromQuery(Name = "durationMaxSeconds")]
    public int? DurationMaxSeconds { get; init; }

    [FromQuery(Name = "linkedSourceKinds")]
    public string? LinkedSourceKinds { get; init; }

    [FromQuery(Name = "relationIds")]
    public string? RelationIds { get; init; }

    public EntityListQuery ToQuery(
        string? kind,
        bool? hideNsfw,
        EntityListSort? sort,
        EntitySortDirection? sortDirection,
        AcquisitionStatus? acquisitionStatus,
        EntityListStatus? status,
        IReadOnlyCollection<Guid>? relationIds) => new() {
        Kind = kind,
        Query = Query,
        Cursor = Cursor,
        HideNsfw = hideNsfw,
        Limit = Limit,
        ReferencedBy = ReferencedBy,
        RelationshipCode = RelationshipCode,
        Sort = sort,
        SortDirection = sortDirection,
        Seed = Seed,
        Favorite = Favorite,
        Organized = Organized,
        RatingMin = RatingMin,
        RatingMax = RatingMax,
        Unrated = Unrated,
        Status = status?.ToCode(),
        BookType = BookType,
        BookFormat = BookFormat,
        Nsfw = Nsfw,
        HasFile = HasFile,
        Engaged = Engaged,
        Orphaned = Orphaned,
        Wanted = Wanted,
        AcquisitionStatus = acquisitionStatus,
        LibraryRootId = LibraryRootId,
        DurationMaxSeconds = DurationMaxSeconds,
        RelationIds = relationIds,
    };
}
