using Prismedia.Application.Files;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Acquisition;

/// <summary>What a merged import does with one incoming file, against the existing on-disk tree.</summary>
public enum MergeFileAction {
    /// <summary>No owned file claims this unit — place it at the target path.</summary>
    PlaceNew,

    /// <summary>The incoming file strictly upgrades the owned one — swap it in atomically.</summary>
    ReplaceUpgrade,

    /// <summary>The owned file is as good or better (or either side is unrankable) — the incoming file is discarded.</summary>
    DropNotUpgrade,

    /// <summary>A genuine upgrade that changes the file extension — never auto-swapped; surfaced for manual import.</summary>
    DropFormatChange,

    /// <summary>The physical-file coverage cannot be reconciled without splitting, merging, or losing episode owners.</summary>
    HoldStructuralConflict,
}

/// <summary>
/// One merged-import decision: the payload-relative source, the absolute target it maps to inside the
/// existing tree, the action, and — for a replace — the owned file being upgraded.
/// </summary>
public sealed record MergedImportItem(
    string SourceRelativePath,
    string TargetAbsolutePath,
    MergeFileAction Action,
    string? OwnedFilePath = null,
    Guid? TargetEntityId = null);

/// <summary>
/// Pure merge planning for a TV import whose acquisition links to a series that already lives on disk.
/// Folders anchor on the EXISTING tree — the season's real folder when the season exists, else a
/// template-named season folder inside the existing series folder; the user's layout is never renamed
/// or reorganized. Per-file collisions follow the upgrade vocabulary of
/// <see cref="MediaUpgradeSpecification"/>: strictly higher on the ladder replaces; equal quality
/// replaces only for a strictly higher PROPER/REPACK revision under
/// <see cref="ProperDownloadPolicy.PreferAndUpgrade"/>; anything unrankable on either side is dropped
/// (never overwrite what we can't judge); an upgrade that would change the file extension is refused
/// (a swapped extension orphans the entity's path) and surfaced for manual import.
/// </summary>
public static class TvExistingTargetMerge {
    /// <param name="units">The release's placeable units (from <see cref="TvImportPlanBuilder.PlanUnits"/>).</param>
    /// <param name="layout">The existing series' on-disk layout.</param>
    /// <param name="seasonSegment">Renders the season folder NAME for a season number the tree doesn't have yet.</param>
    /// <param name="incomingQualityPosition">The selected release's ladder ordinal (0 = unknown).</param>
    /// <param name="incomingRevision">The selected release's PROPER/REPACK revision (1 = plain).</param>
    /// <param name="properPolicy">The profile's proper policy — gates the equal-quality revision replace.</param>
    /// <param name="evaluateOwnedFile">Optional per-file judgment from measured payload evidence; structural coverage guards always remain in force.</param>
    public static IReadOnlyList<MergedImportItem> Plan(
        IReadOnlyList<TvPlanUnit> units,
        TvSeriesDiskLayout layout,
        Func<int, string> seasonSegment,
        int incomingQualityPosition,
        int incomingRevision,
        ProperDownloadPolicy properPolicy,
        bool allowFormatChange = false,
        Func<TvPlanUnit, string, MergeFileAction>? evaluateOwnedFile = null) {
        var ownedPathBySlot = new Dictionary<(int Season, int Episode), string>();
        var ownedSlotsByPath = new Dictionary<string, HashSet<(int Season, int Episode)>>(FileSystemPathComparison.Comparer);
        foreach (var (seasonNumber, season) in layout.Seasons) {
            foreach (var (episodeNumber, path) in season.EpisodeFileByNumber) {
                var slot = (seasonNumber, episodeNumber);
                var fullPath = Path.GetFullPath(path);
                ownedPathBySlot[slot] = fullPath;
                if (!ownedSlotsByPath.TryGetValue(fullPath, out var slots)) {
                    slots = [];
                    ownedSlotsByPath.Add(fullPath, slots);
                }

                slots.Add(slot);
            }
        }

        var claimedSlotsByUnit = units
            .Select(unit => unit.ExtraEpisodes
                .Prepend(unit.Episode)
                .Select(episode => (unit.Season, Episode: episode))
                .ToHashSet())
            .ToArray();
        var occupiedPathsByUnit = claimedSlotsByUnit
            .Select(slots => slots
                .Where(ownedPathBySlot.ContainsKey)
                .Select(slot => ownedPathBySlot[slot])
                .ToHashSet(FileSystemPathComparison.Comparer))
            .ToArray();

        // One automatic replacement can reconcile exactly one incoming physical file with exactly one
        // existing physical file. The forward check catches a bundled incoming file spanning separate
        // owned files; this reverse count catches separate incoming files trying to replace one shared
        // multi-episode file.
        var incomingCountByOwnedPath = new Dictionary<string, int>(FileSystemPathComparison.Comparer);
        foreach (var occupiedPaths in occupiedPathsByUnit) {
            foreach (var path in occupiedPaths) {
                incomingCountByOwnedPath[path] = incomingCountByOwnedPath.GetValueOrDefault(path) + 1;
            }
        }

        var items = new List<MergedImportItem>(units.Count);
        for (var index = 0; index < units.Count; index++) {
            var unit = units[index];
            var claimedSlots = claimedSlotsByUnit[index];
            var occupiedPaths = occupiedPathsByUnit[index];
            var season = layout.Seasons.GetValueOrDefault(unit.Season);
            var seasonFolder = season?.FolderPath
                ?? Path.Combine(layout.SeriesFolderPath, seasonSegment(unit.Season));
            var desiredTarget = Path.Combine(seasonFolder, unit.FileName);

            if (season is { HasUnresolvedOwnership: true }
                || claimedSlots.Any(slot => season?.AmbiguousEpisodeNumbers.Contains(slot.Episode) == true)
                || occupiedPaths.Any(path => layout.UnresolvedSourcePaths.Contains(path))
                || occupiedPaths.Count > 1
                || occupiedPaths.Any(path => incomingCountByOwnedPath[path] > 1)) {
                items.Add(new MergedImportItem(
                    unit.SourceRelativePath,
                    desiredTarget,
                    MergeFileAction.HoldStructuralConflict));
                continue;
            }

            var owned = occupiedPaths.SingleOrDefault();
            if (owned is null) {
                items.Add(new MergedImportItem(
                    unit.SourceRelativePath, desiredTarget, MergeFileAction.PlaceNew));
                continue;
            }

            var action = evaluateOwnedFile?.Invoke(unit, owned) ?? DecideAgainstOwned(
                unit.FileName,
                owned,
                incomingQualityPosition,
                incomingRevision,
                properPolicy,
                allowFormatChange);
            var hasMissingClaims = claimedSlots.Any(slot => !ownedPathBySlot.ContainsKey(slot));
            var cannotDropMissingClaims = hasMissingClaims
                && action is MergeFileAction.DropNotUpgrade or MergeFileAction.DropFormatChange;
            var narrowsSharedOwner = action == MergeFileAction.ReplaceUpgrade
                && ownedSlotsByPath[owned].Any(slot => !claimedSlots.Contains(slot));
            if (cannotDropMissingClaims || narrowsSharedOwner) {
                action = MergeFileAction.HoldStructuralConflict;
            }

            items.Add(new MergedImportItem(
                unit.SourceRelativePath, owned,
                action,
                owned));
        }

        return items;
    }

