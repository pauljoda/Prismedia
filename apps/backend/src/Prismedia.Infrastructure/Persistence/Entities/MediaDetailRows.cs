using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Persistence.Entities;

public sealed class VideoSeriesDetailRow {
    public Guid EntityId { get; set; }
    public string? Status { get; set; }
}

public sealed class GalleryDetailRow {
    public Guid EntityId { get; set; }
    public GalleryType GalleryType { get; set; } = GalleryType.Virtual;
    public Guid? CoverImageEntityId { get; set; }
    /// <summary>Explicit grouping survives automatic collapse of single-image folders.</summary>
    public bool PreserveContainer { get; set; }
}

public sealed class BookDetailRow {
    public Guid EntityId { get; set; }
    public BookType BookType { get; set; } = BookType.Book;
    public BookFormat Format { get; set; } = BookFormat.Epub;

    /// <summary>
    /// Provenance tier of the owned payload (web/retail/unknown), captured at acquisition import. The format
    /// half of the owned quality is derived from <see cref="Format"/> (never stored), so the live owned quality
    /// is <c>(SourceTier, BookQualityRank.TierFor(Format))</c>. Unknown for scanned-in books with no acquisition.
    /// </summary>
    public BookSourceTier SourceTier { get; set; } = BookSourceTier.Unknown;

    /// <summary>Known page count for a fixed-layout book, or a rollup from chapter metadata.</summary>
    public int? PageCount { get; set; }
}

public sealed class BookChapterDetailRow {
    public Guid EntityId { get; set; }

    /// <summary>Known page count for this navigation chapter when supplied by its source metadata.</summary>
    public int? PageCount { get; set; }
}

/// <summary>Persistence details owned by one serialized-comic title or run.</summary>
public sealed class ComicSeriesDetailRow {
    /// <summary>Owning comic-series Entity identifier.</summary>
    public Guid EntityId { get; set; }

    /// <summary>Optional provider status such as releasing, completed, or cancelled.</summary>
    public string? Status { get; set; }
}

/// <summary>Persistence details owned by one independently released comic installment.</summary>
public sealed class ComicInstallmentDetailRow {
    /// <summary>Owning comic-installment Entity identifier.</summary>
    public Guid EntityId { get; set; }

    /// <summary>Canonical released-work subtype.</summary>
    public ComicInstallmentKind InstallmentKind { get; set; }

    /// <summary>Exact number of page resources currently present in the installment manifest.</summary>
    public int PageCount { get; set; }
}

public sealed class AudioTrackDetailRow {
    public Guid EntityId { get; set; }
    public string? EmbeddedArtist { get; set; }
    public string? EmbeddedAlbum { get; set; }

    /// <summary>
    /// Label of the album section (disc) this track belongs to, e.g. "Disc 1". Null when
    /// the album has no sections. Track ordering within a section restarts per section.
    /// </summary>
    public string? SectionLabel { get; set; }

    /// <summary>Zero-based ordinal of the track's section within the album.</summary>
    public int SectionOrder { get; set; }

    /// <summary>Embedded title tag of the file, when the container declares one.</summary>
    public string? EmbeddedTitle { get; set; }

    /// <summary>Embedded track-number tag of the file, when the container declares a usable one.</summary>
    public int? EmbeddedTrackNumber { get; set; }

    /// <summary>
    /// When the probe last recorded the file's tags and which embedded chapters are untitled. Null for a
    /// track probed before those facts were recorded; the startup backfill probes it once more.
    /// </summary>
    public DateTimeOffset? TagsRecordedAt { get; set; }
}

/// <summary>
/// What the camera recorded about one image, read from its source file. A row exists for every image that has
/// been read, including those that turned out to hold nothing.
/// </summary>
public sealed class ImageDetailRow {
    /// <summary>Owning image Entity identifier.</summary>
    public Guid EntityId { get; set; }

    /// <summary>Wall-clock time where the photo was taken, without a time zone. Photos sort by it.</summary>
    public DateTime? TakenAtLocal { get; set; }

