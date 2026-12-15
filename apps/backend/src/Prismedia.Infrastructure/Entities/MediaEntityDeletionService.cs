using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Application.Requests;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Integrations;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>
/// EF-backed implementation of <see cref="IMediaEntityDeletionService"/>: resolves the entity's
/// descendant tree, claims its complete monitor/acquisition lifecycle, deletes every managed source path,
/// and removes the entire selected subtree. Existing monitoring, in-flight work, and stale teardown claims
/// never preserve or reacquire deleted content. Provider identities are suppressed so a monitored ancestor
/// cannot recreate the removed branch, and affected scans are queued to settle bookkeeping.
/// </summary>
public sealed class MediaEntityDeletionService(
    PrismediaDbContext db,
    IFilesPersistence roots,
    IManagedFileStorage storage,
    IWantedSuppressionStore suppressions,
    IAcquisitionRequestService acquisitions,
    IJobQueueService jobs,
    AssetPathService assets,
    IEntityHierarchyReader hierarchy,
    ILogger<MediaEntityDeletionService> logger,
    EntityAssetCleanupService? sharedAssetCleanup = null,
    IJobGraphService? graphs = null,
    Prismedia.Application.Jobs.Ports.ILibraryFileChangeIntake? changeIntake = null,
    ManagedGeneratedSourceRoot? generatedSourceRoot = null,
    Prismedia.Application.Jobs.Ports.IScanSnapshotStore? scanSnapshots = null) : IMediaEntityDeletionService {
    private readonly EntityAssetCleanupService entityAssetCleanup =
        sharedAssetCleanup ?? new EntityAssetCleanupService(assets, logger);
    private readonly EfEntityPhysicalManagedPathProjection physicalManagedPaths = new(db);

    /// <summary>Whether the given kind code may be deleted (with files) through this service.</summary>
    public static bool IsDeletableKind(string? kind) =>
        !string.IsNullOrWhiteSpace(kind)
        && EntityKindRegistry.TryGet(kind, out var value)
        && EntityKindRegistry.Describe(value).SupportsFileDeletion;

    /// <inheritdoc />
    public async Task<MediaEntityBulkDeleteResult> DeleteManyAsync(
        IReadOnlyList<Guid> ids,
        bool deleteFiles,
        CancellationToken cancellationToken) {
        var selectedIds = ids.Distinct().ToArray();
        if (selectedIds.Length == 0) {
            return new MediaEntityBulkDeleteResult(0, 0, [], 0);
        }

        // Snapshot every ancestry chain before the first destructive call. Input order can never turn a
        // selected child into the first disk owner processed while its selected wrapper still exists.
        var selectedSet = selectedIds.ToHashSet();
        var ancestorsById = new Dictionary<Guid, IReadOnlySet<Guid>>();
        foreach (var selectedId in selectedIds) {
            ancestorsById[selectedId] = (await hierarchy.ListAncestorIdsAsync(
                selectedId,
                cancellationToken)).ToHashSet();
        }

        var roots = selectedIds
            .Where(id => !ancestorsById[id].Overlaps(selectedSet))
            .ToArray();
        var coveredCountByRoot = roots.ToDictionary(
            rootId => rootId,
            rootId => selectedIds.Count(id => id != rootId && ancestorsById[id].Contains(rootId)));

        var deleted = 0;
        var filesDeleted = 0;
        var reverted = 0;
        var failures = new List<MediaEntityBulkDeleteFailure>();
        foreach (var rootId in roots) {
            var result = await DeleteAsync(rootId, deleteFiles, cancellationToken);
            if (!result.Deleted) {
                failures.Add(new MediaEntityBulkDeleteFailure(
                    rootId,
                    result.Message ?? "The Entity could not be deleted."));
                continue;
            }

            deleted += 1 + coveredCountByRoot[rootId];
            filesDeleted += result.FilesDeleted;
            if (result.Reverted) {
                reverted++;
            }
        }

        return new MediaEntityBulkDeleteResult(deleted, filesDeleted, failures, reverted);
    }

    /// <inheritdoc />
    public async Task<MediaEntityDeleteResult> DeleteAsync(Guid id, bool deleteFiles, CancellationToken cancellationToken) {
        var entity = await db.Entities.AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => new { row.KindCode, row.Title })
            .FirstOrDefaultAsync(cancellationToken);
        if (entity is null) {
            return new MediaEntityDeleteResult(
                false,
                "The entity no longer exists.",
                FailureKind: MediaEntityDeleteFailureKind.NotFound);
        }

        if (!IsDeletableKind(entity.KindCode)) {
            return new MediaEntityDeleteResult(
                false,
                $"Entities of kind '{entity.KindCode}' cannot be deleted this way.",
                FailureKind: MediaEntityDeleteFailureKind.NotDeletable);
        }

        if (!deleteFiles) {
            return new MediaEntityDeleteResult(
                false,
                "Library-only Entity removal is unsupported because the next library scan would rediscover files that remain on disk. Delete files to remove this Entity, or use Remove wanted / Unmonitor to stop acquisition without deleting media.",
                FailureKind: MediaEntityDeleteFailureKind.NotDeletable);
        }

        var ids = (await hierarchy.ListSubtreeIdsAsync(id, cancellationToken)).ToArray();
        // External file ownership refuses deletion before cancelling work or publishing lifecycle claims.
        var protectedRoots = await db.ExternalLibraryMounts.AsNoTracking().Select(mount => mount.LocalPath).ToArrayAsync(cancellationToken);
        if (protectedRoots.Length > 0) {
            if (await db.EntityLibraryRoots.AnyAsync(link => ids.Contains(link.EntityId)
                && db.ExternalLibraryMounts.Any(mount => mount.LibraryRootId == link.LibraryRootId), cancellationToken))
                return Conflict("This Entity belongs to an externally managed library. Manage those files in the connected application.");
            var physical = await physicalManagedPaths.ListAsync(ids, cancellationToken);
            if (physical.Any(source => protectedRoots.Any(root => CompletedPayloadFileSystem.Overlaps(
                    CompletedPayloadFileSystem.CanonicalPath(root), CompletedPayloadFileSystem.CanonicalPath(source.Path)))))
                return Conflict("This Entity owns files in an externally managed library. Manage those files in the connected application.");
        }
        // Active connected ownership must be cancelled or released first; settled request history and
        // released reservations are removed with the Entity.
        var activeRequestPhases = ManagedRequestPhaseDefinition.Active;
        if (await db.FulfillmentReservations.AnyAsync(owner => owner.ReleasedAt == null && ids.Contains(owner.EntityId), cancellationToken)
            || await db.ManagedRequests.AnyAsync(request => ids.Contains(request.EntityId) && activeRequestPhases.Contains(request.Phase), cancellationToken))
            return Conflict("A connected application still owns this Entity. Cancel its request or stop managing it before deleting.");
        // Confirmed deletion is the terminal owner of this subtree. Resolve every acquisition and graph
        // before any other preflight so active workers cannot keep creating state while removal proceeds.
        var acquisitionIdsByEntity = new Dictionary<Guid, IReadOnlyList<Guid>>();
        foreach (var entityId in ids) {
            var entityAcquisitionIds = (await acquisitions.ListIdsForEntityAsync(entityId, cancellationToken))
                .Distinct()
                .ToArray();
            if (entityAcquisitionIds.Length > 0) {
                acquisitionIdsByEntity[entityId] = entityAcquisitionIds;
            }
        }

        var acquisitionIds = acquisitionIdsByEntity.Values
            .SelectMany(value => value)
            .Distinct()
            .ToArray();
        var relatedWork = await CancelRelatedWorkAsync(ids, acquisitionIds, cancellationToken);

        var hasDeletingFilesMonitor = await db.Monitors.AsNoTracking().AnyAsync(
            monitor => monitor.EntityId != null
                && ids.Contains(monitor.EntityId.Value)
                && monitor.Status == MonitorStatus.DeletingFiles,
            cancellationToken);
        var hasEntityDeletionClaim = await db.Entities.AsNoTracking().AnyAsync(
            row => row.Id == id
                && row.LifecycleClaimKind == EntityLifecycleClaimKind.DeletingFiles,
            cancellationToken);
        var hasStoppingAcquisition = await db.Acquisitions.AsNoTracking().AnyAsync(
            acquisition => acquisition.EntityId != null
                && ids.Contains(acquisition.EntityId.Value)
                && acquisition.Status == AcquisitionStatus.Stopping,
            cancellationToken);
        var resumesManagedDeletion = hasEntityDeletionClaim
            || hasDeletingFilesMonitor
            || hasStoppingAcquisition;

        var tree = await LoadTreeAsync(ids, cancellationToken);
        var identitiesByEntity = await LoadIdentitiesAsync(ids, cancellationToken);

        // Explicit deletion owns the complete selected subtree. Monitors still participate in the lifecycle
        // snapshot and are torn down with their acquisitions, but they never retain or re-want content after
        // the user confirms this irreversible operation.
        var targetedMonitors = await ListTargetedMonitorsAsync(ids, cancellationToken);
        var plan = BuildDeletionPlan(tree);
        // Snapshot concrete statuses as well as graph membership so fresh-claim revalidation detects an
        // import or queue transition that won the Entity lease race.
        var acquisitionStatuses = await db.Acquisitions.AsNoTracking()
            .Where(row => acquisitionIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.Status, cancellationToken);
        var deleteAcquisitionIds = acquisitionIds;

        // Deterministic disk ownership conflicts must be found before lifecycle claims. There is no useful
        // retry while another unrelated Entity owns the same folder/archive, so freezing monitors or
        // acquisitions here would only strand them in cleanup state.
        var physicalPreflight = await PreparePhysicalDeletionAsync(id, ids, cancellationToken);
        if (!physicalPreflight.Succeeded) {
            return Conflict(PhysicalDeletionConflictMessage(physicalPreflight.ToResult()));
        }

        // The stable Entity is the lifecycle owner even when the tree has no direct monitor. Explicit
        // request/monitor/provider mutations lock the same Entity ancestry and reject this durable claim.
        // Publish it only after deterministic preflight, then revalidate every captured scope before the
        // first monitor/acquisition mutation so a pre-claim winner is either included or rejected cleanly.
        var entityDeletionClaim = await ClaimEntityDeletionAsync(
            id,
            allowLegacyResume: resumesManagedDeletion,
            cancellationToken);
        if (entityDeletionClaim is null) {
            return Conflict(
                "This Entity or one of its parents is already being changed. No files were changed; refresh and retry Delete files.");
        }
        if (!entityDeletionClaim.Resumed
            && !await DeletionScopeStillMatchesAsync(
                id,
                ids,
                tree,
                targetedMonitors,
                acquisitionIdsByEntity,
                acquisitionStatuses,
                physicalPreflight,
                cancellationToken)) {
            // A completely fresh claim has not changed monitor/acquisition state yet and is safe to
            // release. Existing partial lifecycle state deliberately retains the claim for crash retry.
            if (!resumesManagedDeletion) {
                await ReleaseEntityDeletionClaimAsync(
                    id,
                    entityDeletionClaim.OperationId,
                    cancellationToken);
            }
            return Conflict(
                "Entity monitoring, acquisition, hierarchy, or source ownership changed while Delete files was being claimed. No files were changed; refresh and retry.");
        }

        var directMonitorIds = targetedMonitors
            .Where(monitor => monitor.Status == MonitorStatus.DeletingFiles
                || monitor.Status == MonitorStatus.Active)
            .Select(monitor => monitor.Id)
            .Distinct()
            .ToArray();
        if (!await ClaimDirectMonitorsAsync(directMonitorIds, cancellationToken)) {
            return Conflict(
                "A monitor changed while managed file deletion was being claimed. No files were changed; refresh and retry Delete files.");
        }

        // Claim every acquisition only after active monitor intent is durably frozen. If one acquisition
        // claim loses a race, DeletingFiles preserves this exact full-removal plan for retry.
        try {
            foreach (var acquisitionId in deleteAcquisitionIds) {
                await acquisitions.ClaimEntityRemovalTeardownAsync(acquisitionId, cancellationToken);
            }
        } catch (AcquisitionConfigurationException exception) {
            return Conflict(exception.Message);
        }

        // Delete files is a local library operation. Once durable claims prevent requeue, ask each owning
        // client to discard its transfer opportunistically, but never strand the Entity because a stale,
        // missing, or offline client cannot confirm remote absence.
        foreach (var acquisitionId in deleteAcquisitionIds) {
            await acquisitions.DiscardTransferForEntityDeletionAsync(acquisitionId, cancellationToken);
        }

        // Every monitor targeting the removed subtree, directly or through an acquisition, is teardown state.
        var doomedTargetedMonitorIds = targetedMonitors
            .Select(monitor => monitor.Id)
            .ToArray();

        // Re-read the physical plan immediately before the irreversible boundary. A new outside owner or a
        // changed source path is a real TOCTOU conflict: claims now deliberately remain retryable, while no
        // disk or library rows are touched under a plan different from the one the user confirmed.
        var revalidatedPhysicalPlan = await PreparePhysicalDeletionAsync(id, ids, cancellationToken);
        if (!revalidatedPhysicalPlan.Succeeded) {
            return Conflict(PhysicalDeletionConflictMessage(revalidatedPhysicalPlan.ToResult()));
        }
        if (!physicalPreflight.HasSameTargets(revalidatedPhysicalPlan)) {
            return Conflict(
                "Managed source ownership changed while deletion was being claimed. No files or library rows were changed; refresh and retry Delete files.");
        }

        // Physical deletion is the irreversible boundary. Do it only after every acquisition and monitor is
        // durably frozen. A transient failure deliberately retains those local claims while leaving
        // library/source rows intact, so nothing can requeue and the user can resolve the path and retry.
        var physicalDeletion = await DeletePreparedSourcePathsAsync(
            revalidatedPhysicalPlan.Plan!,
            cancellationToken);
        if (!physicalDeletion.Succeeded) {
            return Conflict(PhysicalDeletionConflictMessage(physicalDeletion));
        }
        var filesDeleted = physicalDeletion.PathsDeleted;
        // The user has confirmed the irreversible operation and the managed paths are now gone. From this
        // point forward, request disconnects and secondary teardown failures cannot leave a visible Entity
        // pointing at deleted media. App/process termination remains the only interruption boundary.
        var completionToken = CancellationToken.None;

        if (db.Database.IsRelational()) {
            // ClaimEntityDeletionAsync locks these monitor rows into the request tracker before
            // ClaimDirectMonitorsAsync advances Active -> DeletingFiles with ExecuteUpdate. A normal EF
            // Remove would therefore use the stale Active concurrency token and fail on the first press;
            // the retry worked only because it reloaded DeletingFiles. This is the confirmed terminal
            // owner, so delete the exact claimed set directly and detach those stale lock snapshots.
            foreach (var entry in db.ChangeTracker.Entries<MonitorRow>()
                         .Where(entry => doomedTargetedMonitorIds.Contains(entry.Entity.Id)
                             || entry.Entity.AcquisitionId is { } acquisitionId
                             && deleteAcquisitionIds.Contains(acquisitionId))
                         .ToArray()) {
                entry.State = EntityState.Detached;
            }
            await db.Monitors
                .Where(monitor => doomedTargetedMonitorIds.Contains(monitor.Id)
                    || (monitor.AcquisitionId != null
                        && deleteAcquisitionIds.Contains(monitor.AcquisitionId.Value)))
                .ExecuteDeleteAsync(completionToken);
        } else {
            var doomedMonitors = await db.Monitors
                .Where(monitor => doomedTargetedMonitorIds.Contains(monitor.Id)
                    || (monitor.AcquisitionId != null
                        && deleteAcquisitionIds.Contains(monitor.AcquisitionId.Value)))
                .ToArrayAsync(completionToken);
            if (doomedMonitors.Length > 0) {
                db.Monitors.RemoveRange(doomedMonitors);
                await db.SaveChangesAsync(completionToken);
            }
        }
        if (deleteAcquisitionIds.Length > 0) {
            var pointerClearedAt = DateTimeOffset.UtcNow;
            if (db.Database.IsRelational()) {
                await db.Monitors
                    .Where(monitor => monitor.UpgradeChildAcquisitionId != null
                        && deleteAcquisitionIds.Contains(monitor.UpgradeChildAcquisitionId.Value))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(monitor => monitor.UpgradeChildAcquisitionId, (Guid?)null)
                        .SetProperty(monitor => monitor.UpdatedAt, pointerClearedAt), completionToken);
            } else {
                var upgradeOwners = await db.Monitors
                    .Where(monitor => monitor.UpgradeChildAcquisitionId != null
                        && deleteAcquisitionIds.Contains(monitor.UpgradeChildAcquisitionId.Value))
                    .ToArrayAsync(completionToken);
                foreach (var monitor in upgradeOwners) {
                    monitor.UpgradeChildAcquisitionId = null;
                    monitor.UpdatedAt = pointerClearedAt;
                }
                await db.SaveChangesAsync(completionToken);
            }
        }
        foreach (var acquisitionId in deleteAcquisitionIds) {
            try {
                await acquisitions.CompleteTeardownAsync(
                    acquisitionId,
                    AcquisitionTeardownIntent.Remove,
                    completionToken);
            } catch (Exception exception) {
                // The confirmed Entity deletion is the local authority. A child acquisition may race its
                // final worker transition or fail while recording secondary history; neither may force a
                // second button press after the files are already gone. The direct purge below is the
                // deterministic fallback for every still-present local acquisition row.
                logger.LogWarning(
                    exception,
                    "MediaEntityDeletion: acquisition {AcquisitionId} did not complete normal teardown; forcing its local purge.",
                    acquisitionId);
            }
        }
        await ForceDeleteAcquisitionRowsAsync(deleteAcquisitionIds, completionToken);

        // Suppress each removed branch root so a surviving monitored ancestor cannot recreate it.
        foreach (var branchRootId in plan.RemovedBranchRootIds) {
            if (!identitiesByEntity.TryGetValue(branchRootId, out var branchIdentities)
                || branchIdentities.Count == 0
                || !tree.TryGetValue(branchRootId, out var branch)) {
                continue;
            }
            try {
                await suppressions.SuppressAsync(branchIdentities, branch.Kind, branch.Title, completionToken);
            } catch (Exception exception) {
                // Suppression is future rediscovery policy, not ownership of the confirmed deletion. Keep
                // the local purge authoritative even if this secondary write is temporarily unavailable.
                logger.LogWarning(
                    exception,
                    "MediaEntityDeletion: could not suppress removed branch {EntityId}; continuing confirmed deletion.",
                    branchRootId);
            }
        }

        var removedIds = plan.RemovedIds.ToArray();
        var removedArtworkPaths = await db.EntityFiles.AsNoTracking()
            .Where(file => removedIds.Contains(file.EntityId) && file.Role != EntityFileRole.Source)
            .Select(file => file.Path)
            .Distinct()
            .ToArrayAsync(completionToken);
        entityAssetCleanup.Cleanup(removedIds, preserveArtwork: false, removedArtworkPaths);
        var removedRows = await db.Entities.Where(row => removedIds.Contains(row.Id)).ToArrayAsync(completionToken);
        db.Entities.RemoveRange(removedRows);
        await db.SaveChangesAsync(completionToken);

        // Related workflow history is part of the confirmed removal contract. Purge it only after workers
        // have observed cancellation and the Entity/acquisition rows are gone, so no orphaned Frozen-style
        // queue cards survive a successful delete.
        try {
            await PurgeRelatedWorkAsync(relatedWork, completionToken);
        } catch (Exception exception) {
            // The primary deletion is already complete. Preserve its success response and diagnostics;
            // terminal job history is secondary and must never resurrect or strand the removed Entity.
            logger.LogWarning(
                exception,
                "MediaEntityDeletion: related job history cleanup failed after deleting Entity {EntityId}.",
                id);
        }

        // The destructive boundary is complete. The claimed Entity row may already be gone, which makes
        // releasing its operation idempotently a no-op.
        await ReleaseEntityDeletionClaimAsync(
            id,
            entityDeletionClaim.OperationId,
            CancellationToken.None);

        // Scans observe the reconciled model, never the physical/local half-state. Queue only after source
        // rows, Entities, acquisitions, and monitors have all been removed successfully.
        await QueueReconciliationScansAsync(physicalDeletion);

        logger.LogInformation(
            "MediaEntityDeletion: removed \"{Title}\" ({Kind}) — {Removed} Entities and {Files} on-disk paths removed.",
            entity.Title, entity.KindCode, removedRows.Length, filesDeleted);
        return new MediaEntityDeleteResult(
            true,
            FilesDeleted: filesDeleted);
    }

    private async Task ForceDeleteAcquisitionRowsAsync(
        IReadOnlyCollection<Guid> acquisitionIds,
        CancellationToken cancellationToken) {
        if (acquisitionIds.Count == 0) {
            return;
        }

        // A failed normal teardown can leave a concurrency-token snapshot or Deleted entry tracked. Detach
        // only those acquisition snapshots before the unconditional local purge; the in-memory test store
        // still needs the tracked Entity dependents to exercise EF's client-side cascade behavior.
        foreach (var entry in db.ChangeTracker.Entries<AcquisitionRow>()
                     .Where(entry => acquisitionIds.Contains(entry.Entity.Id))
                     .ToArray()) {
            entry.State = EntityState.Detached;
        }
        if (db.Database.IsRelational()) {
            await db.Acquisitions
                .Where(row => acquisitionIds.Contains(row.Id))
                .ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var remaining = await db.Acquisitions
            .Where(row => acquisitionIds.Contains(row.Id))
            .ToArrayAsync(cancellationToken);
        if (remaining.Length == 0) {
            return;
        }

        db.Acquisitions.RemoveRange(remaining);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<RelatedDeletionWork> CancelRelatedWorkAsync(
        IReadOnlyCollection<Guid> entityIds,
        IReadOnlyCollection<Guid> acquisitionIds,
        CancellationToken cancellationToken) {
        var targetIds = entityIds
            .Concat(acquisitionIds)
            .Select(value => value.ToString())
            .ToHashSet(StringComparer.Ordinal);
        var graphIds = (await db.JobGraphs.AsNoTracking()
                .Where(graph => graph.RootEntityId != null && targetIds.Contains(graph.RootEntityId))
                .Select(graph => graph.Id)
                .ToArrayAsync(cancellationToken))
            .ToHashSet();
        graphIds.UnionWith(await db.JobRuns.AsNoTracking()
            .Where(run => run.GraphId != null
                && run.TargetEntityId != null
                && targetIds.Contains(run.TargetEntityId))
            .Select(run => run.GraphId!.Value)
            .ToArrayAsync(cancellationToken));
        graphIds.UnionWith(await db.Acquisitions.AsNoTracking()
            .Where(acquisition => acquisitionIds.Contains(acquisition.Id)
                && acquisition.JobGraphId != null)
            .Select(acquisition => acquisition.JobGraphId!.Value)
            .ToArrayAsync(cancellationToken));

        var hadRunningWork = await db.JobRuns.AsNoTracking().AnyAsync(
            run => (graphIds.Contains(run.GraphId ?? Guid.Empty)
                    || run.TargetEntityId != null && targetIds.Contains(run.TargetEntityId))
                && run.Status == JobRunStatus.Running,
            cancellationToken);
        if (graphs is not null) {
            foreach (var graphId in graphIds) {
                await graphs.CancelAsync(graphId, cancellationToken);
            }
        }

        var standaloneRuns = await db.JobRuns
            .Where(run => run.GraphId == null
                && run.TargetEntityId != null
                && targetIds.Contains(run.TargetEntityId)
                && (run.Status == JobRunStatus.Queued || run.Status == JobRunStatus.Running))
            .ToArrayAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var run in standaloneRuns) {
            run.Status = JobRunStatus.Cancelled;
            run.Message = "Cancelled because its Entity was deleted.";
            run.LockedAt = null;
            run.LockedBy = null;
            run.FinishedAt = now;
        }
        if (standaloneRuns.Length > 0) {
            await db.SaveChangesAsync(cancellationToken);
        }

        // The worker polls durable cancellation once per second. Give an already-running handler one
        // poll interval to observe its cancelled run before files and rows disappear beneath it.
        if (hadRunningWork) {
            await Task.Delay(TimeSpan.FromMilliseconds(1100), cancellationToken);
        }

        return new RelatedDeletionWork(graphIds, targetIds);
    }

    private async Task PurgeRelatedWorkAsync(
        RelatedDeletionWork work,
        CancellationToken cancellationToken) {
        if (work.GraphIds.Count > 0) {
            var graphPointers = await db.Acquisitions
                .Where(acquisition => acquisition.JobGraphId != null
                    && work.GraphIds.Contains(acquisition.JobGraphId.Value))
                .ToArrayAsync(cancellationToken);
            foreach (var acquisition in graphPointers) {
                acquisition.JobGraphId = null;
            }

            var graphsToRemove = await db.JobGraphs
                .Where(graph => work.GraphIds.Contains(graph.Id))
                .ToArrayAsync(cancellationToken);
            db.JobGraphs.RemoveRange(graphsToRemove);
        }

        var standaloneHistory = await db.JobRuns
            .Where(run => run.GraphId == null
                && run.TargetEntityId != null
                && work.TargetIds.Contains(run.TargetEntityId))
            .ToArrayAsync(cancellationToken);
        db.JobRuns.RemoveRange(standaloneHistory);
        await db.SaveChangesAsync(cancellationToken);
    }

    private sealed record RelatedDeletionWork(
        IReadOnlySet<Guid> GraphIds,
        IReadOnlySet<string> TargetIds);

    private static MediaEntityDeleteResult Conflict(string message) =>
        new(false, message, FailureKind: MediaEntityDeleteFailureKind.Conflict);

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

    private async Task<IReadOnlyDictionary<Guid, DeletionTreeEntity>> LoadTreeAsync(
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken cancellationToken) {
        var ids = entityIds.ToArray();
        var rows = await db.Entities.AsNoTracking()
            .Where(row => ids.Contains(row.Id))
            .Select(row => new { row.Id, row.ParentEntityId, row.KindCode, row.Title })
            .ToArrayAsync(cancellationToken);
        return rows.ToDictionary(
            row => row.Id,
            row => new DeletionTreeEntity(
                row.Id,
                row.ParentEntityId,
                EntityKindRegistry.Require(row.KindCode),
                row.Title));
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ExternalIdentity>>> LoadIdentitiesAsync(
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken cancellationToken) {
        var ids = entityIds.ToArray();
        var rows = await db.EntityExternalIds.AsNoTracking()
            .Where(row => ids.Contains(row.EntityId))
            .Select(row => new { row.EntityId, row.Provider, row.Value })
            .ToArrayAsync(cancellationToken);
        return rows
            .GroupBy(row => row.EntityId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<ExternalIdentity>)group
                    .Select(row => new ExternalIdentity(row.Provider, row.Value))
                    .Distinct()
                    .ToArray());
    }

    private static DeletionPlan BuildDeletionPlan(IReadOnlyDictionary<Guid, DeletionTreeEntity> tree) {
        var removedIds = tree.Keys.ToHashSet();
        var removedBranchRootIds = removedIds
            .Where(entityId => tree[entityId].ParentEntityId is not { } parentId || !removedIds.Contains(parentId))
            .ToHashSet();
        return new DeletionPlan(
            removedIds,
            removedBranchRootIds);
    }

    private async Task<IReadOnlyList<TargetedMonitor>> ListTargetedMonitorsAsync(
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken cancellationToken) {
        var targetIds = entityIds.ToArray();
        var targetSet = targetIds.ToHashSet();
        var rows = await (
            from monitor in db.Monitors.AsNoTracking()
            join acquisition in db.Acquisitions.AsNoTracking()
                on monitor.AcquisitionId equals (Guid?)acquisition.Id into linkedAcquisitions
            from acquisition in linkedAcquisitions.DefaultIfEmpty()
            where (monitor.EntityId != null && targetIds.Contains(monitor.EntityId.Value))
                || (acquisition != null
                    && acquisition.EntityId != null
                    && targetIds.Contains(acquisition.EntityId.Value))
            select new {
                monitor.Id,
                monitor.Status,
                monitor.AcquisitionId,
                monitor.EntityId,
                AcquisitionEntityId = acquisition == null ? null : acquisition.EntityId
            })
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => {
                var targetEntityId = new[] { row.EntityId, row.AcquisitionEntityId }
                    .First(candidate => candidate is { } value && targetSet.Contains(value))!.Value;
                return new TargetedMonitor(
                    row.Id,
                    row.Status,
                    targetEntityId,
                    row.AcquisitionId);
            })
            .ToArray();
    }

    private sealed record DeletionTreeEntity(
        Guid Id,
        Guid? ParentEntityId,
        EntityKind Kind,
        string Title);

    private sealed record TargetedMonitor(
        Guid Id,
        MonitorStatus Status,
        Guid TargetEntityId,
        Guid? AcquisitionId);

    private sealed record EntityDeletionClaim(Guid OperationId, bool Resumed);

    private sealed record DeletionPlan(
        IReadOnlySet<Guid> RemovedIds,
        IReadOnlySet<Guid> RemovedBranchRootIds);

    private sealed record PhysicalDeletionFailure(string Path, string Reason);

    private sealed record PhysicalDeletionTarget(string Path, FileLibraryRoot Root);

    private sealed record PhysicalDeletionPlan(IReadOnlyList<PhysicalDeletionTarget> Targets) {
        public static PhysicalDeletionPlan Empty { get; } = new([]);
    }

    private sealed record PhysicalDeletionPreparation(
        PhysicalDeletionPlan? Plan,
        IReadOnlyList<PhysicalDeletionFailure> Failures) {
        public bool Succeeded => Plan is not null && Failures.Count == 0;

        public static PhysicalDeletionPreparation Success(PhysicalDeletionPlan plan) => new(plan, []);

        public static PhysicalDeletionPreparation Failure(
            IReadOnlyList<PhysicalDeletionFailure> failures) => new(null, failures);

        public bool HasSameTargets(PhysicalDeletionPreparation other) {
            if (Plan is null || other.Plan is null) {
                return false;
            }

            var expected = Plan.Targets
                .Select(target => (target.Root.Id, target.Path))
                .ToHashSet();
            return expected.SetEquals(other.Plan.Targets.Select(target => (target.Root.Id, target.Path)));
        }

        public PhysicalDeletionResult ToResult() => new(0, Failures, [], [], []);
    }

    private sealed record PhysicalDeletionResult(
        int PathsDeleted,
        IReadOnlyList<PhysicalDeletionFailure> Failures,
        IReadOnlyList<FileLibraryRoot> TouchedRoots,
        IReadOnlyList<(FileLibraryRoot Root, string Path)> DeletedPaths,
        IReadOnlyCollection<Guid> EmptiedRootIds) {
        public static PhysicalDeletionResult Success { get; } = new(0, [], [], [], []);
        public bool Succeeded => Failures.Count == 0;
    }

    private static string PhysicalDeletionConflictMessage(PhysicalDeletionResult result) {
        var failures = string.Join(
            "; ",
            result.Failures.Select(failure => $"\"{failure.Path}\": {failure.Reason}"));
        var partial = result.PathsDeleted > 0
            ? $" {result.PathsDeleted} path(s) were already removed successfully; their database rows were preserved and retrying is safe."
            : string.Empty;
        return $"Managed file deletion did not complete, so no library rows were changed.{partial} Resolve these paths and retry: {failures}";
    }

    /// <summary>
    /// Freezes the direct monitor set idempotently. Relational updates claim only Active rows, then verify
    /// the complete immutable set is DeletingFiles before any external side effect.
    /// </summary>
    private async Task<bool> ClaimDirectMonitorsAsync(
        IReadOnlyCollection<Guid> monitorIds,
        CancellationToken cancellationToken) {
        if (monitorIds.Count == 0) {
            return true;
        }

        var ids = monitorIds.ToArray();
        var now = DateTimeOffset.UtcNow;
        if (db.Database.IsRelational()) {
            await db.Monitors
                .Where(row => ids.Contains(row.Id) && row.Status == MonitorStatus.Active)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.Status, MonitorStatus.DeletingFiles)
                    .SetProperty(row => row.UpdatedAt, now), cancellationToken);
            return await db.Monitors.AsNoTracking().CountAsync(
                row => ids.Contains(row.Id) && row.Status == MonitorStatus.DeletingFiles,
                cancellationToken) == ids.Length;
        }

        var rows = await db.Monitors.Where(row => ids.Contains(row.Id)).ToArrayAsync(cancellationToken);
        if (rows.Length != ids.Length
            || rows.Any(row => row.Status is not (MonitorStatus.Active or MonitorStatus.DeletingFiles))) {
            return false;
        }
        foreach (var row in rows.Where(row => row.Status == MonitorStatus.Active)) {
            row.Status = MonitorStatus.DeletingFiles;
            row.UpdatedAt = now;
        }
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task QueueReconciliationScansAsync(PhysicalDeletionResult physicalDeletion) {
        var scanRoots = physicalDeletion.TouchedRoots
            .GroupBy(root => root.Id)
            .Select(group => group.First())
            .Where(root => root.Enabled)
            .ToArray();
        if (scanRoots.Length == 0) {
            return;
        }

        var deletedPathsByRoot = physicalDeletion.DeletedPaths
            .GroupBy(entry => entry.Root.Id)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyCollection<string>)group.Select(entry => entry.Path).Distinct().ToArray());

        try {
            // The snapshot store accepts an empty root only when every remembered path across
            // all scan kinds was deliberately removed. Other missing paths stay protected.
            if (scanSnapshots is not null) {
                foreach (var rootId in physicalDeletion.EmptiedRootIds) {
                    await scanSnapshots.ClearAsync(rootId, CancellationToken.None);
                }
            }

            // Everything destructive has already committed. Caller cancellation or a transient queue
            // failure cannot truthfully turn the completed deletion into a failed HTTP operation; the
            // regular scan schedule can reconcile later, while the user receives the real success state.
            foreach (var root in scanRoots) {
                var selection = new LibraryScanSelection(
                    Videos: root.ScanVideos,
                    Images: root.ScanImages,
                    Audio: root.ScanAudio,
                    Books: root.ScanBooks,
                    Comics: root.ScanBooks);
                // Deletions know their exact removed paths, so reconcile surgically through the
                // change ledger instead of rematerializing the whole root.
                if (changeIntake is not null &&
                    deletedPathsByRoot.TryGetValue(root.Id, out var deletedPaths) &&
                    deletedPaths.Count > 0) {
                    await LibraryScanJobs.QueueChangedPathsForRootAsync(
                        jobs,
                        changeIntake,
                        root.Id,
                        root.Label,
                        selection,
                        deletedPaths,
                        CancellationToken.None);
                    continue;
                }

                await LibraryScanJobs.QueueScansForRootAsync(
                    jobs,
                    root.Id,
                    root.Label,
                    selection,
                    CancellationToken.None);
            }
        } catch (Exception exception) {
            logger.LogWarning(
                exception,
                "MediaEntityDeletion: files and Entity state were reconciled, but follow-up library scans could not be queued.");
        }
    }

    /// <summary>
    /// Resolves and validates the immutable physical deletion plan without touching disk or lifecycle
    /// state. Outside-owner candidates are bounded to the watched roots actually touched by this operation,
    /// avoiding an all-library Source-row materialization for a single book, episode, or image.
    /// </summary>
    private async Task<PhysicalDeletionPreparation> PreparePhysicalDeletionAsync(
        Guid targetEntityId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) {
        var entityIds = ids.ToArray();
        var paths = (await physicalManagedPaths.ListAsync(entityIds, cancellationToken))
            .Select(path => path.Path)
            .Distinct()
            .ToList();
        if (paths.Count == 0) {
            return PhysicalDeletionPreparation.Success(PhysicalDeletionPlan.Empty);
        }

        var deletionPaths = TopLevelPaths(paths).ToArray();
        var allRoots = await roots.ListRootsAsync(cancellationToken);
        var targets = new List<PhysicalDeletionTarget>();
        var rootFailures = new List<PhysicalDeletionFailure>();
        foreach (var path in deletionPaths) {
            var root = allRoots
                .Where(candidate => IsUnder(candidate.Path, path))
                .OrderByDescending(candidate => candidate.Path.Length)
                .FirstOrDefault();
            if (root is null &&
                generatedSourceRoot is not null &&
                generatedSourceRoot.TryResolve(path, out var generated)) {
                root = generated.Root;
            }
            if (root is null) {
                rootFailures.Add(new PhysicalDeletionFailure(
                    path,
                    "the path is outside every watched library root"));
                continue;
            }

            targets.Add(new PhysicalDeletionTarget(path, root));
        }
        if (rootFailures.Count > 0) {
            return PhysicalDeletionPreparation.Failure(rootFailures);
        }

        // Load only the identity columns but do not SQL-prefix-filter them. PostgreSQL comparison is
        // always case-sensitive while a Windows media filesystem is not; filtering in SQL could omit a
        // case-variant outside owner and make destructive validation unsafe. The bounded in-memory pass
        // below applies the host's canonical FileSystemPathComparison to every physical managed-path
        // owner. Folder provenance is intentionally included here only: it must protect destructive disk
        // cleanup without turning a container into source-backed or fulfilled media.
        var outsideSources = await physicalManagedPaths.ListOutsideAsync(entityIds, cancellationToken);
        var ancestorIds = (await hierarchy.ListAncestorIdsAsync(targetEntityId, cancellationToken)).ToHashSet();
        var ownershipConflicts = new List<PhysicalDeletionFailure>();
        foreach (var deletionPath in deletionPaths) {
            foreach (var outside in outsideSources) {
                var outsidePath = outside.Path;
                if (IsUnder(deletionPath, outsidePath)) {
                    ownershipConflicts.Add(new PhysicalDeletionFailure(
                        deletionPath,
                        $"it also contains source media owned by Entity {outside.EntityId}"));
                    continue;
                }

                if (IsUnder(outsidePath, deletionPath) && !ancestorIds.Contains(outside.EntityId)) {
                    ownershipConflicts.Add(new PhysicalDeletionFailure(
                        deletionPath,
                        $"it overlaps the source folder owned by unrelated Entity {outside.EntityId}"));
                }
            }
        }
        if (ownershipConflicts.Count > 0) {
            return PhysicalDeletionPreparation.Failure(ownershipConflicts);
        }

        return PhysicalDeletionPreparation.Success(new PhysicalDeletionPlan(targets));
    }

    /// <summary>
    /// Permanently applies a preflighted physical plan. A path already gone counts as done; transient
    /// storage failures are returned as structured conflicts so Entity/source rows stay intact.
    /// </summary>
    private async Task<PhysicalDeletionResult> DeletePreparedSourcePathsAsync(
        PhysicalDeletionPlan plan,
        CancellationToken cancellationToken) {
        var deleted = 0;
        var touchedRoots = new List<FileLibraryRoot>();
        var deletedPaths = new List<(FileLibraryRoot Root, string Path)>();
        var emptiedRootIds = new HashSet<Guid>();
        var failures = new List<PhysicalDeletionFailure>();
        foreach (var target in plan.Targets) {
            try {
                await storage.DeleteAsync(
                    new ResolvedFilePath(
                        target.Root,
                        Path.GetRelativePath(target.Root.Path, target.Path),
                        target.Path),
                    cancellationToken);
                deleted++;
                touchedRoots.Add(target.Root);
                deletedPaths.Add((target.Root, target.Path));
                // Never approve a NotFound below. Only the successful part of a multi-file operation
                // has actually changed on disk, even if another path fails and needs a retry.
                if (scanSnapshots is not null) {
                    try {
                        await scanSnapshots.ApproveRemovalAsync(target.Root.Id, target.Path, CancellationToken.None);
                    } catch (Exception exception) {
                        // Failing closed can result in a storage hold but cannot undo the physical deletion.
                        logger.LogWarning(exception, "MediaEntityDeletion: could not record a confirmed file removal for the next scan.");
                    }
                }
                if (LibraryRootContents.IsReachableAndEmpty(target.Root.Path)) {
                    emptiedRootIds.Add(target.Root.Id);
                }
            } catch (OperationCanceledException) {
                throw;
            } catch (FileNotFoundException) {
                deleted++;
                touchedRoots.Add(target.Root);
                deletedPaths.Add((target.Root, target.Path));
            } catch (DirectoryNotFoundException) {
                deleted++;
                touchedRoots.Add(target.Root);
                deletedPaths.Add((target.Root, target.Path));
            } catch (FileOperationException exception) when (exception.Code == ApiProblemCodes.NotFound) {
                deleted++;
                touchedRoots.Add(target.Root);
                deletedPaths.Add((target.Root, target.Path));
            } catch (Exception ex) {
                logger.LogWarning(ex, "MediaEntityDeletion: failed to delete \"{Path}\".", target.Path);
                failures.Add(new PhysicalDeletionFailure(target.Path, ex.Message));
            }
        }

        return new PhysicalDeletionResult(deleted, failures, touchedRoots, deletedPaths, emptiedRootIds);
    }

    /// <summary>Drops paths contained in another listed path, so a folder delete isn't repeated for its children.</summary>
    private static IEnumerable<string> TopLevelPaths(IReadOnlyList<string> paths) {
        var kept = new List<string>();
        foreach (var path in paths.OrderBy(path => path.Length)) {
            if (!kept.Any(top => IsUnder(top, path))) {
                kept.Add(path);
                yield return path;
            }
        }
    }

    /// <summary>True when <paramref name="path"/> equals or lives under <paramref name="parent"/>.</summary>
    private static bool IsUnder(string parent, string path) =>
        FileSystemPathComparison.IsSameOrDescendant(parent, path);
}
