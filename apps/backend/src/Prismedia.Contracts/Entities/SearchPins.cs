using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Entities;

/// <summary>
/// Search choices to reapply under the current viewer's access when loading a Home shelf.
/// An empty kind list includes every searchable kind. No results, visibility overrides or cursors are saved.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SearchPinCriteria(
    string Query,
    string[] Kinds,
    int? RatingMin = null,
    bool? Favorite = null,
    bool? Organized = null,
    bool? HasFile = null,
    string? Status = null,
    Guid? LibraryRootId = null,
    int? DurationMaxSeconds = null,
    Guid[]? RelationIds = null);

/// <summary>A named, private search pinned to the current user's Home page.</summary>
public sealed record SearchPin(Guid Id, string Name, SearchPinCriteria Criteria);

/// <summary>Names a search and saves its inputs for the signed-in user.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateSearchPinRequest(string Name, SearchPinCriteria Criteria);

/// <summary>Changes only the label, keeping the original search and order.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RenameSearchPinRequest(string Name);
