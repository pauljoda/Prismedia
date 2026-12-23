using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Resolves the nearest profile along a visible structural path. Descendant files are never rewritten.</summary>
public sealed class EfVisualFilterStore(
    PrismediaDbContext db, ICurrentUserContext user, EfEntityLibraryVisibilityFilter visibility) : IVisualFilterStore {
    #region Types

    private sealed record Owner(Guid Id, string Title, string KindCode, Guid? ParentEntityId) {
        internal EntityKind Kind => KindCode.DecodeAs<EntityKind>();
        internal EntityPictureEditing Picture => EntityKindRegistry.Describe(Kind).PictureEditing;
    }

    #endregion

    #region Actions - Visibility

    private async Task<IQueryable<EntityRow>> VisibleAsync(bool hideNsfw, CancellationToken token, string? kindCode = null) {
        var items = db.Entities.AsNoTracking().Where(row => !row.IsLibraryArchived && row.LifecycleClaimKind == null);
        if (kindCode != null) items = items.Where(row => row.KindCode == kindCode);
        if (await visibility.RequiresCurrentUserVisibilityAsync(token))
            items = visibility.ApplyCurrentUserVisibility(items, kindCode);
        return visibility.ApplyCatalogNsfwVisibility(items, hideNsfw || !user.AllowNsfw);
    }

    #endregion

    #region Actions - Profiles

    // Only parent links the kinds declare are followed. A missing or invisible parent must not
    // silently change the requested profile, expose its title, or allow editing its descendants.
    private static async Task<List<Owner>?> LineageAsync(IQueryable<EntityRow> visible, Guid id, CancellationToken token) {
        var owners = new List<Owner>(3);
        while (true) {
            var owner = await visible.Where(row => row.Id == id)
                .Select(row => new Owner(row.Id, row.Title, row.KindCode, row.ParentEntityId))
                .SingleOrDefaultAsync(token);
            if (owner is null || !owner.Picture.AcceptsProfile ||
                owners.Count > 0 && !owners[^1].Picture.InheritsFrom.Contains(owner.Kind)) return null;
            owners.Add(owner);
            if (owner.ParentEntityId is not { } parentId) return owners;
            id = parentId;
        }
    }

    /// <inheritdoc />
    public async Task<VisualFilterState?> GetAsync(Guid entityId, bool hideNsfw, CancellationToken token) {
        var owners = await LineageAsync(await VisibleAsync(hideNsfw, token), entityId, token);
        if (owners is null) return null;

        var ids = owners.Select(item => item.Id).ToArray();
        var profiles = await db.EntityVisualFilters.AsNoTracking().Where(row => ids.Contains(row.EntityId))
            .ToDictionaryAsync(row => row.EntityId, token);
        VisualFilterProfile? Profile(Owner owner) => profiles.TryGetValue(owner.Id, out var row)
            ? new(owner.Id, owner.Title, owner.KindCode,
                new(row.Shadows, row.Brightness, row.Contrast, row.Saturation, row.Warmth, row.Hue))
            : null;
        var own = Profile(owners[0]);
        var inherited = owners.Skip(1).Select(Profile).FirstOrDefault(p => p != null);
        return new(entityId, user.IsAdmin, own, inherited, own ?? inherited);
    }

    /// <inheritdoc />
    public async Task SetAsync(Guid entityId, VisualFilter? profile, CancellationToken token) {
        if (!user.IsAdmin) throw new UnauthorizedAccessException("Shared picture settings require an administrator.");
        if (profile is not { } value) {
            await db.EntityVisualFilters.Where(row => row.EntityId == entityId).ExecuteDeleteAsync(token);
            return;
        }

        // An explicit whole-profile save is atomic even when two editors create the first override.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO entity_visual_filters (entity_id, shadows, brightness, contrast, saturation, warmth, hue)
            VALUES ({entityId}, {value.Shadows}, {value.Brightness}, {value.Contrast}, {value.Saturation}, {value.Warmth}, {value.Hue})
            ON CONFLICT (entity_id) DO UPDATE SET shadows = EXCLUDED.shadows, brightness = EXCLUDED.brightness,
                contrast = EXCLUDED.contrast, saturation = EXCLUDED.saturation, warmth = EXCLUDED.warmth, hue = EXCLUDED.hue
            """, token);
    }

    #endregion

    #region Actions - Sources

    /// <inheritdoc />
    public async Task<VisualFilterSourcePage?> SourcesAsync(Guid entityId, bool hideNsfw, string? search,
        int offset, int limit, CancellationToken token) {
        var visible = await VisibleAsync(hideNsfw, token);
        var owners = await LineageAsync(visible, entityId, token);
        if (owners is null) return null;
        var owner = owners[0];
        if (owner.Picture.SourceKind is not { } sourceKind) return null;

        var playable = (await VisibleAsync(hideNsfw, token, sourceKind.ToCode())).Where(item => !item.IsWanted &&
            db.EntityFiles.Any(file => file.EntityId == item.Id && file.Role == EntityFileRole.Source && file.Path != ""));

        // Keep both branches keyed by parent, including sources attached directly to a grouped container.
        // UNION ALL is safe because a child has only one structural parent.
        var seasonTitle = owner.Picture.LabelsSources ? owner.Title : null;
        var sources = playable.Where(item => item.ParentEntityId == entityId).Select(item => new {
            item.Id, item.KindCode, item.Title, item.SortOrder, item.SortName,
            SeasonId = (Guid?)null, SeasonTitle = seasonTitle, SeasonSortOrder = (int?)null, SeasonSortName = (string?)null
        });
        if (owner.Picture.SourceGroupKind is { } groupKind) {
            var seasons = await VisibleAsync(hideNsfw, token, groupKind.ToCode());
            var nested = from season in seasons
                where season.ParentEntityId == entityId
                join item in playable on season.Id equals item.ParentEntityId
                select new {
                    item.Id, item.KindCode, item.Title, item.SortOrder, item.SortName,
                    SeasonId = (Guid?)season.Id, SeasonTitle = (string?)season.Title,
                    SeasonSortOrder = season.SortOrder, SeasonSortName = (string?)season.SortName
                };
            sources = sources.Concat(nested);
        }

        if (!string.IsNullOrWhiteSpace(search)) {
            var term = search.Trim().ToLowerInvariant();
            sources = sources.Where(row => row.Title.ToLower().Contains(term) ||
                row.SeasonTitle != null && row.SeasonTitle.ToLower().Contains(term));
        }

        var total = await sources.CountAsync(token);
        if (offset >= total) return new([], total);
        var items = await sources.OrderBy(row => row.SeasonId.HasValue)
            .ThenBy(row => row.SeasonSortOrder).ThenBy(row => row.SeasonSortName).ThenBy(row => row.SeasonId)
            .ThenBy(row => row.SortOrder).ThenBy(row => row.SortName).ThenBy(row => row.Id)
            .Skip(offset).Take(limit)
            .Select(row => new VisualFilterSource(row.Id, row.Title, row.KindCode, row.SeasonTitle, row.SortOrder,
                db.EntityVisualFilters.Any(profile => profile.EntityId == row.Id || profile.EntityId == row.SeasonId)))
            .ToArrayAsync(token);
        return new(items, total);
    }

    #endregion
}
