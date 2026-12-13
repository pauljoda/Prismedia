using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Album reads for photos, over the same photos the timeline shows.</summary>
public sealed partial class EfEntityReadService : IPhotoAlbumReader {
    private const int AlbumCoverCount = 3;

    /// <inheritdoc />
    public async Task<PhotoAlbumsResponse> ListAlbumsAsync(bool hideNsfw, CancellationToken cancellationToken) =>
        new(await ReadAlbumsAsync(null, hideNsfw, cancellationToken));

    /// <inheritdoc />
    public async Task<PhotoAlbum?> GetAlbumAsync(Guid albumId, bool hideNsfw, CancellationToken cancellationToken) =>
        (await ReadAlbumsAsync(albumId, hideNsfw, cancellationToken)).FirstOrDefault();

    private async Task<PhotoAlbum[]> ReadAlbumsAsync(Guid? albumId, bool hideNsfw, CancellationToken cancellationToken) {
        var (photos, enforceLibraryVisibility) = await FilterPhotosAsync(
            new PhotoQuery { HideNsfw = hideNsfw },
            cancellationToken);
        var collections = VisibleAlbumCollections(hideNsfw).Where(album => albumId == null || album.EntityId == albumId);
        // One album can be opened before it has photos; the list leaves out collections of other media.
        var listed = await (
                from collection in collections
                join entity in _db.Entities.AsNoTracking() on collection.EntityId equals entity.Id
                where albumId != null ||
                    !_db.CollectionItemDetails.Any(item => item.CollectionEntityId == collection.EntityId) ||
                    _db.CollectionItemDetails.Any(item => item.CollectionEntityId == collection.EntityId &&
                        photos.Any(photo => photo.Id == item.ItemEntityId))
                select new AlbumRow(
                    entity.Id,
                    entity.Title,
                    collection.Mode == CollectionMode.Manual ? PhotoAlbumKind.Album : PhotoAlbumKind.Smart,
                    collection.OwnerUserId == CurrentUserId,
                    collection.RuleTreeJson,
                    null,
                    null))
            .ToListAsync(cancellationToken);
        var collectionIds = listed.Select(album => album.Id).ToArray();
        var members = (await ReadAlbumMembersAsync(
                from item in _db.CollectionItemDetails.AsNoTracking()
                where collectionIds.Contains(item.CollectionEntityId)
                join photo in photos on item.ItemEntityId equals photo.Id
                select new AlbumMember { AlbumId = item.CollectionEntityId, PhotoId = photo.Id },
                cancellationToken))
            .ToDictionary(album => album.AlbumId);

        foreach (var folder in await ReadBackupFoldersAsync(albumId, cancellationToken)) {
            var found = await ReadAlbumMembersAsync(
                InFolder(photos, folder.AbsolutePath)
                    .Select(photo => new AlbumMember { AlbumId = folder.Id, PhotoId = photo.Id }),
                cancellationToken);
            // A folder that was moved or whose library is hidden has nothing to show.
            if (found.Length == 0) continue;
            members[folder.Id] = found[0];
            listed.Add(new AlbumRow(
                folder.Id,
                Path.GetFileName(folder.Path),
                PhotoAlbumKind.Device,
                CanEdit: false,
                RuleTreeJson: null,
                $"{folder.Library}/{folder.Path}",
                folder.LastBackupAt));
        }

        var coverIds = members.Values.SelectMany(album => album.Covers).Distinct().ToArray();
        var covers = (await ProjectThumbnailsAsync(
                await _db.Entities.AsNoTracking()
                    .Where(entity => coverIds.Contains(entity.Id))
                    .ToArrayAsync(cancellationToken),
                hideNsfw,
                enforceLibraryVisibility,
                cancellationToken))
            .ToDictionary(thumbnail => thumbnail.Id);

        return listed
            .OrderBy(album => album.Title, StringComparer.OrdinalIgnoreCase)
            .Select(album => {
                var found = members.GetValueOrDefault(album.Id);
                return new PhotoAlbum(
                    album.Id,
                    album.Title,
                    album.Kind,
                    album.CanEdit,
                    album.RuleTreeJson,
                    album.Location,
                    album.LastBackupAt,
                    found?.Count ?? 0,
                    (found?.Covers ?? []).Where(covers.ContainsKey).Select(id => covers[id]).ToArray());
            })
            .ToArray();
    }

