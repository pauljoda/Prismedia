using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Videos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Videos;

/// <summary>
/// Prepares the next episode's stream-copy timeline while the current one is being watched.
/// </summary>
/// <remarks>
/// A remux playback plan has to wait for an exact whole-file packet walk, which takes many seconds on a
/// large 4K source. The walk is cached durably, so doing it one episode ahead makes the next episode
/// start immediately. Work is queued only after the current episode's own copy has finished, and runs one
/// file at a time at low priority, so it never competes with the stream being watched.
/// </remarks>
public sealed class RemuxTimelineReadAhead : BackgroundService {
    private readonly Channel<Guid> _finishedCopies = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RemuxTimelineReadAhead> _logger;

    /// <summary>Creates the read-ahead worker.</summary>
    /// <param name="scopeFactory">Factory for the scoped database and playback services each item uses.</param>
    /// <param name="logger">Logger for preparation failures.</param>
    public RemuxTimelineReadAhead(IServiceScopeFactory scopeFactory, ILogger<RemuxTimelineReadAhead> logger) {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>Requests preparation of whichever episode follows the given one. Never blocks.</summary>
    /// <param name="entityId">Video whose stream copy is complete.</param>
    public void QueueAfter(Guid entityId) => _finishedCopies.Writer.TryWrite(entityId);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        await foreach (var entityId in _finishedCopies.Reader.ReadAllAsync(stoppingToken)) {
            try {
                await PrepareNextAsync(entityId, stoppingToken);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                _logger.LogWarning(ex, "Could not prepare the episode after {VideoId}.", entityId);
            }
        }
    }

    private async Task PrepareNextAsync(Guid entityId, CancellationToken cancellationToken) {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PrismediaDbContext>();
        if (await FindNextEpisodeAsync(db, entityId, cancellationToken) is not { } nextId) {
            return;
        }

        var source = await scope.ServiceProvider.GetRequiredService<IVideoSourceService>()
            .GetSourceAsync(nextId, cancellationToken);
        if (source is null || source.DirectPlayable) {
            return;
        }

        await scope.ServiceProvider.GetRequiredService<HlsAssetService>()
            .PrepareAsync(source, lowPriority: true, cancellationToken);
    }

    /// <summary>
    /// Finds the episode that follows another in series order, crossing into the next season after a finale.
    /// </summary>
    /// <returns>The next available episode, or null for other kinds and at the end of a series.</returns>
    internal static async Task<Guid?> FindNextEpisodeAsync(
        PrismediaDbContext db,
        Guid entityId,
        CancellationToken cancellationToken) {
        var episodeKind = EntityKind.VideoEpisode.ToCode();
        var current = await db.Entities.AsNoTracking()
            .Where(row => row.Id == entityId && row.KindCode == episodeKind)
            .Select(row => new { row.ParentEntityId, row.SortOrder })
            .SingleOrDefaultAsync(cancellationToken);
        if (current is not { ParentEntityId: { } parentId, SortOrder: { } position }) {
            return null;
        }

        var episodes = db.Entities.AsNoTracking().Where(row => row.KindCode == episodeKind && !row.IsWanted);
        var next = await episodes
            .Where(row => row.ParentEntityId == parentId && row.SortOrder > position)
            .OrderBy(row => row.SortOrder)
            .Select(row => (Guid?)row.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (next is not null) {
            return next;
        }

        var seasonKind = EntityKind.VideoSeason.ToCode();
        var season = await db.Entities.AsNoTracking()
            .Where(row => row.Id == parentId && row.KindCode == seasonKind)
            .Select(row => new { row.ParentEntityId, row.SortOrder })
            .SingleOrDefaultAsync(cancellationToken);
        if (season is not { ParentEntityId: { } seriesId, SortOrder: { } seasonPosition }) {
            return null;
        }

        return await (
            from nextSeason in db.Entities.AsNoTracking()
            where nextSeason.ParentEntityId == seriesId &&
                nextSeason.KindCode == seasonKind &&
                nextSeason.SortOrder > seasonPosition
            join episode in episodes on nextSeason.Id equals episode.ParentEntityId
            orderby nextSeason.SortOrder, episode.SortOrder
            select (Guid?)episode.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
