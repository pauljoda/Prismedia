using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Timeline reads for photos, using the same visibility and filters as every other Entity list.</summary>
public sealed partial class EfEntityReadService : IPhotoTimelineReader {
    private const int SquareShape = 100;
    private const int NarrowestShape = 20;
    private const int WidestShape = 500;

    /// <inheritdoc />
    public async Task<PhotoTimelineResponse> GetTimelineAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var photos = (await FilterPhotosAsync(query, cancellationToken)).Query;
        // Must stay in the order ApplyDateTakenOrdering gives, because pages are read by position.
        var ordered =
            from photo in photos
            join detail in _db.ImageDetails on photo.Id equals detail.EntityId into details
            from detail in details.DefaultIfEmpty()
            join technical in _db.EntityTechnical on photo.Id equals technical.EntityId into technicals
            from technical in technicals.DefaultIfEmpty()
            orderby detail.TakenAtLocal == null, detail.TakenAtLocal descending, photo.CreatedAt descending, photo.Id
            select new { detail.TakenAtLocal, technical.Width, technical.Height };

        var days = new List<PhotoTimelineDay>();
        var shapes = new List<int>();
        DateOnly? current = null;
        var total = 0;
        await foreach (var photo in ordered.AsAsyncEnumerable().WithCancellation(cancellationToken)) {
            var day = photo.TakenAtLocal is { } taken ? DateOnly.FromDateTime(taken) : (DateOnly?)null;
            if (shapes.Count > 0 && day != current) {
                days.Add(new PhotoTimelineDay(current, shapes));
                shapes = [];
            }
            current = day;
            shapes.Add(Shape(photo.Width, photo.Height));
            total++;
        }
        if (shapes.Count > 0) {
            days.Add(new PhotoTimelineDay(current, shapes));
        }