    /// <summary>Counts each album's photos and picks the ones that represent it.</summary>
    private Task<AlbumContent[]> ReadAlbumMembersAsync(IQueryable<AlbumMember> members, CancellationToken cancellationToken) {
        var userId = CurrentUserId;
        return (
                from member in members
                join detail in _db.ImageDetails on member.PhotoId equals detail.EntityId into details
                from detail in details.DefaultIfEmpty()
                join state in _db.UserEntityStates.Where(state => state.UserId == userId)
                    on member.PhotoId equals state.EntityId into states
                from state in states.DefaultIfEmpty()
                select new {
                    member.AlbumId,
                    member.PhotoId,
                    Favorite = state != null && state.IsFavorite,
                    Rating = state == null ? 0 : state.RatingValue ?? 0,
                    TakenAt = detail.TakenAtLocal ?? DateTime.MinValue
                })
            .GroupBy(member => member.AlbumId)
            .Select(album => new AlbumContent(
                album.Key,
                album.Count(),
                album
                    .OrderByDescending(photo => photo.Favorite)
                    .ThenByDescending(photo => photo.Rating)
                    .ThenByDescending(photo => photo.TakenAt)
                    .ThenBy(photo => photo.PhotoId)
                    .Take(AlbumCoverCount)
                    .Select(photo => photo.PhotoId)
                    .ToList()))
            .ToArrayAsync(cancellationToken);
    }

    private async Task<IQueryable<EntityRow>> InAlbumAsync(
        IQueryable<EntityRow> photos,
        Guid albumId,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var folder = (await ReadBackupFoldersAsync(albumId, cancellationToken)).FirstOrDefault();
        if (folder is not null) return InFolder(photos, folder.AbsolutePath);

        var albums = VisibleAlbumCollections(hideNsfw).Where(album => album.EntityId == albumId);
        return photos.Where(photo => _db.CollectionItemDetails.Any(item =>
            item.ItemEntityId == photo.Id && albums.Any(album => album.EntityId == item.CollectionEntityId)));
    }

    private IQueryable<CollectionDetailRow> VisibleAlbumCollections(bool hideNsfw) {
        var visible = ApplyNsfwVisibility(ApplyCollectionVisibility(_db.Entities.AsNoTracking()), hideNsfw);
        return _db.CollectionDetails.AsNoTracking()
            .Where(collection => visible.Any(entity => entity.Id == collection.EntityId));
    }

    private IQueryable<EntityRow> InFolder(IQueryable<EntityRow> photos, string folder) {
        var prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return photos.Where(photo => _db.EntityFiles.Any(file =>
            file.EntityId == photo.Id && file.Role == EntityFileRole.Source && file.Path.StartsWith(prefix)));
    }

    private Task<BackupFolder[]> ReadBackupFoldersAsync(Guid? id, CancellationToken cancellationToken) => (
            from folder in _db.PhotoBackupFolders.AsNoTracking()
            where id == null || folder.Id == id
            join root in _db.LibraryRoots.AsNoTracking() on folder.LibraryRootId equals root.Id
            select new BackupFolder(folder.Id, root.Path, root.Label, folder.Path, folder.LastBackupAt))
        .ToArrayAsync(cancellationToken);

    private sealed record AlbumRow(
        Guid Id,
        string Title,
        PhotoAlbumKind Kind,
        bool CanEdit,
        string? RuleTreeJson,
        string? Location,
        DateTimeOffset? LastBackupAt);

    private sealed record AlbumMember {
        public Guid AlbumId { get; init; }
        public Guid PhotoId { get; init; }
    }

    private sealed record AlbumContent(Guid AlbumId, int Count, List<Guid> Covers);

    private sealed record BackupFolder(
        Guid Id,
        string LibraryPath,
        string Library,
        string Path,
        DateTimeOffset? LastBackupAt) {
        public string AbsolutePath => System.IO.Path.Combine(LibraryPath, Path);
    }
}
