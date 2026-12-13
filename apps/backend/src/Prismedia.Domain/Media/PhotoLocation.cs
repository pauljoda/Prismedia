namespace Prismedia.Domain.Media;

/// <summary>Where a photo was taken.</summary>
/// <param name="Latitude">Degrees north of the equator, from -90 to 90.</param>
/// <param name="Longitude">Degrees east of Greenwich, from -180 to 180.</param>
/// <param name="AltitudeMeters">Height above sea level when recorded.</param>
public sealed record PhotoLocation(double Latitude, double Longitude, double? AltitudeMeters) {
    /// <summary>
    /// Builds a location from recorded coordinates, or null when they name no real place. Cameras write
    /// zero for both coordinates when they had no satellite fix.
    /// </summary>
    public static PhotoLocation? Recorded(double latitude, double longitude, double? altitudeMeters) =>
        double.Abs(latitude) <= 90 && double.Abs(longitude) <= 180 && (latitude != 0 || longitude != 0)
            ? new PhotoLocation(latitude, longitude, altitudeMeters is { } altitude && double.IsFinite(altitude) ? altitude : null)
            : null;
}
