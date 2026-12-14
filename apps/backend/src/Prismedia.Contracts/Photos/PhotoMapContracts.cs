using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Places;

namespace Prismedia.Contracts.Photos;

/// <summary>What the photo map holds, before any of it is drawn.</summary>
/// <param name="Area">Smallest area around the matching photos, or null when none has a place.</param>
/// <param name="PlacedCount">Matching photos that have a place.</param>
/// <param name="UnplacedCount">Matching photos that have none, other than screenshots.</param>
/// <param name="Days">
/// Days that have photos with a place, oldest first. They ignore the dates asked for, so that other dates can be chosen.
/// </param>
public sealed record PhotoMapOverview(
    PhotoMapArea? Area,
    int PlacedCount,
    int UnplacedCount,
    IReadOnlyList<PhotoMapDay> Days);

/// <summary>A rectangle on the map, in degrees.</summary>
/// <param name="West">Longitude of the left edge. Greater than <paramref name="East"/> when the area crosses the 180th meridian.</param>
/// <param name="South">Latitude of the lower edge.</param>
/// <param name="East">Longitude of the right edge.</param>
/// <param name="North">Latitude of the upper edge.</param>
public sealed record PhotoMapArea(double West, double South, double East, double North);

/// <summary>Number of photos with a place on one day.</summary>
/// <param name="Date">Calendar day where the photos were taken.</param>
/// <param name="Count">Number of photos.</param>
public sealed record PhotoMapDay(DateOnly Date, int Count);

/// <summary>Markers for the part of the map that is on screen.</summary>
/// <param name="Places">Places with photos.</param>
public sealed record PhotoMapPlacesResponse(IReadOnlyList<PhotoMapPlace> Places);

/// <summary>Photos that share one marker at the current zoom.</summary>
/// <param name="Name">What most of the photos' places are called, or null at sea.</param>
/// <param name="Latitude">Where the marker goes.</param>
/// <param name="Longitude">Where the marker goes.</param>
/// <param name="Area">Area that holds the photos. Listing photos by it gives <paramref name="Count"/> of them.</param>
/// <param name="Count">Number of photos.</param>
/// <param name="FirstDay">Day of the earliest photo, when any has a date.</param>
/// <param name="LastDay">Day of the latest photo, when any has a date.</param>
/// <param name="Cover">The photo that represents the place: a favorite first, then the highest rated, then the latest.</param>
/// <param name="Town">The town that <paramref name="Name"/> is taken from, which can be renamed. Null when it names a wider area.</param>
public sealed record PhotoMapPlace(
    string? Name,
    double Latitude,
    double Longitude,
    PhotoMapArea Area,
    int Count,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    EntityThumbnail Cover,
    Town? Town);

/// <summary>Trips found in the photos.</summary>
/// <param name="Trips">Trips, newest first.</param>
public sealed record PhotoTripsResponse(IReadOnlyList<PhotoTripSummary> Trips);

/// <summary>Several days of photos far from home.</summary>
/// <param name="FirstDay">First day away.</param>
/// <param name="LastDay">Last day away.</param>
/// <param name="Name">Where the trip went.</param>
/// <param name="Count">Number of photos from the trip, with and without a place.</param>
/// <param name="Area">Area around the trip.</param>
/// <param name="Stops">Places in the order they were visited.</param>
/// <param name="Covers">Photos from different parts of the trip.</param>
/// <param name="AlbumId">An album that already holds most of the photos.</param>
/// <param name="IsDismissed">Whether the viewer does not want the trip suggested as an album.</param>
/// <param name="IsRenamed">Whether the viewer chose <paramref name="Name"/>, which otherwise comes from the places visited.</param>
public sealed record PhotoTripSummary(
    DateOnly FirstDay,
    DateOnly LastDay,
    string Name,
    int Count,
    PhotoMapArea Area,
    IReadOnlyList<PhotoTripPlace> Stops,
    IReadOnlyList<EntityThumbnail> Covers,
    Guid? AlbumId,
    bool IsDismissed,
    bool IsRenamed);

/// <summary>One place visited on a trip.</summary>
/// <param name="Name">What the place is called, or null at sea.</param>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
/// <param name="Count">Number of photos taken there.</param>
public sealed record PhotoTripPlace(string? Name, double Latitude, double Longitude, int Count);

/// <summary>Makes an album from a trip.</summary>
/// <param name="FirstDay">First day of the trip.</param>
/// <param name="LastDay">Last day of the trip.</param>
/// <param name="Title">Name of the album.</param>
public sealed record PhotoTripAlbumRequest(DateOnly FirstDay, DateOnly LastDay, string Title);

/// <summary>The album made from a trip.</summary>
/// <param name="AlbumId">New album.</param>
public sealed record PhotoTripAlbumResponse(Guid AlbumId);

/// <summary>Stops suggesting a trip as an album, or suggests it again.</summary>
/// <param name="FirstDay">First day of the trip.</param>
/// <param name="LastDay">Last day of the trip.</param>
/// <param name="Dismissed">Whether to stop suggesting it.</param>
public sealed record PhotoTripDismissalRequest(DateOnly FirstDay, DateOnly LastDay, bool Dismissed);

/// <summary>Names a trip for the viewer.</summary>
/// <param name="FirstDay">First day of the trip.</param>
/// <param name="LastDay">Last day of the trip.</param>
/// <param name="Name">What to call it, or null to go back to the name made from the places visited.</param>
public sealed record PhotoTripNameRequest(DateOnly FirstDay, DateOnly LastDay, string? Name);

/// <summary>Where a photo without a place was probably taken.</summary>
/// <param name="Place">Place of the photo taken closest in time, or null when none was taken around then.</param>
/// <param name="MinutesApart">Time between the two photos.</param>
public sealed record PhotoPlaceSuggestion(Place? Place, int? MinutesApart);

/// <summary>Sets where photos were taken. Their files are not changed.</summary>
/// <param name="PhotoIds">Photos to change.</param>
/// <param name="Latitude">Degrees north of the equator; null goes back to what the files say.</param>
/// <param name="Longitude">Degrees east of Greenwich; null together with <paramref name="Latitude"/>.</param>
/// <param name="OnlyMissing">Whether photos that already have a place keep it.</param>
public sealed record PhotoPlaceUpdateRequest(
    IReadOnlyList<Guid> PhotoIds,
    double? Latitude,
    double? Longitude,
    bool OnlyMissing = false);
