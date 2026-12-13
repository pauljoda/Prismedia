using System.Globalization;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Bmp;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.FileType;
using MetadataExtractor.Formats.Gif;
using MetadataExtractor.Formats.Heif;
using MetadataExtractor.Formats.Jpeg;
using MetadataExtractor.Formats.Png;
using MetadataExtractor.Formats.QuickTime;
using MetadataExtractor.Formats.WebP;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Media.Processing;
using Directory = MetadataExtractor.Directory;

namespace Prismedia.Infrastructure.Media.Photos;

/// <summary>
/// Reads camera metadata with MetadataExtractor. Only file headers are read; pixels are never decoded.
/// </summary>
public sealed partial class PhotoMetadataReader(TimeProvider? timeProvider = null) : IPhotoMetadataReader {
    #region Static Variables

    /// <summary>QuickTime files without a date store zero, which reads as the start of the format's epoch.</summary>
    private static readonly DateTime QuickTimeEpoch = new(1904, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    private const int FirstSidewaysExifOrientation = 5;
    private const int LastSidewaysExifOrientation = 8;

    #endregion

    #region Variables

    private readonly TimeZoneInfo _serverZone = (timeProvider ?? TimeProvider.System).LocalTimeZone;

    #endregion

    #region Actions - Reading

    /// <inheritdoc />
    public async Task<PhotoFileReading> ReadAsync(string filePath, CancellationToken cancellationToken) {
        var directories = await ReadDirectoriesAsync(filePath, cancellationToken);
        var (width, height) = DisplaySize(directories, filePath);
        var duration = First<QuickTimeMovieHeaderDirectory>(directories)?.GetObject(QuickTimeMovieHeaderDirectory.TagDuration);
        return new PhotoFileReading(
            Photo(directories, filePath),
            width,
            height,
            duration is TimeSpan { TotalSeconds: > 0 } length ? length.TotalSeconds : null,
            First<FileTypeDirectory>(directories)?.GetString(FileTypeDirectory.TagExpectedFileNameExtension));
    }

    private static async Task<IReadOnlyList<Directory>> ReadDirectoriesAsync(string filePath, CancellationToken cancellationToken) {
        await using var stream = File.OpenRead(filePath);
        try {
            return ImageMetadataReader.ReadMetadata(stream);
        } catch (Exception exception) when (exception is not (IOException or OutOfMemoryException)) {
            return [];
        } catch (IOException) {
            // The parser reports a truncated file with the same exception as a failing disk. Reading the
            // file to its end tells them apart: a real read error throws again and the job is retried.
            stream.Position = 0;
            await stream.CopyToAsync(Stream.Null, cancellationToken);
            return [];
        }
    }

    private PhotoMetadata Photo(IReadOnlyList<Directory> directories, string filePath) {
        var main = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var exposure = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var clip = First<QuickTimeMetadataHeaderDirectory>(directories);
        return new PhotoMetadata {
            Taken = RecordedTime(directories, main, exposure, clip) ?? FileTime(filePath),
            Location = Location(directories, clip),
            CameraMake = main?.GetString(ExifDirectoryBase.TagMake) ?? clip?.GetString(QuickTimeMetadataHeaderDirectory.TagMake),
            CameraModel = main?.GetString(ExifDirectoryBase.TagModel) ?? clip?.GetString(QuickTimeMetadataHeaderDirectory.TagModel),
            LensModel = exposure?.GetString(ExifDirectoryBase.TagLensModel),
            Aperture = Number(exposure, ExifDirectoryBase.TagFNumber),
            ExposureSeconds = Number(exposure, ExifDirectoryBase.TagExposureTime),
            Iso = Integer(exposure, ExifDirectoryBase.TagIsoEquivalent),
            FocalLengthMm = Number(exposure, ExifDirectoryBase.TagFocalLength),
            FocalLength35Mm = Number(exposure, ExifDirectoryBase.Tag35MMFilmEquivFocalLength),
            IsScreenshot = IsScreenshot(main, exposure, filePath)
        };
    }

    #endregion

    #region Actions - Screenshots

    /// <summary>
    /// Phones and computers from Apple mark screenshots inside the file. Others only say so in the name of
    /// the file or its folder, which is trusted when no camera claims the picture.
    /// </summary>
    private static bool IsScreenshot(ExifIfd0Directory? main, ExifSubIfdDirectory? exposure, string filePath) =>
        ScreenshotPattern().IsMatch(exposure?.GetDescription(ExifDirectoryBase.TagUserComment) ?? string.Empty)
        || main?.ContainsTag(ExifDirectoryBase.TagMake) != true
            && (ScreenshotPattern().IsMatch(Path.GetFileName(filePath))
                || ScreenshotPattern().IsMatch(Path.GetFileName(Path.GetDirectoryName(filePath)) ?? string.Empty));

    [GeneratedRegex(@"^\s*screen[ _-]?shots?(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScreenshotPattern();

    #endregion

    #region Actions - Capture time

    private PhotoCaptureTime? RecordedTime(
        IReadOnlyList<Directory> directories,
        ExifIfd0Directory? main,
        ExifSubIfdDirectory? exposure,
        QuickTimeMetadataHeaderDirectory? clip) =>
        CameraTime(directories, exposure, ExifDirectoryBase.TagDateTimeOriginal, ExifDirectoryBase.TagTimeZoneOriginal)
        ?? CameraTime(directories, exposure, ExifDirectoryBase.TagDateTimeDigitized, ExifDirectoryBase.TagTimeZoneDigitized)
        ?? ClipTime(directories, clip)
        ?? CameraTime(directories, main, ExifDirectoryBase.TagDateTime, ExifDirectoryBase.TagTimeZone);

    private static PhotoCaptureTime? CameraTime(IReadOnlyList<Directory> directories, Directory? source, int timeTag, int offsetTag) {
        if (source is null || !source.TryGetDateTime(timeTag, out var local)) return null;
        // The offset tags always live beside the exposure data, whichever directory holds the time.
        var offset = directories.OfType<ExifSubIfdDirectory>()
            .Select(directory => Offset(directory.GetString(offsetTag)))
            .FirstOrDefault(value => value is not null);
        if (offset is null && First<GpsDirectory>(directories) is { } gps && gps.TryGetGpsDate(out var satelliteUtc)) {
            offset = PhotoCaptureTime.OffsetBetween(local, satelliteUtc);
        }

        return PhotoCaptureTime.Recorded(local, offset);
    }

    private PhotoCaptureTime? ClipTime(IReadOnlyList<Directory> directories, QuickTimeMetadataHeaderDirectory? clip) {
        if (clip?.GetObject(QuickTimeMetadataHeaderDirectory.TagCreationDate) is DateTimeOffset recorded) {
            return PhotoCaptureTime.Recorded(recorded.DateTime, recorded.Offset);
        }

        // Clips without Apple's zoned date still carry a UTC time, shown in the server's time zone.
        return First<QuickTimeMovieHeaderDirectory>(directories) is { } header
            && header.TryGetDateTime(QuickTimeMovieHeaderDirectory.TagCreated, out var created)
            && created > QuickTimeEpoch
                ? PhotoCaptureTime.At(InServerZone(created), PhotoDateSource.Embedded)
                : null;
    }

    private PhotoCaptureTime FileTime(string filePath) =>
        PhotoCaptureTime.At(InServerZone(File.GetLastWriteTimeUtc(filePath)), PhotoDateSource.FileModified);

    private DateTimeOffset InServerZone(DateTime utc) =>
        TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), _serverZone);

    private static TimeSpan? Offset(string? value) {
        if (value is null || OffsetPattern().Match(value) is not { Success: true } match) return null;
        var offset = new TimeSpan(
            int.Parse(match.Groups["hours"].ValueSpan, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["minutes"].ValueSpan, CultureInfo.InvariantCulture),
            0);
        return match.Groups["sign"].ValueSpan is "-" ? -offset : offset;
    }

    [GeneratedRegex(@"^\s*(?<sign>[+-])(?<hours>\d{2}):?(?<minutes>\d{2})")]
    private static partial Regex OffsetPattern();

    #endregion

    #region Actions - Location

    private static PhotoLocation? Location(IReadOnlyList<Directory> directories, QuickTimeMetadataHeaderDirectory? clip) {
        if (First<GpsDirectory>(directories) is { } gps && gps.TryGetGeoLocation(out var point)) {
            return PhotoLocation.Recorded(point.Latitude, point.Longitude, Altitude(gps));
        }

        return clip?.GetString(QuickTimeMetadataHeaderDirectory.TagGpsLocation) is { } text
            && ClipLocationPattern().Match(text) is { Success: true } match
                ? PhotoLocation.Recorded(
                    Coordinate(match.Groups["latitude"]),
                    Coordinate(match.Groups["longitude"]),
                    match.Groups["altitude"].Success ? Coordinate(match.Groups["altitude"]) : null)
                : null;
    }

    private static double? Altitude(GpsDirectory gps) =>
        Number(gps, GpsDirectory.TagAltitude) is { } meters
            ? gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var reference) && reference == 1 ? -meters : meters
            : null;

