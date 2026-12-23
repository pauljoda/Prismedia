using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Entities;

/// <summary>Relationship-edge metadata carried by the shared credits capability.</summary>
/// <param name="PersonId">Referenced person entity identifier.</param>
/// <param name="Role">Primary provider or domain role code, when known.</param>
/// <param name="Character">Primary character, credit subtitle, or contribution label, when known.</param>
/// <param name="Roles">
/// Every distinct role code linked to the person (e.g. director and writer). Contains
/// <paramref name="Role"/> first when one is known; editors must round-trip the full list so
/// secondary roles survive full-replace metadata saves.
/// </param>
/// <param name="Characters">
/// Every distinct character linked to the person. Contains <paramref name="Character"/> first
/// when one is known; editors must round-trip the full list.
/// </param>
public sealed record EntityCreditMetadata(
    Guid PersonId,
    string? Role,
    string? Character,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Characters);

/// <summary>
/// Backward-compatible name for the shared entity document contract used by existing application
/// and API consumers. New cross-cutting code should depend on <see cref="IEntityDocument"/> when it
/// needs the full detail envelope.
/// </summary>
public interface IEntityCard : IEntityDocument;

/// <summary>
/// Concrete shared Entity document returned by every Entity detail read. Additional
/// readable concepts are carried in <see cref="Capabilities"/>, never derived detail roots.
/// </summary>
public record EntityCard : IEntityCard {
    /// <inheritdoc />
    public required Guid Id { get; init; }

    /// <inheritdoc />
    public required EntityKind Kind { get; init; }

    /// <inheritdoc />
    public required string Title { get; init; }

    /// <inheritdoc />
    public required Guid? ParentEntityId { get; init; }

    /// <inheritdoc />
    public required int? SortOrder { get; init; }

    /// <inheritdoc />
    public bool HasSourceMedia { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<EntityCapability> Capabilities { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<EntityGroup> ChildrenByKind { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<EntityGroup> Relationships { get; init; }
}

/// <summary>
/// Query parameters for the shared entity list endpoint.
/// </summary>
public sealed record EntityListQuery {
    public string? Kind { get; init; }
    public string? Query { get; init; }
    public string? Cursor { get; init; }
    public bool? HideNsfw { get; init; }
    public int? Limit { get; init; }
    public Guid? ReferencedBy { get; init; }
    public string? RelationshipCode { get; init; }
    public EntityListSort? Sort { get; init; }
    public EntitySortDirection? SortDirection { get; init; }
    public int? Seed { get; init; }
    public bool? Favorite { get; init; }
    public bool? Organized { get; init; }
    public int? RatingMin { get; init; }
    public int? RatingMax { get; init; }
    public bool? Unrated { get; init; }
    public string? Status { get; init; }

    /// <summary>Only on the in-progress activity shelf, select dismissed items instead of active ones.</summary>
    public bool Dismissed { get; init; }
    public string? BookType { get; init; }
    public string? BookFormat { get; init; }
    public bool? Nsfw { get; init; }
    public bool? HasFile { get; init; }
    public bool? Engaged { get; init; }
    public bool? Orphaned { get; init; }

    /// <summary>Filters by the latest acquisition lifecycle state linked to the entity.</summary>
    public AcquisitionStatus? AcquisitionStatus { get; init; }

    /// <summary>Filters to wanted placeholders (true), or excludes them (false). Null includes both.</summary>
    public bool? Wanted { get; init; }

    /// <summary>Keeps entities that live in this library, including containers that hold something from it.</summary>
    public Guid? LibraryRootId { get; init; }

    /// <summary>Inclusive upper limit on a known, positive runtime, in seconds.</summary>
    public int? DurationMaxSeconds { get; init; }

    /// <summary>Every selected person and tag must be visible and directly linked to the result.</summary>
    public IReadOnlyCollection<Guid>? RelationIds { get; init; }

    /// <summary>
    /// People, authors, artists and studios an item must be by or with. Each group holds every Entity that carries
    /// one requested name; an item must be linked to, or filed under, at least one Entity of every group.
    /// </summary>
    public IReadOnlyCollection<IReadOnlyCollection<Guid>>? CreatorIds { get; init; }

    /// <summary>Items linked to any of these people or tags are left out.</summary>
    public IReadOnlyCollection<Guid>? ExcludedRelationIds { get; init; }

    /// <summary>Earliest release year to include. Items with no release date are left out.</summary>
    public int? ReleasedFrom { get; init; }

    /// <summary>Latest release year to include. Items with no release date are left out.</summary>
    public int? ReleasedTo { get; init; }

    /// <summary>Optional comma-separated source kinds. Only targets linked from visible items with media match.</summary>
    public string? LinkedSourceKinds { get; init; }

    /// <summary>Recognizes the canonical progress filters and the reading and playback aliases used by older clients.</summary>
    public static EntityListStatus? ParseStatus(string? value) {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.TryDecodeAs<EntityListStatus>(out var status)) return status;
        return value.Trim().ToLowerInvariant() switch {
            "read" or "completed" or "finished" => EntityListStatus.Watched,
            "unread" or "unstarted" or "new" => EntityListStatus.Unwatched,
            "inprogress" or "in_progress" or "reading" or "watching" => EntityListStatus.InProgress,
            _ => null
        };
    }
}

/// <summary>
/// Cursor-paged entity list response.
/// </summary>
/// <param name="Items">Current page of entity cards.</param>
/// <param name="NextCursor">Cursor for the next page, or null when complete.</param>
/// <param name="TotalCount">
/// Total number of entities matching the same filters (kind, query, NSFW) as this
/// response, ignoring the cursor. Allows the client to render accurate page-of-pages
/// indicators and seek-to-end affordances without re-counting after every load.
/// </param>
public sealed record EntityListResponse(
    IReadOnlyList<EntityThumbnail> Items,
    string? NextCursor,
    int TotalCount);

/// <summary>
/// Count-free thumbnail page for shelves and other bounded surfaces. Unlike a browse response,
/// this contract deliberately does not scan the complete matching set.
/// </summary>
/// <param name="Items">Current bounded thumbnail page.</param>
/// <param name="NextCursor">Cursor for another bounded page, or null when complete.</param>
public sealed record EntityShelfResponse(
    IReadOnlyList<EntityThumbnail> Items,
    string? NextCursor);
