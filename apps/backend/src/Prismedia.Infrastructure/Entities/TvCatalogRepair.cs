using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Repairs one explicitly selected season with no file or download client operations.</summary>
public sealed partial class TvCatalogRepair(PrismediaDbContext db, IEntityLifecycleMutationLease lifecycle) {
    /// <summary>Identifies the series, retained season, and optional fileless duplicate to reconcile.</summary>
    public sealed record Request(Guid SeriesId, Guid SeasonId, Guid? DuplicateSeasonId = null,
        SourceMove? MoveSource = null, bool KeepReviewWithSeason = false);

    /// <summary>Reassigns one explicitly reviewed source, backed by the checksum of its fully verified bytes.</summary>
    public sealed record SourceMove(Guid FileId, Guid FromEpisodeId, Guid ToEpisodeId, string Sha256);

    /// <summary>Moves a paused review to the surviving season with its existing acquisition and monitor IDs.</summary>
    public sealed record ReviewMove(Guid AcquisitionId, Guid MonitorId, Guid FromSeasonId, Guid ToSeasonId);

    /// <summary>Catalog state required to review a repair and record its original placement.</summary>
    public sealed record State(Guid Id, string Kind, string Title, int? Order, Guid? ParentId, bool Wanted,
        bool Archived, DateTimeOffset UpdatedAt);

    /// <summary>A proposed change to one catalog row.</summary>
    public sealed record Change(State Before, Guid? ParentId, bool Wanted, bool Archived);

    /// <summary>Changes, or an explanation of the condition that prevented a safe repair.</summary>
    public sealed record Result(string? Confirmation, IReadOnlyList<Change> Changes, string? Blocker = null,
        SourceMove? Source = null, ReviewMove? Review = null);

