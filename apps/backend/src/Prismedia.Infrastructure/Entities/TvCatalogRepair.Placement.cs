using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class TvCatalogRepair {
    /// <summary>Matches verified bytes to an exact episode, with explicit owners for any existing file.</summary>
    public sealed record ReviewedPlacement(Guid EpisodeId, int Number, string Title, string SourcePath, string Sha256,
        string TargetName, Guid? ExistingFileId, Guid? ArchiveOwnerId);

    /// <summary>Identifies a legacy source owner to archive without moving or deleting its file.</summary>
    public sealed record LegacyOwner(Guid EntityId, Guid FileId, string Path);

    /// <summary>Describes a completely reviewed season and its legacy files.</summary>
    public sealed record PlacementRequest(Guid SeriesId, Guid SeasonId, Guid AcquisitionId,
        IReadOnlyList<ReviewedPlacement> Episodes, IReadOnlyList<LegacyOwner> Archive);

    /// <summary>Reports an exact preview or why placement was refused.</summary>
    public sealed record PlacementResult(string? Confirmation, int Episodes, int LegacyOwners, string? Blocker = null);

    /// <summary>Places an explicitly mapped season while keeping every original path and acquisition record.</summary>
    public async Task<PlacementResult> PlaceReviewedSeasonAsync(PlacementRequest request, string? confirmation,
        CancellationToken token) {
        var plan = await ReadPlacementAsync(request, token, verifyBytes: true);
        if (confirmation is null || plan.Result.Blocker is not null) return plan.Result;
        if (confirmation != plan.Result.Confirmation) return PlacementBlocked("The reviewed placement changed. Preview it again.").Result;

        var ids = await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token);
        ids = ids.Concat(request.Episodes.Select(episode => episode.ArchiveOwnerId).OfType<Guid>()).Distinct().ToArray();
        var result = PlacementBlocked("Another catalog operation is in progress.").Result;
        var created = new List<string>();
        try {
            await lifecycle.ExecuteManyAsync(ids, async leaseToken => {
                if (db.Database.IsNpgsql()) {
                    await db.Database.ExecuteSqlRawAsync("LOCK TABLE job_runs IN SHARE MODE NOWAIT", leaseToken);
                }
                var current = await ReadPlacementAsync(request, leaseToken, verifyBytes: false);
                if (current.Result.Confirmation != confirmation) {
                    result = current.Result.Blocker is not null ? current.Result
                        : PlacementBlocked("The reviewed placement changed. Preview it again.").Result;
                    return;
                }
                await ApplyReviewedPlacementAsync(current, request, created, leaseToken);
                result = current.Result;
            }, token);
        } catch {
            // Originals were never removed. Roll back only links that this attempt created and
            // that did not make it into the committed catalog.
            foreach (var path in created) {
                if (!await db.EntityFiles.AsNoTracking().AnyAsync(file => file.Path == path, CancellationToken.None)) {
                    File.Delete(path);
                }
            }
            throw;
        }
        return result;
    }

    private async Task ApplyReviewedPlacementAsync(PlacementPlan plan, PlacementRequest request, List<string> created,
        CancellationToken token) {
        var root = plan.Root!;
        var now = DateTimeOffset.UtcNow;
        var exclusions = await db.MediaFileIgnores.AsNoTracking().Where(item => item.LibraryRootId == root.Id)
            .Select(item => item.Path).ToHashSetAsync(token);
        foreach (var legacy in request.Archive) {
            var owner = await db.Entities.SingleAsync(item => item.Id == legacy.EntityId, token);
            if (plan.Entries.All(entry => entry.DisplacedFile?.EntityId != owner.Id)) {
                owner.IsLibraryArchived = true;
                owner.IsWanted = false;
                owner.ParentEntityId = null;
                owner.UpdatedAt = now;
            }
            if (plan.Entries.All(entry => entry.ExistingFile?.Id != legacy.FileId)) {
                var archivedFile = await db.EntityFiles.SingleAsync(item => item.Id == legacy.FileId, token);
                archivedFile.Role = EntityFileRole.UnavailableSource;
            }
            Exclude(legacy.Path);
        }
        foreach (var entry in plan.Entries) {
            var episode = await db.Entities.SingleAsync(item => item.Id == entry.Input.EpisodeId, token);
            if (entry.DisplacedFile is { } displaced) {
                await MoveFileRecordAsync(displaced.Id, entry.Input.ArchiveOwnerId!.Value, displaced.Path, archive: true);
                Exclude(displaced.Path);
            }
            if (entry.ExistingFile is { } existing) {
                var owner = await db.Entities.SingleAsync(item => item.Id == existing.EntityId, token);
                owner.IsLibraryArchived = true;
                owner.IsWanted = false;
                owner.ParentEntityId = null;
                owner.UpdatedAt = now;
                Exclude(existing.Path);
                await MoveFileRecordAsync(existing.Id, episode.Id, entry.Destination, archive: false);
            } else {
                db.EntityFiles.Add(new EntityFileRow {
                    Id = Guid.NewGuid(), EntityId = episode.Id, Path = entry.Destination, SizeBytes = entry.SourceBytes,
                    Role = EntityFileRole.Source, Source = FileSourceKind.Scan.ToCode(), CreatedAt = now, UpdatedAt = now
                });
            }
            if (!await db.EntityLibraryRoots.AnyAsync(item => item.EntityId == episode.Id && item.LibraryRootId == root.Id, token)) {
                db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = episode.Id, LibraryRootId = root.Id });
            }
            episode.IsWanted = false;
            episode.UpdatedAt = now;
            if (!HardLink.TryCreate(entry.Input.SourcePath, entry.Destination)) {
                throw new IOException("A verified episode could not be published as an exact hard link; originals were preserved.");
            }
            created.Add(entry.Destination);
        }
        await db.SaveChangesAsync(token);

        void Exclude(string path) {
            var relative = Path.GetRelativePath(root.Path, path).Replace('\\', '/');
            if (!exclusions.Add(relative)) return;
            db.MediaFileIgnores.Add(new MediaFileIgnoreRow {
                LibraryRootId = root.Id, Path = relative, Kind = FileEntryKind.File.ToCode(),
                EntityKindCode = EntityKind.VideoEpisode.ToCode(), Reason = MediaFileIgnoreReason.ExcludedFromLibrary.ToCode(),
                CreatedAt = now, UpdatedAt = now
            });
        }

        async Task MoveFileRecordAsync(Guid fileId, Guid owner, string path, bool archive) {
            var file = await db.EntityFiles.SingleAsync(item => item.Id == fileId, token);
            file.EntityId = owner;
            file.Path = path;
            if (archive) file.Role = EntityFileRole.UnavailableSource;
            file.UpdatedAt = now;
            var media = await db.MediaSources.SingleAsync(item => item.EntityFileId == fileId, token);
            media.EntityId = owner;
            media.Path = path;
            media.UpdatedAt = now;
            foreach (var stream in await db.MediaStreams.Where(item => item.MediaSourceId == media.Id).ToArrayAsync(token)) {
                stream.EntityId = owner;
            }
            foreach (var fingerprint in await db.EntityFileFingerprints.Where(item => item.EntityFileId == fileId).ToArrayAsync(token)) {
                fingerprint.EntityId = owner;
            }
        }
    }

    private async Task<PlacementPlan> ReadPlacementAsync(PlacementRequest request, CancellationToken token, bool verifyBytes) {
        var seasonKind = EntityKind.VideoSeason.ToCode();
        var episodeKind = EntityKind.VideoEpisode.ToCode();
        var hold = await db.Acquisitions.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.AcquisitionId
            && item.EntityId == request.SeasonId && item.Kind == EntityKind.VideoSeason
            && item.Status == AcquisitionStatus.ManualImportRequired && item.ImportCheckpointJson == null
            && item.ImportClaimJobId == null && item.TeardownIntent == null, token);
        if (hold is null || !await db.Entities.AnyAsync(item => item.Id == request.SeasonId
            && item.ParentEntityId == request.SeriesId && item.KindCode == seasonKind && !item.IsLibraryArchived, token)) {
            return PlacementBlocked("The reviewed season is not in a quiet import hold.");
        }
        var root = await db.LibraryRoots.AsNoTracking().SingleOrDefaultAsync(item => item.Id == hold.TargetLibraryRootId
            && item.Enabled && item.ScanVideos, token);
        var folderCode = EntitySourceCode.Folder.ToCode();
        var folder = await db.EntitySources.AsNoTracking().Where(item => item.EntityId == request.SeasonId && item.Code == folderCode)
            .Select(item => item.Value).SingleOrDefaultAsync(token);
        var seasonNumber = await db.Entities.AsNoTracking().Where(item => item.Id == request.SeasonId)
            .Select(item => item.SortOrder).SingleAsync(token);
        if (root is null || folder is null || !Directory.Exists(folder) || !WithinRoot(root.Path, folder)
            || request.Episodes.Count == 0 || request.Episodes.Select(item => item.EpisodeId).Distinct().Count() != request.Episodes.Count
            || request.Episodes.Select(item => item.Number).Distinct().Count() != request.Episodes.Count
            || request.Episodes.Where(item => item.ArchiveOwnerId is not null).Select(item => item.ArchiveOwnerId).Distinct().Count()
                != request.Episodes.Count(item => item.ArchiveOwnerId is not null)
            || request.Archive.Select(item => item.EntityId).Distinct().Count() != request.Archive.Count) {
            return PlacementBlocked("The reviewed placements do not identify a unique watched season and episode set.");
        }
        var treeIds = (await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token)).ToArray();
        var archiveIds = request.Episodes.Select(item => item.ArchiveOwnerId).OfType<Guid>().Distinct().ToArray();
        var selectedFileIds = request.Episodes.Select(item => item.ExistingFileId).OfType<Guid>()
            .Concat(request.Archive.Select(item => item.FileId)).Distinct().ToArray();
        var nodes = await db.Entities.AsNoTracking().Where(item => item.KindCode == episodeKind
                && (treeIds.Contains(item.Id) || archiveIds.Contains(item.Id)))
            .ToDictionaryAsync(item => item.Id, token);
        var sources = await db.EntityFiles.AsNoTracking().Where(item => item.Role == EntityFileRole.Source
                && (treeIds.Contains(item.EntityId) || archiveIds.Contains(item.EntityId) || selectedFileIds.Contains(item.Id)))
            .ToArrayAsync(token);
        var files = sources.ToDictionary(item => item.Id);
        var byOwner = sources.ToLookup(item => item.EntityId);
        var currentIds = nodes.Values.Where(item => item.ParentEntityId == request.SeasonId && !item.IsLibraryArchived)
            .Select(item => item.Id).ToHashSet();
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expectedSeasonIds = request.Episodes.Select(item => item.EpisodeId).Concat(request.Archive.Select(item => item.EntityId))
            .ToHashSet();
        if (!currentIds.SetEquals(expectedSeasonIds) || request.Episodes.Any(item => item.Number < 1)
            || request.Archive.Any(item => !files.TryGetValue(item.FileId, out var file) || file.EntityId != item.EntityId
                || file.Path != item.Path || !nodes.TryGetValue(item.EntityId, out var owner)
                || owner.ParentEntityId != request.SeasonId || !WithinRoot(root.Path, file.Path)
                || byOwner[item.EntityId].Count() != 1 || !File.Exists(file.Path))) {
            return PlacementBlocked("The reviewed catalog or an original source owner has changed.");
        }

        var entries = new List<PlacementEntry>();
        foreach (var item in request.Episodes) {
            var existing = item.ExistingFileId is { } fileId ? files.GetValueOrDefault(fileId) : null;
            var current = byOwner[item.EpisodeId].ToArray();
            var destination = Path.Combine(folder, item.TargetName);
            var numbering = TvReleaseTokens.ParseEpisodes(item.TargetName);
            if (!nodes.TryGetValue(item.EpisodeId, out var target) || target.ParentEntityId != request.SeasonId
                || target.Title != item.Title || target.SortOrder != item.Number || Path.GetFileName(item.TargetName) != item.TargetName
                || !TvImportPlanBuilder.IsVideoFile(item.TargetName) || numbering is null
                || numbering.Value.Season != seasonNumber || !numbering.Value.Episodes.SequenceEqual([item.Number])
                || !destinations.Add(destination) || File.Exists(destination)
                || await db.EntityFiles.AnyAsync(file => file.Path == destination, token)
                || item.ExistingFileId is not null && (existing is null || existing.Path != item.SourcePath
                    || !treeIds.Contains(existing.EntityId) || byOwner[existing.EntityId].Count() != 1
                    || !WithinRoot(root.Path, existing.Path))
                || current.Length != (item.ArchiveOwnerId is null ? 0 : 1)
                || item.ArchiveOwnerId is { } archiveId && (!nodes.TryGetValue(archiveId, out var archive)
                    || !archive.IsLibraryArchived || archive.Title != target.Title || byOwner[archiveId].Any())) {
                return PlacementBlocked($"Episode {item.Number} has a changed target, archive, or source owner.");
            }
            var fileInfo = new FileInfo(item.SourcePath);
            if (!fileInfo.Exists || fileInfo.LinkTarget is not null || existing is not null && existing.SizeBytes != fileInfo.Length
                || verifyBytes && !await HasReviewedBytesAsync(item.SourcePath, fileInfo.Length, item.Sha256, token)) {
                return PlacementBlocked($"The verified file for episode {item.Number} is unavailable or has different bytes.");
            }
            entries.Add(new(item, destination, fileInfo.Length, fileInfo.LastWriteTimeUtc, existing, current.SingleOrDefault()));
        }
        if (await ReadOperationBlockerAsync(request.SeriesId, [request.SeasonId], [], hold.Id, token) is { } blocker) {
            return PlacementBlocked(blocker);
        }
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(new { request, hold.UpdatedAt, folder,
            Entries = entries.OrderBy(item => item.Input.Number), Root = root.Id });
        return new(new(Convert.ToHexString(SHA256.HashData(snapshot)), entries.Count, request.Archive.Count), root, entries);
    }

    private static bool WithinRoot(string root, string path) {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != "." && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static PlacementPlan PlacementBlocked(string reason) => new(new(null, 0, 0, reason), null, []);
    private sealed record PlacementPlan(PlacementResult Result, LibraryRootRow? Root, IReadOnlyList<PlacementEntry> Entries);
    private sealed record PlacementEntry(ReviewedPlacement Input, string Destination, long SourceBytes, DateTime SourceWritten,
        EntityFileRow? ExistingFile, EntityFileRow? DisplacedFile);
}
