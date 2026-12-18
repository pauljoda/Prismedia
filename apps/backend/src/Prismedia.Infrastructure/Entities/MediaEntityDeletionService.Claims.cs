using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class MediaEntityDeletionService {
    private sealed record EntityDeletionClaim(Guid OperationId, bool Resumed);

    /// <summary>
    /// Publishes or resumes the durable file-deletion claim while holding the same monitor-chain then
    /// Entity-chain locks used by explicit request/monitor mutations. The operation id survives process
    /// failure and prevents an unrelated completion attempt from clearing another owner's claim.
    /// </summary>
    private async Task<EntityDeletionClaim?> ClaimEntityDeletionAsync(
        Guid entityId,
        bool allowLegacyResume,
        CancellationToken cancellationToken) {
        var lifecycleEntityIds = new[] { entityId }
            .Concat(await hierarchy.ListAncestorIdsAsync(entityId, cancellationToken))
            .Distinct()
            .ToArray();
        var monitorIds = await ListLifecycleMonitorIdsAsync(lifecycleEntityIds, cancellationToken);
        IDbContextTransaction? transaction = null;
        if (db.Database.IsRelational()) {
            transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        }

        try {
            var lockedMonitors = new List<MonitorRow>(monitorIds.Count);
            foreach (var monitorId in monitorIds.Order()) {
                var locked = db.Database.IsRelational()
                    && db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true
                    ? await db.Monitors
                        .FromSqlInterpolated($"SELECT * FROM monitors WHERE id = {monitorId} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Monitors.FirstOrDefaultAsync(
                        row => row.Id == monitorId,
                        cancellationToken);
                if (locked is not null) {
                    lockedMonitors.Add(locked);
                }
            }

            var lockedEntities = new List<EntityRow>(lifecycleEntityIds.Length);
            foreach (var lifecycleEntityId in lifecycleEntityIds.Order()) {
                var locked = db.Database.IsRelational()
                    && db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true
                    ? await db.Entities
                        .FromSqlInterpolated($"SELECT *, xmin FROM entities WHERE id = {lifecycleEntityId} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Entities.FirstOrDefaultAsync(
                        row => row.Id == lifecycleEntityId,
                        cancellationToken);
                if (locked is not null) {
                    lockedEntities.Add(locked);
                }
            }

            var root = lockedEntities.FirstOrDefault(row => row.Id == entityId);
            if (root is null
                || lockedEntities.Any(row => row.Id != entityId && row.LifecycleClaimKind != null)
                || root.LifecycleClaimKind is not (null or EntityLifecycleClaimKind.DeletingFiles)) {
                return null;
            }

            var resumed = root.LifecycleClaimKind == EntityLifecycleClaimKind.DeletingFiles;
            if (!resumed
                && !allowLegacyResume
                && lockedMonitors.Any(row => row.Status == MonitorStatus.DeletingFiles)) {
                return null;
            }

            // The Entity lock may have waited behind an explicit intent that published a new monitor.
            // Re-read after the serialization anchor and validate any newly committed chain row before
            // publishing the claim. A committed row is no longer holding the Entity lock, so this cannot
            // invert the live monitor->Entity lock order.
            var refreshedMonitorIds = await ListLifecycleMonitorIdsAsync(
                lifecycleEntityIds,
                cancellationToken);
            foreach (var monitorId in refreshedMonitorIds.Except(monitorIds).Order()) {
                var locked = db.Database.IsRelational()
                    && db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true
                    ? await db.Monitors
                        .FromSqlInterpolated($"SELECT * FROM monitors WHERE id = {monitorId} FOR UPDATE")
                        .SingleOrDefaultAsync(cancellationToken)
                    : await db.Monitors.FirstOrDefaultAsync(
                        row => row.Id == monitorId,
                        cancellationToken);
                if (locked is not null) {
                    lockedMonitors.Add(locked);
                }
            }
            if (!resumed
                && !allowLegacyResume
                && lockedMonitors.Any(row => row.Status == MonitorStatus.DeletingFiles)) {
                return null;
            }

            var operationId = root.LifecycleClaimId ?? Guid.NewGuid();
            if (!resumed || root.LifecycleClaimId is null) {
                var now = DateTimeOffset.UtcNow;
                root.LifecycleClaimKind = EntityLifecycleClaimKind.DeletingFiles;
                root.LifecycleClaimId = operationId;
                root.LifecycleClaimedAt ??= now;
                root.UpdatedAt = now;
                await db.SaveChangesAsync(cancellationToken);
            }

            if (transaction is not null) {
                await transaction.CommitAsync(cancellationToken);
            }
            return new EntityDeletionClaim(operationId, resumed);
        } finally {
            if (transaction is not null) {
                await transaction.DisposeAsync();
            }
        }
    }

    /// <summary>Monitor ids whose target is the Entity lifecycle target or one of its ancestors.</summary>
    private async Task<IReadOnlySet<Guid>> ListLifecycleMonitorIdsAsync(
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken cancellationToken) {
        var ids = entityIds.Distinct().ToArray();
        var acquisitionIds = await db.Acquisitions.AsNoTracking()
            .Where(row => row.EntityId != null && ids.Contains(row.EntityId.Value))
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);
        return await db.Monitors.AsNoTracking()
            .Where(row => (row.EntityId != null && ids.Contains(row.EntityId.Value))
                || (row.AcquisitionId != null && acquisitionIds.Contains(row.AcquisitionId.Value)))
            .Select(row => row.Id)
            .ToHashSetAsync(cancellationToken);
    }

    /// <summary>Clears only the exact durable claim owned by this completed operation.</summary>
    private async Task ReleaseEntityDeletionClaimAsync(
        Guid entityId,
        Guid operationId,
        CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        if (db.Database.IsRelational()) {
            var released = await db.Entities
                .Where(row => row.Id == entityId
                    && row.LifecycleClaimKind == EntityLifecycleClaimKind.DeletingFiles
                    && row.LifecycleClaimId == operationId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.LifecycleClaimKind, (EntityLifecycleClaimKind?)null)
                    .SetProperty(row => row.LifecycleClaimId, (Guid?)null)
                    .SetProperty(row => row.LifecycleClaimedAt, (DateTimeOffset?)null)
                    .SetProperty(row => row.UpdatedAt, now), cancellationToken);
            if (released > 0) {
                // ExecuteUpdate intentionally bypasses the change tracker. Keep this scoped context in sync
                // in case post-delete reconciliation still identity-resolves the tracked claim owner.
                var tracked = db.ChangeTracker.Entries<EntityRow>()
                    .FirstOrDefault(entry => entry.Entity.Id == entityId);
                if (tracked is not null) {
                    tracked.Entity.LifecycleClaimKind = null;
                    tracked.Entity.LifecycleClaimId = null;
                    tracked.Entity.LifecycleClaimedAt = null;
                    tracked.Entity.UpdatedAt = now;
                    tracked.State = EntityState.Unchanged;
                }
            }
            return;
        }

        var row = await db.Entities.FirstOrDefaultAsync(
            candidate => candidate.Id == entityId
                && candidate.LifecycleClaimKind == EntityLifecycleClaimKind.DeletingFiles
                && candidate.LifecycleClaimId == operationId,
            cancellationToken);
        if (row is null) {
            return;
        }
        row.LifecycleClaimKind = null;
        row.LifecycleClaimId = null;
        row.LifecycleClaimedAt = null;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Revalidates every scope input captured before the stable Entity claim. This is the last point where
    /// a fresh operation can release its claim without leaving any monitor/acquisition lifecycle mutation.
    /// </summary>
    private async Task<bool> DeletionScopeStillMatchesAsync(
        Guid rootEntityId,
        IReadOnlyCollection<Guid> expectedEntityIds,
        IReadOnlyDictionary<Guid, DeletionTreeEntity> expectedTree,
        IReadOnlyList<TargetedMonitor> expectedMonitors,
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> expectedAcquisitionsByEntity,
        IReadOnlyDictionary<Guid, AcquisitionStatus> expectedAcquisitionStatuses,
        PhysicalDeletionPreparation expectedPhysicalPlan,
        CancellationToken cancellationToken) {
        var currentEntityIds = (await hierarchy.ListSubtreeIdsAsync(
            rootEntityId,
            cancellationToken)).ToArray();
        if (!currentEntityIds.ToHashSet().SetEquals(expectedEntityIds)) {
            return false;
        }

        var currentTree = await LoadTreeAsync(currentEntityIds, cancellationToken);
        if (currentTree.Count != expectedTree.Count
            || currentTree.Any(pair => !expectedTree.TryGetValue(pair.Key, out var expected)
                || expected != pair.Value)) {
            return false;
        }

        var currentMonitors = await ListTargetedMonitorsAsync(currentEntityIds, cancellationToken);
        if (!currentMonitors.ToHashSet().SetEquals(expectedMonitors)) {
            return false;
        }

        var currentAcquisitions = new HashSet<(Guid EntityId, Guid AcquisitionId)>();
        foreach (var entityId in currentEntityIds) {
            foreach (var acquisitionId in await acquisitions.ListIdsForEntityAsync(
                entityId,
                cancellationToken)) {
                currentAcquisitions.Add((entityId, acquisitionId));
            }
        }
        var expectedAcquisitions = expectedAcquisitionsByEntity
            .SelectMany(pair => pair.Value.Select(acquisitionId => (pair.Key, acquisitionId)))
            .ToHashSet();
        if (!currentAcquisitions.SetEquals(expectedAcquisitions)) {
            return false;
        }

        if (expectedAcquisitionStatuses.Count > 0) {
            var expectedStatusIds = expectedAcquisitionStatuses.Keys.ToArray();
            var currentStatuses = await db.Acquisitions.AsNoTracking()
                .Where(row => expectedStatusIds.Contains(row.Id))
                .ToDictionaryAsync(row => row.Id, row => row.Status, cancellationToken);
            if (currentStatuses.Count != expectedAcquisitionStatuses.Count
                || currentStatuses.Any(pair => !expectedAcquisitionStatuses.TryGetValue(
                    pair.Key,
                    out var expectedStatus) || expectedStatus != pair.Value)) {
                return false;
            }
        }

        var currentPhysicalPlan = await PreparePhysicalDeletionAsync(
            rootEntityId,
            currentEntityIds,
            cancellationToken);
        return currentPhysicalPlan.Succeeded
            && expectedPhysicalPlan.HasSameTargets(currentPhysicalPlan);
    }
}
