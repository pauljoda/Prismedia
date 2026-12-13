using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Media.Persistence;

public sealed partial class LibraryScanPersistenceService {
    /// <inheritdoc />
    public async Task SavePhotoReadingAsync(Guid imageId, PhotoFileReading reading, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var detail = await _db.ImageDetails.FindAsync([imageId], cancellationToken);
        if (detail is null) {
            detail = new ImageDetailRow { EntityId = imageId };
            _db.ImageDetails.Add(detail);
        }

        var photo = reading.Photo;
        if (detail.DateSource != PhotoDateSource.Manual) {
            detail.TakenAtLocal = photo.Taken?.Local;
            detail.UtcOffsetMinutes = photo.Taken?.UtcOffsetMinutes;
            detail.DateSource = photo.Taken?.Source;
        }
        detail.CameraMake = photo.CameraMake;
        detail.CameraModel = photo.CameraModel;
        detail.LensModel = photo.LensModel;
        detail.Aperture = photo.Aperture;
        detail.ExposureSeconds = photo.ExposureSeconds;
        detail.Iso = photo.Iso;
        detail.FocalLengthMm = photo.FocalLengthMm;
        detail.FocalLength35Mm = photo.FocalLength35Mm;
        if (!detail.IsPlaceManual) {
            detail.Latitude = photo.Location?.Latitude;
            detail.Longitude = photo.Location?.Longitude;
            detail.AltitudeMeters = photo.Location?.AltitudeMeters;
        }
        detail.IsScreenshot = photo.IsScreenshot;
        detail.ReaderVersion = PhotoFileReading.ReaderVersion;
        detail.ReadAt = now;

        var technical = await _db.EntityTechnical.FindAsync([imageId], cancellationToken);
        if (technical is null) {
            technical = new EntityTechnicalRow { EntityId = imageId };
            _db.EntityTechnical.Add(technical);
        }

        technical.Width = reading.Width;
        technical.Height = reading.Height;
        technical.DurationSeconds = reading.DurationSeconds;
        technical.Format = reading.Format;
        technical.UpdatedAt = now;

        await SaveChangesWithLifecycleAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> CountUnreadPhotosAsync(CancellationToken cancellationToken) =>
        UnreadPhotos().CountAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<UnreadPhoto>> ListUnreadPhotosAsync(Guid? afterId, int limit, CancellationToken cancellationToken) {
        var unread = UnreadPhotos();
        if (afterId is { } last) unread = unread.Where(file => file.EntityId > last);
        return await unread
            .OrderBy(file => file.EntityId)
            .Take(limit)
            .Select(file => new UnreadPhoto(file.EntityId, file.Path))
            .ToArrayAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<UnreadPhoto>> ListUnreadPhotosAsync(
        IReadOnlyCollection<Guid> imageIds,
        CancellationToken cancellationToken) =>
        await UnreadPhotos()
            .Where(file => imageIds.Contains(file.EntityId))
            .Select(file => new UnreadPhoto(file.EntityId, file.Path))
            .ToArrayAsync(cancellationToken);

    /// <inheritdoc />
    public async Task MarkPhotosUnreadAsync(IReadOnlyCollection<string> sourcePaths, CancellationToken cancellationToken) {
        var imageIds = await GetSourceEntityIdsForPathsAsync(sourcePaths, cancellationToken);
        if (imageIds.Length == 0) return;

        var details = await _db.ImageDetails
            .Where(detail => imageIds.Contains(detail.EntityId))
            .ToListAsync(cancellationToken);
        foreach (var detail in details) detail.ReaderVersion = 0;
        await SaveChangesWithLifecycleAsync(cancellationToken);
    }

    /// <summary>Source files of images with no reading by the current reader.</summary>
    private IQueryable<EntityFileRow> UnreadPhotos() {
        var imageKind = EntityKind.Image.ToCode();
        return _db.EntityFiles.AsNoTracking().Where(file =>
            file.Role == EntityFileRole.Source &&
            _db.Entities.Any(entity => entity.Id == file.EntityId && entity.KindCode == imageKind) &&
            !_db.ImageDetails.Any(detail =>
                detail.EntityId == file.EntityId && detail.ReaderVersion >= PhotoFileReading.ReaderVersion));
    }
}
