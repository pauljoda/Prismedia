using Prismedia.Domain.Media;

namespace Prismedia.Application.Jobs.Ports;

/// <summary>Reads what a camera stored inside an image file or a short clip kept beside the photos.</summary>
public interface IPhotoMetadataReader {
    /// <summary>
    /// Reads one file. A file that holds no metadata, or is damaged, yields a result with little in it, so
    /// one bad file never blocks a library. A file that cannot be opened or read from disk throws.
    /// </summary>
    /// <param name="filePath">Absolute path of the source file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PhotoFileReading> ReadAsync(string filePath, CancellationToken cancellationToken);
}

/// <summary>Everything one image file says about itself.</summary>
/// <param name="Photo">What the camera recorded.</param>
/// <param name="Width">Width in pixels as displayed, after the stored rotation.</param>
/// <param name="Height">Height in pixels as displayed, after the stored rotation.</param>
/// <param name="DurationSeconds">Length of a clip; null for stills.</param>
/// <param name="Format">Actual file format as its usual extension without the dot, regardless of the file's name.</param>
public sealed record PhotoFileReading(
    PhotoMetadata Photo,
    int? Width,
    int? Height,
    double? DurationSeconds,
    string? Format) {
    /// <summary>
    /// Raise this when the reader learns to recover more from a file, so photos already in the library are
    /// read again after the upgrade.
    /// </summary>
    public const int ReaderVersion = 2;
}