    /// <summary>
    /// The shared per-file gate, also used by the movie merged flow (a movie is one unit).
    /// <paramref name="allowFormatChange"/> — the user's explicit "import anyway" — lets a genuine
    /// upgrade replace the owned file even when the extension differs; automatic imports leave it off
    /// and hold the format change for manual review.
    /// </summary>
    public static MergeFileAction DecideAgainstOwned(
        string incomingFileName,
        string ownedFilePath,
        int incomingQualityPosition,
        int incomingRevision,
        ProperDownloadPolicy properPolicy,
        bool allowFormatChange = false) {
        var ownedName = Path.GetFileNameWithoutExtension(ownedFilePath);
        var ownedPosition = (int)VideoQualityDetection.Detect(ownedName);

        // Conservative on unknowns: an unrankable incoming release never wins, and an unrankable owned
        // file is never overwritten.
        if (incomingQualityPosition <= 0 || ownedPosition <= 0) {
            return MergeFileAction.DropNotUpgrade;
        }

        var upgrade = incomingQualityPosition > ownedPosition
            || (incomingQualityPosition == ownedPosition
                && properPolicy == ProperDownloadPolicy.PreferAndUpgrade
                && incomingRevision > ReleaseRevisionDetection.Detect(ownedName));
        if (!upgrade) {
            return MergeFileAction.DropNotUpgrade;
        }

        return allowFormatChange || string.Equals(
            Path.GetExtension(incomingFileName), Path.GetExtension(ownedFilePath), StringComparison.OrdinalIgnoreCase)
            ? MergeFileAction.ReplaceUpgrade
            : MergeFileAction.DropFormatChange;
    }
}