    /// <summary>Previews the catalog changes, or applies an unchanged preview under the Entity lifecycle lease.</summary>
    public async Task<Result> RunAsync(Request request, string? confirmation, CancellationToken token) {
        if (confirmation is null) return await ReadPlanAsync(request, token);

        var ids = await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token);
        if (ids.Count == 0) return Block("The series no longer exists.");
        var result = Block("A catalog lifecycle operation is already in progress.");
        var locked = await lifecycle.ExecuteManyAsync(ids, async leaseToken => {
            // Prevent a new job from taking a series snapshot between the quiet-window check and commit.
            // NOWAIT lets a competing queue transaction finish without cross-lock deadlocks.
            if (db.Database.IsNpgsql()) {
                await db.Database.ExecuteSqlRawAsync("LOCK TABLE job_runs IN SHARE MODE NOWAIT", leaseToken);
            }

            result = await ReadPlanAsync(request, leaseToken);
            if (result.Blocker is not null) return;
            if (result.Confirmation != confirmation) {
                result = Block("The catalog changed since preview. Review a fresh preview.");
                return;
            }

            var changes = result.Changes.ToDictionary(change => change.Before.Id);
            var changeIds = changes.Keys.ToArray();
            var now = DateTimeOffset.UtcNow;
            foreach (var row in await db.Entities.Where(row => changeIds.Contains(row.Id)).ToArrayAsync(leaseToken)) {
                var change = changes[row.Id];
                row.ParentEntityId = change.ParentId;
                row.IsWanted = change.Wanted;
                row.IsLibraryArchived = change.Archived;
                row.UpdatedAt = now;
            }
            if (result.Source is { } move) {
                var file = await db.EntityFiles.SingleAsync(row => row.Id == move.FileId, leaseToken);
                var media = await db.MediaSources.SingleAsync(row => row.EntityFileId == move.FileId, leaseToken);
                file.EntityId = move.ToEpisodeId;
                media.EntityId = move.ToEpisodeId;
                file.UpdatedAt = now;
                media.UpdatedAt = now;
                foreach (var stream in await db.MediaStreams.Where(row => row.MediaSourceId == media.Id).ToArrayAsync(leaseToken)) {
                    stream.EntityId = move.ToEpisodeId;
                }
                foreach (var fingerprint in await db.EntityFileFingerprints
                    .Where(row => row.EntityFileId == file.Id).ToArrayAsync(leaseToken)) {
                    fingerprint.EntityId = move.ToEpisodeId;
                }
            }
            if (result.Review is { } review) {
                var acquisition = await db.Acquisitions.SingleAsync(row => row.Id == review.AcquisitionId, leaseToken);
                var monitor = await db.Monitors.SingleAsync(row => row.Id == review.MonitorId, leaseToken);
                db.Entry(acquisition).Property(row => row.EntityId).CurrentValue = review.ToSeasonId;
                db.Entry(monitor).Property(row => row.EntityId).CurrentValue = review.ToSeasonId;
            }
            await db.SaveChangesAsync(leaseToken);
        }, token);
        return locked ? result : Block("A catalog lifecycle operation is already in progress.");
    }

    private async Task<Result> ReadPlanAsync(Request request, CancellationToken token) {
        var selectedIds = request.DuplicateSeasonId is { } duplicateId
            ? new[] { request.SeasonId, duplicateId }
            : [request.SeasonId];
        var seriesKind = EntityKind.VideoSeries.ToCode();
        var seasonKind = EntityKind.VideoSeason.ToCode();
        var episodeKind = EntityKind.VideoEpisode.ToCode();
        var series = await db.Entities.AsNoTracking()
            .AnyAsync(row => row.Id == request.SeriesId && row.KindCode == seriesKind && !row.IsLibraryArchived, token);
        var rows = await db.Entities.AsNoTracking().Where(row =>
                selectedIds.Contains(row.Id) || row.ParentEntityId.HasValue && selectedIds.Contains(row.ParentEntityId.Value))
            .OrderBy(row => row.Id)
            .Select(row => new State(row.Id, row.KindCode, row.Title, row.SortOrder, row.ParentEntityId,
                row.IsWanted, row.IsLibraryArchived, row.UpdatedAt))
            .ToArrayAsync(token);
        var season = rows.SingleOrDefault(row => row.Id == request.SeasonId);
        if (!series || season is null || season.ParentId != request.SeriesId || season.Kind != seasonKind
            || season.Archived || season.Order is not >= 0 || request.DuplicateSeasonId == request.SeasonId) {
            return Block("Select a visible TV season belonging to the specified series.");
        }

        var duplicate = rows.SingleOrDefault(row => row.Id == request.DuplicateSeasonId);
        if (duplicate is null && (request.MoveSource is not null || request.KeepReviewWithSeason)) {
            return Block("Source or review reassignment requires an explicitly selected duplicate season.");
        }
        if (request.DuplicateSeasonId is not null && (duplicate is null || duplicate.Kind != seasonKind
            || duplicate.ParentId != request.SeriesId || duplicate.Order != season.Order || duplicate.Archived
            || Normalize(duplicate.Title) != Normalize(season.Title))) {
            return Block("The duplicate must be a visible season with the same series, title, and position.");
        }
        var episodeIds = rows.Where(row => row.Kind == episodeKind).Select(row => row.Id).ToArray();
        var owned = await db.EntityFiles.AsNoTracking().Where(row =>
                (row.Role == EntityFileRole.Source || row.Role == EntityFileRole.UnavailableSource)
                && (selectedIds.Contains(row.EntityId) || episodeIds.Contains(row.EntityId)))
            .Select(row => new { row.Id, row.EntityId, row.Role }).OrderBy(row => row.Id).ToArrayAsync(token);
        var playableIds = owned.Where(row => row.Role == EntityFileRole.Source).Select(row => row.EntityId).ToHashSet();
        var keeperEpisodes = rows.Where(row => row.ParentId == season.Id && row.Kind == episodeKind).ToArray();
        if (!keeperEpisodes.Any(row => playableIds.Contains(row.Id))) {
            return Block("The retained season must already have playable sources.");
        }

        var changes = new List<Change>();
        if (season.Wanted) changes.Add(new(season, season.ParentId, Wanted: false, Archived: false));
        ReviewMove? reviewMove = null;
        if (duplicate is not null) {
            var children = rows.Where(row => row.ParentId == duplicate.Id).ToArray();
            var duplicateIds = children.Select(row => row.Id).Append(duplicate.Id).ToArray();
            var identities = await db.EntityExternalIds.AsNoTracking()
                .Where(row => selectedIds.Contains(row.EntityId) || episodeIds.Contains(row.EntityId))
                .Select(row => new { row.EntityId, row.Provider, row.Value }).ToArrayAsync(token);
            var external = identities.ToLookup(row => row.EntityId, row => (row.Provider, row.Value));
            if (!external[season.Id].Intersect(external[duplicate.Id]).Any()) {
                return Block("The two season records lack a shared external season identity.");
            }
            if (owned.Any(row => duplicateIds.Contains(row.EntityId))
                || await db.MediaSources.AsNoTracking().AnyAsync(row => duplicateIds.Contains(row.EntityId), token)
                || await db.Entities.AsNoTracking().AnyAsync(row => row.ParentEntityId.HasValue
                    && episodeIds.Contains(row.ParentEntityId.Value), token)
                || children.Length == 0 || children.Any(row => row.Kind != episodeKind || row.Archived || row.Order is not > 0)
                || children.GroupBy(row => row.Order).Any(group => group.Count() != 1)) {
                return Block("The duplicate has source ownership or a structure that needs manual reconciliation.");
            }

            if (request.MoveSource is { } move) {
                var oldOwner = keeperEpisodes.SingleOrDefault(row => row.Id == move.FromEpisodeId);
                var target = children.SingleOrDefault(row => row.Id == move.ToEpisodeId);
                if (oldOwner is null || target is null || target.Order == oldOwner.Order
                    || keeperEpisodes.Any(row => row.Order == target.Order)
                    || !keeperEpisodes.Any(row => row.Id != oldOwner.Id && row.Order == oldOwner.Order
                        && Normalize(row.Title) == Normalize(oldOwner.Title) && playableIds.Contains(row.Id))
                    || !await MatchesReviewedFileAsync(move, token)) {
                    return Block("The reviewed source cannot be reassigned without leaving an ambiguous or unsupported owner.");
                }
                changes.Add(new(oldOwner, ParentId: null, Wanted: false, Archived: true));
                keeperEpisodes = keeperEpisodes.Where(row => row.Id != oldOwner.Id).ToArray();
            }
            var positions = keeperEpisodes.ToLookup(row => row.Order);
            foreach (var child in children.OrderBy(row => row.Order)) {
                var occupants = positions[child.Order].ToArray();
                var matches = occupants.Where(row => Normalize(row.Title) == Normalize(child.Title)).ToArray();
                if (occupants.Length == 0 && keeperEpisodes.All(row => Normalize(row.Title) != Normalize(child.Title))) {
                    changes.Add(new(child, season.Id,
                        child.Wanted && request.MoveSource?.ToEpisodeId != child.Id, Archived: false));
                } else if (matches.Length == 1 && (occupants.Length == 1
                           || external[matches[0].Id].Intersect(external[child.Id]).Any())) {
                    changes.Add(new(child, duplicate.Id, Wanted: false, Archived: true));
                } else {
                    return Block($"Episode {child.Order} ({child.Title}) has conflicting catalog owners.");
                }
            }

            // Keep the whole historical record addressable by ID. Detach the archived root so
            // scanners and importers on older servers also see exactly one structural season.
            changes.Add(new(duplicate, ParentId: null, Wanted: false, Archived: true));

            if (request.KeepReviewWithSeason) {
                var held = await db.Acquisitions.AsNoTracking()
                    .Where(row => row.EntityId == duplicate.Id && row.Status == AcquisitionStatus.ManualImportRequired)
                    .Select(row => row.Id).ToArrayAsync(token);
                if (held.Length != 1
                    || await db.Acquisitions.AsNoTracking().AnyAsync(row => row.EntityId == season.Id, token)
                    || await db.Monitors.AsNoTracking().AnyAsync(row => row.EntityId == season.Id, token)) {
                    return Block("The retained season already has acquisition state, or the duplicate has no single held review.");
                }
                var monitors = await db.Monitors.AsNoTracking().Where(row => row.EntityId == duplicate.Id
                    && row.AcquisitionId == held[0] && row.Status == MonitorStatus.Paused)
                    .Select(row => row.Id).ToArrayAsync(token);
                if (monitors.Length != 1) return Block("The import review must have one linked paused monitor.");
                reviewMove = new(held[0], monitors[0], duplicate.Id, season.Id);
            }
        }

        var blocker = await ReadOperationBlockerAsync(request.SeriesId, rows.Select(row => row.Id).ToArray(),
            changes.Select(change => change.Before.Id).ToArray(), reviewMove?.AcquisitionId, token);
        if (blocker is not null) return Block(blocker);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { request, changes, owned, reviewMove });
        return new(Convert.ToHexString(SHA256.HashData(bytes)), changes, Source: request.MoveSource, Review: reviewMove);
    }

    private async Task<bool> MatchesReviewedFileAsync(SourceMove move, CancellationToken token) {
        var files = await db.EntityFiles.AsNoTracking().Where(row =>
                row.EntityId == move.FromEpisodeId && row.Role == EntityFileRole.Source)
            .Select(row => new { row.Id, row.Path, row.SizeBytes }).ToArrayAsync(token);
        if (files.Length != 1 || files[0].Id != move.FileId) return false;
        var source = files[0];
        var media = await db.MediaSources.AsNoTracking()
            .Where(row => row.EntityId == move.FromEpisodeId || row.EntityFileId == source.Id || row.Path == source.Path)
            .Select(row => new { row.EntityId, row.EntityFileId, row.Path }).ToArrayAsync(token);
        if (media.Length != 1 || media[0].EntityId != move.FromEpisodeId || media[0].EntityFileId != source.Id
            || media[0].Path != source.Path
            || await db.EntityFiles.AsNoTracking().AnyAsync(row => row.Id != source.Id && row.Path == source.Path
                && (row.Role == EntityFileRole.Source || row.Role == EntityFileRole.UnavailableSource), token)) return false;
        if (await db.EntityFileFingerprints.AsNoTracking().AnyAsync(row => row.EntityId == move.ToEpisodeId, token)) return false;
        return await HasReviewedBytesAsync(source.Path, source.SizeBytes, move.Sha256, token);
    }

    private static async Task<bool> HasReviewedBytesAsync(string path, long? expectedSize, string sha256, CancellationToken token) {
        try {
            var info = new FileInfo(path);
            if (!info.Exists || info.LinkTarget is not null || expectedSize != info.Length) return false;
            var lastWrite = info.LastWriteTimeUtc;
            await using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            info.Refresh();
            return info.Exists && info.LastWriteTimeUtc == lastWrite && info.Length == expectedSize
                && string.Equals(hash, sha256, StringComparison.OrdinalIgnoreCase);
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    private async Task<string?> ReadOperationBlockerAsync(Guid seriesId, Guid[] affectedIds, Guid[] changedIds,
        Guid? retainedReviewId, CancellationToken token, bool allowTrickplay = false) {
        var ids = (await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(seriesId, token)).ToArray();
        var jobs = await db.Acquisitions.AsNoTracking().Where(row => row.EntityId.HasValue && ids.Contains(row.EntityId.Value))
            .Select(row => new { row.Id, EntityId = row.EntityId!.Value, row.Status, row.TeardownIntent, row.ImportClaimJobId })
            .ToArrayAsync(token);
        if (jobs.Any(row => row.Status is AcquisitionStatus.Importing or AcquisitionStatus.Downloaded or AcquisitionStatus.Stopping
                || row.TeardownIntent is not null || row.ImportClaimJobId is not null)) {
            return "A series import or teardown is still in progress.";
        }
        var allJobTargets = ids.Concat(jobs.Select(row => row.Id)).Select(id => id.ToString()).ToArray();
        if (await db.JobRuns.AsNoTracking().AnyAsync(row => (row.Status == JobRunStatus.Queued || row.Status == JobRunStatus.Running)
            && (!allowTrickplay || row.Type != JobType.GenerateTrickplay)
            && (row.TargetEntityId != null && allJobTargets.Contains(row.TargetEntityId)
                || row.Type == JobType.ScanLibrary && row.Status == JobRunStatus.Running), token)) {
            return "A scan or queued series job must finish before repairing the catalog.";
        }
        var affectedAcquisitions = jobs.Where(row => affectedIds.Contains(row.EntityId)).Select(row => row.Id).ToArray();
        if (await db.Monitors.AsNoTracking().AnyAsync(row =>
                (row.EntityId.HasValue && affectedIds.Contains(row.EntityId.Value)
                    || row.AcquisitionId.HasValue && affectedAcquisitions.Contains(row.AcquisitionId.Value))
                && row.Status != MonitorStatus.Paused && row.Status != MonitorStatus.Fulfilled, token)) {
            return "Pause active monitors for the selected seasons before repairing them.";
        }
        var changedAcquisitions = jobs.Where(row => changedIds.Contains(row.EntityId) && row.Id != retainedReviewId).ToArray();
        if (changedAcquisitions.Any(row => row.Status is not (AcquisitionStatus.Imported or AcquisitionStatus.Cancelled
            or AcquisitionStatus.Failed or AcquisitionStatus.Downloading))) {
            return "A changed entity still has an acquisition that needs attention.";
        }
        var downloading = changedAcquisitions.Where(row => row.Status == AcquisitionStatus.Downloading).Select(row => row.Id).ToArray();
        var stopped = await db.DownloadTransfers.AsNoTracking()
            .Where(row => downloading.Contains(row.AcquisitionId)
                && (row.State == QBittorrentProtocol.StoppedDownload || row.State == QBittorrentProtocol.PausedDownload))
            .Select(row => row.AcquisitionId).ToArrayAsync(token);
        return downloading.Except(stopped).Any() ? "A downloading acquisition is not confirmed paused." : null;
    }

    private static string Normalize(string title) => ReleaseTitleText.Normalize(title).TrimEnd('!', '?', '.');

    private static Result Block(string reason) => new(null, [], reason);
}
