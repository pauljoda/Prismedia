namespace Prismedia.Domain.Media;

/// <summary>
/// What a camera recorded about one photo. Every field is optional because screenshots, scans and images
/// saved from messages carry little or none of it. Values come from untrusted files, so text is trimmed and
/// bounded and impossible numbers are dropped on the way in.
/// </summary>
public sealed record PhotoMetadata {
    #region Static Variables

    /// <summary>Longest camera or lens name kept.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>A photo that carries no readable metadata.</summary>
    public static readonly PhotoMetadata Empty = new();

    #endregion

    #region Variables

    /// <summary>When the photo was taken.</summary>
    public PhotoCaptureTime? Taken { get; init; }

    /// <summary>Where the photo was taken.</summary>
    public PhotoLocation? Location { get; init; }

    /// <summary>Camera manufacturer as the camera spells it.</summary>
    public string? CameraMake { get; init => field = Name(value); }

    /// <summary>Camera model as the camera spells it.</summary>
    public string? CameraModel { get; init => field = Name(value); }

    /// <summary>Lens model.</summary>
    public string? LensModel { get; init => field = Name(value); }

    /// <summary>Aperture as an f-number.</summary>
    public double? Aperture { get; init => field = Positive(value); }

    /// <summary>Shutter time in seconds.</summary>
    public double? ExposureSeconds { get; init => field = Positive(value); }

    /// <summary>Sensor sensitivity.</summary>
    public int? Iso { get; init => field = value > 0 ? value : null; }

    /// <summary>Focal length of the lens in millimeters.</summary>
    public double? FocalLengthMm { get; init => field = Positive(value); }

    /// <summary>Focal length giving the same view on a 35 mm camera, in millimeters.</summary>
    public double? FocalLength35Mm { get; init => field = Positive(value); }

    /// <summary>True when the file is a capture of a screen rather than a photo.</summary>
    public bool IsScreenshot { get; init; }

    #endregion

    #region Actions - Normalization

    private static string? Name(string? value) {
        // Cameras pad fixed-width name fields with NUL characters or spaces.
        var name = value?.Replace('\0', ' ').Trim();
        return string.IsNullOrEmpty(name)
            ? null
            : name.Length <= MaximumNameLength ? name : name[..MaximumNameLength].TrimEnd();
    }

    private static double? Positive(double? value) =>
        value is { } number && double.IsFinite(number) && number > 0 ? number : null;

    #endregion
}
