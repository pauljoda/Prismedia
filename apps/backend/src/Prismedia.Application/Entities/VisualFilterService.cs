using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Application.Entities;

/// <summary>Visibility-scoped storage for non-destructive visual adjustments.</summary>
public interface IVisualFilterStore {
    /// <summary>Resolve a visible supported item, returning null for hidden or unsupported targets.</summary>
    Task<VisualFilterState?> GetAsync(Guid entityId, bool hideNsfw, CancellationToken token);

    /// <summary>Set the item's complete profile, or clear only this override when the profile is null.</summary>
    Task SetAsync(Guid entityId, VisualFilter? profile, CancellationToken token);

    /// <summary>Page through usable descendants within the visible scope, without starting playback.</summary>
    Task<VisualFilterSourcePage?> SourcesAsync(Guid entityId, bool hideNsfw, string? search,
        int offset, int limit, CancellationToken token);
}

/// <summary>Applies shared library adjustments to the explicitly chosen item, never to the preview source.</summary>
public sealed class VisualFilterService(IVisualFilterStore store, ICurrentUserContext user) {
    /// <summary>Replace a complete adjustment or restore inheritance and return the fresh effective picture.</summary>
    public async Task<VisualFilterState?> SetAsync(Guid entityId, VisualFilterAdjustments? adjustments,
        bool hideNsfw, CancellationToken token) {
        if (!user.IsAdmin) throw new UnauthorizedAccessException("Editing shared picture settings requires an administrator.");
        VisualFilter? profile = adjustments is null ? null : new VisualFilter(
            adjustments.Shadows, adjustments.Brightness, adjustments.Contrast, adjustments.Saturation, adjustments.Warmth, adjustments.Hue);
        var state = await store.GetAsync(entityId, hideNsfw, token);
        if (state is null || !state.CanEdit) return null;
        await store.SetAsync(entityId, profile, token);
        return await store.GetAsync(entityId, hideNsfw, token);
    }
}
