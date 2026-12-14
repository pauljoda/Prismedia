using Prismedia.Domain.Media;

namespace Prismedia.Application.Places;

/// <summary>Knows the towns of the world, so that locations can be named without asking anyone else.</summary>
public interface IPlaceDirectory {
    /// <summary>Names a location by its nearest town. Far from every town it only names the region and country.</summary>
    /// <param name="latitude">Degrees north of the equator.</param>
    /// <param name="longitude">Degrees east of Greenwich.</param>
    /// <returns>The name, or null on the open sea.</returns>
    PlaceName? Find(double latitude, double longitude);

    /// <summary>Looks up a town by its full name.</summary>
    /// <returns>The town, the largest when several share the name, or null when there is none.</returns>
    KnownTown? Find(PlaceName name);

    /// <summary>Finds towns whose name starts with, or contains, the given text. Accents and case do not matter.</summary>
    /// <param name="text">Part of a name, optionally followed by a comma and part of the region or country.</param>
    /// <param name="limit">Most towns to return.</param>
    /// <returns>Matching towns, best match and largest first.</returns>
    IReadOnlyList<KnownTown> Search(string text, int limit);
}

/// <summary>A town with its location.</summary>
/// <param name="Name">What the town is called.</param>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
public sealed record KnownTown(PlaceName Name, double Latitude, double Longitude);
