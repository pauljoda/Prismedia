using Microsoft.Extensions.Logging;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Handlers.Scan;

/// <summary>
/// Discovers image files organized by directory, creates gallery and image entities,
/// and chains downstream thumbnail/fingerprint jobs.
/// </summary>
[JobDefinition(JobType.ScanGallery, SingletonBehavior = JobSingletonBehavior.QueueWideWhenUntargeted, BlocksAutoIdentify = true)]
public sealed class ScanGalleryJobHandler(
    ILogger<ScanGalleryJobHandler> logger,
    IFileDiscovery fileDiscovery,
    ILibraryScanRootPersistence roots,
    IImageGalleryScanPersistence images,
    IDownstreamNeedsPersistence downstreamNeeds,
    IScanSnapshotStore? snapshots = null,
    ILibraryFileChangeIntake? changeIntake = null,
    IImportedPublicationTitleResolver? importedTitles = null,
    IPhotoMetadataPersistence? photoMetadata = null) : ScanJobHandler(logger, fileDiscovery, roots, snapshots, changeIntake: changeIntake) {
    protected override bool IsEligibleRoot(LibraryRootData root) => root.ScanImages;

    protected override IReadOnlyList<MediaCategory> ScanCategories => [MediaCategory.Image];

    /// <summary>An edited or replaced photo may carry a different date, place, or size, so it is read again.</summary>
    protected override Task OnChangedFileSignaturesAsync(
        IReadOnlyCollection<string> changedPaths,
        CancellationToken cancellationToken) =>
        photoMetadata?.MarkPhotosUnreadAsync(changedPaths, cancellationToken) ?? Task.CompletedTask;

    protected override async Task<ScanRootOutcome> ScanRootCoreAsync(JobContext context, LibraryRootData root, CancellationToken cancellationToken) {
        logger.LogInformation("ScanGallery: discovering images in {Path}", root.Path);
        var excludedPaths = await Roots.GetExcludedPathsForRootAsync(root.Id, cancellationToken);

        var dirGroups = await FileDiscovery.DiscoverFilesByDirectoryAsync(
            root.Path, MediaCategory.Image, root.Recursive, excludedPaths, cancellationToken);

        logger.LogInformation("ScanGallery: found {DirCount} directories with images in {Label}",
            dirGroups.Count, root.Label);

        var settings = await ScanSettingsAsync(root, cancellationToken);
        var allContainerPaths = ContainerPathsFor(root.Path, dirGroups.Keys);
        // A folder that directly holds exactly one image and has no nested gallery is "collapsed":
        // its single image is reparented to the nearest surviving ancestor gallery (or becomes a
        // loose image when no ancestor survives), and the folder itself never becomes a gallery.
        // This keeps single-file download folders from cluttering the library, and migrates a
        // previously persisted single-image gallery on re-scan because the dropped folder is removed
        // by stale cleanup after its image has been reparented.
        var preserved = await images.GetPreservedGalleryPathsAsync(root.Id, cancellationToken);
        var collapsedTargets = ComputeCollapsedGalleries(root.Path, dirGroups, preserved);
        var collapsedFolders = collapsedTargets.Keys.ToHashSet(FileSystemPathComparison.Comparer);
        var validGalleryPaths = allContainerPaths
            .Where(path => !collapsedFolders.Contains(path))
            .ToArray();
        var galleryIdsByPath = new Dictionary<string, Guid>(FileSystemPathComparison.Comparer);
        var siblingSortOrders = SiblingSortOrders(validGalleryPaths);
        // Galleries and loose images are auto-identify candidates; resolution collapses nested
        // galleries to their top gallery so only the top-level container is queued.
        var autoIdentifyIds = new List<Guid>();

        foreach (var galleryLevel in validGalleryPaths
            .GroupBy(path => PathDepth(root.Path, path))
            .OrderBy(group => group.Key)) {
            var items = new List<GalleryUpsertItem>();
            foreach (var dirPath in galleryLevel.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)) {
                var parentPath = NearestSurvivingAncestor(dirPath, root.Path, collapsedFolders);
                Guid? parentGalleryId = parentPath is not null ? galleryIdsByPath[parentPath] : null;
                items.Add(new(dirPath, await ImportedGalleryTitleAsync(root, dirPath, cancellationToken), root.Id,
                    parentGalleryId, siblingSortOrders[dirPath], root.IsNsfw));
            }
            var galleryItems = items.ToArray();

            var galleryIds = await images.UpsertGalleriesBatchAsync(galleryItems, cancellationToken);
            for (var i = 0; i < galleryItems.Length && i < galleryIds.Count; i++) {
                galleryIdsByPath[galleryItems[i].FolderPath] = galleryIds[i];
                autoIdentifyIds.Add(galleryIds[i]);
            }
        }

        var validLooseImagePaths = new HashSet<string>(FileSystemPathComparison.Comparer);
        var validImagePathsByGalleryPath = validGalleryPaths.ToDictionary(
            path => path,
            _ => new HashSet<string>(FileSystemPathComparison.Comparer),
            FileSystemPathComparison.Comparer);
        var orderedDirGroups = dirGroups
            .OrderBy(group => PathDepth(root.Path, group.Key))
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var processedDirs = 0;
        // Tracks the next sort order per surviving gallery so a lone image merged in from a collapsed
        // child folder appends after the gallery's own images instead of colliding at index 0.
        var nextSortOrderByGalleryPath = new Dictionary<string, int>(FileSystemPathComparison.Comparer);
        var imageItems = new List<ImageUpsertItem>();

        foreach (var (dirPath, imageFiles) in orderedDirGroups) {
            var isRootDirectory = SamePath(dirPath, root.Path);
            // Collapsed single-image folders route their lone image to a surviving ancestor gallery,
            // or to the loose-image bucket when no ancestor survives (target path is null).
            var targetGalleryPath = isRootDirectory
                ? null
                : collapsedTargets.TryGetValue(dirPath, out var survivor)
                    ? survivor
                    : dirPath;
            var validImagePaths = targetGalleryPath is null
                ? validLooseImagePaths
                : validImagePathsByGalleryPath[targetGalleryPath];
            var galleryId = targetGalleryPath is null ? (Guid?)null : galleryIdsByPath[targetGalleryPath];
            var orderedImageFiles = imageFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();

            for (var i = 0; i < orderedImageFiles.Length; i++) {
                var filePath = orderedImageFiles[i];
                var title = await ImportedTitleAsync(root, filePath, cancellationToken);
                validImagePaths.Add(filePath);

                long? size = null;
                try { size = new FileInfo(filePath).Length; } catch { }

                var sortOrder = targetGalleryPath is null ? i : NextSortOrder(nextSortOrderByGalleryPath, targetGalleryPath);
                imageItems.Add(new ImageUpsertItem(filePath, title, root.Id, galleryId, size, sortOrder, root.IsNsfw));
            }

            processedDirs++;

            if (processedDirs % 10 == 0) {
                await context.ReportProgressAsync(processedDirs * 80 / dirGroups.Count,
                    $"Processed {processedDirs}/{dirGroups.Count} directories", cancellationToken);
            }
        }

        var imageIds = await UpsertImagesAndQueueProcessingAsync(context, settings, imageItems, cancellationToken);
        // Loose images (no owning gallery) are their own auto-identify roots; images inside a
        // gallery are covered by that gallery's identification.
        autoIdentifyIds.AddRange(imageIds.Where((_, index) => imageItems[index].GalleryEntityId is null));

        await images.RemoveStaleLooseImagesInRootAsync(root.Id, validLooseImagePaths, cancellationToken);
        await Roots.RemoveEntitiesInExcludedPathsAsync(root.Id, cancellationToken);

        foreach (var galleryPath in validGalleryPaths) {
            await images.RemoveStaleImagesInGalleryAsync(
                galleryIdsByPath[galleryPath],
                validImagePathsByGalleryPath[galleryPath],
                cancellationToken);
        }

        await images.RemoveStaleGalleriesInRootAsync(
            root.Id,
            validGalleryPaths.ToHashSet(FileSystemPathComparison.Comparer),
            cancellationToken);

        await AutoIdentifyScanEnqueue.EnqueueRootsAsync(context, settings, downstreamNeeds, autoIdentifyIds, cancellationToken);

        return ScanRootOutcome.Success;
    }

    /// <summary>
    /// Adds new images to galleries that already exist without revisiting the rest of the library, so a
    /// folder that keeps receiving photos, such as a phone backup, does not rescan every image each time.
    /// Any change that could create, remove, collapse, or re-parent a gallery runs the full reconciler.
    /// </summary>
    protected override async Task<ScanRootOutcome> ScanRootDeltaAsync(
        JobContext context,
        LibraryRootData root,
        IReadOnlyList<FileSignature> current,
        ScanDelta delta,
        bool authoritativeSnapshot,
        CancellationToken cancellationToken) {
        if (delta.Removed.Count > 0 || delta.Changed.Count > 0) {
            return await ScanRootCoreAsync(context, root, cancellationToken);
        }

        var added = delta.Added.Select(signature => signature.Path).ToHashSet(FileSystemPathComparison.Comparer);
        var dirGroups = current
            .Select(signature => signature.Path)
            .GroupBy(path => Path.GetDirectoryName(path)!, FileSystemPathComparison.Comparer)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Order(StringComparer.OrdinalIgnoreCase).ToArray(),
                FileSystemPathComparison.Comparer);
        var receiving = added
            .Select(path => Path.GetDirectoryName(path)!)
            .Distinct(FileSystemPathComparison.Comparer)
            .ToArray();
        // Two images before the change means the folder was already a gallery and stays one.
        if (receiving.Any(folder => SamePath(folder, root.Path) ||
                dirGroups[folder].Count(path => !added.Contains(path)) < 2)) {
            return await ScanRootCoreAsync(context, root, cancellationToken);
        }

        var galleryIds = await images.FindGalleriesByFolderAsync(root.Id, receiving, cancellationToken);
        if (receiving.Any(folder => !galleryIds.ContainsKey(folder))) {
            return await ScanRootCoreAsync(context, root, cancellationToken);
        }

        logger.LogInformation("ScanGallery: adding {Added} of {Total} images to {Galleries} existing galleries in {Label}",
            added.Count, current.Count, receiving.Length, root.Label);
        var preserved = await images.GetPreservedGalleryPathsAsync(root.Id, cancellationToken);
        var mergedByGallery = ComputeCollapsedGalleries(root.Path, dirGroups, preserved)
            .Where(target => target.Value is not null)
            .OrderBy(target => PathDepth(root.Path, target.Key))
            .ThenBy(target => target.Key, StringComparer.OrdinalIgnoreCase)
            .ToLookup(target => target.Value!, target => dirGroups[target.Key][0], FileSystemPathComparison.Comparer);
        var items = new List<ImageUpsertItem>();
        foreach (var folder in receiving) {
            // Same order as the full scan: the gallery's own files, then images merged from collapsed folders.
            var positions = dirGroups[folder]
                .Concat(mergedByGallery[folder])
                .Select((path, index) => (path, index))
                .ToDictionary(entry => entry.path, entry => entry.index, FileSystemPathComparison.Comparer);
            await images.ReorderGalleryImagesAsync(galleryIds[folder], positions, cancellationToken);
            foreach (var path in dirGroups[folder].Where(added.Contains)) {
                long? size = null;
                try { size = new FileInfo(path).Length; } catch { }
                items.Add(new(path, await ImportedTitleAsync(root, path, cancellationToken), root.Id,
                    galleryIds[folder], size, positions[path], root.IsNsfw));
            }
        }

        var settings = await ScanSettingsAsync(root, cancellationToken);
        await UpsertImagesAndQueueProcessingAsync(context, settings, items, cancellationToken);
        await AutoIdentifyScanEnqueue.EnqueueRootsAsync(
            context, settings, downstreamNeeds, galleryIds.Values.ToArray(), cancellationToken);
        return ScanRootOutcome.Success;
    }

    private async Task<LibrarySettingsData> ScanSettingsAsync(LibraryRootData root, CancellationToken cancellationToken) {
        var settings = await Roots.GetSettingsAsync(cancellationToken);
        // Honor this root's Auto Identify opt-out without touching other generation settings.
        return root.AutoIdentify ? settings : settings with { AutoIdentifyEnabled = false };
    }

    private async Task<IReadOnlyList<Guid>> UpsertImagesAndQueueProcessingAsync(
        JobContext context,
        LibrarySettingsData settings,
        IReadOnlyList<ImageUpsertItem> items,
        CancellationToken cancellationToken) {
        var imageIds = await images.UpsertImagesBatchAsync(items, cancellationToken);
        if (imageIds.Count == 0) {
            return imageIds;
        }

        var needs = await downstreamNeeds.CheckDownstreamNeedsBatchAsync(imageIds, cancellationToken);
        var requests = new List<EnqueueJobRequest>();
        for (var i = 0; i < imageIds.Count; i++) {
            if (needs.TryGetValue(imageIds[i], out var imageNeeds)) {
                requests.AddRange(EntityProcessingPlanRequests.ForEntity(
                    EntityKind.Image, imageIds[i], items[i].Title, settings, imageNeeds));
            }
        }

        if (requests.Count > 0) {
            await context.EnqueueBatchAsync(requests, cancellationToken);
        }

        return imageIds;
    }

    /// <summary>Materializes exact loose images or one explicit child-folder gallery without discovery or stale cleanup.</summary>
    public async Task MaterializeImportedPathsAsync(LibraryRootData root, IReadOnlyList<string> paths, CancellationToken cancellationToken) {
        if (!root.Enabled || root.IsReadOnly || !root.ScanImages || paths.Count == 0 || paths.Any(path => !File.Exists(path)))
            throw new InvalidOperationException("Image imports require existing files inside an enabled image library.");
        var folders = paths.Select(path => Path.GetDirectoryName(Path.GetFullPath(path))!).Distinct(FileSystemPathComparison.Comparer).ToArray();
        if (folders.Length != 1) throw new InvalidOperationException("An image import must have one exact folder scope.");
        Guid? galleryId = null;
        if (!SamePath(folders[0], root.Path)) {
            if (!root.Recursive || !SamePath(Path.GetDirectoryName(folders[0])!, root.Path))
                throw new InvalidOperationException("A gallery import requires one direct child folder in a recursive image library.");
            galleryId = (await images.UpsertGalleriesBatchAsync([
                new(folders[0], await ImportedGalleryTitleAsync(root, folders[0], cancellationToken), root.Id, null, 0, root.IsNsfw, PreserveContainer: true)
            ], cancellationToken)).Single();
        }
        var items = new List<ImageUpsertItem>();
        foreach (var path in paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase)) {
            items.Add(new(path, await ImportedTitleAsync(root, path, cancellationToken), root.Id, galleryId,
                new FileInfo(path).Length, items.Count, root.IsNsfw));
        }
        await images.UpsertImagesBatchAsync(items, cancellationToken);
    }

    private async Task<string> ImportedGalleryTitleAsync(LibraryRootData root, string path, CancellationToken cancellationToken) =>
        (importedTitles is null ? null : await importedTitles.ResolveAsync(root.Id, EntityKind.Gallery, path, cancellationToken))
        ?? Path.GetFileName(path);

    private async Task<string> ImportedTitleAsync(LibraryRootData root, string path, CancellationToken cancellationToken) =>
        (importedTitles is null ? null : await importedTitles.ResolveAsync(root.Id, EntityKind.Image, path, cancellationToken))
        ?? Path.GetFileNameWithoutExtension(path);

    private static bool SamePath(string left, string right) =>
        FileSystemPathComparison.Equals(NormalizePath(left), NormalizePath(right));

    private static string NormalizePath(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>
    /// Identifies folders that should be collapsed instead of becoming galleries: a folder that
    /// directly holds exactly one image and has no descendant folder that also holds images. Each
    /// collapsed folder maps to the path of the nearest surviving ancestor gallery, or null when the
    /// image should become a loose image at the root.
    /// </summary>
    private static Dictionary<string, string?> ComputeCollapsedGalleries(
        string rootPath,
        IReadOnlyDictionary<string, IReadOnlyList<string>> dirGroups,
        IReadOnlySet<string> preserved) {
        var collapsed = new HashSet<string>(FileSystemPathComparison.Comparer);

        foreach (var (dirPath, imageFiles) in dirGroups) {
            if (SamePath(dirPath, rootPath) || imageFiles.Count != 1 || preserved.Contains(dirPath)) {
                continue;
            }

            if (HasDescendantImageDir(dirPath, dirGroups.Keys)) {
                continue;
            }

            collapsed.Add(dirPath);
        }

        var targets = new Dictionary<string, string?>(FileSystemPathComparison.Comparer);
        foreach (var folder in collapsed) {
            targets[folder] = NearestSurvivingAncestor(folder, rootPath, collapsed);
        }

        return targets;
    }

    private static bool HasDescendantImageDir(string folder, IEnumerable<string> dirsWithImages) {
        foreach (var dir in dirsWithImages) {
            if (!SamePath(dir, folder) && IsBelowRoot(folder, dir)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Walks up from <paramref name="path"/> toward the root, skipping any collapsed folders, and
    /// returns the first ancestor that survives as a gallery, or null when the root is reached.
    /// </summary>
    private static string? NearestSurvivingAncestor(string path, string rootPath, ISet<string> collapsedFolders) {
        var parent = Path.GetDirectoryName(path);
        while (parent is not null && !SamePath(parent, rootPath)) {
            if (!collapsedFolders.Contains(parent)) {
                return parent;
            }

            parent = Path.GetDirectoryName(parent);
        }

        return null;
    }

    private static int NextSortOrder(Dictionary<string, int> counters, string galleryPath) {
        var value = counters.TryGetValue(galleryPath, out var current) ? current : 0;
        counters[galleryPath] = value + 1;
        return value;
    }

    private static IReadOnlyList<string> ContainerPathsFor(string rootPath, IEnumerable<string> directoryPaths) {
        var containers = new HashSet<string>(FileSystemPathComparison.Comparer);

        foreach (var directoryPath in directoryPaths) {
            if (!IsBelowRoot(rootPath, directoryPath)) {
                continue;
            }

            var current = NormalizePath(directoryPath);
            while (!SamePath(current, rootPath)) {
                containers.Add(current);
                var parent = Path.GetDirectoryName(current);
                if (parent is null) {
                    break;
                }

                current = parent;
            }
        }

        return containers
            .OrderBy(path => PathDepth(rootPath, path))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsBelowRoot(string rootPath, string path) {
        if (SamePath(rootPath, path)) {
            return false;
        }

        var relative = Path.GetRelativePath(rootPath, path);
        return !relative.Equals("..", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }

    private static int PathDepth(string rootPath, string path) {
        var relative = Path.GetRelativePath(rootPath, path);
        return relative == "."
            ? 0
            : relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private static Dictionary<string, int> SiblingSortOrders(IReadOnlyList<string> folderPaths) {
        var sortOrders = new Dictionary<string, int>(FileSystemPathComparison.Comparer);

        foreach (var siblings in folderPaths.GroupBy(
                     path => Path.GetDirectoryName(path) ?? string.Empty,
                     FileSystemPathComparison.Comparer)) {
            var ordered = siblings
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            for (var i = 0; i < ordered.Length; i++) {
                sortOrders[ordered[i]] = i;
            }
        }

        return sortOrders;
    }
}
