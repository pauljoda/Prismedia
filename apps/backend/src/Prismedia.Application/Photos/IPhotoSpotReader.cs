using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Photos;

/// <summary>When and where a photo was taken, with what makes it a good cover.</summary>
/// <param name="Id">Photo identifier.</param>
/// <param name="TakenAt">Local time where the photo was taken, or null without a date.</param>
/// <param name="HasRealDate">Whether the date was recorded or entered instead of standing in from the file.</param>
/// <param name="Location">Where the photo was taken, when known.</param>
/// <param name="IsScreenshot">Whether the picture shows a screen.</param>
/// <param name="IsFavorite">Whether the viewer marked the photo as a favorite.</param>
/// <param name="Rating">The viewer's rating, or zero.</param>
/// <param name="IsDateEntered">Whether a person entered the date.</param>
/// <param name="IsPlaceEntered">Whether a person entered the place.</param>
public sealed record PhotoSpot(
    Guid Id,
    DateTime? TakenAt,
    bool HasRealDate,
    PhotoLocation? Location,
    bool IsScreenshot,
    bool IsFavorite,
    int Rating,
    bool IsDateEntered,
    bool IsPlaceEntered);

/// <summary>Reads what the photo map needs to know about photos.</summary>
public interface IPhotoSpotReader {
    /// <summary>Reads every matching photo, oldest first and photos without a date last.</summary>
    Task<IReadOnlyList<PhotoSpot>> ListSpotsAsync(PhotoQuery query, CancellationToken cancellationToken);

    /// <summary>Reads photos by identifier. Photos the viewer may not see are left out.</summary>
    Task<IReadOnlyDictionary<Guid, EntityThumbnail>> ReadThumbnailsAsync(
        IReadOnlyCollection<Guid> photoIds,
        bool hideNsfw,
        CancellationToken cancellationToken);

    /// <summary>Counts how many of the given photos each album the viewer may open holds.</summary>
    /// <param name="photoIds">Photos to look for.</param>
    /// <param name="hideNsfw">Withholds NSFW albums because of the viewer's privacy setting.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Each photo's albums.</returns>
    Task<ILookup<Guid, Guid>> ReadAlbumsOfAsync(
        IReadOnlyCollection<Guid> photoIds,
        bool hideNsfw,
        CancellationToken cancellationToken);
}

/// <summary>Remembers which trips a person does not want suggested as albums.</summary>
public interface IPhotoTripDismissals {
    /// <summary>Reads the days of every dismissed trip.</summary>
    Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Dismisses the trip on the given days, or takes back every dismissal that overlaps them.</summary>
    Task SetAsync(DateOnly firstDay, DateOnly lastDay, bool dismissed, CancellationToken cancellationToken);
}
