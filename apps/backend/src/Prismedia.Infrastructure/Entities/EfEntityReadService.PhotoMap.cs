using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Map reads for photos, over the same photos the timeline shows.</summary>
public sealed partial class EfEntityReadService : IPhotoSpotReader {
    /// <inheritdoc />
    public async Task<IReadOnlyList<PhotoSpot>> ListSpotsAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var photos = (await FilterPhotosAsync(query, cancellationToken)).Query;
        var userId = CurrentUserId;
        var rows = await (
                from photo in photos
                join detail in _db.ImageDetails on photo.Id equals detail.EntityId into details
                from detail in details.DefaultIfEmpty()
                join state in _db.UserEntityStates.Where(state => state.UserId == userId)
                    on photo.Id equals state.EntityId into states
                from state in states.DefaultIfEmpty()
                orderby detail.TakenAtLocal == null, detail.TakenAtLocal, photo.Id
                select new {
                    photo.Id,
                    detail.TakenAtLocal,
                    detail.DateSource,
                    detail.Latitude,
                    detail.Longitude,
                    IsPlaceManual = detail != null && detail.IsPlaceManual,
                    IsScreenshot = detail != null && detail.IsScreenshot,
                    IsFavorite = state != null && state.IsFavorite,
                    Rating = state == null ? 0 : state.RatingValue ?? 0
                })
            .ToArrayAsync(cancellationToken);
        return rows
            .Select(row => new PhotoSpot(
                row.Id,
                row.TakenAtLocal,
                row.DateSource is not null and not PhotoDateSource.FileModified,
                row.Latitude is { } latitude && row.Longitude is { } longitude
                    ? PhotoLocation.Recorded(latitude, longitude, null)
                    : null,
                row.IsScreenshot,
                row.IsFavorite,
                row.Rating,
                row.DateSource is PhotoDateSource.Manual,
                row.IsPlaceManual))
            .ToArray();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, EntityThumbnail>> ReadThumbnailsAsync(
        IReadOnlyCollection<Guid> photoIds,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var (photos, enforceLibraryVisibility) = await FilterPhotosAsync(
            new PhotoQuery { HideNsfw = hideNsfw, PhotoIds = photoIds.Distinct().ToArray() },
            cancellationToken);
        return (await ProjectThumbnailsAsync(
                await photos.ToArrayAsync(cancellationToken),
                hideNsfw,
                enforceLibraryVisibility,
                cancellationToken))
            .ToDictionary(thumbnail => thumbnail.Id);
    }

    /// <inheritdoc />
    public async Task<ILookup<Guid, Guid>> ReadAlbumsOfAsync(
        IReadOnlyCollection<Guid> photoIds,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var albums = VisibleAlbumCollections(hideNsfw).Where(album => album.Mode == CollectionMode.Manual);
        var items = await _db.CollectionItemDetails.AsNoTracking()
            .Where(item => photoIds.Contains(item.ItemEntityId) &&
                albums.Any(album => album.EntityId == item.CollectionEntityId))
            .Select(item => new { item.ItemEntityId, item.CollectionEntityId })
            .ToArrayAsync(cancellationToken);
        return items.ToLookup(item => item.ItemEntityId, item => item.CollectionEntityId);
    }

    /// <summary>Adds the name of the place to photos that have coordinates.</summary>
    private async Task<IReadOnlyList<EntityCapability>> NamePlacesAsync(
        IReadOnlyList<EntityCapability> capabilities,
        CancellationToken cancellationToken) {
        if (_placeNames is null || !capabilities.Any(capability => capability is PhotoMetadataCapability { Latitude: not null })) {
            return capabilities;
        }
        var places = await _placeNames.OpenAsync(cancellationToken);
        return capabilities
            .Select(capability => capability is PhotoMetadataCapability { Latitude: { } latitude, Longitude: { } longitude } photo
                ? photo with { PlaceName = places.Find(latitude, longitude)?.ToString() }
                : capability)
            .ToArray();
    }
}
