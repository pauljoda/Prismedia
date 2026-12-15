using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Entities;

/// <summary>Result of a pin edit. An absent pin without a validation error means it was not found.</summary>
public sealed record SearchPinEdit(SearchPin? Pin, string? Error = null);

/// <summary>Names and validates saved searches without persisting media or account permissions.</summary>
public sealed class SearchPinService(ISearchPinStore store) {
    private static readonly HashSet<string> SearchableKinds = EntityKindRegistry.All
        .Where(definition => definition.Search is not null)
        .Select(definition => definition.Code)
        .ToHashSet(StringComparer.Ordinal);
    private const string InvalidName = "Enter a plain text name of 1 to 60 characters.";

    /// <summary>Returns the current user's shelves in the order they were pinned.</summary>
    public Task<IReadOnlyList<SearchPin>> ListAsync(CancellationToken cancellationToken) =>
        store.ListAsync(cancellationToken);

    /// <summary>Saves the supplied search after checking every filter, or returns its validation error.</summary>
    public async Task<SearchPinEdit> CreateAsync(CreateSearchPinRequest request, CancellationToken cancellationToken) {
        if (ValidName(request.Name) is not { } name) return new(null, InvalidName);
        var criteria = request.Criteria;
        if (criteria?.Query is null || criteria.Kinds is null) return new(null, "Provide the search text and kinds.");

        var query = criteria.Query.Trim();
        if (query.Length == 1 || query.Contains('\0')) return new(null, "Use plain search text of at least two characters.");
        if (criteria.Kinds.Any(kind => !SearchableKinds.Contains(kind)) ||
            criteria.RatingMin is < 1 or > 5 || criteria.DurationMaxSeconds is <= 0 ||
            criteria.Status is not null && !criteria.Status.TryDecodeAs<EntityListStatus>(out _) ||
            criteria.LibraryRootId == Guid.Empty || criteria.RelationIds?.Contains(Guid.Empty) == true) {
            return new(null, "One or more search filters are invalid.");
        }

        var kinds = criteria.Kinds.Distinct().ToArray();
        var relations = criteria.RelationIds?.Distinct().ToArray();
        var allKinds = kinds.Length == 0 || kinds.Length == SearchableKinds.Count;
        if (query.Length == 0 && allKinds && criteria.RatingMin is null && criteria.Favorite != true &&
            criteria.Organized is null && criteria.HasFile is null && criteria.Status is null &&
            criteria.LibraryRootId is null && criteria.DurationMaxSeconds is null && relations is not { Length: > 0 }) {
            return new(null, "Enter a search or choose a filter before pinning.");
        }

        var normalized = criteria with {
            Query = query,
            Kinds = allKinds ? [] : kinds,
            Favorite = criteria.Favorite == true ? true : null,
            Status = criteria.Status?.DecodeAs<EntityListStatus>().ToCode(),
            RelationIds = relations is { Length: > 0 } ? relations : null
        };
        return new(await store.CreateAsync(name, normalized, cancellationToken));
    }

    /// <summary>Renames the given private pin or returns an error for an invalid name.</summary>
    public async Task<SearchPinEdit> RenameAsync(Guid id, RenameSearchPinRequest request, CancellationToken cancellationToken) =>
        ValidName(request.Name) is { } name
            ? new(await store.RenameAsync(id, name, cancellationToken))
            : new(null, InvalidName);

    /// <summary>Unpins the given search without changing the underlying library.</summary>
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        store.DeleteAsync(id, cancellationToken);

    private static string? ValidName(string? input) =>
        input?.Trim() is { Length: >= 1 and <= 60 } name && !name.Any(char.IsControl) ? name : null;
}
