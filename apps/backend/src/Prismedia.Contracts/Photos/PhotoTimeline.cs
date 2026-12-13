using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;

namespace Prismedia.Contracts.Photos;

/// <summary>Photos to include in a timeline. Unset filters include everything the viewer may see.</summary>
public sealed record PhotoQuery {
    /// <summary>Text the photo's title must contain.</summary>
    public string? Query { get; init; }

    /// <summary>Withholds NSFW photos because of the viewer's privacy setting.</summary>
    public bool HideNsfw { get; init; }

    /// <summary>When true, only the viewer's favorites.</summary>
    public bool? Favorite { get; init; }

    /// <summary>When set, only organized (true) or unorganized (false) photos.</summary>
    public bool? Organized { get; init; }

    /// <summary>Inclusive minimum rating; excludes unrated photos.</summary>
    public int? RatingMin { get; init; }

    /// <summary>Inclusive maximum rating; excludes unrated photos.</summary>
    public int? RatingMax { get; init; }

    /// <summary>When true, only photos the viewer has not rated.</summary>
    public bool? Unrated { get; init; }

    /// <summary>When set, only NSFW (true) or only other (false) photos, within what privacy allows.</summary>
    public bool? Nsfw { get; init; }

    /// <summary>When set, only photos stored in this library.</summary>
    public Guid? LibraryRootId { get; init; }

    /// <summary>Only photos that have every one of these tags.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>When true, only photos without any tag.</summary>
    public bool Untagged { get; init; }

    /// <summary>When set, only photos in this album, if the viewer may open it.</summary>
    public Guid? AlbumId { get; init; }

    /// <summary>When set, only these photos.</summary>
    public IReadOnlyList<Guid>? PhotoIds { get; init; }

    /// <summary>Photos to leave out.</summary>
    public IReadOnlyList<Guid> ExcludedPhotoIds { get; init; } = [];

    /// <summary>When set, only photos taken on or after this day.</summary>
    public DateOnly? TakenFrom { get; init; }

    /// <summary>When set, only photos taken on or before this day.</summary>
    public DateOnly? TakenTo { get; init; }

    /// <summary>When set, only photos taken inside this area.</summary>
    public GeoArea? Area { get; init; }

    /// <summary>When set, only photos with (true) or without (false) a place.</summary>
    public bool? IsPlaced { get; init; }

    /// <summary>When set, only photos in this review list.</summary>
    public PhotoReviewList? ReviewList { get; init; }
}

/// <summary>
/// Every matching photo's place in the timeline, newest day first. It carries only what a client needs to
/// lay out the whole timeline; the photos themselves are read in pages that follow the same order.
/// </summary>
/// <param name="Days">Days that have photos. Photos without a date come last, in one day without a date.</param>
/// <param name="TotalCount">Number of matching photos.</param>
public sealed record PhotoTimelineResponse(IReadOnlyList<PhotoTimelineDay> Days, int TotalCount);

/// <summary>One day in the timeline.</summary>
/// <param name="Date">Calendar day where the photos were taken, or null for photos without a date.</param>
/// <param name="Shapes">
/// Each photo's width as a percentage of its height, newest photo first. A photo whose size is unknown is square.
/// </param>
public sealed record PhotoTimelineDay(DateOnly? Date, IReadOnlyList<int> Shapes);

/// <summary>A run of photos in timeline order.</summary>
/// <param name="Items">Photos starting at the requested position.</param>
/// <param name="TotalCount">Number of matching photos; a change means the timeline is out of date.</param>
public sealed record PhotoPageResponse(IReadOnlyList<EntityThumbnail> Items, int TotalCount);

/// <summary>Cover photos for individual days.</summary>
/// <param name="Covers">One cover for each requested day that has photos, newest day first.</param>
public sealed record PhotoDayCoversResponse(IReadOnlyList<PhotoDayCover> Covers);

/// <summary>The photo that represents a day: a favorite first, then the highest rated, then the latest.</summary>
/// <param name="Date">Calendar day the photo was taken.</param>
/// <param name="Photo">The chosen photo.</param>
public sealed record PhotoDayCover(DateOnly Date, EntityThumbnail Photo);
