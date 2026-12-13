using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers.Probe;
using Prismedia.Application.Jobs.Handlers.Scan;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Application.Photos;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Jobs;
using Prismedia.Infrastructure.Media.Adapters;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Media.Photos;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using static Prismedia.Infrastructure.Tests.PhotoFileFixtures;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// A photo library has to learn when its photos were taken even if they were added long ago, and has to
/// notice when a photo is replaced. These run the real gallery scan, reader, and list query.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoMetadataPostgresTests : IAsyncLifetime {
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("prismedia-photos-");
    private readonly Guid _rootId = Guid.NewGuid();
    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        // File names run opposite to the capture dates, so neither name nor import order gives the answer.
        Write("a-newest.jpg", Photo("2024:08:01 09:00:00"));
        Write("b-oldest.jpg", Photo("2019:01:05 18:00:00"));
        Write("c-middle.jpg", Photo("2021:03:03 12:00:00", location: [
            Text(1, "S"), Fractions(2, (33, 1), (51, 1), (0, 1)), Text(3, "E"), Fractions(4, (151, 1), (12, 1), (0, 1))
        ]));
        await using var db = _database.CreateContext();
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = _rootId,
            Path = _root.FullName,
            Label = "Photos",
            Enabled = true,
            Recursive = true,
            ScanImages = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
        _root.Delete(recursive: true);
    }

    [Fact]
    public async Task ExistingPhotosGainDatesPlacesAndSizesAndSortByWhenTheyWereTaken() {
        var queued = await ScanAsync();
        Assert.Equal(3, queued.Count(request => request.Type == JobType.ProbeImage));
        File.Move(Path.Combine(_root.FullName, "b-oldest.jpg"), Path.Combine(_root.FullName, "away"));

        await SweepAsync();

        // A photo whose file is out of reach stays unread and sorts last until a later sweep finds it.
        Assert.Equal(["a-newest", "c-middle", "b-oldest"], await TitlesByDateTakenAsync(EntitySortDirection.Descending));
        Assert.Equal(["c-middle", "a-newest", "b-oldest"], await TitlesByDateTakenAsync(EntitySortDirection.Ascending));

        File.Move(Path.Combine(_root.FullName, "away"), Path.Combine(_root.FullName, "b-oldest.jpg"));
        await SweepAsync();

        Assert.Equal(["a-newest", "c-middle", "b-oldest"], await TitlesByDateTakenAsync(EntitySortDirection.Descending));
        Assert.Equal(["b-oldest", "c-middle", "a-newest"], await TitlesByDateTakenAsync(EntitySortDirection.Ascending));
        var document = await DocumentAsync("c-middle");
        var photo = Assert.Single(document.Capabilities.OfType<PhotoMetadataCapability>());
        Assert.Equal(new DateTime(2021, 3, 3, 12, 0, 0), photo.TakenAt);
        Assert.Equal(PhotoDateSource.Embedded, photo.DateSource);
        Assert.Equal((-33.85, 151.2), (photo.Latitude, photo.Longitude));
        var technical = Assert.Single(document.Capabilities.OfType<TechnicalCapability>());
        Assert.Equal((40, 30, "jpg"), (technical.Width, technical.Height, technical.Format));
    }

    [Fact]
    public async Task AReplacedPhotoIsReadAgainAndAnUnchangedOneIsNot() {
        await ScanAsync();
        await SweepAsync();
        Write("c-middle.jpg", Photo("2025:12:25 08:00:00"));

        var queued = await ScanAsync();

        var probe = Assert.Single(queued, request => request.Type == JobType.ProbeImage);
        Assert.Equal("c-middle", probe.TargetLabel);
        await SweepAsync();
        var photo = Assert.Single((await DocumentAsync("c-middle")).Capabilities.OfType<PhotoMetadataCapability>());
        Assert.Equal(new DateTime(2025, 12, 25, 8, 0, 0), photo.TakenAt);
        Assert.Null(photo.Latitude);

        // A file that stops being a photo is recorded as one without details, not asked about again as a clip.
        Write("a-newest.jpg", "damaged"u8.ToArray());
        await ScanAsync();
        await SweepAsync();
        var damaged = await DocumentAsync("a-newest");
        Assert.Equal(PhotoDateSource.FileModified, Assert.Single(damaged.Capabilities.OfType<PhotoMetadataCapability>()).DateSource);
        Assert.Null(damaged.Capabilities.OfType<TechnicalCapability>().SingleOrDefault()?.Width);
    }

    [Fact]
    public async Task TakingBackAnEnteredDateAndPlaceRestoresTheOnesInTheFileAtOnce() {
        await ScanAsync();
        await SweepAsync();
        Guid[] photo = [(await DocumentAsync("c-middle")).Id];
        Guid[] both = [.. photo, (await DocumentAsync("a-newest")).Id];
        // Nobody entered anything for this one, so nothing may be taken from it while its file is out of reach.
        File.Delete(Path.Combine(_root.FullName, "a-newest.jpg"));

        await EditAsync(async editor => {
            await editor.SetTakenAtAsync(photo, new DateTime(1998, 8, 2, 15, 30, 0), CancellationToken.None);
            await editor.SetLocationAsync(photo, new PhotoLocation(51.4552, -2.5967, null), false, CancellationToken.None);
        });
        var entered = Assert.Single((await DocumentAsync("c-middle")).Capabilities.OfType<PhotoMetadataCapability>());
        Assert.Equal((new DateTime(1998, 8, 2, 15, 30, 0), 51.4552), (entered.TakenAt, entered.Latitude));

        await EditAsync(async editor => {
            Assert.Equal(1, await editor.SetTakenAtAsync(both, null, CancellationToken.None));
            Assert.Equal(1, await editor.SetLocationAsync(both, null, false, CancellationToken.None));
        });
        var restored = Assert.Single((await DocumentAsync("c-middle")).Capabilities.OfType<PhotoMetadataCapability>());
        Assert.Equal(
            (new DateTime(2021, 3, 3, 12, 0, 0), PhotoDateSource.Embedded, -33.85, 151.2),
            (restored.TakenAt, restored.DateSource, restored.Latitude, restored.Longitude));
        var untouched = Assert.Single((await DocumentAsync("a-newest")).Capabilities.OfType<PhotoMetadataCapability>());
        Assert.Equal(new DateTime(2024, 8, 1, 9, 0, 0), untouched.TakenAt);
    }

    private async Task EditAsync(Func<PhotoDetailEditor, Task> change) {
        await using var db = _database.CreateContext();
        var persistence = new LibraryScanPersistenceService(db);
        await change(new PhotoDetailEditor(new EfPhotoReviewStore(db), persistence, Recorder(persistence)));
    }

    private static byte[] Photo(string taken, Tag[]? location = null) =>
        Jpeg(40, 30, main: [Text(0x010F, "Camera")], exposure: [Text(0x9003, taken)], location: location);

    private void Write(string name, byte[] content) => File.WriteAllBytes(Path.Combine(_root.FullName, name), content);

    private async Task<IReadOnlyList<EnqueueJobRequest>> ScanAsync() {
        await using var db = _database.CreateContext();
        var persistence = new LibraryScanPersistenceService(db);
        var queue = new MergedImportTestSupport.RecordingJobQueue();
        await new ScanGalleryJobHandler(
            NullLogger<ScanGalleryJobHandler>.Instance,
            new FileDiscoveryAdapter(new FileDiscoveryService()),
            persistence,
            persistence,
            persistence,
            new EfScanSnapshotStore(db),
            photoMetadata: persistence).HandleAsync(Job(JobType.ScanGallery, queue), CancellationToken.None);
        return queue.Enqueued;
    }

    private static PhotoMetadataRecorder Recorder(LibraryScanPersistenceService persistence) => new(
        NullLogger<PhotoMetadataRecorder>.Instance, new PhotoMetadataReader(), new NoMediaProbe(), persistence);

    private async Task SweepAsync() {
        await using var db = _database.CreateContext();
        var persistence = new LibraryScanPersistenceService(db);
        await new PhotoMetadataSweepJobHandler(
            NullLogger<PhotoMetadataSweepJobHandler>.Instance,
            persistence,
            persistence,
            Recorder(persistence))
            .HandleAsync(Job(JobType.PhotoMetadataSweep, new MergedImportTestSupport.RecordingJobQueue()), CancellationToken.None);
    }

    private JobContext Job(JobType type, IJobQueueService queue) => new(
        new JobRunSnapshot(
            Guid.NewGuid(), type, JobRunStatus.Running, 0, null, new ScanRootPayload(_rootId).ToJson(),
            JobTargetKinds.LibraryRoot, _rootId.ToString(), "Photos", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null),
        queue);

    private async Task<string[]> TitlesByDateTakenAsync(EntitySortDirection direction) {
        await using var db = _database.CreateContext();
        var page = await Reads(db).ListAsync(
            EntityKind.Image.ToCode(), null, null, null, null, CancellationToken.None,
            sort: EntityListSort.DateTaken, sortDirection: direction);
        return page.Items.Select(item => item.Title).ToArray();
    }

    private async Task<EntityCard> DocumentAsync(string title) {
        await using var db = _database.CreateContext();
        var id = await db.Entities.Where(entity => entity.Title == title).Select(entity => entity.Id).SingleAsync();
        return (await Reads(db).GetAsync(id, hideNsfw: false, CancellationToken.None))!;
    }

    private static EfEntityReadService Reads(PrismediaDbContext db) {
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }

    private sealed class NoMediaProbe : IMediaProbe {
        public Task<VideoProbeData?> ProbeVideoAsync(string filePath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AudioProbeData?> ProbeAudioAsync(string filePath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ImageProbeData?> ProbeImageAsync(string filePath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<SubtitleStreamData>> ProbeSubtitleStreamsAsync(string filePath, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
