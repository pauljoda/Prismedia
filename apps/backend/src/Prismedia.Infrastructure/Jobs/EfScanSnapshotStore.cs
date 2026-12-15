using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Jobs;

/// <summary>
/// EF Core adapter for <see cref="IScanSnapshotStore"/>. Stores one <see cref="ScannedFileRow"/> per
/// file a scan last saw, keyed by <c>(root, scan kind, path)</c>, and applies a computed delta as the
/// minimal set of inserts, updates, and deletes so a rescan only writes what changed.
/// </summary>
public sealed class EfScanSnapshotStore(PrismediaDbContext db) : IScanSnapshotStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<FileSignature>> LoadAsync(
        Guid rootId, string scanKind, CancellationToken cancellationToken) =>
        await db.ScannedFiles.AsNoTracking()
            .Where(row => row.LibraryRootId == rootId && row.ScanKind == scanKind)
            .Select(row => new FileSignature(row.Path, row.SizeBytes, row.ModifiedTicks) {
                StorageHold = row.StorageHold, RemovalApproved = row.RemovalApproved
            })
            .ToArrayAsync(cancellationToken);

    /// <inheritdoc />
    public async Task ApplyAsync(
        Guid rootId, string scanKind, ScanDelta delta, CancellationToken cancellationToken) {
        if (!delta.HasChanges) {
            return;
        }

        var now = DateTimeOffset.UtcNow;

        // Only the delta's own rows are loaded: a one-file change previously materialized and
        // tracked the entire root snapshot (thousands of rows) just to touch one of them.
        var affectedPaths = delta.Changed
            .Concat(delta.Removed)
            .Select(signature => signature.Path)
            .ToArray();
        var existingRows = affectedPaths.Length > 0
            ? await db.ScannedFiles
                .Where(row => row.LibraryRootId == rootId && row.ScanKind == scanKind &&
                    affectedPaths.Contains(row.Path))
                .ToArrayAsync(cancellationToken)
            : [];

        foreach (var added in delta.Added) {
            db.ScannedFiles.Add(new ScannedFileRow {
                LibraryRootId = rootId,
                ScanKind = scanKind,
                Path = added.Path,
                SizeBytes = added.SizeBytes,
                ModifiedTicks = added.ModifiedTicks,
                UpdatedAt = now
            });
        }

        if (delta.Changed.Count > 0) {
            var changedByPath = delta.Changed.ToDictionary(
                signature => signature.Path, FileSystemPathComparison.Comparer);
            foreach (var row in existingRows) {
                if (!changedByPath.TryGetValue(row.Path, out var signature)) {
                    continue;
                }

                row.SizeBytes = signature.SizeBytes;
                row.ModifiedTicks = signature.ModifiedTicks;
                row.UpdatedAt = now;
                row.StorageHold = false;
                row.RemovalApproved = false;
                // Set-based flag updates may have bypassed this context's tracked snapshot.
                db.Entry(row).Property(file => file.StorageHold).IsModified = true;
                db.Entry(row).Property(file => file.RemovalApproved).IsModified = true;
            }
        }

        if (delta.Removed.Count > 0) {
            var removedPaths = delta.Removed
                .Select(signature => signature.Path)
                .ToHashSet(FileSystemPathComparison.Comparer);
            var toRemove = existingRows
                .Where(row => removedPaths.Contains(row.Path))
                .ToArray();
            db.ScannedFiles.RemoveRange(toRemove);
        }

        // Inserts, updates, and deletes apply in a single transaction so a partially-saved snapshot
        // never disagrees with what the scan just processed.
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task ResetApprovalsAsync(Guid rootId, string scanKind, IReadOnlyCollection<string> paths,
        CancellationToken cancellationToken) {
        if (paths.Count == 0) return;
        var returned = paths.ToArray();
        var rows = db.ScannedFiles.Where(row => row.LibraryRootId == rootId && row.ScanKind == scanKind &&
            row.RemovalApproved && returned.Contains(row.Path));
        if (db.Database.IsRelational()) {
            await rows.ExecuteUpdateAsync(update => update.SetProperty(row => row.RemovalApproved, false), cancellationToken);
            return;
        }

        foreach (var row in await rows.ToArrayAsync(cancellationToken)) row.RemovalApproved = false;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> HasStorageHoldAsync(Guid rootId, CancellationToken cancellationToken) =>
        db.ScannedFiles.AnyAsync(row => row.LibraryRootId == rootId && row.StorageHold, cancellationToken);

    /// <inheritdoc />
    public async Task SetStorageHoldAsync(Guid rootId, string scanKind, IReadOnlyCollection<string> paths,
        CancellationToken cancellationToken) {
        var held = paths.Distinct(FileSystemPathComparison.Comparer).ToArray();
        var snapshot = db.ScannedFiles.Where(row => row.LibraryRootId == rootId && row.ScanKind == scanKind);
        // One statement replaces the set. Never rewrite unmodified signatures or set a hold over
        // an intentional removal that committed after the scanner read its snapshot.
        var changed = held.Length == 0
            ? snapshot.Where(row => row.StorageHold)
            : snapshot.Where(row => row.StorageHold != (!row.RemovalApproved && held.Contains(row.Path)));
        if (db.Database.IsRelational()) {
            await changed.ExecuteUpdateAsync(update => update.SetProperty(row => row.StorageHold, row => !row.StorageHold),
                cancellationToken);
            return;
        }

        foreach (var row in await changed.ToArrayAsync(cancellationToken)) row.StorageHold = !row.StorageHold;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task ApproveRemovalAsync(Guid rootId, string absolutePath, CancellationToken cancellationToken) {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(absolutePath));
        var prefix = path + Path.DirectorySeparatorChar;
        var snapshot = db.ScannedFiles.Where(row => row.LibraryRootId == rootId && !row.RemovalApproved);
        // Removing a directory does not prove a missing child was still there. A held child
        // requires direct evidence of its own return or an explicit reconciliation.
        var matches = OperatingSystem.IsWindows()
            ? snapshot.Where(row => row.Path.ToUpper() == path.ToUpper() ||
                (!row.StorageHold && row.Path.ToUpper().StartsWith(prefix.ToUpper())))
            : snapshot.Where(row => row.Path == path || (!row.StorageHold && row.Path.StartsWith(prefix)));
        if (db.Database.IsRelational()) {
            await matches.ExecuteUpdateAsync(update => update
                .SetProperty(row => row.RemovalApproved, true)
                .SetProperty(row => row.StorageHold, false), cancellationToken);
            return;
        }

        foreach (var row in await matches.ToArrayAsync(cancellationToken)) {
            row.RemovalApproved = true;
            row.StorageHold = false;
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task ClearAsync(Guid rootId, CancellationToken cancellationToken) {
        var snapshot = db.ScannedFiles.Where(row => row.LibraryRootId == rootId);
        // Guard and delete in the same statement. A directory being empty does not by itself
        // authorize accepting the loss of any unrelated files or other scan kinds.
        var rows = snapshot.Where(row => row.RemovalApproved && !snapshot.Any(other => !other.RemovalApproved));
        if (db.Database.IsRelational()) {
            await rows.ExecuteDeleteAsync(cancellationToken);
            return;
        }

        db.ScannedFiles.RemoveRange(await rows.ToArrayAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
    }
}
