using Prismedia.Contracts.Photos;

namespace Prismedia.Application.Photos;

/// <summary>
/// Reads photos by the day they were taken. Days follow the local time where each photo was taken, so a
/// photo keeps its day wherever it is viewed.
/// </summary>
public interface IPhotoTimelineReader {
    /// <summary>Reads the days and photo shapes that make up the whole timeline.</summary>
    Task<PhotoTimelineResponse> GetTimelineAsync(PhotoQuery query, CancellationToken cancellationToken);

    /// <summary>Reads photos by position in the order <see cref="GetTimelineAsync"/> lists them.</summary>
    /// <param name="query">The same filters the timeline was read with.</param>
    /// <param name="offset">Number of photos to skip.</param>
    /// <param name="limit">Most photos to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PhotoPageResponse> ListPhotosAsync(
        PhotoQuery query,
        int offset,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Picks one matching photo to represent each of the given days.</summary>
    Task<PhotoDayCoversResponse> GetDayCoversAsync(
        PhotoQuery query,
        IReadOnlyList<DateOnly> days,
        CancellationToken cancellationToken);
}
