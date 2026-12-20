using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Collections;

/// <summary>Persistence port used by collection command orchestration.</summary>
public interface ICollectionCommandPersistence {
    /// <summary>Persists a new collection aggregate and returns its identifier.</summary>
    Task<Guid> CreateAsync(Collection collection, string? description, CancellationToken cancellationToken);

    /// <summary>Persists collection aggregate settings and description for an existing collection.</summary>
    Task<bool> UpdateAsync(Collection collection, string? description, Guid ownerUserId, CancellationToken cancellationToken);

    /// <summary>Soft-deletes a collection entity.</summary>
    Task<bool> DeleteAsync(Guid collectionId, Guid ownerUserId, CancellationToken cancellationToken);

    /// <summary>Atomically deletes an unchanged, private collection with the original memberships.</summary>
    Task<bool> DeleteUnchangedAsync(Guid collectionId, Guid ownerUserId, CollectionAddition addition, CancellationToken cancellationToken);

    /// <summary>Returns owner-editable collection settings for an active owned collection.</summary>
    Task<CollectionEditState?> GetEditStateAsync(
        Guid collectionId,
        Guid ownerUserId,
        CancellationToken cancellationToken);

    /// <summary>Returns membership settings for an active collection so the domain can authorize contributions.</summary>
    Task<CollectionMembershipState?> GetMembershipStateAsync(
        Guid collectionId,
        CancellationToken cancellationToken);

    /// <summary>Loads active entities by id so the application can validate collection membership.</summary>
    Task<IReadOnlyDictionary<Guid, CollectionItemCandidate>> GetActiveItemsAsync(
        IReadOnlyList<Guid> entityIds,
        CancellationToken cancellationToken);

    /// <summary>Adds manual collection item rows, skipping already-present entity ids.</summary>
    Task<CollectionAddition?> AddManualItemsAsync(
        Guid collectionId,
        Guid actingUserId,
        IReadOnlyList<Guid> entityIds,
        CancellationToken cancellationToken);

    /// <summary>Removes collection item rows by collection item id or by contained entity id.</summary>
    Task<int> RemoveItemsAsync(
        Guid collectionId,
        Guid ownerUserId,
        IReadOnlyList<Guid> itemIds,
        IReadOnlyList<Guid> entityIds,
        CancellationToken cancellationToken);

    /// <summary>Reorders existing collection item rows by preferred item id order.</summary>
    Task<int> ReorderItemsAsync(
        Guid collectionId,
        Guid ownerUserId,
        IReadOnlyList<Guid> itemIds,
        CancellationToken cancellationToken);

    /// <summary>Returns whether an active collection exists.</summary>
    Task<bool> ExistsAsync(Guid collectionId, Guid ownerUserId, CancellationToken cancellationToken);

    /// <summary>Counts persisted collection item rows.</summary>
    Task<int> CountItemsAsync(Guid collectionId, Guid ownerUserId, CancellationToken cancellationToken);

    /// <summary>Filters rule matches to active, visible entities while preserving rule-order uniqueness.</summary>
    Task<IReadOnlyList<CollectionVisibleRuleMatch>> FilterVisibleRuleMatchesAsync(
        IReadOnlyList<CollectionRuleMatch> matches,
        bool hideNsfw,
        CancellationToken cancellationToken);
}

/// <summary>Active entity candidate used to validate manual collection membership requests.</summary>
public sealed record CollectionItemCandidate(Guid EntityId, EntityKind EntityKind);

/// <summary>Persisted settings needed to authorize and normalize an owner edit.</summary>
public sealed record CollectionEditState(CollectionMode Mode, bool IsShared);

/// <summary>Persisted ownership and mode needed to authorize manual membership contributions.</summary>
public sealed record CollectionMembershipState(Guid OwnerUserId, CollectionMode Mode, bool IsShared);

/// <summary>Visible rule match after persistence-level visibility filtering.</summary>
public sealed record CollectionVisibleRuleMatch(string EntityType, Guid EntityId);
