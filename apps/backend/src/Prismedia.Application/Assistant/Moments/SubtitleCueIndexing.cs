using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Prismedia.Application.Assistant.Moments;

/// <summary>A subtitle track whose stored WebVTT has changed since it was last indexed.</summary>
/// <param name="SubtitleId">Subtitle track identifier.</param>
/// <param name="EntityId">Owning video.</param>
/// <param name="StoragePath">Absolute path of the normalized WebVTT file.</param>
/// <param name="Language">Track language code.</param>
public sealed record StaleSubtitleTrack(Guid SubtitleId, Guid EntityId, string StoragePath, string Language);

/// <summary>Persistence for the server-side subtitle cue index used by moment search.</summary>
public interface ISubtitleCueIndexStore {
    /// <summary>Lists tracks never indexed or whose file signature changed, oldest first.</summary>
    Task<IReadOnlyList<StaleSubtitleTrack>> ListStaleAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Replaces a track's cues and records the file signature they came from.</summary>
    Task ReplaceAsync(StaleSubtitleTrack track, IReadOnlyList<SubtitleCue> cues, long sourceLength, DateTimeOffset sourceModifiedAt, CancellationToken cancellationToken);

    /// <summary>Records that a track's file is missing or unreadable, so it is retried only after it changes.</summary>
    Task MarkUnreadableAsync(StaleSubtitleTrack track, CancellationToken cancellationToken);

    /// <summary>Counts tracks with at least one indexed cue.</summary>
    Task<int> CountIndexedAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Brings the subtitle cue index up to date in bounded batches. Indexing reads Prismedia's own
/// normalized WebVTT copies, never the user's media files.
/// </summary>
public sealed class SubtitleCueIndexer(ISubtitleCueIndexStore store, ILogger<SubtitleCueIndexer> logger) {
    private const int BatchSize = 200;
    private const long MaxFileBytes = 8 * 1024 * 1024;

    /// <summary>Indexes stale tracks until none remain or <paramref name="maxTracks"/> is reached. Returns the number indexed.</summary>
    public async Task<int> IndexPendingAsync(int maxTracks, CancellationToken cancellationToken) {
        var indexed = 0;
        while (indexed < maxTracks) {
            var batch = await store.ListStaleAsync(Math.Min(BatchSize, maxTracks - indexed), cancellationToken);
            if (batch.Count == 0) break;
            foreach (var track in batch) {
                cancellationToken.ThrowIfCancellationRequested();
                var file = new FileInfo(track.StoragePath);
                if (!file.Exists || file.Length > MaxFileBytes) {
                    await store.MarkUnreadableAsync(track, cancellationToken);
                    continue;
                }
                try {
                    var content = await File.ReadAllTextAsync(file.FullName, cancellationToken);
                    await store.ReplaceAsync(track, WebVttCueParser.Parse(content), file.Length, file.LastWriteTimeUtc, cancellationToken);
                } catch (IOException exception) {
                    logger.LogWarning(exception, "Could not read subtitle track {SubtitleId} for the cue index.", track.SubtitleId);
                    await store.MarkUnreadableAsync(track, cancellationToken);
                }
                indexed++;
            }
        }
        return indexed;
    }
}

/// <summary>Keeps the cue index current in the worker: shortly after startup, then every few minutes.</summary>
public sealed class SubtitleCueIndexWorker(IServiceScopeFactory scopes, ILogger<SubtitleCueIndexWorker> logger) : BackgroundService {
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        try { await Task.Delay(InitialDelay, stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested) {
            try {
                await using var scope = scopes.CreateAsyncScope();
                var count = await scope.ServiceProvider.GetRequiredService<SubtitleCueIndexer>().IndexPendingAsync(5_000, stoppingToken);
                if (count > 0) logger.LogInformation("Indexed {Count} subtitle tracks for moment search.", count);
            } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                break;
            } catch (Exception exception) {
                logger.LogError(exception, "Subtitle cue indexing failed.");
            }
            try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
