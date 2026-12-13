namespace Prismedia.Domain.Media;

/// <summary>When and where one photo was taken.</summary>
/// <param name="TakenAt">Local time where the photo was taken.</param>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
public readonly record struct PhotoMoment(DateTime TakenAt, double Latitude, double Longitude);

/// <summary>A stay away from home.</summary>
/// <param name="FirstDay">First day with a photo away from home.</param>
/// <param name="LastDay">Last day with a photo away from home.</param>
/// <param name="Stops">Places in the order they were visited.</param>
/// <param name="Homes">Places that count as home at that time.</param>
public sealed record PhotoTrip(
    DateOnly FirstDay,
    DateOnly LastDay,
    IReadOnlyList<PhotoTripStop> Stops,
    IReadOnlyList<PhotoHome> Homes) {
    /// <summary>Whether a location is far enough from home to belong to the trip.</summary>
    public bool IsAway(double latitude, double longitude) => Homes.All(home => !home.IsNear(latitude, longitude));
}

/// <summary>One place visited on a trip.</summary>
/// <param name="Latitude">Middle of the photos taken there.</param>
/// <param name="Longitude">Middle of the photos taken there.</param>
/// <param name="PhotoCount">Number of photos taken there.</param>
public sealed record PhotoTripStop(double Latitude, double Longitude, int PhotoCount);

/// <summary>A place someone regularly takes photos at.</summary>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
public sealed record PhotoHome(double Latitude, double Longitude) {
    /// <summary>How far from home a trip begins.</summary>
    private const double TripDistanceKilometers = 60;

    /// <summary>Whether a location is too close to be a trip.</summary>
    public bool IsNear(double latitude, double longitude) =>
        GeoDistance.Kilometers(Latitude, Longitude, latitude, longitude) < TripDistanceKilometers;
}

/// <summary>
/// Finds trips by what a library shows about everyday life: places with photos in many different weeks are
/// home, and several days of photos far from them are a trip.
/// </summary>
public static class PhotoTrips {
    #region Static Variables

    /// <summary>Fewest photos that make a trip.</summary>
    private const int MinimumPhotos = 8;

    /// <summary>Longest stretch without photos inside one trip, in days.</summary>
    private const int LongestPause = 3;

    /// <summary>Months before and after a trip that tell where home was.</summary>
    private const int HomeMonths = 6;

    /// <summary>Fewest weeks with photos at the place someone lives.</summary>
    private const int MinimumHomeWeeks = 3;

    /// <summary>Share of weeks that makes any other place an everyday one too, such as work or a second home.</summary>
    private const double EverydayShare = 0.25;

    /// <summary>Side of the squares in which weeks are counted, in degrees.</summary>
    private const double HomeSquareDegrees = 0.25;

    /// <summary>Distance within which photos belong to the same stop.</summary>
    private const double StopKilometers = 20;

    #endregion

    #region Actions - Trips

    /// <summary>Finds every trip.</summary>
    /// <param name="photos">Photos with a place and a date that a camera recorded or a person entered.</param>
    /// <returns>Trips, newest first.</returns>
    public static IReadOnlyList<PhotoTrip> Find(IEnumerable<PhotoMoment> photos) {
        var ordered = photos.OrderBy(photo => photo.TakenAt).ToArray();
        var trips = new List<PhotoTrip>();
        var current = new List<PhotoMoment>();
        IReadOnlyList<PhotoHome> currentHomes = [];
        foreach (var month in ordered.GroupBy(photo => (photo.TakenAt.Year, photo.TakenAt.Month))) {
            var homes = HomesAround(ordered, new DateTime(month.Key.Year, month.Key.Month, 1));
            foreach (var day in month.GroupBy(photo => DateOnly.FromDateTime(photo.TakenAt))) {
                var away = homes.Count == 0
                    ? []
                    : day.Where(photo => homes.All(home => !home.IsNear(photo.Latitude, photo.Longitude))).ToArray();
                var paused = current.Count > 0 &&
                    day.Key.DayNumber - DateOnly.FromDateTime(current[^1].TakenAt).DayNumber > LongestPause + 1;
                if (away.Length == 0 || paused) {
                    Finish();
                }
                if (away.Length == 0) continue;
                if (current.Count == 0) currentHomes = homes;
                current.AddRange(away);
            }
        }
        Finish();
        trips.Reverse();
        return trips;

        void Finish() {
            if (current.Count >= MinimumPhotos && current[^1].TakenAt.Date > current[0].TakenAt.Date) {
                trips.Add(new PhotoTrip(
                    DateOnly.FromDateTime(current[0].TakenAt),
                    DateOnly.FromDateTime(current[^1].TakenAt),
                    StopsOf(current),
                    currentHomes));
            }
            current.Clear();
        }
    }

    private static IReadOnlyList<PhotoTripStop> StopsOf(IReadOnlyList<PhotoMoment> photos) {
        var stops = new List<PhotoTripStop>();
        foreach (var photo in photos) {
            if (stops.Count > 0 && stops[^1] is var stop &&
                GeoDistance.Kilometers(stop.Latitude, stop.Longitude, photo.Latitude, photo.Longitude) <= StopKilometers) {
                var count = stop.PhotoCount + 1;
                stops[^1] = new PhotoTripStop(
                    stop.Latitude + (photo.Latitude - stop.Latitude) / count,
                    stop.Longitude + (photo.Longitude - stop.Longitude) / count,
                    count);
            } else {
                stops.Add(new PhotoTripStop(photo.Latitude, photo.Longitude, 1));
            }
        }
        return stops;
    }

    #endregion

    #region Actions - Home

    /// <summary>
    /// Finds the everyday places around a month. Counting weeks instead of photos or days keeps one long holiday
    /// from looking like home, and looking only at nearby months follows someone who moves.
    /// </summary>
    private static IReadOnlyList<PhotoHome> HomesAround(PhotoMoment[] ordered, DateTime month) {
        var from = month.AddMonths(-HomeMonths);
        var until = month.AddMonths(HomeMonths + 1);
        var nearby = ordered.SkipWhile(photo => photo.TakenAt < from).TakeWhile(photo => photo.TakenAt < until).ToArray();
        var squares = nearby
            .GroupBy(photo => (X: (int)Math.Floor(photo.Longitude / HomeSquareDegrees), Y: (int)Math.Floor(photo.Latitude / HomeSquareDegrees)))
            .Select(square => (
                Weeks: square.Select(Week).Distinct().Count(),
                Home: new PhotoHome(square.Average(photo => photo.Latitude), square.Average(photo => photo.Longitude))))
            .OrderByDescending(square => square.Weeks)
            .ToArray();
        if (squares.Length == 0 || squares[0].Weeks < MinimumHomeWeeks) return [];

        var allWeeks = nearby.Select(Week).Distinct().Count();
        return squares
            .Where((square, index) => index == 0 || square.Weeks >= Math.Max(MinimumHomeWeeks + 1, allWeeks * EverydayShare))
            .Select(square => square.Home)
            .ToArray();
    }

    private static int Week(PhotoMoment photo) => DateOnly.FromDateTime(photo.TakenAt).DayNumber / 7;

    #endregion
}
