using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Acquisition;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfContentFinder {
    private DbSet<ContentInspectionRow> Checks => db.Set<ContentInspectionRow>();
    private IQueryable<EntityRow> Accessible => visibility.ApplyCatalogNsfwVisibility(
        visibility.ApplyCurrentUserVisibility(db.Entities.Where(e => e.LifecycleClaimKind == null)), true);

    private IQueryable<EntityRow> MonitoredContainers() {
        var books = EntityKind.Book.ToCode();
        var seasons = EntityKind.VideoSeason.ToCode();
        var albums = EntityKind.AudioLibrary.ToCode();
        var active = db.Monitors.Where(m => m.Status == MonitorStatus.Active && m.UpgradeChildAcquisitionId == null);
        return Visible.Where(e =>
            e.KindCode == books && active.Any(m => m.EntityId == e.Id && m.BookRendition == BookRendition.Audiobook)
            || (e.KindCode == seasons || e.KindCode == albums)
                && (active.Any(m => m.EntityId == e.Id)
                    || e.ParentEntityId != null && active.Any(m => m.EntityId == e.ParentEntityId)
                    || Visible.Any(child => child.ParentEntityId == e.Id && active.Any(m => m.EntityId == child.Id)))
                && !db.Monitors.Any(m => m.EntityId != null && (m.EntityId == e.Id || m.EntityId == e.ParentEntityId)
                    && (m.Status != MonitorStatus.Active || m.UpgradeChildAcquisitionId != null)));
    }

    internal async Task InspectAsync(CancellationToken token) {
        if (!user.IsAdmin || !(await availability.ReadAsync(token)).UpgradeReady) return;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var due = Now.AddDays(-1);
        var settled = Now.AddMinutes(-5);
        var albums = EntityKind.AudioLibrary.ToCode();
        var cancelledTracks = db.Acquisitions.Where(a => a.Kind == EntityKind.AudioTrack
            && a.Status == AcquisitionStatus.Cancelled && a.StatusMessage == AcquisitionReconciliationMessage.FulfilledElsewhere
            && a.UpdatedAt <= settled);
        var ids = await (from e in MonitoredContainers()
            join row in Checks on e.Id equals row.EntityId into previous
            from check in previous.DefaultIfEmpty()
            where check == null || check.CheckedAt < due
                || e.KindCode == albums && Visible.Any(t => t.ParentEntityId == e.Id
                    && cancelledTracks.Any(a => a.EntityId == t.Id && a.UpdatedAt > check.CheckedAt))
            orderby check == null ? DateTimeOffset.MinValue : check.CheckedAt, e.Id
            select e.Id).Take(12).ToArrayAsync(token);
        foreach (var id in ids) {
            if (!await AuthorizedAsync(token)) return;
            var target = await MonitoredContainers().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, token);
            if (target == null) continue;
            var check = await Checks.SingleOrDefaultAsync(row => row.EntityId == id, token);
            if (check == null) Checks.Add(check = new() { EntityId = id });
            check.CheckedAt = Now;
            check.Finding = null;
            if (await InScopeAsync(id, token)) {
                if (target.KindCode == EntityKind.VideoSeason.ToCode()) check.Finding = await SeasonAsync(id, token);
                else if (target.KindCode == EntityKind.AudioLibrary.ToCode()) check.Finding = await AlbumAsync(id, token);
                else if (check.ArchivedAt == null) await CheckBookAsync(check, token);
            }
            await db.SaveChangesAsync(token);
        }
    }

    private Task<bool> AuthorizedAsync(CancellationToken token) => Settings.AnyAsync(c => c.Enabled && c.UserId == user.UserId
        && !db.DisabledAi().Any() && db.AssistantAdmins().Any(u => u.Id == c.UserId), token);

    private async Task<string?> SeasonAsync(Guid id, CancellationToken token) {
        if (await db.EntityPositions.AnyAsync(p => p.EntityId == id && p.Code == EntityPositionCodes.Season && p.Value == 0, token)) return null;
        var files = await (from child in Visible
            join number in db.EntityPositions on child.Id equals number.EntityId
            join file in db.EntityFiles on child.Id equals file.EntityId
            where child.ParentEntityId == id && child.KindCode == EntityKind.VideoEpisode.ToCode()
                && number.Code == EntityPositionCodes.Episode && file.Role == EntityFileRole.Source
            select new { child.Id, number.Value, file.Path, Duration = db.MediaSources.Where(s => s.EntityId == child.Id
                && s.EntityFileId == file.Id && s.Path == file.Path).Select(s => s.DurationSeconds).FirstOrDefault() })
            .Take(5001).ToArrayAsync(token);
        if (files.Length > 5000) return null;
        var paths = files.ToLookup(f => f.Path, FileSystemPathComparison.Comparer);
        var episodes = files.GroupBy(f => f.Id).Select(g => new InspectedEpisode(g.First().Value, g.First().Duration,
            g.Count() > 1 || paths[g.First().Path].Count() > 1)).ToArray();
        return ContentInspection.Season(episodes);
    }

    private async Task<string?> AlbumAsync(Guid id, CancellationToken token) {
        var tracks = Visible.Where(t => t.ParentEntityId == id && t.KindCode == EntityKind.AudioTrack.ToCode() && t.IsWanted
            && !db.EntityFiles.Any(f => f.EntityId == t.Id && f.Role == EntityFileRole.Source));
        var missing = await tracks.CountAsync(token);
        var queued = await RecoverInterruptedTracksAsync(id, token);
        var note = queued == 0 ? null : $"Queued audio checks for {queued} interrupted {(queued == 1 ? "import" : "imports")}";
        if (missing == 0) return note;
        var active = await tracks.CountAsync(t => db.Monitors.Any(m => m.EntityId == t.Id && m.Status == MonitorStatus.Active), token);
        return $"{missing} wanted {(missing == 1 ? "track" : "tracks")} · {active} monitored" + (note == null ? "" : " · " + note);
    }

    // A concurrent scan can fulfill a track after placement but before the import schedules
    // probing. Only repair that exact case. Never re-download or retry known probe failures.
    private async Task<int> RecoverInterruptedTracksAsync(Guid album, CancellationToken token) {
        if (jobs == null) return 0;
        var settled = Now.AddMinutes(-5);
        var candidates = await (from t in Visible
            join f in db.EntityFiles on t.Id equals f.EntityId
            where t.ParentEntityId == album && t.KindCode == EntityKind.AudioTrack.ToCode() && !t.IsWanted
                && f.Role == EntityFileRole.Source && f.SizeBytes > 0 && f.CreatedAt <= settled
                && !db.EntityFiles.Any(other => other.Role == EntityFileRole.Source && other.Id != f.Id
                    && (other.EntityId == t.Id || other.Path == f.Path))
                && !db.MediaSources.Any(s => s.EntityId == t.Id || s.EntityFileId == f.Id)
                && !db.EntityTechnical.Any(s => s.EntityId == t.Id && s.ProbeFailedAt != null)
                && !db.Monitors.Any(m => m.EntityId == t.Id && (m.Status != MonitorStatus.Active || m.UpgradeChildAcquisitionId != null))
                && db.Acquisitions.Any(a => a.EntityId == t.Id && a.Kind == EntityKind.AudioTrack
                    && a.Status == AcquisitionStatus.Cancelled && a.StatusMessage == AcquisitionReconciliationMessage.FulfilledElsewhere
                    && a.UpdatedAt <= settled)
            orderby f.CreatedAt
            select new { t.Id, t.Title, f.Path, f.SizeBytes }).Take(25).ToArrayAsync(token);
        if (candidates.Length == 0) return 0;
        var roots = await db.LibraryRoots.Where(r => r.Enabled && !r.IsNsfw && r.ScanAudio).Select(r => r.Path).ToArrayAsync(token);
        var queued = 0;
        foreach (var track in candidates) {
            if (!await InScopeAsync(track.Id, token) || await jobs.HasPendingAsync(JobType.ProbeAudio, track.Id.ToString(), token)) continue;
            try {
                if (!Path.IsPathFullyQualified(track.Path) || !roots.Any(root =>
                        FileSystemPathComparison.IsSameOrDescendant(root, track.Path)
                        && FileSystemPathComparison.IsSameOrDescendant(CompletedPayloadFileSystem.CanonicalPath(root),
                            CompletedPayloadFileSystem.CanonicalPath(track.Path, rejectLeafLink: true)))
                    || new FileInfo(track.Path) is not { Exists: true, LinkTarget: null } file || file.Length != track.SizeBytes) continue;
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { continue; }
            if (!await AuthorizedAsync(token)) break;
            await jobs.EnqueueAsync(EnqueueJobRequest.ForEntity(JobType.ProbeAudio, EntityKind.AudioTrack,
                track.Id.ToString(), track.Title), token);
            queued++;
        }
        return queued;
    }

    private async Task CheckBookAsync(ContentInspectionRow check, CancellationToken token) {
        var book = check.EntityId;
        var ids = await (from t in Visible
            where t.ParentEntityId == book && t.KindCode == EntityKind.AudioTrack.ToCode() && !t.IsWanted
                && !db.EntityFiles.Any(f => f.EntityId == t.Id && f.Role == EntityFileRole.Source)
                && db.MediaSources.Any(s => s.EntityId == t.Id && s.EntityFileId == null)
            select t.Id).Take(2).ToArrayAsync(token);
        if (ids.Length == 0) return;
        check.Finding = "Audio entry without a linked file. Check the chapter list.";
        if (ids.Length != 1 || lifecycle == null) return;
        var track = ids[0];
        await lifecycle.ExecuteManyAsync([book, track], async ct => {
            if (!await MonitoredContainers().AnyAsync(e => e.Id == book, ct)
                || await db.Monitors.AnyAsync(m => m.EntityId == track, ct)
                || await db.BookChapterAudioMappings.AnyAsync(m => m.AudioTrackEntityId == track, ct)
                || await db.UserProgressCheckpoints.AnyAsync(p => p.PositionEntityId == track || p.EntityId == track, ct)
                || await db.UserEntityStates.AnyAsync(s => s.EntityId == track, ct)
                || await db.Acquisitions.AnyAsync(a => (a.EntityId == book || a.EntityId == track)
                    && a.Status != AcquisitionStatus.Imported && a.Status != AcquisitionStatus.Cancelled && a.Status != AcquisitionStatus.Failed, ct)
                || !await db.Acquisitions.AnyAsync(a => a.EntityId == book && a.BookRendition == BookRendition.Audiobook
                    && a.Status == AcquisitionStatus.Imported && a.TeardownIntent == null, ct)) return;
            var ghost = await Visible.SingleOrDefaultAsync(t => t.Id == track && t.ParentEntityId == book && !t.IsWanted
                && t.KindCode == EntityKind.AudioTrack.ToCode() && !db.EntityFiles.Any(f => f.EntityId == t.Id && f.Role == EntityFileRole.Source), ct);
            if (ghost == null || !await VerifiedReplacementAsync(book, track, ct)
                || !await AuthorizedAsync(ct) || !await InScopeAsync(book, ct)) return;
            ghost.IsLibraryArchived = true;
            ghost.UpdatedAt = Now;
            check.ArchivedAt = ghost.UpdatedAt;
            check.TrackId = track;
            check.Finding = null;
            await db.SaveChangesAsync(ct);
        }, token);
    }

    private async Task<bool> VerifiedReplacementAsync(Guid book, Guid track, CancellationToken token) {
        var originals = await db.MediaSources.AsNoTracking().Where(s => s.EntityId == track).Take(2).ToArrayAsync(token);
        if (originals is not [{ EntityFileId: null, DurationSeconds: > 0 } old] || !Path.IsPathFullyQualified(old.Path)) return false;
        var folder = Path.GetDirectoryName(old.Path);
        if (folder == null) return false;
        var roots = await db.LibraryRoots.Where(r => r.Enabled && !r.IsNsfw && r.ScanBooks).Select(r => r.Path).ToArrayAsync(token);
        var root = roots.Where(path => FileSystemPathComparison.IsSameOrDescendant(path, folder))
            .OrderByDescending(path => path.Length).FirstOrDefault();
        if (root == null || !double.IsFinite(old.DurationSeconds.Value)) return false;
        var siblings = Visible.Where(e => e.ParentEntityId == book && e.Id != track && e.KindCode == EntityKind.AudioTrack.ToCode());
        var current = await (from t in siblings
            join f in db.EntityFiles on t.Id equals f.EntityId
            join s in db.MediaSources on f.Id equals s.EntityFileId
            where !t.IsWanted && f.Role == EntityFileRole.Source && s.EntityId == t.Id && s.Path == f.Path
                && s.DurationSeconds > 0 && s.SizeBytes > 0 && s.CreatedAt > old.CreatedAt
            select new { t.Id, f.Path, s.SizeBytes, s.DurationSeconds }).Take(501).ToArrayAsync(token);
        if (current.Length is < 2 or > 500 || current.Length != await siblings.CountAsync(token)
            || current.DistinctBy(s => s.Id).Count() != current.Length
            || current.DistinctBy(s => s.Path, FileSystemPathComparison.Comparer).Count() != current.Length
            || current.Any(s => !double.IsFinite(s.DurationSeconds!.Value))
            || Math.Abs(current.Sum(s => s.DurationSeconds!.Value) - old.DurationSeconds.Value) > 10) return false;
        try {
            // A missing mount, permission failure, linked file or partial replacement cannot establish absence.
            if (!FileSystemPathComparison.IsSameOrDescendant(CompletedPayloadFileSystem.CanonicalPath(root),
                CompletedPayloadFileSystem.CanonicalPath(folder, rejectLeafLink: true))) return false;
            var names = Directory.EnumerateFileSystemEntries(folder).Take(10001).ToHashSet(FileSystemPathComparison.Comparer);
            if (names.Count > 10000) return false;
            if (names.Contains(old.Path) || File.Exists(old.Path)) return false;
            return current.All(s => names.Contains(s.Path) && new FileInfo(s.Path) is { LinkTarget: null, Exists: true } file
                && file.Length == s.SizeBytes);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public async Task<bool> RestoreTrackAsync(Guid bookId, CancellationToken token) {
        if (!user.IsAdmin || lifecycle == null) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var check = await Checks.SingleOrDefaultAsync(c => c.EntityId == bookId && c.RestoredAt == null, token);
        if (check?.TrackId is not Guid track) return false;
        var restored = false;
        await lifecycle.ExecuteManyAsync([bookId, track], async ct => {
            if (!await Visible.AnyAsync(e => e.Id == bookId, ct)) return;
            var ghost = await Accessible.SingleOrDefaultAsync(e => e.Id == track && e.ParentEntityId == bookId
                && e.IsLibraryArchived && e.UpdatedAt == check.ArchivedAt && e.KindCode == EntityKind.AudioTrack.ToCode(), ct);
            if (ghost == null) return;
            ghost.IsLibraryArchived = false;
            ghost.UpdatedAt = Now;
            check.RestoredAt = Now;
            await db.SaveChangesAsync(ct);
            restored = true;
        }, token);
        return restored;
    }

    private async Task<List<ContentInspectionView>> InspectionsAsync(CancellationToken token) {
        var rows = await (from check in Checks.AsNoTracking()
            join e in Visible on check.EntityId equals e.Id
            where check.ArchivedAt != null || check.Finding != null && MonitoredContainers().Any(m => m.Id == e.Id)
            orderby check.ArchivedAt != null descending, check.CheckedAt descending, e.Id
            select new { Check = check, e.Title, e.KindCode, Parent = Visible.Where(p => p.Id == e.ParentEntityId)
                .Select(p => new { p.Id, p.Title }).FirstOrDefault(), CanRestore = check.RestoredAt == null &&
                Accessible.Any(t => t.Id == check.TrackId && t.ParentEntityId == e.Id && t.IsLibraryArchived && t.UpdatedAt == check.ArchivedAt) })
            .ToListAsync(token);
        return rows.Select(r => new ContentInspectionView(r.Check.EntityId, r.KindCode,
            r.Parent == null ? r.Title : $"{r.Parent.Title} · {r.Title}", r.Check.RestoredAt ?? r.Check.ArchivedAt ?? r.Check.CheckedAt,
            r.Check.RestoredAt != null ? "Restored audiobook entry. Protected from cleanup." :
            r.Check.ArchivedAt != null ? "Archived an obsolete audiobook entry after verifying its replacement chapters." :
            r.Check.Finding!, r.CanRestore, r.Parent?.Id)).ToList();
    }
}
