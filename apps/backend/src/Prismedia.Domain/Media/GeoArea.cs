using System.Globalization;

namespace Prismedia.Domain.Media;

/// <summary>A rectangle on the map, in degrees.</summary>
/// <param name="West">Longitude of the left edge. Greater than <paramref name="East"/> when the area crosses the 180th meridian.</param>
/// <param name="South">Latitude of the lower edge.</param>
/// <param name="East">Longitude of the right edge.</param>
/// <param name="North">Latitude of the upper edge.</param>
public sealed record GeoArea(double West, double South, double East, double North) {
    #region Static Variables

    /// <summary>The whole world.</summary>
    public static readonly GeoArea World = new(-180, -90, 180, 90);

    /// <summary>Digits kept after the decimal point, which is about ten centimeters.</summary>
    private const int Precision = 6;

    #endregion

    #region Actions - Comparison

    /// <summary>Whether the area crosses the 180th meridian, so that its left edge has the greater longitude.</summary>
    public bool CrossesDateLine => West > East;

    /// <summary>Whether a location lies inside the area or on its edge.</summary>
    public bool Contains(double latitude, double longitude) =>
        latitude >= South && latitude <= North &&
        (CrossesDateLine ? longitude >= West || longitude <= East : longitude >= West && longitude <= East);

    #endregion

    #region Actions - Creation

    /// <summary>
    /// The smallest area that holds every location. Its edges are rounded outwards, so the area still holds them
    /// after it was written to text and read again.
    /// </summary>
    /// <param name="locations">At least one location.</param>
    public static GeoArea Around(IEnumerable<(double Latitude, double Longitude)> locations) {
        var all = locations.ToArray();
        var longitudes = all.Select(location => location.Longitude).Order().ToArray();
        var (west, east) = (longitudes[0], longitudes[^1]);
        // Going around the other way is shorter when the widest empty stretch lies between two locations.
        var widestGap = 360 - (east - west);
        for (var index = 1; index < longitudes.Length; index++) {
            if (longitudes[index] - longitudes[index - 1] <= widestGap) continue;
            widestGap = longitudes[index] - longitudes[index - 1];
            (west, east) = (longitudes[index], longitudes[index - 1]);
        }
        return new GeoArea(
            Down(west),
            Down(all.Min(location => location.Latitude)),
            Up(east),
            Up(all.Max(location => location.Latitude)));
    }

    /// <summary>Reads an area written by <see cref="ToString"/>, or null when the text names no area.</summary>
    public static GeoArea? Parse(string? text) {
        var edges = (text ?? string.Empty).Split(',');
        if (edges.Length != 4) return null;
        var values = new double[4];
        for (var index = 0; index < edges.Length; index++) {
            if (!double.TryParse(edges[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]) ||
                !double.IsFinite(values[index])) {
                return null;
            }
        }
        var area = new GeoArea(values[0], values[1], values[2], values[3]);
        return Math.Abs(area.West) <= 180 && Math.Abs(area.East) <= 180 && area.South <= area.North ? area : null;
    }

    /// <summary>Writes the edges as west, south, east, and north, separated by commas.</summary>
    public override string ToString() =>
        string.Join(',', new[] { West, South, East, North }.Select(edge => edge.ToString(CultureInfo.InvariantCulture)));

    private static double Down(double degrees) => Math.Round(Math.Floor(degrees * 1e6) / 1e6, Precision);

    private static double Up(double degrees) => Math.Round(Math.Ceiling(degrees * 1e6) / 1e6, Precision);

    #endregion
}
