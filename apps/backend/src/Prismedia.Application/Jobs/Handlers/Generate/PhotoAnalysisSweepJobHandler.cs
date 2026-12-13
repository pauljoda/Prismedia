using Microsoft.Extensions.Logging;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Handlers.Generate;

/// <summary>
/// Measures photos that already have a thumbnail, for finding copies, repeated shots, and blurry photos.
/// New photos are measured when their thumbnail is made, so this covers libraries from before that.
/// One job covers the whole library and picks up where it stopped if it is interrupted.
/// </summary>
[JobDefinition(JobType.PhotoAnalysisSweep, ResourceClass = JobResourceClass.StandardCpu, SingletonBehavior = JobSingletonBehavior.QueueWide)]
public sealed class PhotoAnalysisSweepJobHandler(
    ILogger<PhotoAnalysisSweepJobHandler> logger,
    IMediaAssetGenerator assets,
    IPhotoAnalyzer analyzer,
    IPhotoAnalysisPersistence persistence) : IJobHandler {
    private const int PageSize = 100;

    /// <inheritdoc />
    public async Task HandleAsync(JobContext context, CancellationToken cancellationToken) {
        var total = await persistence.CountUnmeasuredPhotosAsync(cancellationToken);
        var visited = 0;
        Guid? last = null;
        while (await persistence.ListUnmeasuredPhotosAsync(last, PageSize, cancellationToken) is { Count: > 0 } page) {
            foreach (var imageId in page) {
                cancellationToken.ThrowIfCancellationRequested();
                // A missing thumbnail is made again by the next scan, which also measures it.
                if (File.Exists(assets.ImageThumbnailPath(imageId))) {
                    await persistence.SavePhotoAnalysisAsync(
                        imageId, analyzer.Analyze(assets.ImageThumbnailPath(imageId)), cancellationToken);
                }
            }

            last = page[^1];
            visited += page.Count;
            await context.ReportProgressAsync(
                Math.Min(99, visited * 100 / Math.Max(1, total)), $"Compared {visited}/{total} photos", cancellationToken);
        }

        logger.LogInformation("PhotoAnalysisSweep: measured {Visited} photos", visited);
        await context.ReportProgressAsync(100, $"Compared {visited} photos", cancellationToken);
    }
}
