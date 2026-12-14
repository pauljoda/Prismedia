using Prismedia.Application.Places;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.Places;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Photos;

/// <summary>Arranges photos on the map.</summary>
public sealed class PhotoMapService(IPhotoSpotReader photos, PlaceNameService names) {
    /// <summary>Longest time between two photos that still suggests they were taken in the same place.</summary>
    private static readonly TimeSpan SuggestionReach = TimeSpan.FromHours(3);

    /// <summary>Digits of a degree that tell towns apart, which is about a kilometer.</summary>
    private const int NamingPrecision = 2;

    /// <summary>Counts the photos on the map and finds the area around them.</summary>
    public async Task<PhotoMapOverview> GetOverviewAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var all = await photos.ListSpotsAsync(query with { TakenFrom = null, TakenTo = null }, cancellationToken);
        var matching = all.Where(photo => IsTakenWithin(photo, query.TakenFrom, query.TakenTo)).ToArray();
        var located = matching.Where(photo => photo.Location is not null).ToArray();
        return new PhotoMapOverview(
            located.Length == 0 ? null : ToArea(GeoArea.Around(located.Select(Coordinates))),
            located.Length,
            matching.Count(photo => photo is { Location: null, IsScreenshot: false }),
            all.Where(photo => photo.Location is not null && photo.TakenAt is not null)
                .CountBy(photo => DateOnly.FromDateTime(photo.TakenAt!.Value))
                .Select(day => new PhotoMapDay(day.Key, day.Value))
                .ToArray());
    }

    /// <summary>Groups photos into markers for one zoom level.</summary>
    /// <param name="query">Photos to show.</param>
    /// <param name="zoom">Zoom level of the map.</param>
    /// <param name="view">Part of the map to return markers for.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<PhotoMapPlacesResponse> GetPlacesAsync(
        PhotoQuery query,
        int zoom,
        GeoArea view,
        CancellationToken cancellationToken) {
        var located = (await photos.ListSpotsAsync(query with { IsPlaced = true }, cancellationToken))
            .Where(photo => photo.Location is not null)
            .ToArray();
        // Grouping everything keeps markers in place while the map moves; only those in view are described.
        var groups = PhotoMapGroups.At(located.Select(Coordinates), zoom)
            .Where(group => view.Contains(group.Latitude, group.Longitude))
            .Select(group => (Group: group, Members: new List<PhotoSpot>()))
            .ToArray();
        foreach (var photo in located) {
            foreach (var (group, members) in groups) {
                if (group.Area.Contains(photo.Location!.Latitude, photo.Location.Longitude)) members.Add(photo);
            }
        }

        var places = await names.OpenAsync(cancellationToken);
        var covers = groups.Select(entry => BestOf(entry.Members).Id).ToArray();
        var thumbnails = await photos.ReadThumbnailsAsync(covers, query.HideNsfw, cancellationToken);
        return new PhotoMapPlacesResponse(groups
            .Select((entry, index) => (entry.Group, entry.Members, Cover: covers[index]))
            .Where(entry => thumbnails.ContainsKey(entry.Cover))
            .Select(entry => {
                var days = entry.Members.Where(photo => photo.TakenAt is not null).Select(photo => photo.TakenAt!.Value).ToArray();
                var named = Names(places, entry.Members);
                return new PhotoMapPlace(
                    PlaceName.Covering(named),
                    entry.Group.Latitude,
                    entry.Group.Longitude,
                    ToArea(entry.Group.Area),
                    entry.Members.Count,
                    days.Length == 0 ? null : DateOnly.FromDateTime(days.Min()),
                    days.Length == 0 ? null : DateOnly.FromDateTime(days.Max()),
                    thumbnails[entry.Cover],
                    PlaceName.MainTown(named) is { Town: { } town } place
                        ? new Town(town, place.Region, place.Country, places.IsGiven(place))
                        : null);
            })
            .ToArray());
    }

    /// <summary>Finds towns by name.</summary>
    public async Task<PlaceSearchResponse> SearchPlacesAsync(string text, int limit, CancellationToken cancellationToken) =>
        new((await names.OpenAsync(cancellationToken)).Search(text, limit)
            .Select(town => ToPlace(town.Name, town.Latitude, town.Longitude))
            .ToArray());

    /// <summary>Describes the dates and places of photos picked to be changed together.</summary>
    /// <param name="photoIds">Photos to look at.</param>
    /// <param name="shift">How far their dates are about to be moved, which decides what was taken around then.</param>
    /// <param name="hideNsfw">Withholds NSFW photos because of the viewer's privacy setting.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    public async Task<PhotoSelectionSummary> DescribeSelectionAsync(
        IReadOnlyCollection<Guid> photoIds,
        TimeSpan shift,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var selected = await photos.ListSpotsAsync(
            new PhotoQuery { HideNsfw = hideNsfw, PhotoIds = photoIds.Distinct().ToArray() }, cancellationToken);
        return new PhotoSelectionSummary(
            selected.Count,
            selected.Count(photo => photo.TakenAt is not null),
            selected.Min(photo => photo.TakenAt),
            selected.Count(photo => photo.IsDateEntered),
            selected.Count(photo => photo.Location is not null),
            selected.Count(photo => photo.IsPlaceEntered),
            await SuggestPlaceAsync(selected, shift, hideNsfw, cancellationToken));
    }

    /// <summary>Guesses where a photo was taken from the photo with a place taken closest in time.</summary>
    public async Task<PhotoPlaceSuggestion> SuggestPlaceAsync(Guid photoId, bool hideNsfw, CancellationToken cancellationToken) =>
        await SuggestPlaceAsync(
            await photos.ListSpotsAsync(new PhotoQuery { HideNsfw = hideNsfw, PhotoIds = [photoId] }, cancellationToken),
            TimeSpan.Zero,
            hideNsfw,
            cancellationToken);

    /// <summary>
    /// Guesses where photos were taken. The answer has to fit all that have no place yet, so there is none for
    /// photos taken too far apart.
    /// </summary>
    private async Task<PhotoPlaceSuggestion> SuggestPlaceAsync(
        IReadOnlyList<PhotoSpot> selected,
        TimeSpan shift,
        bool hideNsfw,
        CancellationToken cancellationToken) {
        var nothing = new PhotoPlaceSuggestion(null, null);
        var isShifted = shift != TimeSpan.Zero;
        // A date that stands in from the file says nothing about the picture until someone corrects it.
        var times = selected
            .Where(photo => photo is { Location: null, TakenAt: not null } && (photo.HasRealDate || isShifted))
            .Select(photo => photo.TakenAt!.Value + shift)
            .ToArray();
        if (times.Length == 0) return nothing;

        var earliest = times.Max() - SuggestionReach;
        var latest = times.Min() + SuggestionReach;
        if (earliest > latest) return nothing;

        // The dates of selected photos with a place are about to move as well, so they cannot be compared with.
        var moving = isShifted ? selected.Select(photo => photo.Id).ToHashSet() : [];
        var closest = (await photos.ListSpotsAsync(
                new PhotoQuery {
                    HideNsfw = hideNsfw,
                    IsPlaced = true,
                    TakenFrom = DateOnly.FromDateTime(earliest),
                    TakenTo = DateOnly.FromDateTime(latest)
                },
                cancellationToken))
            .Where(photo => photo is { HasRealDate: true, Location: not null } &&
                photo.TakenAt >= earliest && photo.TakenAt <= latest && !moving.Contains(photo.Id))
            .Select(photo => (
                Location: photo.Location!,
                Apart: times.Min(time => (photo.TakenAt!.Value - time).Duration())))
            .OrderBy(candidate => candidate.Apart)
            .FirstOrDefault();
        if (closest.Location is not { } location) return nothing;

        var places = await names.OpenAsync(cancellationToken);
        return new PhotoPlaceSuggestion(
            ToPlace(places.Find(location.Latitude, location.Longitude), location.Latitude, location.Longitude),
            (int)Math.Round(closest.Apart.TotalMinutes));
    }

    /// <summary>Counts photos by the name of their place.</summary>
    internal static IReadOnlyList<(PlaceName Place, int Photos)> Names(IPlaceDirectory places, IEnumerable<PhotoSpot> located) => located
        .Where(photo => photo.Location is not null)
        .CountBy(photo => (
            Latitude: Math.Round(photo.Location!.Latitude, NamingPrecision),
            Longitude: Math.Round(photo.Location.Longitude, NamingPrecision)))
        .Select(spot => (Place: places.Find(spot.Key.Latitude, spot.Key.Longitude), Photos: spot.Value))
        .Where(spot => spot.Place is not null)
        .Select(spot => (spot.Place!, spot.Photos))
        .ToArray();

    /// <summary>The photo that represents others: a favorite first, then the highest rated, then the latest.</summary>
    internal static PhotoSpot BestOf(IEnumerable<PhotoSpot> candidates) => candidates
        .OrderByDescending(photo => photo.IsFavorite)
        .ThenByDescending(photo => photo.Rating)
        .ThenByDescending(photo => photo.TakenAt)
        .ThenBy(photo => photo.Id)
        .First();

    internal static PhotoMapArea ToArea(GeoArea area) => new(area.West, area.South, area.East, area.North);

    internal static (double Latitude, double Longitude) Coordinates(PhotoSpot photo) =>
        (photo.Location!.Latitude, photo.Location.Longitude);

    private static bool IsTakenWithin(PhotoSpot photo, DateOnly? from, DateOnly? to) =>
        from is null && to is null ||
        photo.TakenAt is { } taken && DateOnly.FromDateTime(taken) is var day && (from is null || day >= from) && (to is null || day <= to);

    private static Place ToPlace(PlaceName? name, double latitude, double longitude) => new(
        name?.Town,
        name is null ? string.Empty : new PlaceName(null, name.Region, name.Country).ToString(),
        latitude,
        longitude);
}
