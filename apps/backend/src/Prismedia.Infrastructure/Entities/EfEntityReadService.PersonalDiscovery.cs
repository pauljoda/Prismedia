using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

public sealed partial class EfEntityReadService : IPersonalDiscoveryReader {
    private const int DiscoveryShelfSize = 12;
    private const int DiscoverySeedLimit = 6;
    private static readonly string[] DiscoverySources = [
        EntityKind.MusicArtist.ToCode(), EntityKind.BookAuthor.ToCode(), EntityKind.Person.ToCode(),
        EntityKind.Studio.ToCode(), EntityKind.Tag.ToCode()
    ];
    private static readonly string[] DiscoveryLinks = [
        RelationshipKind.Cast.ToCode(), RelationshipKind.Credits.ToCode(),
        RelationshipKind.Tags.ToCode(), RelationshipKind.Studio.ToCode()
    ];

    /// <inheritdoc />
    public async Task<PersonalDiscovery> DiscoverAsync(bool hideNsfw, CancellationToken cancellationToken) {
        var viewer = CurrentUserId;
        if (viewer == Guid.Empty) return new([]);

        // Apply the same access, hierarchy, collection and content filters to the reasons as to the results.
        var catalog = await FilterEntitiesAsync(new EntityListQuery { HideNsfw = hideNsfw }, cancellationToken);
        var visible = catalog.Query;
        var opinions = _db.UserEntityStates.AsNoTracking().Where(state => state.UserId == viewer);
        var seeds = from state in opinions
                    join entity in visible on state.EntityId equals entity.Id
                    where state.IsFavorite || state.RatingValue >= 4
                    orderby state.IsFavorite descending, state.FavoritedAt != null descending,
                        state.FavoritedAt descending, state.RatingValue descending, entity.Id
                    select entity;
        var creators = await seeds.Where(entity => DiscoverySources.Contains(entity.KindCode))
            .Take(DiscoverySeedLimit).ToArrayAsync(cancellationToken);
        var liked = await seeds.Where(entity => !DiscoverySources.Contains(entity.KindCode))
            .Take(DiscoverySeedLimit).ToArrayAsync(cancellationToken);
        if (creators.Length == 0 && liked.Length == 0) return new([]);

        var titles = await _sourceOwnershipFilter.ApplyFilterAsync(
            visible.Where(entity => !DiscoverySources.Contains(entity.KindCode)), true, cancellationToken);
        var unseen = titles.Where(entity => !opinions.Any(state => state.EntityId == entity.Id &&
            (state.IsFavorite || state.RatingValue != null || state.CompletionCount > 0 || state.CompletedAt != null)));
        var shelves = new List<(string Title, EntityRow[] Rows)>();
        var links = _db.EntityRelationshipLinks.AsNoTracking()
            .Where(link => DiscoveryLinks.Contains(link.RelationshipCode));

        // Authors and artists can own structural children. People, tags and studios have inbound links.
        Guid[] fromCreator = [];
        if (creators.Length > 0) {
            var creatorIds = creators.Select(entity => entity.Id).ToArray();
            var related = await unseen.Where(entity =>
                    (entity.ParentEntityId != null && creatorIds.Contains(entity.ParentEntityId.Value)) ||
                    links.Any(link => link.EntityId == entity.Id && creatorIds.Contains(link.TargetEntityId)))
                .OrderByDescending(entity => entity.CreatedAt).ThenBy(entity => entity.Id)
                .Take(DiscoverySeedLimit * DiscoveryShelfSize).ToArrayAsync(cancellationToken);
            var ids = related.Select(entity => entity.Id).ToArray();
            var credits = await links.Where(link => ids.Contains(link.EntityId) && creatorIds.Contains(link.TargetEntityId))
                .Select(link => new { link.EntityId, link.TargetEntityId }).ToArrayAsync(cancellationToken);
            foreach (var creator in creators) {
                var works = related.Where(row => row.ParentEntityId == creator.Id ||
                        credits.Any(link => link.TargetEntityId == creator.Id && link.EntityId == row.Id))
                    .Take(DiscoveryShelfSize).ToArray();
                if (works.Length == 0) continue;
                fromCreator = works.Select(row => row.Id).ToArray();
                shelves.Add(($"More from {creator.Title}", works));
                break;
            }
        }

        if (liked.Length > 0) {
            var seedIds = liked.Select(row => row.Id).ToArray();
            var interests = await links.Where(link => seedIds.Contains(link.EntityId) &&
                    visible.Any(subject => subject.Id == link.TargetEntityId))
                .Select(link => new { link.EntityId, link.TargetEntityId }).Distinct().ToArrayAsync(cancellationToken);
            // Bound both the seed set and the work per seed. Count a shared credit once across multiple roles.
            foreach (var seed in liked) {
                var shared = interests.Where(edge => edge.EntityId == seed.Id).Select(edge => edge.TargetEntityId).Order().Take(64).ToArray();
                if (shared.Length == 0) continue;
                // Score each candidate once, even when a popular tag matches most of the library.
                var scores = links.Where(edge => shared.Contains(edge.TargetEntityId))
                    .GroupBy(edge => edge.EntityId)
                    .Select(group => new {
                        EntityId = group.Key,
                        Count = group.Select(edge => edge.TargetEntityId).Distinct().Count()
                    });
                var suggestions = await (
                    from score in scores
                    join row in unseen on score.EntityId equals row.Id
                    where !fromCreator.Contains(row.Id)
                    orderby score.Count descending, row.KindCode == seed.KindCode descending,
                        row.CreatedAt descending, row.Id
                    select row).Take(DiscoveryShelfSize).ToArrayAsync(cancellationToken);
                if (suggestions.Length == 0) continue;
                shelves.Insert(0, ($"Because you liked {seed.Title}", suggestions));
                break;
            }
        }

        var cutoff = DateTimeOffset.UtcNow.AddDays(-30);
        var rediscover = await (
            from state in opinions
            join entity in titles on state.EntityId equals entity.Id
            where state.IsFavorite && (state.FavoritedAt == null || state.FavoritedAt < cutoff)
                && (state.LastActiveAt == null || state.LastActiveAt < cutoff)
                && (state.LastAccessedAt == null || state.LastAccessedAt < cutoff)
                && (state.ProgressUpdatedAt == null || state.ProgressUpdatedAt < cutoff)
            orderby state.LastActiveAt ?? state.LastAccessedAt ?? state.FavoritedAt ?? state.UpdatedAt, entity.Id
            select entity).Take(DiscoveryShelfSize).ToArrayAsync(cancellationToken);
        if (rediscover.Length > 0) shelves.Add(("Rediscover", rediscover));
        if (shelves.Count == 0) return new([]);

        var results = await ProjectThumbnailsAsync(
            shelves.SelectMany(shelf => shelf.Rows).ToArray(), hideNsfw, catalog.EnforceLibraryVisibility,
            cancellationToken, projectionMode: ThumbnailProjectionMode.Compact);
        var byId = results.ToDictionary(item => item.Id);
        return new(shelves.Select(shelf => new PersonalDiscoveryShelf(shelf.Title,
            shelf.Rows.Where(row => byId.ContainsKey(row.Id)).Select(row => byId[row.Id]).ToArray()))
            .Where(shelf => shelf.Items.Count > 0).ToArray());
    }
}
