using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Collections;

/// <summary>
/// Infrastructure adapter for <see cref="ICollectionRefreshPersistence"/>.
/// Manages dynamic collection membership against the entity model.
/// </summary>
public sealed class CollectionRefreshPersistenceService(PrismediaDbContext db) : ICollectionRefreshPersistence {
    public async Task<CollectionRefreshData?> GetDynamicCollectionAsync(
        Guid collectionEntityId, CancellationToken cancellationToken) {
        var row = await db.CollectionDetails
            .Where(c => c.EntityId == collectionEntityId &&
                        (c.Mode == CollectionMode.Dynamic || c.Mode == CollectionMode.Hybrid))
            .Select(c => new { c.EntityId, c.OwnerUserId, c.Mode, c.RuleTreeJson })
            .FirstOrDefaultAsync(cancellationToken);

        if (row?.RuleTreeJson is null) return null;

        var entity = await db.Entities
            .Where(e => e.Id == collectionEntityId)
            .Select(e => e.Title)
            .FirstOrDefaultAsync(cancellationToken);

        if (entity is null) return null;

        return new CollectionRefreshData(
            row.EntityId,
            entity,
            row.OwnerUserId,
            row.Mode,
            row.RuleTreeJson);
    }

    public async Task<IReadOnlyList<CollectionRefreshData>> ListDynamicCollectionsAsync(CancellationToken cancellationToken) {
        var rows = await (
            from detail in db.CollectionDetails.AsNoTracking()
            join entity in db.Entities.AsNoTracking() on detail.EntityId equals entity.Id
            where (detail.Mode == CollectionMode.Dynamic || detail.Mode == CollectionMode.Hybrid) &&
                  detail.RuleTreeJson != null
            orderby entity.Title, entity.Id
            select new CollectionRefreshData(
                detail.EntityId,
                entity.Title,
                detail.OwnerUserId,
                detail.Mode,
                detail.RuleTreeJson!))
            .ToArrayAsync(cancellationToken);

        return rows;
    }

    public async Task<bool> RefreshCollectionItemsAsync(
        Guid collectionEntityId,
        IReadOnlyList<CollectionRuleMatch> resolvedItems,
        CancellationToken cancellationToken) {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var existing = await db.CollectionItemDetails
            .Where(item => item.CollectionEntityId == collectionEntityId)
            .ToListAsync(cancellationToken);
        var matches = resolvedItems.Select(match => match.EntityId).ToHashSet();
        var departed = existing
            .Where(item => item.Source == CollectionItemSource.Dynamic && !matches.Contains(item.ItemEntityId))
            .ToArray();
        matches.ExceptWith(existing.Select(item => item.ItemEntityId));
        var changed = departed.Length > 0 || matches.Count > 0;

        var now = DateTimeOffset.UtcNow;
        var sortOrder = existing.Except(departed).Select(item => item.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        db.CollectionItemDetails.RemoveRange(departed);
        foreach (var match in resolvedItems) {
            // Removing as it goes also keeps a match that is listed twice from being added twice.
            if (!matches.Remove(match.EntityId)) continue;

            db.CollectionItemDetails.Add(new CollectionItemDetailRow {
                Id = Guid.NewGuid(),
                CollectionEntityId = collectionEntityId,
                ItemEntityId = match.EntityId,
                Source = CollectionItemSource.Dynamic,
                SortOrder = sortOrder++,
                AddedAt = now
            });
        }

        (await db.CollectionDetails.FirstAsync(
            detail => detail.EntityId == collectionEntityId, cancellationToken)).LastRefreshedAt = now;
        if (changed) {
            (await db.Entities.FirstAsync(
                entity => entity.Id == collectionEntityId, cancellationToken)).UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }
}
