using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Ports;

/// <summary>
/// Port for collection membership operations during dynamic rule refresh.
/// </summary>
public interface ICollectionRefreshPersistence {
    /// <summary>
    /// Gets a dynamic collection's metadata by its entity ID.
    /// Returns null if the collection doesn't exist or is not dynamic/hybrid mode.
    /// </summary>
    Task<CollectionRefreshData?> GetDynamicCollectionAsync(Guid collectionEntityId, CancellationToken cancellationToken);

    /// <summary>
    /// Lists every dynamic or hybrid collection that has a rule tree and can be refreshed by
    /// the scheduled aggregate collection refresh job.
    /// </summary>
    Task<IReadOnlyList<CollectionRefreshData>> ListDynamicCollectionsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Makes a collection's dynamic items match the given resolved items, leaving manual items and items that
    /// still match in place, and updates the collection's refresh timestamp.
    /// </summary>
    /// <returns>Whether any item was added or removed.</returns>
    Task<bool> RefreshCollectionItemsAsync(
        Guid collectionEntityId,
        IReadOnlyList<CollectionRuleMatch> resolvedItems,
        CancellationToken cancellationToken);
}

/// <summary>
/// Snapshot of a dynamic collection's metadata needed for rule evaluation.
/// </summary>
/// <param name="EntityId">The collection entity's ID.</param>
/// <param name="Title">Collection title for logging.</param>
/// <param name="OwnerUserId">User whose engagement and library scope govern the rules.</param>
/// <param name="Mode">Collection mode (dynamic or hybrid).</param>
/// <param name="RuleTreeJson">The stored rule tree JSON.</param>
public sealed record CollectionRefreshData(
    Guid EntityId,
    string Title,
    Guid OwnerUserId,
    CollectionMode Mode,
    string RuleTreeJson);
