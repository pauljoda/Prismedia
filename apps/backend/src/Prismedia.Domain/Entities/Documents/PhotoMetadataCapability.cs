using Prismedia.Domain.Entities;

namespace Prismedia.Contracts.Entities;

/// <summary>What the camera recorded about an image, with nulls for anything the file does not hold.</summary>
/// <param name="TakenAt">Wall-clock time where the photo was taken, without a time zone.</param>
/// <param name="UtcOffsetMinutes">Offset of <paramref name="TakenAt"/> from UTC in minutes, when known.</param>
/// <param name="DateSource">Whether the camera recorded the date, a person entered it, or the file's own date stands in.</param>
/// <param name="CameraMake">Camera manufacturer.</param>
/// <param name="CameraModel">Camera model.</param>
/// <param name="LensModel">Lens model.</param>
/// <param name="Aperture">Aperture as an f-number.</param>
/// <param name="ExposureSeconds">Shutter time in seconds.</param>
/// <param name="Iso">Sensor sensitivity.</param>
/// <param name="FocalLengthMm">Focal length in millimeters.</param>
/// <param name="FocalLength35Mm">35 mm equivalent focal length in millimeters.</param>
/// <param name="Latitude">Degrees north of the equator.</param>
/// <param name="Longitude">Degrees east of Greenwich.</param>
/// <param name="AltitudeMeters">Height above sea level in meters.</param>
[CapabilityKind("photo-metadata")]
public sealed record PhotoMetadataCapability(
    DateTime? TakenAt,
    int? UtcOffsetMinutes,
    PhotoDateSource? DateSource,
    string? CameraMake,
    string? CameraModel,
    string? LensModel,
    double? Aperture,
    double? ExposureSeconds,
    int? Iso,
    double? FocalLengthMm,
    double? FocalLength35Mm,
    double? Latitude,
    double? Longitude,
    double? AltitudeMeters) : EntityCapability {
    /// <summary>What the place is called, from the nearest town up to the country, when it has coordinates.</summary>
    public string? PlaceName { get; init; }
}
