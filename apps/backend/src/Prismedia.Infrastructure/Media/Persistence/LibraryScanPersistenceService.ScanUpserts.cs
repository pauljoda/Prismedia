using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Settings;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Settings;

namespace Prismedia.Infrastructure.Media.Persistence;

/// <summary>
/// Implements entity persistence operations for library scanning against the entity schema.
/// </summary>

public sealed partial class LibraryScanPersistenceService {
    // ── Entity upsert ──

    public async Task<Guid> UpsertImageAsync(string filePath, string title, Guid libraryRootId, Guid? galleryEntityId, long? sizeBytes, int sortOrder, bool isNsfw, CancellationToken cancellationToken) {
        var id = await UpsertImageCoreAsync(
            new ImageUpsertItem(filePath, title, libraryRootId, galleryEntityId, sizeBytes, sortOrder, isNsfw),
            cancellationToken);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<Guid>> UpsertImagesBatchAsync(
        IReadOnlyList<ImageUpsertItem> items, CancellationToken cancellationToken) {
        if (items.Count == 0) return [];

        var ids = new List<Guid>(items.Count);
        foreach (var item in items) {
            ids.Add(await UpsertImageCoreAsync(item, cancellationToken));
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return ids;
    }

    private async Task<Guid> UpsertImageCoreAsync(
        ImageUpsertItem item, CancellationToken cancellationToken) {
        var (filePath, title, libraryRootId, galleryEntityId, sizeBytes, sortOrder, isNsfw) = item;
        var owningLibraryRootId = await ResolveSourceLibraryRootAsync(
            filePath,
            libraryRootId,
            cancellationToken);
        var existing = await FindEntityBySourcePath(EntityKind.Image.ToCode(), filePath, cancellationToken);
        if (existing is not null) {
            var updatedAt = DateTimeOffset.UtcNow;
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                var shouldMarkAncestors = ShouldMarkAutoIdentifyAncestors(tracked, galleryEntityId);
                tracked.Title = title;
                tracked.ParentEntityId = galleryEntityId;
                tracked.SortOrder = galleryEntityId is null ? null : sortOrder;
                tracked.UpdatedAt = updatedAt;
                if (isNsfw) tracked.IsNsfw = true;
                if (shouldMarkAncestors) {
                    await MarkAutoIdentifyAncestorsUnorganizedAsync(galleryEntityId, updatedAt, cancellationToken);
                }
            }

            await SetEntityLibraryRootAsync(existing.Id, owningLibraryRootId, cancellationToken);
            await SaveChangesWithLifecycleAsync(cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Image.ToCode(), Title = title, ParentEntityId = galleryEntityId, SortOrder = galleryEntityId is null ? null : sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = id,
            LibraryRootId = owningLibraryRootId
        });
        _db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = id,
            Role = EntityFileRole.Source,
            Path = filePath,
            SizeBytes = sizeBytes,
            CreatedAt = now,
            UpdatedAt = now
        });

        if (galleryEntityId is not null) {
            await UpsertStructuralChildLinkAsync(
                galleryEntityId.Value,
                id,
                sortOrder,
                now,
                    cancellationToken);
        }

