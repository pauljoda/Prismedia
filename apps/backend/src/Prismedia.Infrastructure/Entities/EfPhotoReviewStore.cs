using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Stores review decisions. A kept photo is an organized one, so every other list can filter by it too.</summary>
public sealed class EfPhotoReviewStore(PrismediaDbContext db) : IPhotoReviewStore {
    private IQueryable<EntityRow> Photos(IReadOnlyCollection<Guid> photoIds) {
        var imageKind = EntityKind.Image.ToCode();
        return db.Entities.Where(entity => entity.KindCode == imageKind && photoIds.Contains(entity.Id));
    }

    /// <inheritdoc />
    public async Task<int> SetKeptAsync(IReadOnlyCollection<Guid> photoIds, bool kept, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var reviews = await ReviewsAsync(photoIds, cancellationToken);
        foreach (var review in reviews) review.KeptAt = kept ? now : null;
        if (kept) {
            var photos = await Photos(photoIds).Where(photo => !photo.IsOrganized).ToArrayAsync(cancellationToken);
            foreach (var photo in photos) {
                photo.IsOrganized = true;
                photo.UpdatedAt = now;
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        return reviews.Count;
    }

    /// <inheritdoc />
    public async Task<int> SetComparedAsync(IReadOnlyCollection<Guid> photoIds, bool compared, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var reviews = await ReviewsAsync(photoIds, cancellationToken);
        foreach (var review in reviews) review.ComparedAt = compared ? now : null;
        await db.SaveChangesAsync(cancellationToken);
        return reviews.Count;
    }

    /// <inheritdoc />
    public Task<int> OrganizeAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        return Photos(photoIds)
            .Where(photo => !photo.IsOrganized)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(photo => photo.IsOrganized, true)
                    .SetProperty(photo => photo.UpdatedAt, now),
                cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> SetTakenAtAsync(IReadOnlyCollection<Guid> photoIds, DateTime? takenAt, CancellationToken cancellationToken) =>
        ChangeDetailsAsync(
            Photos(photoIds).Where(photo => takenAt != null || db.ImageDetails.Any(detail =>
                detail.EntityId == photo.Id && detail.DateSource == PhotoDateSource.Manual)),
            detail => {
                detail.TakenAtLocal = takenAt is { } time ? DateTime.SpecifyKind(time, DateTimeKind.Unspecified) : null;
                detail.UtcOffsetMinutes = null;
                detail.DateSource = takenAt is null ? null : PhotoDateSource.Manual;
                if (takenAt is null) detail.ReaderVersion = 0;
            },
            cancellationToken);

    /// <inheritdoc />
    public async Task<int?> ShiftTakenAtAsync(
        IReadOnlyCollection<Guid> photoIds,
        DateTime firstTakenAt,
        TimeSpan shift,
        CancellationToken cancellationToken) {
        var dated = db.ImageDetails.Where(detail =>
            detail.TakenAtLocal != null && Photos(photoIds).Any(photo => photo.Id == detail.EntityId));
        if (await dated.MinAsync(detail => detail.TakenAtLocal, cancellationToken) != firstTakenAt) return null;

        // Nothing tells whether the clock or its time zone was wrong, so the offset is unknown from here on.
        return await dated.ExecuteUpdateAsync(
            update => update
                .SetProperty(detail => detail.TakenAtLocal, detail => detail.TakenAtLocal!.Value + shift)
                .SetProperty(detail => detail.UtcOffsetMinutes, (int?)null)
                .SetProperty(detail => detail.DateSource, PhotoDateSource.Manual),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> SetLocationAsync(
        IReadOnlyCollection<Guid> photoIds,
        PhotoLocation? location,
        bool onlyMissing,
        CancellationToken cancellationToken) =>
        ChangeDetailsAsync(
            location is null
                ? Photos(photoIds).Where(photo => db.ImageDetails.Any(detail => detail.EntityId == photo.Id && detail.IsPlaceManual))
                : Photos(photoIds).Where(photo => !onlyMissing || !db.ImageDetails.Any(detail =>
                    detail.EntityId == photo.Id && detail.Latitude != null && detail.Longitude != null)),
            detail => {
                detail.Latitude = location?.Latitude;
                detail.Longitude = location?.Longitude;
                detail.AltitudeMeters = location?.AltitudeMeters;
                detail.IsPlaceManual = location is not null;
                if (location is null) detail.ReaderVersion = 0;
            },
            cancellationToken);

    private async Task<int> ChangeDetailsAsync(
        IQueryable<EntityRow> photos,
        Action<ImageDetailRow> change,
        CancellationToken cancellationToken) {
        var ids = await photos.Select(photo => photo.Id).ToArrayAsync(cancellationToken);
        var details = await db.ImageDetails
            .Where(detail => ids.Contains(detail.EntityId))
            .ToDictionaryAsync(detail => detail.EntityId, cancellationToken);
        foreach (var id in ids) {
            if (!details.TryGetValue(id, out var detail)) {
                detail = new ImageDetailRow { EntityId = id };
                db.ImageDetails.Add(detail);
            }
            change(detail);
        }
        await db.SaveChangesAsync(cancellationToken);
        return ids.Length;
    }

    private async Task<IReadOnlyList<PhotoReviewRow>> ReviewsAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken) {
        var ids = await Photos(photoIds).Select(photo => photo.Id).ToArrayAsync(cancellationToken);
        var reviews = await db.PhotoReviews.Where(review => ids.Contains(review.EntityId)).ToListAsync(cancellationToken);
        var missing = ids.Except(reviews.Select(review => review.EntityId)).Select(id => new PhotoReviewRow { EntityId = id }).ToArray();
        db.PhotoReviews.AddRange(missing);
        return [.. reviews, .. missing];
    }
}
