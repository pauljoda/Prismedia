using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;

namespace Prismedia.Infrastructure.Acquisition;

/// <summary>Removed-target reconciliation for <see cref="EfMonitorStore"/>.</summary>
public sealed partial class EfMonitorStore {
    private static readonly AcquisitionStatus[] OrphanRetirableStatuses = [
        AcquisitionStatus.Pending,
        AcquisitionStatus.WaitingForRelease,
        AcquisitionStatus.ManualSearchRequired,
        AcquisitionStatus.Searching,
        AcquisitionStatus.AwaitingSelection,
        AcquisitionStatus.Failed,
        AcquisitionStatus.ManualImportRequired
    ];

    /// <summary>Reconciles passive work whose target disappeared or was fulfilled outside that work.</summary>
    private async Task ReconcilePassiveTargetsAsync(CancellationToken cancellationToken) {
        await RetireMissingEntityTargetsAsync(cancellationToken);
        await PromoteOwnedTvContainersAsync(cancellationToken);
        await RetireFulfilledEntityTargetsAsync(cancellationToken);
    }

    // Imports bind the playable episode. A folder is no longer a placeholder once it
    // has an owned episode, even while other children are still being monitored.
    private async Task PromoteOwnedTvContainersAsync(CancellationToken token) {
        var series = EntityKind.VideoSeries.ToCode();
        var season = EntityKind.VideoSeason.ToCode();
        var episode = EntityKind.VideoEpisode.ToCode();
        var active = db.Entities.Where(e => !e.IsLibraryArchived && e.LifecycleClaimKind == null);
        var episodes = active.Where(e => e.KindCode == episode && !e.IsWanted &&
            db.EntityFiles.Any(file => file.EntityId == e.Id && file.Role == EntityFileRole.Source));
        var ownedSeasons = active.Where(s => s.KindCode == season && episodes.Any(e => e.ParentEntityId == s.Id));
        var containers = active.Where(e => e.IsWanted && (e.KindCode == season && episodes.Any(child => child.ParentEntityId == e.Id)
            || e.KindCode == series && (ownedSeasons.Any(child => child.ParentEntityId == e.Id)
                || episodes.Any(child => child.ParentEntityId == e.Id))));
        var ids = await containers.Select(e => e.Id).Take(64).ToArrayAsync(token);
        if (ids.Length == 0) return;
        await lifecycle.ExecuteManyAsync(ids, async ct => {
            var now = DateTimeOffset.UtcNow;
            foreach (var container in await containers.Where(e => ids.Contains(e.Id)).ToArrayAsync(ct)) {
                container.IsWanted = false;
                container.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);
        }, token);
    }

    /// <summary>
    /// Retires passive monitoring rows whose target Entity no longer exists. Imported and cancelled
    /// acquisitions remain as history, while passive work is cancelled and its now-unusable import hints
    /// are removed. Transfer-owning states are deliberately left alone for the normal teardown workflow.
    /// </summary>
    private async Task RetireMissingEntityTargetsAsync(CancellationToken cancellationToken) {
        var missingTargets = await db.Monitors
            .Where(monitor => monitor.EntityId != null
                && !db.Entities.Any(entity => entity.Id == monitor.EntityId))
            .ToArrayAsync(cancellationToken);
        if (missingTargets.Length == 0) {
            return;
        }

        var acquisitionIds = missingTargets
            .Where(monitor => monitor.AcquisitionId != null)
            .Select(monitor => monitor.AcquisitionId!.Value)
            .Distinct()
            .ToArray();
        var acquisitions = await db.Acquisitions
            .Where(acquisition => acquisitionIds.Contains(acquisition.Id))
            .ToArrayAsync(cancellationToken);
        var acquisitionById = acquisitions.ToDictionary(acquisition => acquisition.Id);
        var safelyRetired = missingTargets
            .Where(monitor => monitor.AcquisitionId is not { } acquisitionId
                || !acquisitionById.TryGetValue(acquisitionId, out var acquisition)
                || acquisition.Status is AcquisitionStatus.Imported or AcquisitionStatus.Cancelled
                || OrphanRetirableStatuses.Contains(acquisition.Status))
            .ToArray();
        if (safelyRetired.Length == 0) {
            return;
        }

        var safelyRetiredAcquisitionIds = safelyRetired
            .Where(monitor => monitor.AcquisitionId != null)
            .Select(monitor => monitor.AcquisitionId!.Value)
            .Distinct()
            .ToArray();
        var now = DateTimeOffset.UtcNow;
        foreach (var acquisition in acquisitions.Where(acquisition =>
            safelyRetiredAcquisitionIds.Contains(acquisition.Id)
            && OrphanRetirableStatuses.Contains(acquisition.Status))) {
            acquisition.Status = AcquisitionStatus.Cancelled;
            acquisition.StatusMessage = "Target Entity no longer exists; monitoring was retired.";
            acquisition.ImportCheckpointJson = null;
            acquisition.ImportClaimJobId = null;
            acquisition.UpdatedAt = now;
        }

        db.AcquisitionImportHints.RemoveRange(await db.AcquisitionImportHints
            .Where(hint => safelyRetiredAcquisitionIds.Contains(hint.AcquisitionId))
            .ToArrayAsync(cancellationToken));
        db.Monitors.RemoveRange(safelyRetired);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Cancels passive non-upgrade acquisitions after another import or scan fulfills their complete Entity
    /// subtree. The stable Entity monitor remains Active and detaches from transient acquisition bookkeeping.
    /// </summary>
    private async Task RetireFulfilledEntityTargetsAsync(CancellationToken cancellationToken) {
        var candidates = await (
            from monitor in db.Monitors
            where monitor.AcquisitionId != null
            join acquisition in db.Acquisitions on monitor.AcquisitionId equals acquisition.Id
            where acquisition.EntityId != null
                && acquisition.UpgradeOfAcquisitionId == null
                && OrphanRetirableStatuses.Contains(acquisition.Status)
                && !db.Acquisitions.Any(recovery => recovery.RecoveryOfAcquisitionId == acquisition.Id)
            select new { Monitor = monitor, Acquisition = acquisition })
            .ToArrayAsync(cancellationToken);
        if (candidates.Length == 0) {
            return;
        }

        var fulfilledEntityIds = await new EfEntityFulfillmentProjection(db).ResolveAsync(
            candidates.Select(candidate => candidate.Acquisition.EntityId!.Value).Distinct().ToArray(),
            cancellationToken);
        var fulfilled = candidates
            .Where(candidate => fulfilledEntityIds.Contains(candidate.Acquisition.EntityId!.Value))
            .ToArray();
        if (fulfilled.Length == 0) {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var acquisitionIds = new HashSet<Guid>();
        foreach (var candidate in fulfilled) {
            candidate.Acquisition.Status = AcquisitionStatus.Cancelled;
            candidate.Acquisition.StatusMessage = AcquisitionReconciliationMessage.FulfilledElsewhere;
            candidate.Acquisition.ImportCheckpointJson = null;
            candidate.Acquisition.ImportClaimJobId = null;
            candidate.Acquisition.UpdatedAt = now;
            acquisitionIds.Add(candidate.Acquisition.Id);

            candidate.Monitor.EntityId ??= candidate.Acquisition.EntityId;
            candidate.Monitor.AcquisitionId = null;
            candidate.Monitor.UpdatedAt = now;
        }

        db.AcquisitionImportHints.RemoveRange(await db.AcquisitionImportHints
            .Where(hint => acquisitionIds.Contains(hint.AcquisitionId))
            .ToArrayAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
    }
}
