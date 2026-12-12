using Prismedia.Application.Jobs;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Ports;

/// <summary>Reads library roots, scan settings, and root-scoped exclusions used by scan handlers.</summary>
public interface ILibraryScanRootPersistence {
    Task<LibraryRootData?> GetLibraryRootAsync(Guid rootId, CancellationToken cancellationToken);
    Task<IReadOnlyList<LibraryRootData>> GetEnabledRootsAsync(CancellationToken cancellationToken);
    Task<LibrarySettingsData> GetSettingsAsync(CancellationToken cancellationToken);
    Task UpdateRootLastScannedAsync(Guid rootId, CancellationToken cancellationToken);
    Task<IReadOnlySet<string>> GetExcludedPathsForRootAsync(Guid rootId, CancellationToken cancellationToken);
    Task<int> RemoveEntitiesInExcludedPathsAsync(Guid rootId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes media source entities whose source file paths are no longer under any configured
    /// library root. This recovers data left behind by older root deletions that removed the root row
    /// before media cleanup could run. Disabled roots still count as configured roots so their hidden
    /// media can be restored by re-enabling them.
    /// </summary>
    Task<int> RemoveEntitiesOutsideLibraryRootsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Deletes tags that nothing references (no inbound relationship links). Returns the count
    /// removed. Lives here, on the scan-root port, because orphan-tag cleanup runs once at the end of
    /// every scan kind — not just the video scan — so the base scan handler can invoke it.
    /// </summary>
    Task<int> RemoveOrphanTagsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Verifies the shared import readiness invariant after scan persistence: every placed media file
/// has a Source owner, and for a linked request every expected owner belongs to that exact Entity's
/// canonical <c>ParentEntityId</c> subtree after the target leaves Wanted.
/// </summary>
public interface IImportedEntityReadinessPersistence {
    /// <summary>Returns whether the imported Entity graph is immediately usable.</summary>
    Task<bool> IsReadyAsync(
        Guid? entityId,
        IReadOnlyCollection<string> placedMediaPaths,
        CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the exact source-owning entities and their ancestors for already-materialized paths.
    /// The lookup is path-scoped and must not enumerate a library root.
    /// </summary>
    Task<ImportedEntityReadyScope> ResolveScopeAsync(
        IReadOnlyCollection<string> placedMediaPaths,
        CancellationToken cancellationToken) =>
        Task.FromResult(new ImportedEntityReadyScope([], []));
}

/// <summary>One source-owning Entity resolved from an exact imported path.</summary>
public sealed record ImportedEntityOwner(Guid Id, EntityKind Kind);

/// <summary>Exact source owners and affected hierarchy projections for an import.</summary>
public sealed record ImportedEntityReadyScope(
    IReadOnlyList<ImportedEntityOwner> Owners,
    IReadOnlyList<Guid> AncestorIds);

/// <summary>Video scan persistence operations for discovered files and stale cleanup.</summary>
public interface IVideoScanPersistence {
    /// <summary>Existing connected holdings whose mapped root must be reconciled through stable external identity rather than path discovery.</summary>
    Task<IReadOnlyList<Guid>> ListManagedHoldingsForRootAsync(Guid rootId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);
    Task<int> RemoveStalePlayableVideosByRootAsync(
        Guid rootId,
        IReadOnlySet<string> validPaths,
        CancellationToken cancellationToken,
        bool authoritativeSnapshot = true);
    Task<int> RemoveStaleMoviesByRootAsync(Guid rootId, IReadOnlySet<string> validFolderPaths, CancellationToken cancellationToken);
    Task<int> RemoveOrphanSeriesAndSeasonsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Upserts a batch of video entities in a single database round-trip,
    /// returning the entity ID for each input file path in the same order.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertVideosBatchAsync(
        IReadOnlyList<VideoUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// Discards any pending, unsaved persistence state a failed upsert left behind, so later
    /// operations in the same scan start from a clean slate instead of re-attempting the failure.
    /// </summary>
    Task DiscardPendingScanChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Moves every Source owner of <paramref name="previousPath"/> to <paramref name="replacementPath"/>
    /// before an upsert. Used by consented cross-format upgrades to preserve the episode Entity and its
    /// user state even though the file extension—and therefore its stable source path—changed.
    /// Returns every existing owner whose byte-derived state was invalidated.
    /// </summary>
    Task<IReadOnlyList<Guid>> RebindPlayableVideoSourceAsync(
        string previousPath,
        string replacementPath,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>Rebinds an exclusively owned comic installment source while invalidating bytes-derived reader assets.</summary>
    Task<IReadOnlyList<Guid>> RebindConnectedComicSourceAsync(
        string previousPath,
        string replacementPath,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>Rebinds an exact Book or AudioTrack source and invalidates its byte-derived assets.</summary>
    Task<IReadOnlyList<Guid>> RebindConnectedBookSourceAsync(
        string previousPath,
        string replacementPath,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>
    /// Paths reserved by unfinished video replacements. Discovery must defer them until recovery
    /// commits their existing owner; a path alone cannot prove that installation succeeded.
    /// </summary>
    Task<IReadOnlyList<string>> ListPendingVideoReplacementPathsAsync(
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// Returns every Entity owning each requested Source path. Unlike the positional batch-upsert
    /// result, this preserves all co-owners of a multi-episode physical file.
    /// </summary>
    Task<IReadOnlyList<PlayableVideoSourceOwner>> ListPlayableVideoSourceOwnersAsync(
        IReadOnlyCollection<string> filePaths,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PlayableVideoSourceOwner>>([]);

    /// <summary>
    /// Marks subtitle extraction incomplete for video owners whose successfully reconciled sidecar
    /// signature differs from the files currently beside their source video. The successful signature
    /// is advanced only by subtitle reconciliation, never by the scan that notices a change.
    /// </summary>
    Task InvalidateSubtitleStateAsync(
        IReadOnlyCollection<VideoSubtitleSidecarState> states,
        CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Lists every source-backed video under a library root so an unchanged scan can recover subtitle
    /// extraction work that was cancelled or exhausted its retries after the detailed scan.
    /// </summary>
    Task<IReadOnlyList<PlayableVideoRefreshSourceTarget>> GetPlayableVideoTargetsInRootAsync(
        Guid rootId,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PlayableVideoRefreshSourceTarget>>([]);

    /// <summary>
    /// Loads every existing video under a root together with its downstream recovery state. The
    /// persistence implementation evaluates the root as one set so unchanged scans do not repeat
    /// the downstream-state query group for each materialization-sized batch.
    /// </summary>
    Task<IReadOnlyList<PlayableVideoRecoveryTarget>> GetPlayableVideoRecoveryTargetsInRootAsync(
        Guid rootId,
        CancellationToken cancellationToken);
}

/// <summary>One video Entity and the exact shared-or-exclusive Source path it owns.</summary>
public sealed record PlayableVideoSourceOwner(Guid EntityId, string FilePath, EntityKind Kind);

/// <summary>Current sidecar-set signature for one video Entity owner.</summary>
public sealed record VideoSubtitleSidecarState(Guid EntityId, string Signature);

/// <summary>Existing source-backed video considered by an unchanged scan.</summary>
public sealed record PlayableVideoRefreshSourceTarget(
    Guid Id,
    string Title,
    string SourcePath,
    EntityKind Kind);

/// <summary>Existing source-backed video and the downstream work an unchanged scan must recover.</summary>
public sealed record PlayableVideoRecoveryTarget(
    Guid Id,
    string Title,
    string SourcePath,
    DownstreamNeeds Needs,
    EntityKind Kind);

/// <summary>Image and gallery scan persistence operations for discovered files and stale cleanup.</summary>
public interface IImageGalleryScanPersistence {
    Task<Guid> UpsertImageAsync(string filePath, string title, Guid libraryRootId, Guid? galleryEntityId, long? sizeBytes, int sortOrder, bool isNsfw, CancellationToken cancellationToken);
    Task<Guid> UpsertGalleryAsync(string folderPath, string title, Guid libraryRootId, Guid? parentGalleryEntityId, int sortOrder, bool isNsfw, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts discovered gallery folders as one persistence unit, returning IDs in input order.
    /// Parent IDs must already be known, so callers batch by hierarchy depth.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertGalleriesBatchAsync(
        IReadOnlyList<GalleryUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts discovered image files as one persistence unit, returning IDs in input order.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertImagesBatchAsync(
        IReadOnlyList<ImageUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>Folders whose explicit gallery grouping must survive single-image scanner collapse.</summary>
    Task<IReadOnlySet<string>> GetPreservedGalleryPathsAsync(Guid rootId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

    /// <summary>
    /// Finds the galleries already catalogued for exact folders. Folders without one are absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<string, Guid>> FindGalleriesByFolderAsync(
        Guid rootId, IReadOnlyCollection<string> folderPaths, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, Guid>>(new Dictionary<string, Guid>());

    /// <summary>
    /// Moves a gallery's catalogued images to the given positions, writing only those that changed.
    /// </summary>
    /// <param name="galleryEntityId">Gallery whose images are reordered.</param>
    /// <param name="sortOrderByPath">Position of each image by source path.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task ReorderGalleryImagesAsync(
        Guid galleryEntityId, IReadOnlyDictionary<string, int> sortOrderByPath, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    Task<int> RemoveStaleLooseImagesInRootAsync(Guid rootId, IReadOnlySet<string> validPaths, CancellationToken cancellationToken);
    Task<int> RemoveStaleImagesInGalleryAsync(Guid galleryEntityId, IReadOnlySet<string> validPaths, CancellationToken cancellationToken);
    Task<int> RemoveStaleGalleriesInRootAsync(Guid rootId, IReadOnlySet<string> validFolderPaths, CancellationToken cancellationToken);
}

/// <summary>Audio scan persistence operations for discovered tracks/libraries and stale cleanup.</summary>
public interface IAudioScanPersistence {
    /// <summary>
    /// Upserts an audio track under its album. <paramref name="sectionLabel"/> names the
    /// album section (disc) the track belongs to, or null for an unsectioned album;
    /// <paramref name="sectionOrder"/> orders sections within the album. <paramref name="sortOrder"/>
    /// is the album-global ordinal (sections concatenated in section order, then file order)
    /// so play-all ordering is preserved.
    /// </summary>
    Task<Guid> UpsertAudioTrackAsync(string filePath, string title, Guid libraryRootId, Guid? audioLibraryId, int sortOrder, string? sectionLabel, int sectionOrder, bool isNsfw, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts an album folder. <paramref name="parentEntityId"/> is the owning
    /// <see cref="EntityKind.MusicArtist"/> id, or null for an album with no artist folder.
    /// </summary>
    Task<Guid> UpsertAudioLibraryAsync(string folderPath, string title, Guid libraryRootId, Guid? parentEntityId, int sortOrder, bool isNsfw, CancellationToken cancellationToken);

    /// <summary>Upserts an artist folder that groups albums under one heading.</summary>
    Task<Guid> UpsertMusicArtistAsync(string folderPath, string title, Guid libraryRootId, int sortOrder, bool isNsfw, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts discovered artist grouping folders as one persistence unit, returning IDs in input order.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertMusicArtistsBatchAsync(
        IReadOnlyList<MusicArtistUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts discovered album folders as one persistence unit, returning IDs in input order.
    /// Parent artist IDs must already be resolved by the caller.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertAudioLibrariesBatchAsync(
        IReadOnlyList<AudioLibraryUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// Upserts discovered audio tracks as one persistence unit, returning IDs in input order.
    /// </summary>
    Task<IReadOnlyList<Guid>> UpsertAudioTracksBatchAsync(
        IReadOnlyList<AudioTrackUpsertItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a Book's audiobook playback order as its tracks' sort order, from the one audiobook
    /// track-order rule over every playable track's source path and recorded track-number tag.
    /// </summary>
    /// <param name="bookId">Identifier of the Book that owns the tracks.</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    Task ApplyAudiobookTrackOrderAsync(Guid bookId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Lists existing audio tracks under a library root without re-running discovery/upsert. Used by
    /// unchanged scans to recover downstream work such as cancelled waveform jobs.
    /// </summary>
    Task<IReadOnlyList<EntityRefreshTarget>> GetAudioTrackTargetsInRootAsync(
        Guid rootId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EntityRefreshTarget>>([]);

    /// <summary>
    /// Lists the highest album or artist container entities under a library root. Used by scans to
    /// backfill one bottom-up thumbnail-chain job per independent audio hierarchy, including containers
    /// that inherit their static artwork from descendants.
    /// </summary>
    Task<IReadOnlyList<EntityRefreshTarget>> GetAudioContainerTargetsInRootAsync(
        Guid rootId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EntityRefreshTarget>>([]);

    Task<int> RemoveStaleLooseAudioTracksInRootAsync(Guid rootId, IReadOnlySet<string> validPaths, CancellationToken cancellationToken);
    Task<int> RemoveStaleAudioTracksInLibraryAsync(Guid libraryEntityId, IReadOnlySet<string> validPaths, CancellationToken cancellationToken);
    Task<int> RemoveStaleAudioLibrariesInRootAsync(Guid rootId, IReadOnlySet<string> validFolderPaths, CancellationToken cancellationToken);

    /// <summary>Removes artist groupings in the root whose folders no longer exist.</summary>
    Task<int> RemoveStaleMusicArtistsInRootAsync(Guid rootId, IReadOnlySet<string> validFolderPaths, CancellationToken cancellationToken);
}

/// <summary>Book scan persistence operations for whole-book files, audiobook owners, and stale cleanup.</summary>
public interface IBookScanPersistence {
    /// <summary>
    /// Upserts an audio-only Book whose ordered audio-track children live in one source folder.
    /// </summary>
    Task<Guid> UpsertAudiobookBookAsync(
        string folderPath,
        string title,
        Guid libraryRootId,
        bool isNsfw,
        BookType bookType,
        BookFormat format,
        CancellationToken cancellationToken);

    /// <summary>
    /// Upserts a single-file book (EPUB/PDF) where the file itself is the whole book and
    /// no chapter/page entities are created. Stores the book format and content type so the
    /// reader can stream the raw file and select the matching renderer.
    /// When <paramref name="parentEntityId"/> is supplied, the book is attached to a BookAuthor
    /// grouping and ordered by <paramref name="sortOrder"/>.
    /// </summary>
    Task<Guid> UpsertSingleFileBookAsync(
        string sourcePath,
        string title,
        Guid libraryRootId,
        bool isNsfw,
        BookType bookType,
        BookFormat format,
        string contentType,
        Guid? parentEntityId,
        int? sortOrder,
        CancellationToken cancellationToken);

    /// <summary>
    /// Upserts a folder-backed author grouping that gathers an author's single-file books as children,
    /// mirroring how a music artist groups albums. Returns the author entity id.
    /// </summary>
    Task<Guid> UpsertBookAuthorAsync(string folderPath, string title, int? sortOrder, bool isNsfw, CancellationToken cancellationToken);

    Task<int> RemoveStaleBooksInRootAsync(Guid rootId, IReadOnlySet<string> validPaths, CancellationToken cancellationToken);

    /// <summary>Removes author groupings that no longer have any child books (run after stale book cleanup).</summary>
    Task<int> RemoveEmptyBookAuthorsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Normalizes explicitly bounded loose comic pages into managed archives while retaining originals.
/// </summary>
public interface IComicFolderNormalizer {
    /// <summary>
    /// Finds explicit loose-page comic boundaries beneath one library root and materializes verified,
    /// managed CBZ representations without modifying any original source file.
    /// </summary>
    Task<ComicFolderNormalizationBatch> NormalizeAsync(
        LibraryRootData root,
        IReadOnlySet<string> excludedPaths,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes obsolete files created by this normalizer for one root. Implementations must constrain
    /// deletion to their own root-scoped managed directory.
    /// </summary>
    Task PruneAsync(
        Guid rootId,
        IReadOnlySet<string> retainedArchivePaths,
        CancellationToken cancellationToken);
}

/// <summary>One managed comic archive and the original folder facts used to produce it.</summary>
public sealed record NormalizedComicArchive(
    string ArchivePath,
    string ClassificationPath,
    string OriginFolderPath,
    string OriginSignature);

/// <summary>Results from normalizing every explicit loose-page comic boundary in one root.</summary>
public sealed record ComicFolderNormalizationBatch(
    IReadOnlyList<NormalizedComicArchive> Archives,
    IReadOnlyCollection<string> FailedPaths) {
    /// <summary>Whether any explicit boundary could not be safely normalized.</summary>
    public bool HasFailures => FailedPaths.Count > 0;
}

/// <summary>Provenance attached to an installment whose canonical source is generated and managed.</summary>
public sealed record ComicSourceProvenance(string OriginFolderPath, string OriginSignature);

/// <summary>
/// Serialized-comic scan persistence. Installments own source archives; series and optional volumes
/// are structural catalog entities and never masquerade as readable source files.
/// </summary>
public interface IComicScanPersistence {
    /// <summary>Connected comic holdings whose mapped root is reconciled by its manager before path discovery.</summary>
    Task<IReadOnlyList<Guid>> ListManagedComicHoldingsForRootAsync(Guid rootId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);

    /// <summary>Upserts one comic title/run, using a real grouping folder when one exists.</summary>
    Task<Guid> UpsertComicSeriesAsync(
        string? folderPath,
        string title,
        Guid libraryRootId,
        bool isNsfw,
        CancellationToken cancellationToken);

    /// <summary>Upserts an optional collected volume under a comic series.</summary>
    Task<Guid> UpsertComicVolumeAsync(
        Guid seriesEntityId,
        string title,
        int volumeNumber,
        bool isNsfw,
        CancellationToken cancellationToken);

    /// <summary>Upserts one independently released archive-backed installment.</summary>
    Task<Guid> UpsertComicInstallmentAsync(
        string archivePath,
        string title,
        Guid libraryRootId,
        Guid parentEntityId,
        int sortOrder,
        int position,
        string positionLabel,
        ComicInstallmentKind installmentKind,
        long? sizeBytes,
        bool isNsfw,
        ComicSourceProvenance? sourceProvenance,
        CancellationToken cancellationToken);

    /// <summary>Removes source-backed installments whose archives disappeared from the root.</summary>
    Task<int> RemoveStaleComicInstallmentsInRootAsync(
        Guid rootId,
        IReadOnlySet<string> validArchivePaths,
        CancellationToken cancellationToken);

    /// <summary>Prunes now-empty derived comic volume and series containers.</summary>
    Task<int> RemoveEmptyComicContainersAsync(CancellationToken cancellationToken);
}

/// <summary>Reads downstream processing state used to decide which jobs are still needed.</summary>
public interface IDownstreamNeedsPersistence {
    /// <summary>
    /// Checks what downstream jobs are needed for a batch of entities in a single query.
    /// Returns one <see cref="DownstreamNeeds"/> per entity ID.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, DownstreamNeeds>> CheckDownstreamNeedsBatchAsync(
        IReadOnlyList<Guid> entityIds, CancellationToken cancellationToken);

    Task<bool> HasEntityTechnicalAsync(Guid entityId, CancellationToken cancellationToken);
    Task<bool> HasEntityFingerprintAsync(Guid entityId, FingerprintAlgorithm algorithm, CancellationToken cancellationToken);
    Task<bool> HasEntityFileAsync(Guid entityId, EntityFileRole role, CancellationToken cancellationToken);
    Task<bool> IsEntityOrganizedAsync(Guid entityId, CancellationToken cancellationToken) => Task.FromResult(false);
    Task<bool> HasSubtitlesExtractedAsync(Guid entityId, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the distinct top-level ancestors of the given scanned entities. Children (episodes,
    /// images in a gallery, tracks in an album) collapse to their root so auto identify targets only
    /// the parent, which cascades down to its descendants. Each root is returned once.
    /// </summary>
    /// <param name="entityIds">Scanned entity IDs to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<AutoIdentifyRootTarget>> ResolveAutoIdentifyRootsAsync(
        IReadOnlyList<Guid> entityIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AutoIdentifyRootTarget>>([]);

    /// <summary>
    /// Resolves structural roots for one post-import processing batch without applying Auto Identify
    /// attempt or organization eligibility. Technical reconciliation must remain one album/series tree
    /// even when its eventual identify node will skip by policy.
    /// </summary>
    Task<IReadOnlyList<AutoIdentifyRootTarget>> ResolveEntityProcessingRootsAsync(
        IReadOnlyList<Guid> entityIds,
        CancellationToken cancellationToken) =>
        ResolveAutoIdentifyRootsAsync(entityIds, cancellationToken);
}

/// <summary>
/// A distinct top-level entity that auto identify should target.
/// </summary>
/// <param name="Id">Root entity identifier.</param>
/// <param name="KindCode">Root entity kind code.</param>
/// <param name="Title">Root entity title for job dashboards.</param>
/// <param name="IsOrganized">Whether the root is already marked organized.</param>
public sealed record AutoIdentifyRootTarget(Guid Id, string KindCode, string Title, bool IsOrganized = false);

/// <summary>Writes media processing outputs and source-file metadata for entities.</summary>
public interface IMediaProcessingStatePersistence {
    Task UpsertEntityTechnicalAsync(Guid entityId, double? duration, int? width, int? height,
        double? frameRate, int? bitRate, int? sampleRate, int? channels,
        string? codec, string? container, string? format, CancellationToken cancellationToken);

    Task UpsertMediaSourceAsync(
        Guid entityId,
        string path,
        MediaSourceProbeData source,
        IReadOnlyList<MediaStreamProbeData> streams,
        CancellationToken cancellationToken);

    Task UpsertTrickplayInfoAsync(
        Guid entityId,
        TrickplayInfoData info,
        CancellationToken cancellationToken);

    Task UpsertEntityFileAsync(Guid entityId, EntityFileRole role, string path, string? mimeType, long? sizeBytes, CancellationToken cancellationToken);

    Task UpsertEntityFingerprintAsync(Guid entityId, FingerprintAlgorithm algorithm, string value, Guid? entityFileId, CancellationToken cancellationToken);

    Task<Guid?> GetSourceFileIdAsync(Guid entityId, CancellationToken cancellationToken);

    Task<string?> GetSourceFilePathAsync(Guid entityId, CancellationToken cancellationToken);

    Task MarkSubtitlesExtractedAsync(Guid entityId, CancellationToken cancellationToken);

    Task UpsertSubtitleAsync(Guid entityId, string language, string? label, string format,
        EntitySubtitleSource source, string storagePath, string sourceFormat, int streamIndex, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces Prismedia-managed embedded and sidecar subtitle tracks with the successfully
    /// materialized extraction manifest. User uploads and provider/manual tracks are preserved.
    /// The sidecar signature and extracted timestamp advance only when <paramref name="isComplete"/>
    /// is true; a partial manifest remains explicitly eligible for retry.
    /// </summary>
    Task<SubtitleReconciliationResult> ReconcileManagedSubtitlesAsync(
        Guid entityId,
        string sidecarSignature,
        IReadOnlyList<ManagedSubtitleTrackData> tracks,
        bool isComplete,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("Managed subtitle reconciliation is not implemented.");

    /// <summary>
    /// Records a probed audio file's embedded tags. Title and track number are stored exactly as the
    /// file states them (including their absence) with the time they were recorded; a track owned by a
    /// Book then has its Book's playback order reapplied.
    /// </summary>
    Task UpsertAudioTrackTagsAsync(
        Guid entityId,
        string? artist,
        string? album,
        string? title,
        int? trackNumber,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the ordered chapter windows discovered inside one audio source. Implementations
    /// preserve marker identities by source order so persisted book mappings remain stable across
    /// an unchanged re-probe.
    /// </summary>
    Task ReplaceEmbeddedAudioChaptersAsync(
        Guid entityId,
        IReadOnlyList<AudioChapterProbeData> chapters,
        CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Returns the direct structural parent used for aggregate follow-up jobs.</summary>
    Task<DirectEntityParentData?> GetDirectParentAsync(
        Guid entityId,
        CancellationToken cancellationToken) => Task.FromResult<DirectEntityParentData?>(null);

    Task<EntityTechnicalData?> GetEntityTechnicalAsync(Guid entityId, CancellationToken cancellationToken);

    /// <summary>
    /// Records that probing the entity's source file failed (corrupt or unreadable media). While the
    /// marker is set, scans stop re-enqueueing probe and generation work for the entity so one bad
    /// file cannot churn the queue forever. A later successful probe clears the marker.
    /// </summary>
    Task MarkEntityProbeFailedAsync(Guid entityId, CancellationToken cancellationToken);

    /// <summary>
    /// Clears probe-failure markers for entities whose source file is one of the given paths. Called
    /// by scans for files whose on-disk signature changed, so a repaired or replaced file gets a
    /// fresh probing chance.
    /// </summary>
    Task ClearProbeFailuresForPathsAsync(IReadOnlyCollection<string> sourcePaths, CancellationToken cancellationToken);

    /// <summary>
    /// Marks managed subtitle reconciliation incomplete for entities whose source media changed.
    /// Sidecar-only paths do not match Source rows, while repaired/replaced videos receive a fresh
    /// embedded-stream probe on the same scan that clears their probe-failure marker.
    /// </summary>
    Task ClearManagedSubtitleCompletionForPathsAsync(
        IReadOnlyCollection<string> sourcePaths,
        CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Minimal direct-parent projection needed by media processing handlers.</summary>
public sealed record DirectEntityParentData(Guid Id, string KindCode, string Title);

/// <summary>One fully materialized subtitle track owned by Prismedia's extraction pipeline.</summary>
public sealed record ManagedSubtitleTrackData(
    EntitySubtitleSource Source,
    string SourceKey,
    string Language,
    string? Label,
    string Format,
    string StoragePath,
    string SourceFormat,
    string? SourcePath,
    bool IsDefault = false);

/// <summary>Asset paths retained and retired by one subtitle reconciliation.</summary>
public sealed record SubtitleReconciliationResult(
    IReadOnlyList<string> RetainedAssetPaths,
    IReadOnlyList<string> ObsoleteAssetPaths);

/// <summary>Reads entity trees for refresh jobs that re-queue processing work.</summary>
public interface IEntityRefreshTreePersistence {
    /// <summary>
    /// Returns summary info for an entity and all its descendants (recursive children).
    /// Used by the refresh-entity job to re-queue processing for an entity tree.
    /// </summary>
    Task<IReadOnlyList<EntityRefreshTarget>> GetEntityTreeAsync(Guid entityId, CancellationToken cancellationToken);
}

public sealed record LibraryRootData(
    Guid Id,
    string Path,
    string Label,
    bool Enabled,
    bool Recursive,
    bool ScanVideos,
    bool ScanImages,
    bool ScanAudio,
    bool ScanBooks,
    bool IsNsfw,
    bool AutoIdentify = true,
    bool IsReadOnly = false) {
    /// <summary>Whether this enabled, writable root can receive an import governed by <paramref name="policy"/>.</summary>
    public bool Accepts(IntegrationImportPolicy policy) =>
        Enabled && !IsReadOnly && Scans(policy.RootCapability) && (!policy.RequiresRecursiveRoot || Recursive);

    /// <summary>Whether this root scans the media a library-root capability names.</summary>
    public bool Scans(LibraryRootMediaCapability capability) => capability switch {
        LibraryRootMediaCapability.ScanBooks => ScanBooks,
        LibraryRootMediaCapability.ScanVideos => ScanVideos,
        LibraryRootMediaCapability.ScanAudio => ScanAudio,
        LibraryRootMediaCapability.ScanImages => ScanImages,
        _ => false
    };
}

public sealed record EntityTechnicalData(
    double? DurationSeconds,
    int? Width,
    int? Height,
    double? FrameRate,
    int? BitRate,
    int? SampleRate,
    int? Channels,
    string? Codec,
    string? Container,
    DateTimeOffset? ProbeFailedAt = null);

public sealed record MediaSourceProbeData(
    double? DurationSeconds,
    long? SizeBytes,
    int? BitRate,
    string? Container,
    string? VideoCodec,
    string? AudioCodec,
    int? Width,
    int? Height,
    double? FrameRate);

public sealed record MediaStreamProbeData(
    int StreamIndex,
    string Type,
    string? Codec,
    string? Language,
    string? Title,
    int? Width,
    int? Height,
    double? FrameRate,
    int? BitRate,
    int? SampleRate,
    int? Channels,
    bool IsDefault,
    bool IsForced,
    string? PixelFormat = null,
    int? BitDepth = null,
    string? ColorRange = null,
    string? ColorSpace = null,
    string? ColorTransfer = null,
    string? ColorPrimaries = null,
    int? DvProfile = null,
    int? DvLevel = null,
    bool? RpuPresentFlag = null,
    bool? ElPresentFlag = null,
    bool? BlPresentFlag = null,
    int? DvBlSignalCompatibilityId = null,
    bool Hdr10PlusPresentFlag = false);

public sealed record TrickplayInfoData(
    int Width,
    int Height,
    int TileWidth,
    int TileHeight,
    int ThumbnailCount,
    double IntervalSeconds,
    int Bandwidth);

/// <param name="AutoIdentifyEnabled">Whether scanned media should be auto-identified via enabled plugins.</param>
/// <param name="AutoIdentifyKinds">Selector kind codes (video, gallery, image, audio, book) auto identify applies to.</param>
/// <param name="RemoveOrphanTags">Whether scan cleanup should delete tags that nothing references.</param>
/// <param name="AutoIdentifyUnorganizedOnly">Whether scans should skip auto-identify roots already marked organized.</param>
public sealed record LibrarySettingsData(
    bool AutoGenerateMetadata,
    bool AutoGenerateOshash,
    bool AutoGenerateMd5,
    bool AutoGeneratePreview,
    bool GenerateTrickplay,
    int TrickplayIntervalSeconds,
    int PreviewClipDurationSeconds,
    int ThumbnailQuality,
    int TrickplayQuality,
    bool AutoIdentifyEnabled = false,
    IReadOnlyList<string>? AutoIdentifyKinds = null,
    bool RemoveOrphanTags = false,
    bool AutoIdentifyUnorganizedOnly = true);

/// <summary>
/// Describes a video file discovered by a scan and the structural series context inferred from its path.
/// </summary>
/// <param name="FilePath">Absolute path to the playable video file.</param>
/// <param name="Title">Display title inferred from the filename or imported metadata.</param>
/// <param name="LibraryRootId">Library root that owns the file.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
/// <param name="Movie">Optional movie folder context for single-film releases.</param>
/// <param name="Series">Optional series folder context for episode-style video files.</param>
/// <param name="Season">Optional season folder context when the file lives beneath a season grouping.</param>
/// <param name="EpisodeNumber">Episode number parsed from the filename when available.</param>
/// <param name="AbsoluteEpisodeNumber">Absolute episode number parsed from the filename when available.</param>
/// <param name="Metadata">Optional sidecar metadata read during scan.</param>
/// <param name="Movie">Optional movie folder context for single-film releases.</param>
/// <param name="FolderSortOrder">
/// Filename-based ordering index for a video grouped into a series purely because its folder holds
/// multiple loose videos (no season folders or episode tokens). Used to order such episodes
/// alphabetically when no real episode number exists.
/// </param>
/// <param name="ScanPlacement">
/// Definition-owned structural role selected by Application's filesystem layout classifier. The
/// concrete playable Entity kind is resolved through the discovered definition contract.
/// </param>
public sealed record VideoUpsertItem(
    string FilePath,
    string Title,
    Guid LibraryRootId,
    bool IsNsfw,
    PlayableVideoScanPlacement ScanPlacement,
    VideoSeriesScanInfo? Series = null,
    VideoSeasonScanInfo? Season = null,
    int? EpisodeNumber = null,
    int? AbsoluteEpisodeNumber = null,
    VideoSidecarMetadata? Metadata = null,
    MovieScanInfo? Movie = null,
    int? FolderSortOrder = null) {
    /// <summary>Final direct Entity kind selected by the discovered playable definition.</summary>
    public EntityKind MaterializedKind => EntityKindRegistry.PlayableVideoKindFor(ScanPlacement);

    /// <summary>
    /// Stable structural ordinal used to distinguish co-owned multi-episode source files during a
    /// rescan. Episode placement always persists this as the Entity structural sort order.
    /// </summary>
    public int StructuralSortOrder => EpisodeNumber ?? AbsoluteEpisodeNumber ?? FolderSortOrder ?? 0;
}

/// <summary>One TV file placed by an acquisition, with the structural episode identity used by scanning.</summary>
/// <param name="FilePath">Final absolute library path of the playable file.</param>
/// <param name="SeasonNumber">Season number represented by the file.</param>
/// <param name="EpisodeNumber">Primary episode number represented by the file.</param>
/// <param name="CoveredEpisodeNumbers">Additional episode entities satisfied by the same multi-episode file.</param>
/// <param name="PreviousFilePath">Prior source path for an in-place upgrade whose extension changed.</param>
public sealed record ImportedTvEpisode(
    string FilePath,
    int SeasonNumber,
    int EpisodeNumber,
    IReadOnlyList<int> CoveredEpisodeNumbers,
    string? PreviousFilePath = null);

/// <summary>The exact, already-placed TV files that must be cataloged before an acquisition is Imported.</summary>
/// <param name="AcquisitionId">Acquisition whose hint/binding scope owns this materialization.</param>
/// <param name="Root">Video library root that owns the placed files.</param>
/// <param name="SeriesFolderPath">Final absolute path of the owning series folder.</param>
/// <param name="Episodes">Placed episode files and their decoded positions.</param>
public sealed record ImportedTvMaterializationRequest(
    Guid AcquisitionId,
    LibraryRootData Root,
    string SeriesFolderPath,
    IReadOnlyList<ImportedTvEpisode> Episodes);

/// <summary>
/// Materializes exact TV import output through the same wanted binding, Entity upsert, hint, and
/// downstream-job semantics as a video scan. Completion guarantees every file is Source-backed.
/// </summary>
public interface IImportedVideoMaterializer {
    Task<Prismedia.Application.Jobs.Handlers.Scan.ImportedEntityMaterializationResult> MaterializeAsync(
        JobContext context,
        ImportedTvMaterializationRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Image file discovered during a gallery scan.
/// </summary>
/// <param name="FilePath">Absolute file path used as the source identity.</param>
/// <param name="Title">Display title inferred from the file name.</param>
/// <param name="LibraryRootId">Library root that discovered the file.</param>
/// <param name="GalleryEntityId">Optional owning gallery entity ID.</param>
/// <param name="SizeBytes">Observed file size when available.</param>
/// <param name="SortOrder">Position within the owning gallery.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
public sealed record ImageUpsertItem(
    string FilePath,
    string Title,
    Guid LibraryRootId,
    Guid? GalleryEntityId,
    long? SizeBytes,
    int SortOrder,
    bool IsNsfw);

/// <summary>
/// Gallery folder discovered during an image scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path used as the source identity.</param>
/// <param name="Title">Display title inferred from the folder name.</param>
/// <param name="LibraryRootId">Library root that owns the folder.</param>
/// <param name="ParentGalleryEntityId">Optional parent gallery entity ID.</param>
/// <param name="SortOrder">Position within the parent gallery.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
/// <param name="PreserveContainer">Retain this explicit group even when it contains only one image.</param>
public sealed record GalleryUpsertItem(
    string FolderPath,
    string Title,
    Guid LibraryRootId,
    Guid? ParentGalleryEntityId,
    int SortOrder,
    bool IsNsfw,
    bool PreserveContainer = false);

/// <summary>
/// Audio track discovered during an audio scan.
/// </summary>
/// <param name="FilePath">Absolute file path used as the source identity.</param>
/// <param name="Title">Display title inferred from the file name.</param>
/// <param name="LibraryRootId">Library root that discovered the file.</param>
/// <param name="AudioLibraryId">Optional album entity ID.</param>
/// <param name="SortOrder">Album-global position, spanning disc sections.</param>
/// <param name="SectionLabel">Optional disc/section label.</param>
/// <param name="SectionOrder">Ordering index for the disc/section.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
public sealed record AudioTrackUpsertItem(
    string FilePath,
    string Title,
    Guid LibraryRootId,
    Guid? AudioLibraryId,
    int SortOrder,
    string? SectionLabel,
    int SectionOrder,
    bool IsNsfw) {
    /// <summary>Keep the requested track's title and album position after an exact acquisition mapping.</summary>
    public bool PreserveRequestedMetadata { get; init; }
}

/// <summary>
/// Album folder discovered during an audio scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path used as the source identity.</param>
/// <param name="Title">Display title inferred from the folder name.</param>
/// <param name="LibraryRootId">Library root that owns the album.</param>
/// <param name="ParentEntityId">Optional artist grouping entity ID.</param>
/// <param name="SortOrder">Position within the parent artist/root.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
public sealed record AudioLibraryUpsertItem(
    string FolderPath,
    string Title,
    Guid LibraryRootId,
    Guid? ParentEntityId,
    int SortOrder,
    bool IsNsfw);

/// <summary>
/// Artist grouping folder discovered during an audio scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path used as the source identity.</param>
/// <param name="Title">Display title inferred from the folder name.</param>
/// <param name="LibraryRootId">Library root that owns the artist grouping.</param>
/// <param name="SortOrder">Position within the root.</param>
/// <param name="IsNsfw">Whether the owning library root marks discovered media as NSFW.</param>
public sealed record MusicArtistUpsertItem(
    string FolderPath,
    string Title,
    Guid LibraryRootId,
    int SortOrder,
    bool IsNsfw);

/// <summary>
/// Movie folder context inferred during a scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path that identifies the movie in the library.</param>
/// <param name="Title">Movie title inferred from the folder name or sidecar metadata.</param>
public sealed record MovieScanInfo(string FolderPath, string Title);

/// <summary>
/// Series folder context inferred during a scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path that identifies the series in the library.</param>
/// <param name="Title">Series title inferred from the folder name.</param>
public sealed record VideoSeriesScanInfo(string FolderPath, string Title);

/// <summary>
/// Season folder context inferred during a scan.
/// </summary>
/// <param name="FolderPath">Absolute folder path that identifies the season in the library.</param>
/// <param name="Title">Season title inferred from the folder name.</param>
/// <param name="SeasonNumber">Numeric season index used for ordering and metadata.</param>
public sealed record VideoSeasonScanInfo(string FolderPath, string Title, int SeasonNumber);

/// <summary>
/// Flags indicating which downstream jobs are still needed for an entity.
/// </summary>
/// <param name="NeedsProbe">Technical metadata has not been probed yet.</param>
/// <param name="MissingOshash">No stored oshash fingerprint exists for the entity.</param>
/// <param name="MissingMd5">No stored MD5 fingerprint exists for the entity.</param>
/// <param name="NeedsPreview">No preview asset (thumbnail, waveform, or animated image clip) exists yet.</param>
/// <param name="NeedsTrickplay">No trickplay tiles exist yet.</param>
/// <param name="NeedsSubtitleExtraction">Managed embedded/sidecar subtitles require reconciliation.</param>
/// <param name="NeedsGridThumbnail">Own or structural-child artwork exists but its static grid-card variant is missing.</param>
public sealed record DownstreamNeeds(
    bool NeedsProbe,
    bool MissingOshash,
    bool MissingMd5,
    bool NeedsPreview,
    bool NeedsTrickplay,
    bool NeedsSubtitleExtraction,
    bool NeedsGridThumbnail);

/// <summary>
/// Lightweight entity info used by the refresh-entity job to decide which downstream jobs to queue.
/// </summary>
/// <param name="Id">Entity identifier.</param>
/// <param name="KindCode">Entity kind code (e.g. "video", "image", "audio-track").</param>
/// <param name="Title">Entity title for dashboard display.</param>
/// <param name="SourcePath">
/// Source-backed media path, when the entity owns one. Refresh handlers use this to inspect external
/// companions before deciding which derived state must be rebuilt.
/// </param>
public sealed record EntityRefreshTarget(Guid Id, string KindCode, string Title, string? SourcePath = null);