        return id;
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetPreservedGalleryPathsAsync(Guid rootId, CancellationToken cancellationToken) {
        var folderCode = EntitySourceCode.Folder.ToCode();
        var paths = await (from detail in _db.GalleryDetails.AsNoTracking()
            join source in _db.EntitySources.AsNoTracking() on detail.EntityId equals source.EntityId
            join root in _db.EntityLibraryRoots.AsNoTracking() on detail.EntityId equals root.EntityId
            where detail.PreserveContainer && source.Code == folderCode && root.LibraryRootId == rootId
            select source.Value).ToArrayAsync(cancellationToken);
        return paths.ToHashSet(FileSystemPathComparison.Comparer);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, Guid>> FindGalleriesByFolderAsync(
        Guid rootId, IReadOnlyCollection<string> folderPaths, CancellationToken cancellationToken) {
        var folderCode = EntitySourceCode.Folder.ToCode();
        var galleryCode = EntityKind.Gallery.ToCode();
        var paths = folderPaths.ToArray();
        var galleries = await (from source in _db.EntitySources.AsNoTracking()
            join entity in _db.Entities.AsNoTracking() on source.EntityId equals entity.Id
            join root in _db.EntityLibraryRoots.AsNoTracking() on entity.Id equals root.EntityId
            where source.Code == folderCode && entity.KindCode == galleryCode
                && root.LibraryRootId == rootId && paths.Contains(source.Value)
            select new { source.Value, entity.Id }).ToArrayAsync(cancellationToken);
        return galleries
            .DistinctBy(gallery => gallery.Value, FileSystemPathComparison.Comparer)
            .ToDictionary(gallery => gallery.Value, gallery => gallery.Id, FileSystemPathComparison.Comparer);
    }

    /// <inheritdoc />
    public async Task ReorderGalleryImagesAsync(
        Guid galleryEntityId, IReadOnlyDictionary<string, int> sortOrderByPath, CancellationToken cancellationToken) {
        var imageCode = EntityKind.Image.ToCode();
        var images = await (from entity in _db.Entities.AsNoTracking()
            join file in _db.EntityFiles.AsNoTracking() on entity.Id equals file.EntityId
            where entity.ParentEntityId == galleryEntityId && entity.KindCode == imageCode
                && file.Role == EntityFileRole.Source
            select new { entity.Id, entity.SortOrder, file.Path }).ToArrayAsync(cancellationToken);
        var moved = images
            .Where(image => sortOrderByPath.TryGetValue(image.Path, out var position) && image.SortOrder != position)
            .DistinctBy(image => image.Id)
            .ToDictionary(image => image.Id, image => sortOrderByPath[image.Path]);
        if (moved.Count == 0) {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var movedIds = moved.Keys.ToArray();
        foreach (var row in await _db.Entities.Where(entity => movedIds.Contains(entity.Id)).ToListAsync(cancellationToken)) {
            row.SortOrder = moved[row.Id];
            row.UpdatedAt = now;
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
    }

    public async Task<Guid> UpsertGalleryAsync(
        string folderPath,
        string title,
        Guid libraryRootId,
        Guid? parentGalleryEntityId,
        int sortOrder,
        bool isNsfw,
        CancellationToken cancellationToken) {
        var id = await UpsertGalleryCoreAsync(
            new GalleryUpsertItem(folderPath, title, libraryRootId, parentGalleryEntityId, sortOrder, isNsfw),
            cancellationToken);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<Guid>> UpsertGalleriesBatchAsync(
        IReadOnlyList<GalleryUpsertItem> items, CancellationToken cancellationToken) {
        if (items.Count == 0) return [];

        var ids = new List<Guid>(items.Count);
        foreach (var item in items) {
            ids.Add(await UpsertGalleryCoreAsync(item, cancellationToken));
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return ids;
    }

    private async Task<Guid> UpsertGalleryCoreAsync(
        GalleryUpsertItem item, CancellationToken cancellationToken) {
        var (folderPath, title, libraryRootId, parentGalleryEntityId, sortOrder, isNsfw, preserveContainer) = item;
        var existing = await FindEntityByFolderSourcePathAsync(EntityKind.Gallery.ToCode(), folderPath, cancellationToken);
        if (existing is not null) {
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                var updatedAt = DateTimeOffset.UtcNow;
                var shouldMarkAncestors = ShouldMarkAutoIdentifyAncestors(tracked, parentGalleryEntityId);
                tracked.Title = title;
                tracked.ParentEntityId = parentGalleryEntityId;
                tracked.SortOrder = sortOrder;
                tracked.UpdatedAt = updatedAt;
                if (isNsfw) tracked.IsNsfw = true;
                if (shouldMarkAncestors) {
                    await MarkAutoIdentifyAncestorsUnorganizedAsync(parentGalleryEntityId, updatedAt, cancellationToken);
                }
            }

            var detail = await _db.GalleryDetails.FindAsync([existing.Id], cancellationToken);
            if (detail is null) _db.GalleryDetails.Add(new GalleryDetailRow { EntityId = existing.Id, GalleryType = GalleryType.Folder, PreserveContainer = preserveContainer });
            else if (preserveContainer) detail.PreserveContainer = true;
            await SetEntityLibraryRootAsync(existing.Id, libraryRootId, cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Gallery.ToCode(), Title = title, ParentEntityId = parentGalleryEntityId, SortOrder = sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.GalleryDetails.Add(new GalleryDetailRow { EntityId = id, GalleryType = GalleryType.Folder, PreserveContainer = preserveContainer });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = libraryRootId });
        _db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = now
        });
        await MarkAutoIdentifyAncestorsUnorganizedAsync(parentGalleryEntityId, now, cancellationToken);

        return id;
    }

    public async Task<Guid> UpsertAudioTrackAsync(string filePath, string title, Guid libraryRootId, Guid? audioLibraryId, int sortOrder, string? sectionLabel, int sectionOrder, bool isNsfw, CancellationToken cancellationToken) {
        var id = await UpsertAudioTrackCoreAsync(
            new AudioTrackUpsertItem(filePath, title, libraryRootId, audioLibraryId, sortOrder, sectionLabel, sectionOrder, isNsfw),
            cancellationToken);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<Guid>> UpsertAudioTracksBatchAsync(
        IReadOnlyList<AudioTrackUpsertItem> items, CancellationToken cancellationToken) {
        if (items.Count == 0) return [];

        var ids = new List<Guid>(items.Count);
        foreach (var item in items) {
            ids.Add(await UpsertAudioTrackCoreAsync(item, cancellationToken));
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return ids;
    }

    private async Task<Guid> UpsertAudioTrackCoreAsync(
        AudioTrackUpsertItem item, CancellationToken cancellationToken) {
        var (filePath, title, libraryRootId, audioLibraryId, sortOrder, sectionLabel, sectionOrder, isNsfw) = item;
        var owningLibraryRootId = await ResolveSourceLibraryRootAsync(
            filePath,
            libraryRootId,
            cancellationToken);
        var existing = await FindEntityBySourcePath(EntityKind.AudioTrack.ToCode(), filePath, cancellationToken);
        if (existing is not null) {
            var updatedAt = DateTimeOffset.UtcNow;
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                var shouldMarkAncestors = ShouldMarkAutoIdentifyAncestors(tracked, audioLibraryId);
                if (!item.PreserveRequestedMetadata && !tracked.IsOrganized
                    && !await _db.EntityExternalIds.AsNoTracking().AnyAsync(
                        row => row.EntityId == tracked.Id,
                        cancellationToken)) {
                    tracked.Title = title;
                }
                tracked.ParentEntityId = audioLibraryId;
                if (!item.PreserveRequestedMetadata) {
                    tracked.SortOrder = audioLibraryId is null ? null : sortOrder;
                }
                tracked.UpdatedAt = updatedAt;
                if (isNsfw) tracked.IsNsfw = true;
                if (shouldMarkAncestors) {
                    await MarkAutoIdentifyAncestorsUnorganizedAsync(audioLibraryId, updatedAt, cancellationToken);
                }
            }

            await EnsureAudioTrackDetailAsync(existing.Id, sectionLabel, sectionOrder, cancellationToken);
            await SetEntityLibraryRootAsync(existing.Id, owningLibraryRootId, cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.AudioTrack.ToCode(), Title = title, ParentEntityId = audioLibraryId, SortOrder = audioLibraryId is null ? null : sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = id, SectionLabel = sectionLabel, SectionOrder = sectionOrder });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = id,
            LibraryRootId = owningLibraryRootId
        });
        _db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = id,
            Role = EntityFileRole.Source,
            Path = filePath,
            SizeBytes = LibraryScanFileSystem.TryGetFileSize(filePath),
            CreatedAt = now,
            UpdatedAt = now
        });
        await MarkAutoIdentifyAncestorsUnorganizedAsync(audioLibraryId, now, cancellationToken);