/// <summary>
/// Pure merge planning for a music import whose album (or artist) already lives on disk: plan items are
/// re-anchored from the template-rendered album folder onto the existing one. Exact paths and uniquely
/// equivalent track titles are dropped — Soulseek peers often spell the same track with different track
/// prefixes and filesystem punctuation, while track filenames carry no reliable quality signal for replacement.
/// The known artist and album let names that lead with the release identify the same track.
/// </summary>
public static class MusicExistingTargetMerge {
    public static IReadOnlyList<MergedImportItem> Plan(
        IReadOnlyList<ImportPlanItem> items,
        string albumFolderAbsolute,
        IReadOnlySet<string> existingRelativeFiles,
        string? artist = null,
        string? album = null) {
        var incomingTitleCounts = CountTrackTitles(items.Select(item => item.TargetRelativePath), artist, album);
        var existingTitleCounts = CountTrackTitles(existingRelativeFiles, artist, album);
        var merged = new List<MergedImportItem>(items.Count);
        foreach (var item in items) {
            // Template plans render as "<album folder>/<inner path>"; the inner path (disc folders,
            // track names) is preserved, only the album folder is re-anchored.
            var inner = InnerRelativePath(item.TargetRelativePath);
            var titleIdentity = TrackTitleIdentity(inner, artist, album);
            var alreadyOwnsTrack = MusicImportPlanBuilder.IsAudioFile(item.SourceRelativePath)
                && titleIdentity.Length > 0
                && incomingTitleCounts.GetValueOrDefault(titleIdentity) == 1
                && existingTitleCounts.GetValueOrDefault(titleIdentity) == 1;
            merged.Add(new MergedImportItem(
                item.SourceRelativePath,
                Path.Combine(albumFolderAbsolute, inner),
                existingRelativeFiles.Contains(inner) || alreadyOwnsTrack
                    ? MergeFileAction.DropNotUpgrade
                    : MergeFileAction.PlaceNew,
                TargetEntityId: item.TargetEntityId));
        }

        return merged;
    }

    /// <summary>
    /// Downloaded audio that was left out of the plan because the album already has that track, so the
    /// import can report it instead of silently adding fewer files than the release contains.
    /// </summary>
    public static IReadOnlyList<MergedImportItem> AlreadyOwned(
        IReadOnlyList<ImportCandidateFile> payload,
        IReadOnlyList<ImportPlanItem> planned,
        string albumFolderAbsolute,
        IReadOnlySet<string> existingRelativeFiles,
        string? artist = null,
        string? album = null) {
        var plannedSources = planned.Select(item => item.SourceRelativePath).ToHashSet(FileSystemPathComparison.Comparer);
        var existingByTitle = existingRelativeFiles
            .Where(MusicImportPlanBuilder.IsAudioFile)
            .GroupBy(path => TrackTitleIdentity(path, artist, album), StringComparer.Ordinal)
            .Where(group => group.Key.Length > 0 && group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        return payload
            .Where(file => MusicImportPlanBuilder.IsAudioFile(file.RelativePath) && !plannedSources.Contains(file.RelativePath))
            .Select(file => (File: file, Owned: existingByTitle.GetValueOrDefault(TrackTitleIdentity(file.RelativePath, artist, album))))
            .Where(match => match.Owned is not null)
            .Select(match => new MergedImportItem(
                match.File.RelativePath,
                Path.Combine(albumFolderAbsolute, match.Owned!),
                MergeFileAction.DropNotUpgrade))
            .ToArray();
    }

    private static Dictionary<string, int> CountTrackTitles(IEnumerable<string> paths, string? artist, string? album) =>
        paths
            .Where(MusicImportPlanBuilder.IsAudioFile)
            .Select(path => TrackTitleIdentity(path, artist, album))
            .Where(identity => identity.Length > 0)
            .GroupBy(identity => identity, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    private static string TrackTitleIdentity(string path, string? artist, string? album) {
        var normalized = path.Replace('\\', '/');
        var fileName = normalized[(normalized.LastIndexOf('/') + 1)..];
        return AudioTrackTitleText.Normalize(
            AudioTrackTitleText.WithoutReleasePrefix(Path.GetFileNameWithoutExtension(fileName), artist, album));
    }

    /// <summary>The path inside the album folder: the render's segments beyond the album-folder prefix.</summary>
    private static string InnerRelativePath(string targetRelativePath) {
        var segments = targetRelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Music templates render "{Artist}/{Album}" as the folder (2 segments) plus the preserved inner
        // structure; a custom single-segment folder template degrades gracefully to dropping one segment.
        var prefix = Math.Min(2, Math.Max(segments.Length - 1, 0));
        return string.Join('/', segments[prefix..]);
    }
}
