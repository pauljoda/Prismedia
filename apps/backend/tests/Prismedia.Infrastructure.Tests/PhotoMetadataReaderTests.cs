using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Media.Photos;
using static Prismedia.Infrastructure.Tests.PhotoFileFixtures;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Cameras, phones and messaging apps each store a different part of a photo's history, so the reader has to
/// recover the capture moment and place from whichever parts are there and admit when none are.
/// </summary>
public sealed class PhotoMetadataReaderTests : IDisposable {
    private static readonly DateTime ModifiedUtc = new(2021, 6, 1, 18, 30, 0, DateTimeKind.Utc);
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"prismedia-photo-{Guid.NewGuid():N}.bin");
    private readonly PhotoMetadataReader _reader = new(new ServerInDenver());

    [Fact]
    public async Task ReadsEverythingAPhoneRecordsAndTurnsTheSizeUpright() {
        var reading = await ReadAsync(Jpeg(400, 300,
            main: [Text(0x010F, "Apple"), Text(0x0110, "iPhone 17 Pro"), Number(0x0112, 6)],
            exposure: [
                Fractions(0x829A, (1, 209)), Fractions(0x829D, (12, 5)), Number(0x8827, 64),
                Text(0x9003, "2024:07:04 21:15:30"), Text(0x9011, "-06:00"),
                Fractions(0x920A, (6, 1)), Number(0xA405, 52), Text(0xA434, "iPhone 17 Pro back camera 6mm f/2.4")
            ],
            location: [
                Text(1, "N"), Fractions(2, (39, 1), (44, 1), (2124, 100)),
                Text(3, "W"), Fractions(4, (104, 1), (59, 1), (525, 100)),
                new Tag(5, 1, 1, [0, 0, 0, 0]), Fractions(6, (1609, 1))
            ]));

        var photo = reading.Photo;
        Assert.Equal(new PhotoCaptureTime(new DateTime(2024, 7, 4, 21, 15, 30), -360, PhotoDateSource.Embedded), photo.Taken);
        Assert.Equal(("Apple", "iPhone 17 Pro", "iPhone 17 Pro back camera 6mm f/2.4"), (photo.CameraMake, photo.CameraModel, photo.LensModel));
        Assert.Equal((2.4, 64, 6.0, 52.0), (photo.Aperture, photo.Iso, photo.FocalLengthMm, photo.FocalLength35Mm));
        Assert.Equal(1 / 209.0, photo.ExposureSeconds!.Value, 6);
        Assert.Equal(39.7392, photo.Location!.Latitude, 4);
        Assert.Equal(-104.9848, photo.Location.Longitude, 4);
        Assert.Equal(1609, photo.Location.AltitudeMeters);
        Assert.Equal((300, 400, "jpg"), (reading.Width, reading.Height, reading.Format));
    }

    [Theory]
    [InlineData("IMG_0042.PNG", "Screenshot", null, true)]
    [InlineData("Screenshot_20260704-1200.jpg", null, null, true)]
    [InlineData("Screen Shot 2021-06-01 at 10.00.00.png", null, null, true)]
    [InlineData("screenshotter.jpg", null, null, false)]
    [InlineData("Screenshot of our trip.jpg", null, "Canon", false)]
    public async Task TellsScreenshotsFromPhotos(string name, string? comment, string? make, bool expected) {
        var folder = Directory.CreateTempSubdirectory("prismedia-photo-");
        try {
            var path = Path.Combine(folder.FullName, name);
            await File.WriteAllBytesAsync(path, Jpeg(40, 30,
                main: make is null ? [] : [Text(0x010F, make)],
                exposure: comment is null ? [] : [Text(0x9286, $"ASCII\0\0\0{comment}") with { Type = 7 }]));

            Assert.Equal(expected, (await _reader.ReadAsync(path, CancellationToken.None)).Photo.IsScreenshot);
        } finally {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(19, 14, 18, -420)]
    [InlineData(6, 44, 19, 330)]
    [InlineData(19, 31, 0, null)]
    public async Task WorksOutTheTimeZoneFromTheSatelliteClockUnlessTheClocksDisagree(int hour, int minute, int second, int? expectedOffset) {
        var reading = await ReadAsync(Jpeg(40, 30,
            main: [],
            exposure: [Text(0x9003, "2018:03:30 12:14:19")],
            location: [
                Fractions(7, ((uint)hour, 1), ((uint)minute, 1), ((uint)second, 1)), Text(0x1D, "2018:03:30")
            ]));

        Assert.Equal(new DateTime(2018, 3, 30, 12, 14, 19), reading.Photo.Taken!.Local);
        Assert.Equal(expectedOffset, reading.Photo.Taken.UtcOffsetMinutes);
    }

    [Fact]
    public async Task ReadsAnUprightPhoneClip() {
        var reading = await ReadAsync(SidewaysClip(1920, 1080, createdUtcSeconds: 3_800_000_000,
            ("com.apple.quicktime.creationdate", "2024-07-04T21:15:30-0600"),
            ("com.apple.quicktime.location.ISO6709", "+39.7392-104.9848+1609.000/"),
            ("com.apple.quicktime.make", "Apple"),
            ("com.apple.quicktime.model", "iPhone 17 Pro")));

        Assert.Equal(new PhotoCaptureTime(new DateTime(2024, 7, 4, 21, 15, 30), -360, PhotoDateSource.Embedded), reading.Photo.Taken);
        Assert.Equal(new PhotoLocation(39.7392, -104.9848, 1609), reading.Photo.Location);
        Assert.Equal(("Apple", "iPhone 17 Pro"), (reading.Photo.CameraMake, reading.Photo.CameraModel));
        Assert.Equal((1080, 1920, 2.5, "mov"), (reading.Width, reading.Height, reading.DurationSeconds, reading.Format));
    }

    [Fact]
    public async Task ShowsAClipsUtcTimeInTheServersZone() {
        // 2024-07-05 03:15:30 UTC counted from the QuickTime epoch.
        var created = (uint)(new DateTime(2024, 7, 5, 3, 15, 30) - new DateTime(1904, 1, 1)).TotalSeconds;

        var reading = await ReadAsync(SidewaysClip(1920, 1080, created));

        Assert.Equal(new PhotoCaptureTime(new DateTime(2024, 7, 4, 21, 15, 30), -360, PhotoDateSource.Embedded), reading.Photo.Taken);
    }

    [Fact]
    public async Task FallsBackToTheFileDateAndSaysSo() {
        var withoutFix = await ReadAsync(Jpeg(40, 30,
            main: [Text(0x010F, "   ")],
            exposure: [Text(0x9003, "0000:00:00 00:00:00"), Fractions(0x829D, (0, 0))],
            location: [Text(1, "N"), Fractions(2, (0, 1), (0, 1), (0, 1)), Text(3, "E"), Fractions(4, (0, 1), (0, 1), (0, 1))]));

        Assert.Equal(new PhotoCaptureTime(new DateTime(2021, 6, 1, 12, 30, 0), -360, PhotoDateSource.FileModified), withoutFix.Photo.Taken);
        Assert.Null(withoutFix.Photo.Location);
        Assert.Null(withoutFix.Photo.CameraMake);
        Assert.Null(withoutFix.Photo.Aperture);
    }

    [Fact]
    public async Task DamagedFilesReadAsHavingNoMetadataButMissingFilesFail() {
        var truncated = await ReadAsync(Jpeg(40, 30, main: [Text(0x010F, "Camera maker with a long name")])[..40]);
        var unknown = await ReadAsync("not a photo"u8.ToArray());

        Assert.Equal(PhotoDateSource.FileModified, truncated.Photo.Taken!.Source);
        Assert.Equal(PhotoDateSource.FileModified, unknown.Photo.Taken!.Source);
        Assert.Null(unknown.Format);
        File.Delete(_path);
        await Assert.ThrowsAsync<FileNotFoundException>(() => _reader.ReadAsync(_path, CancellationToken.None));
    }

    public void Dispose() => File.Delete(_path);

    private async Task<Prismedia.Application.Jobs.Ports.PhotoFileReading> ReadAsync(byte[] content) {
        await File.WriteAllBytesAsync(_path, content);
        File.SetLastWriteTimeUtc(_path, ModifiedUtc);
        return await _reader.ReadAsync(_path, CancellationToken.None);
    }

    private sealed class ServerInDenver : TimeProvider {
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
    }
}
