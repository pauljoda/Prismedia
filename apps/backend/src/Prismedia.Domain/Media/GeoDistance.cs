namespace Prismedia.Domain.Media;

/// <summary>Distances between places on the Earth's surface.</summary>
public static class GeoDistance {
    /// <summary>Kilometers between two parallels one degree apart.</summary>
    public const double KilometersPerDegree = 111.195;

    private const double EarthRadiusKilometers = 6371.0088;

    /// <summary>Length of the shortest way between two locations, in kilometers.</summary>
    public static double Kilometers(double latitude, double longitude, double otherLatitude, double otherLongitude) {
        var north = Math.Sin(double.DegreesToRadians(otherLatitude - latitude) / 2);
        var east = Math.Sin(double.DegreesToRadians(otherLongitude - longitude) / 2);
        var chord = north * north +
            Math.Cos(double.DegreesToRadians(latitude)) * Math.Cos(double.DegreesToRadians(otherLatitude)) * east * east;
        return 2 * EarthRadiusKilometers * Math.Asin(Math.Min(1, Math.Sqrt(chord)));
    }
}