    private static double Coordinate(Group group) => double.Parse(group.ValueSpan, CultureInfo.InvariantCulture);

    /// <summary>Signed decimal degrees as clips write them, for example "+37.7601-122.5096+004.580/".</summary>
    [GeneratedRegex(@"^(?<latitude>[+-]\d{1,2}(\.\d+)?)(?<longitude>[+-]\d{1,3}(\.\d+)?)(?<altitude>[+-]\d+(\.\d+)?)?")]
    private static partial Regex ClipLocationPattern();

    #endregion

    #region Actions - Size

    private static (int? Width, int? Height) DisplaySize(IReadOnlyList<Directory> directories, string filePath) {
        var (width, height, sideways) = StoredSize(directories, filePath);
        return width is > 0 && height is > 0
            ? sideways ? (height, width) : (width, height)
            : (null, null);
    }

    private static (int? Width, int? Height, bool Sideways) StoredSize(IReadOnlyList<Directory> directories, string filePath) {
        if (First<HeicImagePropertiesDirectory>(directories) is { } heif) {
            // HEIF keeps its rotation beside the image and ignores the EXIF orientation.
            var quarterTurns = HeifPrimaryImage.Read(filePath)?.Transforms.Count(transform =>
                transform is HeifTransform.RotateClockwise or HeifTransform.RotateCounterClockwise) ?? 0;
            return Size(heif, HeicImagePropertiesDirectory.TagImageWidth, HeicImagePropertiesDirectory.TagImageHeight, quarterTurns % 2 == 1);
        }

        if (directories.OfType<QuickTimeTrackHeaderDirectory>().FirstOrDefault(track =>
                Integer(track, QuickTimeTrackHeaderDirectory.TagWidth) > 0) is { } video) {
            var turned = Number(video, QuickTimeTrackHeaderDirectory.TagRotation) is { } degrees
                && (int)Math.Round(degrees / 90) % 2 != 0;
            return Size(video, QuickTimeTrackHeaderDirectory.TagWidth, QuickTimeTrackHeaderDirectory.TagHeight, turned);
        }

        var main = First<ExifIfd0Directory>(directories);
        var sideways = Integer(main, ExifDirectoryBase.TagOrientation)
            is >= FirstSidewaysExifOrientation and <= LastSidewaysExifOrientation;
        return First<JpegDirectory>(directories) is { } jpeg
                ? Size(jpeg, JpegDirectory.TagImageWidth, JpegDirectory.TagImageHeight, sideways)
            : First<PngDirectory>(directories) is { } png
                ? Size(png, PngDirectory.TagImageWidth, PngDirectory.TagImageHeight, sideways)
            : First<WebPDirectory>(directories) is { } webp
                ? Size(webp, WebPDirectory.TagImageWidth, WebPDirectory.TagImageHeight, sideways)
            : First<GifHeaderDirectory>(directories) is { } gif
                ? Size(gif, GifHeaderDirectory.TagImageWidth, GifHeaderDirectory.TagImageHeight, false)
            : First<BmpHeaderDirectory>(directories) is { } bitmap
                ? Size(bitmap, BmpHeaderDirectory.TagImageWidth, BmpHeaderDirectory.TagImageHeight, false)
            : main is not null
                ? Size(main, ExifDirectoryBase.TagImageWidth, ExifDirectoryBase.TagImageHeight, sideways)
            : default;
    }

    private static (int? Width, int? Height, bool Sideways) Size(Directory directory, int widthTag, int heightTag, bool sideways) =>
        (Integer(directory, widthTag), Integer(directory, heightTag) is { } height ? Math.Abs(height) : null, sideways);

    #endregion

    #region Actions - Values

    private static TDirectory? First<TDirectory>(IReadOnlyList<Directory> directories) where TDirectory : Directory =>
        directories.OfType<TDirectory>().FirstOrDefault();

    private static double? Number(Directory? directory, int tag) =>
        directory is null ? null
            // Cameras store fractions; converting one directly would round it to single precision first.
            : directory.TryGetRational(tag, out var fraction) ? (double)fraction.Numerator / fraction.Denominator
            : directory.TryGetDouble(tag, out var value) ? value : null;

    private static int? Integer(Directory? directory, int tag) =>
        directory is not null && directory.TryGetInt32(tag, out var value) ? value : null;

    #endregion
}
