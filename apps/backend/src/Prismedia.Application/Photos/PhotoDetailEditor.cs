using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Photos;

/// <summary>Changes when and where photos were taken. Their files are read, but never changed.</summary>
public sealed class PhotoDetailEditor(
    IPhotoReviewStore store,
    IPhotoMetadataPersistence metadata,
    PhotoMetadataRecorder recorder) {
    /// <summary>Furthest that dates can be moved, which covers a camera clock that was never set.</summary>
    public static readonly TimeSpan MaximumShift = TimeSpan.FromDays(100 * 366);

    /// <summary>Sets when photos were taken.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="takenAt">Local time where the photos were taken; null goes back to what their files say.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed.</returns>
    public async Task<int> SetTakenAtAsync(
        IReadOnlyCollection<Guid> photoIds,
        DateTime? takenAt,
        CancellationToken cancellationToken) {
        var changed = await store.SetTakenAtAsync(photoIds, takenAt, cancellationToken);
        if (takenAt is null) await ReadFilesAsync(photoIds, cancellationToken);
        return changed;
    }

    /// <summary>Sets where photos were taken.</summary>
    /// <param name="photoIds">Photos to change.</param>
    /// <param name="location">Where the photos were taken; null goes back to what their files say.</param>
    /// <param name="onlyMissing">Whether photos that already have a place keep it.</param>
    /// <param name="cancellationToken">Cancels the change.</param>
    /// <returns>Number of photos that changed.</returns>
    public async Task<int> SetLocationAsync(
        IReadOnlyCollection<Guid> photoIds,
        PhotoLocation? location,
        bool onlyMissing,
        CancellationToken cancellationToken) {
        var changed = await store.SetLocationAsync(photoIds, location, onlyMissing, cancellationToken);
        if (location is null) await ReadFilesAsync(photoIds, cancellationToken);
        return changed;
    }

    /// <summary>
    /// Reads the files right away, so a photo never waits for the next library pass without its own date and
    /// place. A file that cannot be reached is left for that pass.
    /// </summary>
    private async Task ReadFilesAsync(IReadOnlyCollection<Guid> photoIds, CancellationToken cancellationToken) {
        foreach (var photo in await metadata.ListUnreadPhotosAsync(photoIds, cancellationToken)) {
            await recorder.TryRecordAsync(photo, cancellationToken);
        }
    }
}
