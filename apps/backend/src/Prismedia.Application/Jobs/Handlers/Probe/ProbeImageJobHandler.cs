using Microsoft.Extensions.Logging;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Jobs.Handlers.Probe;

/// <summary>
/// Reads the capture date, camera, location, and size of one image. A damaged file is stored as having no
/// metadata rather than failing, because its thumbnail and fingerprint may still be worth generating.
/// </summary>
[JobDefinition(JobType.ProbeImage, BlocksAutoIdentify = true)]
public sealed class ProbeImageJobHandler(
    ILogger<ProbeImageJobHandler> logger,
    IMediaProcessingStatePersistence persistence,
    PhotoMetadataRecorder recorder) : EntityFileJobHandler(logger, persistence) {
    /// <inheritdoc />
    protected override async Task ExecuteAsync(
        JobContext context, Guid entityId, string filePath, CancellationToken cancellationToken) {
        await context.ReportProgressAsync(10, "Reading photo metadata", cancellationToken);
        await recorder.RecordAsync(entityId, filePath, cancellationToken);
        await context.ReportProgressAsync(100, "Photo metadata read", cancellationToken);
    }
}
