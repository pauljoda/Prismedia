using System.Globalization;
using Prismedia.Application.Entities;
using Prismedia.Application.Videos;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Processes;

namespace Prismedia.Infrastructure.Videos;

/// <summary>Seek before decode. Each settled scrub needs one frame, no audio or segment packaging.</summary>
internal sealed class PictureFrameReader(IVisualFilterStore filters, IVideoSourceService sources,
    ProcessExecutor processes, MediaToolOptions tools) : IPictureFrameReader {
    private static readonly SemaphoreSlim Slots = new(2, 2);

    /// <inheritdoc />
    public async Task<byte[]?> ReadAsync(Guid entityId, double seconds, bool hideNsfw, CancellationToken token) {
        if (!double.IsFinite(seconds) || seconds < 0 ||
            await filters.GetAsync(entityId, hideNsfw, token) is not { CanEdit: true }) return null;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try {
            if (!await Slots.WaitAsync(TimeSpan.FromSeconds(1), limit.Token)) return null;
            try {
                var source = await sources.GetSourceAsync(entityId, limit.Token);
                if (source?.DurationSeconds is not > 0 || seconds >= source.DurationSeconds ||
                    !Path.IsPathFullyQualified(source.Path)) return null;

                var stream = source.Streams?.FirstOrDefault(s => s.Type == StreamKind.Video.ToCode());
                const string scale = "scale=w='trunc(min(1280,720*dar)/2)*2':h='trunc(min(720,1280/dar)/2)*2',setsar=1";
                var filter = VideoPlaybackRangePolicy.Classify(stream) == VideoPlaybackRange.Sdr
                    ? scale
                    : FfmpegToneMapping.BuildFilter(stream?.ColorTransfer, stream?.DvProfile, stream?.DvBlSignalCompatibilityId, scale);
                using var output = new MemoryStream();
                var result = await processes.RunToStreamAsync(tools.FfmpegPath, [
                    "-nostdin", "-v", "error", "-threads", "2", "-protocol_whitelist", "file",
                    "-format_whitelist", MediaContainers.LocalDemuxers, "-ss", seconds.ToString("F3", CultureInfo.InvariantCulture),
                    "-i", source.Path, "-map", "0:V:0", "-map_metadata", "-1", "-an", "-sn", "-dn",
                    "-frames:v", "1", "-filter_threads", "2", "-vf", filter, "-threads", "1",
                    "-q:v", "2", "-c:v", "mjpeg", "-f", "image2pipe", "pipe:1"
                ], null, output, limit.Token);
                return result.ExitCode == 0 && output.Length > 0 ? output.ToArray() : null;
            } finally {
                Slots.Release();
            }
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            return null;
        }
    }
}
