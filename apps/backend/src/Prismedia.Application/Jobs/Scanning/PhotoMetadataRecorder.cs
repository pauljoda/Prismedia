using Prismedia.Application.Jobs.Ports;

namespace Prismedia.Application.Jobs.Scanning;

/// <summary>Reads one image file and stores the result, the same way for a new photo and a backfilled one.</summary>
public sealed class PhotoMetadataRecorder(
    IPhotoMetadataReader reader,
    IMediaProbe mediaProbe,
    IPhotoMetadataPersistence persistence) {
    /// <summary>Reads a source file and replaces the image's stored metadata with the result.</summary>
    /// <param name="imageId">Image that owns the file.</param>
    /// <param name="filePath">Absolute path of the source file.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task RecordAsync(Guid imageId, string filePath, CancellationToken cancellationToken) {
        var reading = await reader.ReadAsync(filePath, cancellationToken);
        if (reading is { Format: not null, Width: null }) {
            // Matroska and WebM clips are recognized but not parsed, so ffprobe supplies their size. It is not
            // asked about unrecognized files: it reports a damaged photo's embedded preview as the photo.
            var probe = await mediaProbe.ProbeImageAsync(filePath, cancellationToken);
            reading = reading with { Width = probe?.Width, Height = probe?.Height };
        }

        await persistence.SavePhotoReadingAsync(imageId, reading, cancellationToken);
    }
}
