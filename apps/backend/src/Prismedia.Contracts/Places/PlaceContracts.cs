namespace Prismedia.Contracts.Places;

/// <summary>Towns that match a search.</summary>
/// <param name="Places">Best match first.</param>
public sealed record PlaceSearchResponse(IReadOnlyList<Place> Places);

/// <summary>A location with its name.</summary>
/// <param name="Name">Nearest town, or null when none is close.</param>
/// <param name="Area">Region and country around it.</param>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
public sealed record Place(string? Name, string Area, double Latitude, double Longitude);
