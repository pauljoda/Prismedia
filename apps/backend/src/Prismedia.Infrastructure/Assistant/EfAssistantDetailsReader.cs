using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Reads the stored details an administrator may correct. Callers check visibility first.</summary>
public sealed class EfAssistantDetailsReader(PrismediaDbContext db) : IAssistantDetailsReader {
    private static readonly string TagsCode = RelationshipKind.Tags.ToCode();

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantStoredDetails>> ReadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) {
        var entities = await db.Entities.AsNoTracking().Where(entity => ids.Contains(entity.Id))
            .Select(entity => new { entity.Id, entity.KindCode, entity.Title }).ToArrayAsync(cancellationToken);
        var descriptions = await db.EntityDescriptions.AsNoTracking().Where(row => ids.Contains(row.EntityId))
            .ToDictionaryAsync(row => row.EntityId, row => row.Value, cancellationToken);
        var dates = (await db.EntityDates.AsNoTracking().Where(row => ids.Contains(row.EntityId))
            .Select(row => new { row.EntityId, row.Code, row.Value }).ToArrayAsync(cancellationToken)).ToLookup(row => row.EntityId);
        var tags = (await (
            from link in db.EntityRelationshipLinks.AsNoTracking()
            where ids.Contains(link.EntityId) && link.RelationshipCode == TagsCode
            join tag in db.Entities.AsNoTracking() on link.TargetEntityId equals tag.Id
            orderby link.SortOrder, tag.Id
            select new { link.EntityId, tag.Title }).ToArrayAsync(cancellationToken)).ToLookup(row => row.EntityId, row => row.Title);
        return entities.Select(entity => new AssistantStoredDetails(entity.Id, entity.KindCode, entity.Title, descriptions.GetValueOrDefault(entity.Id),
            dates[entity.Id].ToDictionary(row => row.Code, row => row.Value), tags[entity.Id].ToArray())).ToArray();
    }
}
