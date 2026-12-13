namespace Prismedia.Domain.Entities;

/// <summary>What decides which photos belong to an album.</summary>
public enum PhotoAlbumKind {
    /// <summary>A collection whose photos people choose.</summary>
    [Code("album")]
    Album,

    /// <summary>A collection that follows rules.</summary>
    [Code("smart")]
    Smart,

    /// <summary>A folder that a device backs its photos up to.</summary>
    [Code("device")]
    Device
}