        return new PhotoTimelineResponse(days, total);
    }

    /// <inheritdoc />
    public async Task<PhotoPageResponse> ListPhotosAsync(
        PhotoQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken) {
        var (photos, enforceLibraryVisibility) = await FilterPhotosAsync(query, cancellationToken);
        var total = await photos.CountAsync(cancellationToken);
        var rows = await ApplyDateTakenOrdering(photos, descending: true)
            .Skip(Math.Max(0, offset))
            .Take(Math.Clamp(limit, 1, MaxPageSize))
            .ToArrayAsync(cancellationToken);
        return new PhotoPageResponse(
            await ProjectThumbnailsAsync(rows, query.HideNsfw, enforceLibraryVisibility, cancellationToken),
            total);
    }

    /// <inheritdoc />
    public async Task<PhotoDayCoversResponse> GetDayCoversAsync(
        PhotoQuery query,
        IReadOnlyList<DateOnly> days,
        CancellationToken cancellationToken) {
        if (days.Count == 0) {
            return new PhotoDayCoversResponse([]);
        }

        var (photos, enforceLibraryVisibility) = await FilterPhotosAsync(query, cancellationToken);
        var userId = CurrentUserId;
        var starts = days.Distinct().Select(day => day.ToDateTime(TimeOnly.MinValue)).ToArray();
        var earliest = starts.Min();
        var end = starts.Max().AddDays(1);
        var candidates =
            from photo in photos
            join detail in _db.ImageDetails on photo.Id equals detail.EntityId
            where detail.TakenAtLocal >= earliest && detail.TakenAtLocal < end &&
                starts.Contains(detail.TakenAtLocal!.Value.Date)
            join state in _db.UserEntityStates.Where(state => state.UserId == userId)
                on photo.Id equals state.EntityId into states
            from state in states.DefaultIfEmpty()
            select new {
                Day = detail.TakenAtLocal!.Value.Date,
                photo.Id,
                Favorite = state != null && state.IsFavorite,
                Rating = state == null ? 0 : state.RatingValue ?? 0,
                detail.TakenAtLocal
            };
        var chosen = await candidates
            .GroupBy(photo => photo.Day)
            .Select(group => group
                .OrderByDescending(photo => photo.Favorite)
                .ThenByDescending(photo => photo.Rating)
                .ThenByDescending(photo => photo.TakenAtLocal)
                .ThenBy(photo => photo.Id)
                .First())
            .ToArrayAsync(cancellationToken);

        var ids = chosen.Select(photo => photo.Id).ToArray();
        var rows = await _db.Entities.AsNoTracking()
            .Where(entity => ids.Contains(entity.Id))
            .ToArrayAsync(cancellationToken);
        var thumbnails = (await ProjectThumbnailsAsync(
                rows,
                query.HideNsfw,
                enforceLibraryVisibility,
                cancellationToken))
            .ToDictionary(thumbnail => thumbnail.Id);
        return new PhotoDayCoversResponse(chosen
            .Where(photo => thumbnails.ContainsKey(photo.Id))
            .OrderByDescending(photo => photo.Day)
            .Select(photo => new PhotoDayCover(DateOnly.FromDateTime(photo.Day), thumbnails[photo.Id]))
            .ToArray());
    }

    private async Task<FilteredEntities> FilterPhotosAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var filtered = await FilterEntitiesAsync(
            new EntityListQuery {
                Kind = EntityKind.Image.ToCode(),
                Query = query.Query,
                HideNsfw = query.HideNsfw,
                Favorite = query.Favorite,
                Organized = query.Organized,
                RatingMin = query.RatingMin,
                RatingMax = query.RatingMax,
                Unrated = query.Unrated,
                Nsfw = query.Nsfw
            },
            cancellationToken);
        var photos = filtered.Query;
        if (query.LibraryRootId is { } rootId) {
            photos = photos.Where(photo => _db.EntityRollups.Any(rollup =>
                rollup.EntityId == photo.Id && rollup.EffectiveLibraryRootId == rootId));
        }
        if (query.AlbumId is { } albumId) {
            photos = await InAlbumAsync(photos, albumId, query.HideNsfw, cancellationToken);
        }
        if (query.PhotoIds is { } photoIds) {
            photos = photos.Where(photo => photoIds.Contains(photo.Id));
        }
        foreach (var tagId in query.TagIds.Distinct()) {
            photos = photos.Where(photo => PhotoTagLinks.Any(link =>
                link.EntityId == photo.Id && link.TargetEntityId == tagId));
        }
        if (query.ExcludedPhotoIds is { Count: > 0 } excluded) {
            photos = photos.Where(photo => !excluded.Contains(photo.Id));
        }
        if (query.TakenFrom is { } firstDay) {
            var start = firstDay.ToDateTime(TimeOnly.MinValue);
            photos = photos.Where(photo => _db.ImageDetails.Any(detail =>
                detail.EntityId == photo.Id && detail.TakenAtLocal >= start));
        }
        if (query.TakenTo is { } lastDay) {
            var end = lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue);
            photos = photos.Where(photo => _db.ImageDetails.Any(detail =>
                detail.EntityId == photo.Id && detail.TakenAtLocal < end));
        }
        if (query.Area is { } area) {
            photos = photos.Where(photo => _db.ImageDetails.Any(detail =>
                detail.EntityId == photo.Id &&
                detail.Latitude >= area.South && detail.Latitude <= area.North &&
                (area.West <= area.East
                    ? detail.Longitude >= area.West && detail.Longitude <= area.East
                    : detail.Longitude >= area.West || detail.Longitude <= area.East)));
        }
        if (query.IsPlaced is { } isPlaced) {
            photos = photos.Where(photo => isPlaced == _db.ImageDetails.Any(detail =>
                detail.EntityId == photo.Id && detail.Latitude != null && detail.Longitude != null));
        }
        if (query.ReviewList is { } list) {
            photos = InReviewList(photos, list);
        }
        if (query.Untagged) {
            photos = photos.Where(photo => !PhotoTagLinks.Any(link => link.EntityId == photo.Id));
        }
        return filtered with { Query = photos };
    }

    /// <summary>Width as a percentage of height, kept within what a row of photos can show.</summary>
    private static int Shape(int? width, int? height) =>
        width is > 0 && height is > 0
            ? (int)Math.Clamp(Math.Round(width.Value * 100d / height.Value), NarrowestShape, WidestShape)
            : SquareShape;
}
