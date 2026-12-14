using Prismedia.Application.Collections;
using Prismedia.Application.Places;
using Prismedia.Contracts.Collections;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Photos;

/// <summary>Finds trips in photos and turns them into albums.</summary>
public sealed class PhotoTripService(
    IPhotoSpotReader photos,
    PlaceNameService names,
    IPhotoTripStore store,
    ICollectionCommandService collections) {
    private const int CoverCount = 4;

    /// <summary>Share of a trip's photos that makes an album the trip's own.</summary>
    private const double AlbumShare = 0.5;

    /// <summary>Lists every trip, newest first.</summary>
    /// <param name="hideNsfw">Withholds NSFW photos because of the viewer's privacy setting.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<PhotoTripsResponse> ListAsync(bool hideNsfw, CancellationToken cancellationToken) {
        var trips = await FindAsync(hideNsfw, cancellationToken);
        var places = await names.OpenAsync(cancellationToken);
        var dismissed = await store.ListDismissedAsync(cancellationToken);
        var given = await store.ListNamesAsync(cancellationToken);
        var albums = await photos.ReadAlbumsOfAsync(
            trips.SelectMany(trip => trip.Photos).Select(photo => photo.Id).ToArray(), hideNsfw, cancellationToken);
        var covers = trips.Select(trip => CoversOf(trip.Photos)).ToArray();
        var thumbnails = await photos.ReadThumbnailsAsync(
            covers.SelectMany(photos => photos).Select(photo => photo.Id).ToArray(), hideNsfw, cancellationToken);

        return new PhotoTripsResponse(trips.Select((entry, index) => {
            var (trip, members) = entry;
            var largestAlbum = members
                .SelectMany(photo => albums[photo.Id])
                .CountBy(album => album)
                .OrderByDescending(album => album.Value)
                .FirstOrDefault();
            var name = NameOf(trip, given);
            return new PhotoTripSummary(
                trip.FirstDay,
                trip.LastDay,
                name ?? PlaceName.Journey(PhotoMapService.Names(places, members)) ?? Dates(trip),
                members.Count,
                PhotoMapService.ToArea(GeoArea.Around(trip.Stops.Select(stop => (stop.Latitude, stop.Longitude)))),
                trip.Stops
                    .Select(stop => new PhotoTripPlace(
                        places.Find(stop.Latitude, stop.Longitude) is { } name ? name.Town ?? name.Region ?? name.Country : null,
                        stop.Latitude,
                        stop.Longitude,
                        stop.PhotoCount))
                    .ToArray(),
                covers[index].Where(photo => thumbnails.ContainsKey(photo.Id)).Select(photo => thumbnails[photo.Id]).ToArray(),
                largestAlbum.Value >= members.Count * AlbumShare ? largestAlbum.Key : null,
                dismissed.Any(days => days.FirstDay <= trip.LastDay && days.LastDay >= trip.FirstDay),
                name is not null);
        }).ToArray());
    }

    /// <summary>Makes an album with the photos of a trip.</summary>
    /// <returns>The album, or null when there is no trip on those days.</returns>
    public async Task<Guid?> MakeAlbumAsync(PhotoTripAlbumRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        var trip = (await FindAsync(hideNsfw, cancellationToken))
            .FirstOrDefault(entry => entry.Trip.FirstDay <= request.LastDay && entry.Trip.LastDay >= request.FirstDay);
        if (trip.Trip is null) return null;

        var created = await collections.CreateAsync(
            new CollectionWriteRequest(request.Title, null, CollectionMode.Manual, null, null, null, null), cancellationToken);
        if (created.Status != CollectionCommandStatus.Succeeded || created.Collection is not { } album) {
            throw new InvalidOperationException(created.Message ?? "The album could not be made.");
        }
        var added = await collections.AddItemsAsync(
            album.Id,
            new CollectionAddItemsRequest(trip.Photos
                .Select(photo => new CollectionItemReference(EntityKind.Image, photo.Id))
                .ToArray()),
            cancellationToken);
        if (added.Status == CollectionCommandStatus.Succeeded) return album.Id;

        // A photo went away in between. An empty album would look like the trip was lost.
        await collections.DeleteAsync(album.Id, cancellationToken);
        throw new InvalidOperationException(added.Message ?? "The photos could not be added to the album.");
    }

    private async Task<IReadOnlyList<(PhotoTrip Trip, IReadOnlyList<PhotoSpot> Photos)>> FindAsync(
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var dated = (await photos.ListSpotsAsync(new PhotoQuery { HideNsfw = hideNsfw }, cancellationToken))
            .Where(photo => photo is { TakenAt: not null, HasRealDate: true, IsScreenshot: false })
            .ToArray();
        return PhotoTrips.Find(dated
                .Where(photo => photo.Location is not null)
                .Select(photo => new PhotoMoment(photo.TakenAt!.Value, photo.Location!.Latitude, photo.Location.Longitude)))
            // Photos without a place were most likely taken on the trip too, by a camera that does not record one.
            .Select(trip => (trip, (IReadOnlyList<PhotoSpot>)dated
                .Where(photo => DateOnly.FromDateTime(photo.TakenAt!.Value) is var day && day >= trip.FirstDay && day <= trip.LastDay)
                .Where(photo => photo.Location is not { } location || trip.IsAway(location.Latitude, location.Longitude))
                .ToArray()))
            .ToArray();
    }

    /// <summary>The name given to a trip. Trips grow with new photos, so the one that shares the most days counts.</summary>
    private static string? NameOf(PhotoTrip trip, IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay, string Name)> given) => given
        .Where(entry => entry.FirstDay <= trip.LastDay && entry.LastDay >= trip.FirstDay)
        .OrderByDescending(entry => Math.Min(entry.LastDay.DayNumber, trip.LastDay.DayNumber) -
            Math.Max(entry.FirstDay.DayNumber, trip.FirstDay.DayNumber))
        .Select(entry => entry.Name)
        .FirstOrDefault();

    /// <summary>Picks the best photo from each part of a trip, in the order they were taken.</summary>
    private static PhotoSpot[] CoversOf(IReadOnlyList<PhotoSpot> members) => members
        .Chunk(Math.Max(1, (members.Count + CoverCount - 1) / CoverCount))
        .Select(PhotoMapService.BestOf)
        .ToArray();

    private static string Dates(PhotoTrip trip) => $"{trip.FirstDay:d MMMM} – {trip.LastDay:d MMMM yyyy}";
}
