namespace Prismedia.Application.Jobs.Ports;

/// <summary>Stores what was read from image files and tracks which images still need reading.</summary>
public interface IPhotoMetadataPersistence {
    /// <summary>
    /// Replaces everything stored from an image's file with a new reading, so values the file no longer
    /// holds disappear. A date or place that a person entered stays.
    /// </summary>
    /// <param name="imageId">Image that owns the file.</param>
    /// <param name="reading">Result of reading the file.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task SavePhotoReadingAsync(Guid imageId, PhotoFileReading reading, CancellationToken cancellationToken);

    /// <summary>Counts images never read, changed on disk since, or read by an older reader.</summary>
    Task<int> CountUnreadPhotosAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Lists unread images in identifier order. Callers page with the last identifier they received, so an
    /// image that cannot be read now is passed over instead of returned forever.
    /// </summary>
    /// <param name="afterId">Last identifier of the previous page, or null for the first page.</param>
    /// <param name="limit">Largest number of images to return.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    Task<IReadOnlyList<UnreadPhoto>> ListUnreadPhotosAsync(Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>Lists which of the given images are unread.</summary>
    Task<IReadOnlyList<UnreadPhoto>> ListUnreadPhotosAsync(IReadOnlyCollection<Guid> imageIds, CancellationToken cancellationToken);

    /// <summary>Marks the images behind changed files as unread while keeping their values until then.</summary>
    Task MarkPhotosUnreadAsync(IReadOnlyCollection<string> sourcePaths, CancellationToken cancellationToken);
}

/// <summary>An image whose file has not been read by the current reader.</summary>
/// <param name="Id">Image identifier.</param>
/// <param name="SourcePath">Absolute path of the source file.</param>
public sealed record UnreadPhoto(Guid Id, string SourcePath);
