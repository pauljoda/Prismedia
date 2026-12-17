using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Entities;

/// <summary>
/// A complete, non-destructive picture adjustment. Hue is measured in degrees from -180 to 180.
/// The other sliders range from -100 to 100. Zero is neutral for every control.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VisualFilterAdjustments(
    [property: JsonRequired] int Shadows,
    [property: JsonRequired] int Brightness,
    [property: JsonRequired] int Contrast,
    [property: JsonRequired] int Saturation,
    [property: JsonRequired] int Warmth,
    [property: JsonRequired] int Hue);

/// <summary>One saved picture adjustment and its owning library item.</summary>
public sealed record VisualFilterProfile(Guid EntityId, string Title, string Kind, VisualFilterAdjustments Adjustments);

/// <summary>
/// Picture settings for an item, including the parent fallback even when overridden locally.
/// A saved all-zero profile explicitly displays the original picture. Delete it to inherit.
/// </summary>
public sealed record VisualFilterState(
    Guid EntityId, bool CanEdit, VisualFilterProfile? Own, VisualFilterProfile? Inherited, VisualFilterProfile? Effective);

/// <summary>A playable descendant. HasOverride includes any closer profile between the editor and the source.</summary>
public sealed record VisualFilterSource(
    Guid EntityId, string Title, string Kind, string? SeasonTitle, int? SortOrder, bool HasOverride);

/// <summary>One page and the total number of matching, visible preview sources.</summary>
public sealed record VisualFilterSourcePage(IReadOnlyList<VisualFilterSource> Items, int Total);
