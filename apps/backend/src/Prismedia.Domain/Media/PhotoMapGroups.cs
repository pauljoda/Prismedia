namespace Prismedia.Domain.Media;

/// <summary>Photos close enough together on the map to share one marker.</summary>
/// <param name="Latitude">Where the marker goes, which is where most of the photos were taken.</param>
/// <param name="Longitude">Where the marker goes.</param>
/// <param name="Area">Smallest area around the photos.</param>
public sealed record PhotoMapGroup(double Latitude, double Longitude, GeoArea Area);

/// <summary>Gathers photos into markers that leave each other room at a zoom level.</summary>
public static class PhotoMapGroups {
    #region Static Variables

    /// <summary>Closest zoom at which grouping still changes.</summary>
    public const int MaximumZoom = 18;

    /// <summary>Width of the whole world at zoom zero, in pixels.</summary>
    private const double WorldPixels = 512;

    /// <summary>Distance a marker covers around itself, in pixels.</summary>
    private const double Reach = 84;

    /// <summary>Photos are first gathered into squares this many times smaller than <see cref="Reach"/>.</summary>
    private const int SquaresPerReach = 6;

    /// <summary>Latitude at which the map ends, above which it would stretch without limit.</summary>
    private const double MaximumLatitude = 85.0511;

    #endregion

    #region Actions - Grouping

    /// <summary>
    /// Groups locations for one zoom level. The result depends only on the locations and the zoom, so markers
    /// stay where they are while the map moves.
    /// </summary>
    /// <param name="locations">Where each photo was taken.</param>
    /// <param name="zoom">Zoom level, where each level doubles the size of the world.</param>
    /// <returns>Groups, the one with the fullest center first.</returns>
    public static IReadOnlyList<PhotoMapGroup> At(IEnumerable<(double Latitude, double Longitude)> locations, int zoom) {
        var side = Reach / SquaresPerReach / (WorldPixels * Math.Pow(2, Math.Clamp(zoom, 0, MaximumZoom)));
        var squares = new Dictionary<(long X, long Y), Square>();
        foreach (var (latitude, longitude) in locations) {
            var (x, y) = Project(latitude, longitude);
            var key = ((long)Math.Floor(x / side), (long)Math.Floor(y / side));
            if (!squares.TryGetValue(key, out var square)) squares[key] = square = new Square(key);
            square.Add(latitude, longitude);
        }

        var groups = new List<PhotoMapGroup>();
        foreach (var center in squares.Values.OrderByDescending(square => square.Locations.Count).ThenBy(square => square.Key).ToArray()) {
            if (!squares.ContainsKey(center.Key)) continue;
            var members = new List<(double Latitude, double Longitude)>();
            for (var dx = -SquaresPerReach; dx <= SquaresPerReach; dx++) {
                for (var dy = -SquaresPerReach; dy <= SquaresPerReach; dy++) {
                    if (dx * dx + dy * dy <= SquaresPerReach * SquaresPerReach &&
                        squares.Remove((center.Key.X + dx, center.Key.Y + dy), out var square)) {
                        members.AddRange(square.Locations);
                    }
                }
            }
            groups.Add(new PhotoMapGroup(
                center.Locations.Average(location => location.Latitude),
                center.Locations.Average(location => location.Longitude),
                GeoArea.Around(members)));
        }
        return groups;
    }

    /// <summary>Places a location on a square map of the world whose sides run from zero to one.</summary>
    private static (double X, double Y) Project(double latitude, double longitude) {
        var sine = Math.Sin(double.DegreesToRadians(Math.Clamp(latitude, -MaximumLatitude, MaximumLatitude)));
        return (longitude / 360 + 0.5, 0.5 - Math.Log((1 + sine) / (1 - sine)) / (4 * Math.PI));
    }

    private sealed class Square((long X, long Y) key) {
        public (long X, long Y) Key { get; } = key;

        public List<(double Latitude, double Longitude)> Locations { get; } = [];

        public void Add(double latitude, double longitude) => Locations.Add((latitude, longitude));
    }

    #endregion
}
