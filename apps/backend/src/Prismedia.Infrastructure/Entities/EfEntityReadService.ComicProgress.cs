using Microsoft.EntityFrameworkCore;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class EfEntityReadService {
    /// <summary>
    /// Comic readers save a page on the installment. Build the volume or series cursor from those
    /// same records, including reads made before the parent had a cursor and chapters moved since.
    /// A newer explicit action on the container (for example Mark read) takes precedence.
    /// </summary>
    private async Task<EntityCard> EnrichComicProgressAsync(
        EntityCard card,
        EntityRow[] visibleChildren,
        bool hideNsfw,
        bool enforceLibraryVisibility,
        CancellationToken cancellationToken) {
        // Keep direct releases first, then each visible volume in child order. Use the complete
        // parent list, even when the detail response only includes one page of thumbnails.
        var parents = visibleChildren
            .Where(row => !row.IsLibraryArchived && row.KindCode == EntityKind.ComicVolume.ToCode())
            .Select(row => row.Id)
            .Prepend(card.Id)
            .ToArray();
        var chapters = VisibleChildrenQuery(parents.ToHashSet(), enforceLibraryVisibility, hideNsfw)
            .Where(row => row.KindCode == EntityKind.ComicInstallment.ToCode() && !row.IsWanted &&
                _db.EntityFiles.Any(file => file.EntityId == row.Id && file.Role == EntityFileRole.Source) &&
                _db.EntityPageManifests.Any(manifest => manifest.EntityId == row.Id));
        var reading = _db.UserEntityStates.AsNoTracking()
            .Where(row => row.UserId == CurrentUserId &&
                (row.ProgressCurrentEntityId == row.EntityId || row.ProgressCompletedAt != null));
        var rows = await (
            from chapter in chapters
            join state in reading on chapter.Id equals state.EntityId into states
            from state in states.DefaultIfEmpty()
            orderby chapter.SortOrder, chapter.Title, chapter.Id
            select new {
                chapter.Id,
                ParentId = chapter.ParentEntityId!.Value,
                UpdatedAt = state == null ? (DateTimeOffset?)null : state.ProgressUpdatedAt ?? state.ProgressCompletedAt ?? state.UpdatedAt,
                CompletedAt = state == null ? null : state.ProgressCompletedAt,
                Index = state == null ? 0 : state.ProgressIndex,
                Consumed = state == null ? 0 : state.ProgressConsumedCount,
                Total = state == null ? 0 : state.ProgressTotal
            }).ToArrayAsync(cancellationToken);

        var grouped = rows.ToLookup(row => row.ParentId);
        var ordered = parents.SelectMany(parent => grouped[parent]).ToArray();
        var latest = ordered.MaxBy(row => row.UpdatedAt);
        var saved = card.Capabilities.OfType<ProgressCapability>().SingleOrDefault();
        if (saved?.UpdatedAt is { } savedAt && (latest?.UpdatedAt is null || savedAt >= latest.UpdatedAt) &&
            (saved.CurrentEntityId is null || ordered.Any(row => row.Id == saved.CurrentEntityId))) {
            return card;
        }
        if (latest?.UpdatedAt is null) {
            return saved?.CurrentEntityId is null ? card : RemoveProgress(card);
        }

        // Finish a chapter to advance, wrapping past the end only to fill previously skipped gaps.
        // A completed scope keeps the final cursor so Re-read can explicitly start from the first.
        var index = Array.IndexOf(ordered, latest);
        var completed = ordered.Count(row => row.CompletedAt is not null);
        if (latest.CompletedAt is not null && completed < ordered.Length) {
            do {
                index = (index + 1) % ordered.Length;
            } while (ordered[index].CompletedAt is not null);
        }
        var coverage = ordered.Sum(row => {
            if (row.CompletedAt is not null) return 1d;
            if (row.Total <= 0) return 0d;
            var pages = CapabilityProgress.RestoreConsumedCount(
                row.Id, row.Index, row.Total, row.CompletedAt, row.Consumed);
            return Math.Clamp((double)pages / row.Total, 0, 1);
        });
        var progress = new ProgressCapability(
            ordered[index].Id,
            ProgressUnit.Item,
            index,
            ordered.Length,
            Mode: null,
            CompletedAt: completed == ordered.Length ? latest.CompletedAt : null,
            UpdatedAt: latest.UpdatedAt,
            ConsumedCount: completed,
            ConsumedTotal: ordered.Length,
            ConsumedPercent: coverage / ordered.Length);
        return ReplaceProgress(card, progress);
    }
}
