namespace Prismedia.Domain.Entities;

/// <summary>Photos that may need a decision, by what is open about them.</summary>
public enum PhotoReviewList {
    /// <summary>Photos nobody has reviewed yet.</summary>
    [Code("new")]
    New,

    /// <summary>Photos without any tag.</summary>
    [Code("untagged")]
    Untagged,

    /// <summary>Photos whose date only comes from the file.</summary>
    [Code("no-date")]
    NoDate,

    /// <summary>Photos, other than screenshots, that do not say where they were taken.</summary>
    [Code("no-place")]
    NoPlace,

    /// <summary>Repeated shots of one scene that nobody has compared yet.</summary>
    [Code("similar")]
    Similar,

    /// <summary>Files that hold the same picture and nobody has compared yet.</summary>
    [Code("duplicates")]
    Duplicates,

    /// <summary>Screenshots nobody has looked at and kept.</summary>
    [Code("screenshots")]
    Screenshots,

    /// <summary>Photos that look blurred and nobody has looked at and kept.</summary>
    [Code("blurry")]
    Blurry
}