    /// <summary>Offset of <see cref="TakenAtLocal"/> from UTC in minutes, when known.</summary>
    public int? UtcOffsetMinutes { get; set; }

    /// <summary>Whether the date was recorded by the camera or stands in from the file.</summary>
    public PhotoDateSource? DateSource { get; set; }

    public string? CameraMake { get; set; }
    public string? CameraModel { get; set; }
    public string? LensModel { get; set; }

    /// <summary>Aperture as an f-number.</summary>
    public double? Aperture { get; set; }

    public double? ExposureSeconds { get; set; }
    public int? Iso { get; set; }
    public double? FocalLengthMm { get; set; }
    public double? FocalLength35Mm { get; set; }

    /// <summary>Degrees north of the equator; set together with <see cref="Longitude"/>.</summary>
    public double? Latitude { get; set; }

    /// <summary>Degrees east of Greenwich; set together with <see cref="Latitude"/>.</summary>
    public double? Longitude { get; set; }

    public double? AltitudeMeters { get; set; }

    /// <summary>True when a person entered the place, which then stays when the file is read again.</summary>
    public bool IsPlaceManual { get; set; }

    /// <summary>True when the file is a capture of a screen.</summary>
    public bool IsScreenshot { get; set; }

    /// <summary>
    /// Version of the reader that filled this row. Zero marks a file that changed on disk. Anything below the
    /// current version is read again.
    /// </summary>
    public int ReaderVersion { get; set; }

    public DateTimeOffset ReadAt { get; set; }
}

/// <summary>What a person decided about a photo while reviewing. Kept apart from what jobs write.</summary>
public sealed class PhotoReviewRow {
    /// <summary>Owning image Entity identifier.</summary>
    public Guid EntityId { get; set; }

    /// <summary>When someone looked at the photo and kept it, which settles suggestions about it.</summary>
    public DateTimeOffset? KeptAt { get; set; }

    /// <summary>When someone compared the photo with others like it.</summary>
    public DateTimeOffset? ComparedAt { get; set; }
}

/// <summary>Days of a trip that a person does not want suggested as an album.</summary>
public sealed class PhotoTripDismissalRow {
    /// <summary>Who dismissed the trip.</summary>
    public Guid UserId { get; set; }

    /// <summary>First day of the trip.</summary>
    public DateOnly FirstDay { get; set; }

    /// <summary>Last day of the trip.</summary>
    public DateOnly LastDay { get; set; }
}

/// <summary>What a person calls the trip on these days.</summary>
public sealed class PhotoTripNameRow {
    /// <summary>Who named the trip.</summary>
    public Guid UserId { get; set; }

    /// <summary>First day of the trip.</summary>
    public DateOnly FirstDay { get; set; }

    /// <summary>Last day of the trip.</summary>
    public DateOnly LastDay { get; set; }

    /// <summary>Name that stands in for the one made from the places visited.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>What a town is called here instead of the name that ships with the server.</summary>
public sealed class TownNameRow {
    /// <summary>Country of the town.</summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>First division of the country, or empty when unknown.</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>Name that ships with the server.</summary>
    public string Town { get; set; } = string.Empty;

    /// <summary>Name a person gave.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>What was measured from a photo's thumbnail.</summary>
public sealed class PhotoAnalysisRow {
    /// <summary>Owning image Entity identifier.</summary>
    public Guid EntityId { get; set; }

    /// <summary>Stored <see cref="Domain.Media.PhotoSignature"/>; null when the picture could not be read.</summary>
    public byte[]? Signature { get; set; }

    /// <summary>Crispness from 0 to 100; null when there is too little detail to judge.</summary>
    public int? Sharpness { get; set; }

    /// <summary>Version of the analyzer that filled this row. Anything below the current one is measured again.</summary>
    public int AnalyzerVersion { get; set; }

    public DateTimeOffset AnalyzedAt { get; set; }
}
