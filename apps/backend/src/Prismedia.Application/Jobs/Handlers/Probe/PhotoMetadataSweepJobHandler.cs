using Microsoft.Extensions.Logging;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Handlers.Probe;

/// <summary>
/// Reads photo metadata for images already in the library. Scans skip files that have not changed, so
/// without this pass photos added before metadata was read, or read by an older version, would never get it.
/// One job covers the whole library and picks up where it stopped if it is interrupted.
/// </summary>
[JobDefinition(JobType.PhotoMetadataSweep, SingletonBehavior = JobSingletonBehavior.QueueWide)]
public sealed class PhotoMetadataSweepJobHandler(
    ILogger<PhotoMetadataSweepJobHandler> logger,
    ILibraryScanRootPersistence roots,
    IPhotoMetadataPersistence persistence,
    PhotoMetadataRecorder recorder) : IJobHandler {
    private const int PageSize = 100;

    /// <inheritdoc />
    public async Task HandleAsync(JobContext context, CancellationToken cancellationToken) {
        var settings = await roots.GetSettingsAsync(cancellationToken);
        var total = settings.AutoGenerateMetadata ? await persistence.CountUnreadPhotosAsync(cancellationToken) : 0;
        if (total == 0) {
            await context.ReportProgressAsync(100, "Photo metadata up to date", cancellationToken);
            return;
        }

        var visited = 0;
        var read = 0;
        Guid? last = null;
        while (await persistence.ListUnreadPhotosAsync(last, PageSize, cancellationToken) is { Count: > 0 } page) {
            foreach (var photo in page) {
                if (await TryRecordAsync(photo, cancellationToken)) read++;
            }

            last = page[^1].Id;
            visited += page.Count;
            await context.ReportProgressAsync(
                Math.Min(99, visited * 100 / total), $"Read {visited}/{total} photos", cancellationToken);
        }

        logger.LogInformation("PhotoMetadataSweep: read {Read} of {Visited} photos", read, visited);
        await context.ReportProgressAsync(100, $"Read {read} photos", cancellationToken);
    }

    private async Task<bool> TryRecordAsync(UnreadPhoto photo, CancellationToken cancellationToken) {
        if (!File.Exists(photo.SourcePath)) return false;
        try {
            await recorder.RecordAsync(photo.Id, photo.SourcePath, cancellationToken);
            return true;
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            // The photo stays unread, so the next sweep tries it again.
            logger.LogWarning(exception, "PhotoMetadataSweep: could not read the file of image {ImageId}", photo.Id);
            return false;
        }
    }
}
