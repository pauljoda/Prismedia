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

/// <summary>A town as it is called here.</summary>
/// <param name="Name">What the town is called.</param>
/// <param name="Region">First division of the country, when known.</param>
/// <param name="Country">Country.</param>
/// <param name="IsRenamed">Whether a person gave it this name.</param>
public sealed record Town(string Name, string? Region, string Country, bool IsRenamed);

/// <summary>Calls a town something else wherever it appears.</summary>
/// <param name="Town">What the town is called now.</param>
/// <param name="Region">First division of the country, when known.</param>
/// <param name="Country">Country.</param>
/// <param name="Name">What to call it, or null to go back to its original name.</param>
public sealed record TownRenameRequest(string Town, string? Region, string Country, string? Name);
