namespace Prismedia.Domain.Entities;

/// <summary>Sets of tiles the photo map is drawn from.</summary>
public enum MapLayer {
    /// <summary>Land, water, and borders.</summary>
    [Code("outlines")]
    Outlines,

    /// <summary>Names of towns.</summary>
    [Code("labels")]
    Labels
}
