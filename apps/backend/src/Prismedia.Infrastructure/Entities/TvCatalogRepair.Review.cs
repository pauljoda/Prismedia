using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class TvCatalogRepair {
    /// <summary>Records the attached file and reviewed whole-file checksum for one covered episode.</summary>
    public sealed record ReviewedEpisode(Guid EntityId, string Sha256);

    /// <summary>An operator-reviewed alternate container covered by one of the attached episodes.</summary>
    public sealed record RetainedVideo(string RelativePath, string Sha256, Guid AttachedEpisodeId);

    /// <summary>Closes only the specified hold after the current catalog and exact reviewed bytes agree.</summary>
    public sealed record ReviewRequest(Guid SeriesId, Guid AcquisitionId, IReadOnlyList<ReviewedEpisode> Episodes,
        IReadOnlyList<RetainedVideo> Retained);

    /// <summary>Reports the exact review token or the reason the hold could not safely be closed.</summary>
    public sealed record ReviewResult(string? Confirmation, int Attached, int Retained, string? Blocker = null);

    /// <summary>Reconciles a hold without removing, resuming, or handing off its transfer.</summary>
    public async Task<ReviewResult> ResolveReviewAsync(ReviewRequest request, string? confirmation, CancellationToken token) {
        var plan = await ReadHoldPlanAsync(request, token);
        if (confirmation is null || plan.Result.Blocker is not null) return plan.Result;
        if (confirmation != plan.Result.Confirmation) return ReviewBlocked("The review has changed since preview.");
        var ids = await new EfEntityHierarchyReader(db).ListSubtreeIdsAsync(request.SeriesId, token);
        var result = ReviewBlocked("Another catalog operation is in progress.");
        await lifecycle.ExecuteManyAsync(ids, async leaseToken => {
            if (db.Database.IsNpgsql()) {
                await db.Database.ExecuteSqlRawAsync("LOCK TABLE job_runs IN SHARE MODE NOWAIT", leaseToken);
            }
            var current = await ReadHoldPlanAsync(request, leaseToken, verifyBytes: false);
            if (current.Result.Confirmation != confirmation) {
                result = current.Result.Blocker is not null ? current.Result : ReviewBlocked("The review has changed since preview.");
                return;
            }
            var row = await db.Acquisitions.SingleAsync(item => item.Id == request.AcquisitionId, leaseToken);
            var season = await db.Entities.SingleAsync(item => item.Id == row.EntityId, leaseToken);
            var now = DateTimeOffset.UtcNow;
            var message = request.Retained.Count > 0
                ? "Reviewed retained video coverage. The corresponding episode is already attached; the payload was preserved."
                : "Reconciled the season against verified library sources. The original download was preserved.";
            if (current.Ledger is { } ledger) {
                var reviewed = request.Retained.Select(item => item.RelativePath).ToHashSet(StringComparer.Ordinal);
                row.ImportResultJson = AcquisitionImportFileLedgerJson.Serialize(ledger with {
                    Files = ledger.Files.Select(file => reviewed.Contains(file.SourceRelativePath)
                        ? file with { Decision = AcquisitionImportDecision.SkipExisting, TechnicalError = null }
                        : file).ToArray()
                });
            }
            row.FinalSourcePath ??= current.LibraryFolder;
            row.Status = AcquisitionStatus.Imported;
            row.StatusMessage = message;
            row.ImportManualReview = false;
            row.UpdatedAt = now;
            season.IsWanted = false;
            season.UpdatedAt = now;
            db.AcquisitionHistory.Add(new AcquisitionHistoryRow {
                Id = Guid.NewGuid(), AcquisitionId = row.Id, EntityId = season.Id, Kind = EntityKind.VideoSeason,
                Event = AcquisitionHistoryEvent.MappingRepaired, Title = row.Title, Message = message, CreatedAt = now
            });
            await db.SaveChangesAsync(leaseToken);
            result = current.Result;
        }, token);
        return result;
    }

    private async Task<HoldPlan> ReadHoldPlanAsync(ReviewRequest request, CancellationToken token, bool verifyBytes = true) {
        var row = await db.Acquisitions.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.AcquisitionId, token);
        var transfer = await db.DownloadTransfers.AsNoTracking().Where(item => item.AcquisitionId == request.AcquisitionId)
            .OrderByDescending(item => item.CreatedAt).FirstOrDefaultAsync(token);
        if (row is not { Kind: EntityKind.VideoSeason, EntityId: { } seasonId,
                ImportCheckpointJson: null, ImportClaimJobId: null, TeardownIntent: null }
            || row.Status != AcquisitionStatus.ManualImportRequired && !(row is {
                Status: AcquisitionStatus.Cancelled, ImportManualReview: true,
                StatusMessage: AcquisitionReconciliationMessage.FulfilledElsewhere })
            || transfer is not { Progress: >= 1, SeedingSince: null, ContentPath: { Length: > 0 } contentPath }) {
            return HoldBlocked("The acquisition is not a quiet, completed TV download held for review.");
        }
        var seasonKind = EntityKind.VideoSeason.ToCode();
        var episodeKind = EntityKind.VideoEpisode.ToCode();
        if (!await db.Entities.AnyAsync(item => item.Id == seasonId && item.ParentEntityId == request.SeriesId
                && item.KindCode == seasonKind && !item.IsLibraryArchived, token)) {
            return HoldBlocked("The acquisition no longer belongs to the specified series.");
        }
        var needed = await db.Entities.AsNoTracking().Where(item => item.ParentEntityId == seasonId
                && item.KindCode == episodeKind && !item.IsLibraryArchived)
            .Select(item => new { item.Id, item.Title, item.SortOrder, item.UpdatedAt }).OrderBy(item => item.Id).ToArrayAsync(token);
        var explicitIds = request.Episodes.Select(item => item.EntityId).ToArray();
        if (request.Episodes.Count == 0 || explicitIds.Distinct().Count() != request.Episodes.Count
            || explicitIds.Any(id => !needed.Any(item => item.Id == id))
                && request.Retained.Count == 0) {
            return HoldBlocked("The reviewed episode identities do not belong to the retained season.");
        }
        var seriesSeasonIds = await db.Entities.AsNoTracking().Where(item => item.ParentEntityId == request.SeriesId
                && item.KindCode == seasonKind && !item.IsLibraryArchived)
            .Select(item => item.Id).ToArrayAsync(token);
        if (await db.Entities.AsNoTracking().CountAsync(item => explicitIds.Contains(item.Id)
                && item.KindCode == episodeKind && !item.IsLibraryArchived && item.ParentEntityId.HasValue
                && seriesSeasonIds.Contains(item.ParentEntityId.Value), token) != explicitIds.Length) {
            return HoldBlocked("An explicitly reviewed episode does not belong to this series.");
        }
        var neededIds = needed.Select(item => item.Id).ToArray();
        var sourceIds = neededIds.Concat(explicitIds).Distinct().ToArray();
        var sources = await db.MediaSources.AsNoTracking().Where(item => sourceIds.Contains(item.EntityId) && item.EntityFileId != null)
            .Join(db.EntityFiles.AsNoTracking().Where(file => file.Role == EntityFileRole.Source),
                item => new { Id = item.EntityFileId, item.EntityId, item.Path },
                file => new { Id = (Guid?)file.Id, file.EntityId, file.Path },
                (item, file) => new { item.Id, item.EntityId, item.Path, file.SizeBytes })
            .OrderBy(item => item.Id).ToArrayAsync(token);
        if (needed.Length == 0 || !neededIds.All(id => sources.Count(item => item.EntityId == id) == 1)
            || sources.Any(item => !File.Exists(item.Path))
            || request.Retained.Count == 0 && !neededIds.ToHashSet().SetEquals(explicitIds)) {
            return HoldBlocked("The reviewed season needs exactly one live attached source per episode.");
        }
        var observations = new List<(string Path, long Bytes, DateTime Written)>();
        foreach (var item in request.Episodes) {
            var live = sources.Where(source => source.EntityId == item.EntityId).ToArray();
            if (live.Length != 1 || Observe(live[0].Path, live[0].SizeBytes) is not { } observation
                || verifyBytes && !await HasReviewedBytesAsync(observation.Path, observation.Bytes, item.Sha256, token)) {
                return HoldBlocked("An attached source no longer matches its reviewed file.");
            }
            observations.Add(observation);
        }
        AcquisitionImportFileLedger? ledger = null;
        if (row.ImportResultJson is not null && !AcquisitionImportFileLedgerJson.TryDeserialize(row.ImportResultJson, out ledger)) {
            return HoldBlocked("The previous import ledger is unreadable.");
        }
        var retainedNames = ledger?.Files.Where(file => file.Role == AcquisitionImportFileRole.Media
                && file.ContentKind == AcquisitionImportContentKind.Video && file.Status == AcquisitionImportFileStatus.Skipped
                && file.Decision is AcquisitionImportDecision.Ambiguous or AcquisitionImportDecision.HoldVerification)
            .Select(file => file.SourceRelativePath).ToHashSet(StringComparer.Ordinal) ?? [];
        if (!retainedNames.SetEquals(request.Retained.Select(file => file.RelativePath))
            || retainedNames.Count != request.Retained.Count) {
            return HoldBlocked("The review must account for every video retained by the import ledger.");
        }
        foreach (var item in request.Retained) {
            var path = Path.GetFullPath(Path.Combine(contentPath, item.RelativePath));
            if (Path.GetDirectoryName(path) != contentPath || !explicitIds.Contains(item.AttachedEpisodeId)
                || Observe(path, ledger!.Files.Single(file => file.SourceRelativePath == item.RelativePath).SizeBytes) is not { } observation
                || verifyBytes && !await HasReviewedBytesAsync(path, observation.Bytes, item.Sha256, token)) {
                return HoldBlocked("A held video no longer matches its reviewed file.");
            }
            observations.Add(observation);
        }
        if (await ReadOperationBlockerAsync(request.SeriesId, [seasonId], [], row.Id, token, allowTrickplay: true) is { } blocker) {
            return HoldBlocked(blocker);
        }
        var libraryFolder = row.FinalSourcePath;
        if (ledger is null) {
            var folderCode = EntitySourceCode.Folder.ToCode();
            var root = await db.LibraryRoots.AsNoTracking().SingleOrDefaultAsync(item => item.Id == row.TargetLibraryRootId
                && item.Enabled && item.ScanVideos, token);
            libraryFolder = await db.EntitySources.AsNoTracking()
                .Where(item => item.EntityId == seasonId && item.Code == folderCode)
                .Select(item => item.Value).SingleOrDefaultAsync(token);
            if (root is null || libraryFolder is null || !WithinRoot(root.Path, libraryFolder)
                || sources.Any(item => !WithinRoot(libraryFolder, item.Path))) {
                return HoldBlocked("The reviewed sources are no longer inside the season’s enabled library folder.");
            }
            ledger = new(AcquisitionImportPhase.Imported, sources.Select(item => new AcquisitionImportFileLedgerEntry(
                item.Id.ToString("N"), Path.GetFileName(item.Path), item.SizeBytes ?? 0, Path.GetFileName(item.Path),
                Path.GetRelativePath(root.Path, item.Path).Replace('\\', '/'), AcquisitionImportFileRole.Media,
                AcquisitionImportContentKind.Video, AcquisitionImportFileStatus.Imported,
                AcquisitionImportDecision.AdoptExisting, null)).ToArray());
        }
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(new { request, seasonId, row.UpdatedAt, row.ImportResultJson,
            transfer.Id, transfer.ContentPath, needed, sources, observations, libraryFolder, ledger },
            new JsonSerializerOptions { IncludeFields = true });
        return new(new(Convert.ToHexString(SHA256.HashData(snapshot)), needed.Length, request.Retained.Count), ledger, libraryFolder);
    }

    private static (string Path, long Bytes, DateTime Written)? Observe(string path, long? size) {
        var info = new FileInfo(path);
        return info.Exists && info.Length == size && info.LinkTarget is null
            ? (path, info.Length, info.LastWriteTimeUtc)
            : null;
    }

    private static HoldPlan HoldBlocked(string reason) => new(ReviewBlocked(reason), null, null);
    private static ReviewResult ReviewBlocked(string reason) => new(null, 0, 0, reason);
    private sealed record HoldPlan(ReviewResult Result, AcquisitionImportFileLedger? Ledger, string? LibraryFolder);
}
