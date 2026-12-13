using Prismedia.Domain.Entities;

namespace Prismedia.Domain.Media;

/// <summary>
/// When a photo was taken, kept as the wall-clock time at the place it was taken. Photos group and sort by
/// that local time, so a sunset shot abroad stays an evening photo after the trip.
/// </summary>
public sealed record PhotoCaptureTime {
    #region Static Variables

    private static readonly TimeSpan LargestUtcOffset = TimeSpan.FromHours(14);
    private static readonly TimeSpan SatelliteClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Offsets in use that are not whole hours, in minutes from UTC.</summary>
    private static readonly int[] PartialHourOffsets = [-570, -210, -150, 210, 270, 330, 345, 390, 525, 570, 630, 765, 825];

    /// <summary>Older than any photograph, so an earlier date means the camera's clock was never set.</summary>
    private const int EarliestYear = 1826;

    #endregion

    #region Variables

    /// <summary>Wall-clock time where the photo was taken, without a time zone.</summary>
    public DateTime Local { get; }

    /// <summary>Offset of <see cref="Local"/> from UTC in minutes, or null when the file does not say.</summary>
    public int? UtcOffsetMinutes { get; }

    /// <summary>Where the date came from.</summary>
    public PhotoDateSource Source { get; }

    #endregion

    #region Constructors

    /// <summary>Restores a stored capture time.</summary>
    public PhotoCaptureTime(DateTime local, int? utcOffsetMinutes, PhotoDateSource source) {
        Local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        UtcOffsetMinutes = utcOffsetMinutes;
        Source = source;
    }

    #endregion

    #region Actions - Reading

    /// <summary>
    /// Builds a capture time from the local time a camera wrote, or null when that time is a placeholder.
    /// </summary>
    /// <param name="local">Wall-clock time recorded by the camera.</param>
    /// <param name="utcOffset">Recorded offset from UTC, ignored when no time zone could have it.</param>
    public static PhotoCaptureTime? Recorded(DateTime local, TimeSpan? utcOffset) =>
        local.Year < EarliestYear
            ? null
            : new PhotoCaptureTime(
                local,
                utcOffset is { } offset && offset.Duration() <= LargestUtcOffset ? (int)offset.TotalMinutes : null,
                PhotoDateSource.Embedded);

    /// <summary>Builds a capture time from a known instant, shown in the zone its offset names.</summary>
    /// <param name="instant">Moment the photo was taken.</param>
    /// <param name="source">Where the moment came from.</param>
    public static PhotoCaptureTime At(DateTimeOffset instant, PhotoDateSource source) =>
        new(instant.DateTime, (int)instant.Offset.TotalMinutes, source);

    /// <summary>
    /// Works out the offset between a camera's local time and the satellite time stored beside it. Cameras
    /// without a time-zone tag often still record both. Returns null when the two clocks disagree by
    /// something other than a time zone, such as a camera clock that was never set.
    /// </summary>
    /// <param name="local">Wall-clock time recorded by the camera.</param>
    /// <param name="satelliteUtc">UTC time recorded from the location fix.</param>
    public static TimeSpan? OffsetBetween(DateTime local, DateTime satelliteUtc) {
        var difference = local - satelliteUtc;
        var wholeHours = TimeSpan.FromHours(Math.Round(difference.TotalHours));
        var offset = PartialHourOffsets
            .Select(minutes => TimeSpan.FromMinutes(minutes))
            .Prepend(wholeHours)
            .MinBy(candidate => (difference - candidate).Duration());
        return offset.Duration() <= LargestUtcOffset && (difference - offset).Duration() <= SatelliteClockTolerance
            ? offset
            : null;
    }

    #endregion
}