        return id;
    }

    public async Task<Guid> UpsertAudioLibraryAsync(
        string folderPath,
        string title,
        Guid libraryRootId,
        Guid? parentEntityId,
        int sortOrder,
        bool isNsfw,
        CancellationToken cancellationToken) {
        var id = await UpsertAudioLibraryCoreAsync(
            new AudioLibraryUpsertItem(folderPath, title, libraryRootId, parentEntityId, sortOrder, isNsfw),
            cancellationToken);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<Guid>> UpsertAudioLibrariesBatchAsync(
        IReadOnlyList<AudioLibraryUpsertItem> items, CancellationToken cancellationToken) {
        if (items.Count == 0) return [];

        var ids = new List<Guid>(items.Count);
        foreach (var item in items) {
            ids.Add(await UpsertAudioLibraryCoreAsync(item, cancellationToken));
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return ids;
    }

    private async Task<Guid> UpsertAudioLibraryCoreAsync(
        AudioLibraryUpsertItem item, CancellationToken cancellationToken) {
        var (folderPath, title, libraryRootId, parentEntityId, sortOrder, isNsfw) = item;
        var existing = await FindEntityByFolderSourcePathAsync(EntityKind.AudioLibrary.ToCode(), folderPath, cancellationToken);
        if (existing is not null) {
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                var updatedAt = DateTimeOffset.UtcNow;
                var shouldMarkAncestors = ShouldMarkAutoIdentifyAncestors(tracked, parentEntityId);
                if (!tracked.IsOrganized) {
                    tracked.Title = title;
                }
                tracked.ParentEntityId = parentEntityId;
                tracked.SortOrder = sortOrder;
                tracked.UpdatedAt = updatedAt;
                if (isNsfw) tracked.IsNsfw = true;
                if (shouldMarkAncestors) {
                    await MarkAutoIdentifyAncestorsUnorganizedAsync(parentEntityId, updatedAt, cancellationToken);
                }
            }

            await SetEntityLibraryRootAsync(existing.Id, libraryRootId, cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.AudioLibrary.ToCode(), Title = title, ParentEntityId = parentEntityId, SortOrder = sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = libraryRootId });
        _db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = now
        });
        await MarkAutoIdentifyAncestorsUnorganizedAsync(parentEntityId, now, cancellationToken);

        return id;
    }

    public async Task<Guid> UpsertMusicArtistAsync(
        string folderPath,
        string title,
        Guid libraryRootId,
        int sortOrder,
        bool isNsfw,
        CancellationToken cancellationToken) {
        var id = await UpsertMusicArtistCoreAsync(
            new MusicArtistUpsertItem(folderPath, title, libraryRootId, sortOrder, isNsfw),
            cancellationToken);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<IReadOnlyList<Guid>> UpsertMusicArtistsBatchAsync(
        IReadOnlyList<MusicArtistUpsertItem> items, CancellationToken cancellationToken) {
        if (items.Count == 0) return [];

        var ids = new List<Guid>(items.Count);
        foreach (var item in items) {
            ids.Add(await UpsertMusicArtistCoreAsync(item, cancellationToken));
        }

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return ids;
    }

    private async Task<Guid> UpsertMusicArtistCoreAsync(
        MusicArtistUpsertItem item, CancellationToken cancellationToken) {
        var (folderPath, title, libraryRootId, sortOrder, isNsfw) = item;
        var existing = await FindEntityByFolderSourcePathAsync(EntityKind.MusicArtist.ToCode(), folderPath, cancellationToken);
        if (existing is not null) {
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                tracked.Title = title;
                tracked.ParentEntityId = null;
                tracked.SortOrder = sortOrder;
                tracked.UpdatedAt = DateTimeOffset.UtcNow;
                if (isNsfw) tracked.IsNsfw = true;
            }

            await SetEntityLibraryRootAsync(existing.Id, libraryRootId, cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.MusicArtist.ToCode(), Title = title, ParentEntityId = null, SortOrder = sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = libraryRootId });
        _db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = now
        });

        return id;
    }

    public async Task<Guid> UpsertBookAuthorAsync(
        string folderPath, string title, int? sortOrder, bool isNsfw, CancellationToken cancellationToken) {
        var existing = await FindEntityByFolderSourcePathAsync(EntityKind.BookAuthor.ToCode(), folderPath, cancellationToken);
        if (existing is not null) {
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                tracked.Title = title;
                tracked.ParentEntityId = null;
                tracked.SortOrder = sortOrder;
                tracked.UpdatedAt = DateTimeOffset.UtcNow;
                if (isNsfw) tracked.IsNsfw = true;
            }

            await SaveChangesWithLifecycleAsync(cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.BookAuthor.ToCode(), Title = title, ParentEntityId = null, SortOrder = sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = now
        });
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<int> RemoveEmptyBookAuthorsAsync(CancellationToken cancellationToken) {
        // An author grouping with no remaining child books is stale (its books were removed or moved).
        var emptyAuthorIds = await _db.Entities
            .Where(entity => entity.KindCode == EntityKind.BookAuthor.ToCode())
            .Where(entity => !_db.Entities.Any(child => child.ParentEntityId == entity.Id))
            .Select(entity => entity.Id)
            .ToListAsync(cancellationToken);
        if (emptyAuthorIds.Count == 0) {
            return 0;
        }

        var rows = await _db.Entities.Where(entity => emptyAuthorIds.Contains(entity.Id)).ToListAsync(cancellationToken);
        _db.Entities.RemoveRange(rows);
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return rows.Count;
    }

    public async Task<Guid> UpsertAudiobookBookAsync(
        string folderPath,
        string title,
        Guid libraryRootId,
        bool isNsfw,
        BookType bookType,
        BookFormat format,
        CancellationToken cancellationToken) {
        var existing = await FindEntityByFolderSourcePathAsync(EntityKind.Book.ToCode(), folderPath, cancellationToken);
        if (existing is not null) {
            var detail = await _db.BookDetails.FindAsync([existing.Id], cancellationToken);
            var hasReadableRendition = detail?.Format is BookFormat.Epub or BookFormat.Pdf;
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                if (!hasReadableRendition) {
                    tracked.Title = title;
                    tracked.ParentEntityId = null;
                    tracked.SortOrder = null;
                }
                tracked.UpdatedAt = DateTimeOffset.UtcNow;
                if (isNsfw) tracked.IsNsfw = true;
            }
            if (detail is not null) {
                if (!hasReadableRendition) {
                    detail.BookType = bookType;
                    detail.Format = format;
                }
            } else {
                _db.BookDetails.Add(new BookDetailRow { EntityId = existing.Id, BookType = bookType, Format = format });
            }
            if (!hasReadableRendition)
                await SetEntityLibraryRootAsync(existing.Id, libraryRootId, cancellationToken);
            await SaveChangesWithLifecycleAsync(cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Book.ToCode(), Title = title, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.BookDetails.Add(new BookDetailRow { EntityId = id, BookType = bookType, Format = format });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = libraryRootId });
        _db.EntitySources.Add(new EntitySourceRow {
            EntityId = id,
            Code = EntitySourceCode.Folder.ToCode(),
            Value = folderPath,
            UpdatedAt = now
        });
        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

    public async Task<Guid> UpsertSingleFileBookAsync(
        string sourcePath,
        string title,
        Guid libraryRootId,
        bool isNsfw,
        BookType bookType,
        BookFormat format,
        string contentType,
        Guid? parentEntityId,
        int? sortOrder,
        CancellationToken cancellationToken) {
        var existing = await FindEntityBySourcePath(EntityKind.Book.ToCode(), sourcePath, cancellationToken);
        if (existing is not null) {
            var tracked = await _db.Entities.FindAsync([existing.Id], cancellationToken);
            if (tracked is not null) {
                var updatedAt = DateTimeOffset.UtcNow;
                var shouldMarkAncestors = ShouldMarkAutoIdentifyAncestors(tracked, parentEntityId);
                tracked.Title = title;
                tracked.ParentEntityId = parentEntityId;
                tracked.SortOrder = sortOrder;
                tracked.UpdatedAt = updatedAt;
                if (isNsfw) tracked.IsNsfw = true;
                if (shouldMarkAncestors) {
                    await MarkAutoIdentifyAncestorsUnorganizedAsync(parentEntityId, updatedAt, cancellationToken);
                }
            }
            var detail = await _db.BookDetails.FindAsync([existing.Id], cancellationToken);
            if (detail is not null) {
                detail.BookType = bookType;
                detail.Format = format;
            }
            await SetEntityLibraryRootAsync(existing.Id, libraryRootId, cancellationToken);
            await SaveChangesWithLifecycleAsync(cancellationToken);
            return existing.Id;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();

        _db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Book.ToCode(), Title = title, ParentEntityId = parentEntityId, SortOrder = sortOrder, IsNsfw = isNsfw, CreatedAt = now, UpdatedAt = now });
        _db.BookDetails.Add(new BookDetailRow { EntityId = id, BookType = bookType, Format = format });
        _db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = libraryRootId });
        _db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = id,
            Role = EntityFileRole.Source,
            Path = sourcePath,
            MimeType = contentType,
            SizeBytes = LibraryScanFileSystem.TryGetFileSize(sourcePath),
            CreatedAt = now,
            UpdatedAt = now
        });
        await MarkAutoIdentifyAncestorsUnorganizedAsync(parentEntityId, now, cancellationToken);

        await SaveChangesWithLifecycleAsync(cancellationToken);
        return id;
    }

}
