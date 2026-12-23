using Microsoft.EntityFrameworkCore;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Consumption;

/// <summary>Decides which entities activity may be reported for, and finds their covers. Shared by statistics and reviews.</summary>
internal sealed class ConsumptionEntityReader(PrismediaDbContext db, EfEntityLibraryVisibilityFilter libraryVisibility) {
    #region Actions - Reading

    /// <summary>Entities the signed-in viewer may see in their own activity.</summary>
    internal async Task<IQueryable<EntityRow>> VisibleAsync(bool hideNsfw, CancellationToken cancellationToken) =>
        Visible(hideNsfw, await libraryVisibility.RequiresCurrentUserVisibilityAsync(cancellationToken));

    /// <summary>Entities visible under an already resolved library scope.</summary>
    internal IQueryable<EntityRow> Visible(bool hideNsfw, bool enforceLibraryVisibility, bool includeArchived = true) {
        var all = db.Entities.AsNoTracking();
        // Removal from the current library must not erase the viewer's historical activity totals.
        var entities = EntityCatalogQueryPolicy.Apply(all, all, EntityCatalogSurface.Statistics, includeArchived: includeArchived);
        if (enforceLibraryVisibility) {
            entities = libraryVisibility.ApplyCurrentUserVisibility(entities);
        }
        return libraryVisibility.ApplyCatalogNsfwVisibility(entities, hideNsfw);
    }

    /// <summary>Cover asset paths of the entities that have one.</summary>
    internal async Task<IReadOnlyDictionary<Guid, string>> LoadCoverPathsAsync(
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken cancellationToken) {
        if (entityIds.Count == 0) {
            return new Dictionary<Guid, string>();
        }
        var files = await db.EntityFiles.AsNoTracking()
            .Where(file => entityIds.Contains(file.EntityId))
            .Where(file => EntityCoverSelection.CoverRoles.Contains(file.Role))
            .ToArrayAsync(cancellationToken);
        return files.GroupBy(file => file.EntityId)
            .Select(group => new { EntityId = group.Key, File = EntityCoverSelection.Select(group) })
            .Where(item => item.File is not null)
            .ToDictionary(item => item.EntityId, item => item.File!.Path);
    }

    #endregion
}
