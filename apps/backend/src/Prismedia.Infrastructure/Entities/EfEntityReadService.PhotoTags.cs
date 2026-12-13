using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Tag reads for photos, over the same photos the timeline shows.</summary>
public sealed partial class EfEntityReadService : IPhotoTagReader {
    private static readonly string TagKindCode = EntityKind.Tag.ToCode();
    private static readonly string TagLinkCode = RelationshipKind.Tags.ToCode();

    private IQueryable<EntityRelationshipLinkRow> PhotoTagLinks =>
        _db.EntityRelationshipLinks.AsNoTracking().Where(link => link.RelationshipCode == TagLinkCode);

    /// <inheritdoc />
    public async Task<PhotoTagsResponse> GetTagsAsync(PhotoQuery query, CancellationToken cancellationToken) {
        var photos = (await FilterPhotosAsync(query, cancellationToken)).Query;
        var tags = ApplyNsfwVisibility(
            _db.Entities.AsNoTracking().Where(tag => tag.KindCode == TagKindCode),
            query.HideNsfw);
        var counts = await (
                from link in PhotoTagLinks
                join photo in photos on link.EntityId equals photo.Id
                join tag in tags on link.TargetEntityId equals tag.Id
                group link by new { tag.Id, tag.Title } into used
                select new { used.Key.Id, used.Key.Title, Count = used.Count() })
            .ToArrayAsync(cancellationToken);
        var total = await photos.CountAsync(cancellationToken);
        var untagged = await photos.CountAsync(
            photo => !PhotoTagLinks.Any(link => link.EntityId == photo.Id),
            cancellationToken);

        return new PhotoTagsResponse(
            counts
                .OrderByDescending(tag => tag.Count)
                .ThenBy(tag => tag.Title, StringComparer.OrdinalIgnoreCase)
                .Select(tag => new PhotoTag(tag.Id, tag.Title, tag.Count))
                .ToArray(),
            untagged,
            total);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> GetTagNamesAsync(
        IReadOnlyCollection<Guid> photoIds,
        CancellationToken cancellationToken) {
        var imageCode = EntityKind.Image.ToCode();
        var photos = await _db.Entities.AsNoTracking()
            .Where(photo => photoIds.Contains(photo.Id) && photo.KindCode == imageCode)
            .Select(photo => photo.Id)
            .ToArrayAsync(cancellationToken);
        var names = await (
                from link in PhotoTagLinks
                where photos.Contains(link.EntityId)
                join tag in _db.Entities.AsNoTracking() on link.TargetEntityId equals tag.Id
                orderby link.SortOrder, tag.Title
                select new { link.EntityId, tag.Title })
            .ToArrayAsync(cancellationToken);
        var byPhoto = names.ToLookup(name => name.EntityId, name => name.Title);
        return photos.ToDictionary(id => id, id => (IReadOnlyList<string>)byPhoto[id].ToArray());
    }
}
