using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Maintains the subtitle cue index against the stored WebVTT files.</summary>
public sealed class EfSubtitleCueIndexStore(PrismediaDbContext db, TimeProvider clock) : ISubtitleCueIndexStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<StaleSubtitleTrack>> ListStaleAsync(int limit, CancellationToken cancellationToken) {
        var candidates = await (
            from subtitle in db.EntitySubtitles.AsNoTracking()
            join index in db.SubtitleCueIndexes.AsNoTracking() on subtitle.Id equals index.SubtitleId into indexes
            from index in indexes.DefaultIfEmpty()
            orderby subtitle.CreatedAt, subtitle.Id
            select new { subtitle.Id, subtitle.EntityId, subtitle.StoragePath, subtitle.Language, Index = index })
            .ToListAsync(cancellationToken);
        var stale = new List<StaleSubtitleTrack>();
        foreach (var candidate in candidates) {
            if (stale.Count == limit) break;
            if (candidate.Index is { } index) {
                var file = new FileInfo(candidate.StoragePath);
                var unchanged = file.Exists
                    ? index.SourceLength == file.Length && index.SourceModifiedAt == new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)
                    : index.Unreadable;
                if (unchanged) continue;
            }
            stale.Add(new StaleSubtitleTrack(candidate.Id, candidate.EntityId, candidate.StoragePath, candidate.Language));
        }
        return stale;
    }

    /// <inheritdoc />
    public async Task ReplaceAsync(StaleSubtitleTrack track, IReadOnlyList<SubtitleCue> cues, long sourceLength, DateTimeOffset sourceModifiedAt, CancellationToken cancellationToken) {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SubtitleCues.Where(cue => cue.SubtitleId == track.SubtitleId).ExecuteDeleteAsync(cancellationToken);
        db.SubtitleCues.AddRange(cues.Select(cue => new SubtitleCueRow {
            SubtitleId = track.SubtitleId, Ordinal = cue.Ordinal, EntityId = track.EntityId,
            StartSeconds = cue.StartSeconds, EndSeconds = cue.EndSeconds, Text = cue.Text, Language = track.Language
        }));
        await UpsertIndexAsync(track, sourceLength, new DateTimeOffset(sourceModifiedAt.UtcDateTime, TimeSpan.Zero), cues.Count, unreadable: false, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public async Task MarkUnreadableAsync(StaleSubtitleTrack track, CancellationToken cancellationToken) {
        await db.SubtitleCues.Where(cue => cue.SubtitleId == track.SubtitleId).ExecuteDeleteAsync(cancellationToken);
        await UpsertIndexAsync(track, -1, null, 0, unreadable: true, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public Task<int> CountIndexedAsync(CancellationToken cancellationToken) =>
        db.SubtitleCueIndexes.AsNoTracking().CountAsync(index => index.CueCount > 0, cancellationToken);

    private async Task UpsertIndexAsync(StaleSubtitleTrack track, long length, DateTimeOffset? modified, int count, bool unreadable, CancellationToken cancellationToken) {
        var row = await db.SubtitleCueIndexes.FirstOrDefaultAsync(index => index.SubtitleId == track.SubtitleId, cancellationToken);
        if (row is null) {
            row = new SubtitleCueIndexRow { SubtitleId = track.SubtitleId };
            db.SubtitleCueIndexes.Add(row);
        }
        row.EntityId = track.EntityId;
        row.SourceLength = length;
        row.SourceModifiedAt = modified;
        row.CueCount = count;
        row.Unreadable = unreadable;
        row.IndexedAt = clock.GetUtcNow();
    }
}
