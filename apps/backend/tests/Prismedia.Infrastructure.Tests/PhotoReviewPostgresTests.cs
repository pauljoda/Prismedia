using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Handlers.Generate;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Security;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Media.Adapters;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Media.Photos;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using SkiaSharp;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Reviewing has to find the photos worth a decision from their pictures alone, and every decision has to
/// take a photo off the lists for good. These measure real pictures and read the lists from them.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoReviewPostgresTests : IAsyncLifetime {
    private static readonly DateTimeOffset Added = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Noon = new(2025, 7, 4, 12, 0, 0);
    private static readonly Guid Library = Guid.NewGuid();
    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("prismedia-review-");
    private readonly Dictionary<string, Guid> _ids = [];
    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        db.Users.Add(new UserRow {
            Id = TestUserContext.UserId, Username = "owner", NormalizedUsername = "owner", DisplayName = "owner",
            Role = UserRole.Admin, Enabled = true, CreatedAt = Added, UpdatedAt = Added
        });
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = Library, Path = "/media/Photos", Label = "Photos", CreatedAt = Added, UpdatedAt = Added
        });
        AddPhoto(db, "lake", "2025/lake.jpg", Noon, scene: 1, width: 4000);
        AddPhoto(db, "lake again", "2025/lake-again.jpg", Noon.AddSeconds(3), scene: 1, width: 4000, moved: 12);
        AddPhoto(db, "lake sent", "Messages/lake.jpg", null, scene: 1, width: 1600);
        AddPhoto(db, "shaken", "2025/shaken.jpg", Noon.AddHours(1), scene: 2, width: 4000, blur: 6);
        AddPhoto(db, "settings", "Screenshots/settings.png", Noon.AddHours(2), scene: 3, width: 4000, screenshot: true);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
        _data.Delete(recursive: true);
    }

    [Fact]
    public async Task ListsFollowFromThePicturesAndEmptyAsPhotosAreReviewed() {
        await MeasureAsync();

        Assert.Equal(
            new Dictionary<PhotoReviewList, int> {
                [PhotoReviewList.New] = 5,
                [PhotoReviewList.Untagged] = 5,
                [PhotoReviewList.NoDate] = 1,
                [PhotoReviewList.NoPlace] = 4,
                [PhotoReviewList.Similar] = 1,
                [PhotoReviewList.Duplicates] = 1,
                [PhotoReviewList.Screenshots] = 1,
                [PhotoReviewList.Blurry] = 1
            },
            await CountsAsync());
        Assert.Equal(["shaken"], await TitlesAsync(PhotoReviewList.Blurry));
        Assert.Equal(["settings"], await TitlesAsync(PhotoReviewList.Screenshots));
        Assert.Equal(["lake sent"], await TitlesAsync(PhotoReviewList.NoDate));

        // A photo already decided on is left out everywhere, and a group of one is no group.
        var withoutCopy = await CountsAsync(_ids["lake sent"]);
        Assert.Equal((4, 0, 0), (withoutCopy[PhotoReviewList.New], withoutCopy[PhotoReviewList.NoDate], withoutCopy[PhotoReviewList.Duplicates]));

        // Keeping shots one by one is not comparing them, and organizing everything is not looking at it.
        await StoreAsync(store => store.SetKeptAsync([_ids["lake"], _ids["lake again"], _ids["settings"]], true, CancellationToken.None));
        await using (var db = _database.CreateContext()) {
            var unseen = await Reads(db).ListNewPhotoIdsAsync(new PhotoQuery(), CancellationToken.None);
            Assert.Equal(2, await StoreAsync(store => store.OrganizeAsync(unseen, CancellationToken.None)));
        }
        var organized = await CountsAsync();
        Assert.Equal((0, 1, 1), (organized[PhotoReviewList.New], organized[PhotoReviewList.Similar], organized[PhotoReviewList.Duplicates]));
        Assert.Equal((0, 1), (organized[PhotoReviewList.Screenshots], organized[PhotoReviewList.Blurry]));

        // A copy nobody has compared still brings the photo it resembles back, although that one was compared.
        await StoreAsync(store => store.SetComparedAsync([_ids["lake"], _ids["lake again"]], true, CancellationToken.None));
        var compared = await CountsAsync();
        Assert.Equal((0, 1), (compared[PhotoReviewList.Similar], compared[PhotoReviewList.Duplicates]));

        await StoreAsync(store => store.SetKeptAsync([_ids["settings"]], false, CancellationToken.None));
        Assert.Equal(1, (await CountsAsync())[PhotoReviewList.Screenshots]);
    }

    [Fact]
    public async Task GroupsSuggestTheFullFileAndTheFavoriteShot() {
        await MeasureAsync();
        await using (var db = _database.CreateContext()) {
            db.UserEntityStates.Add(new UserEntityStateRow {
                UserId = TestUserContext.UserId, EntityId = _ids["lake again"], IsFavorite = true, UpdatedAt = Added
            });
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var copies = await Reads(read).ListPhotoGroupsAsync(new PhotoQuery(), PhotoReviewList.Duplicates, 10, CancellationToken.None);
        var shots = await Reads(read).ListPhotoGroupsAsync(new PhotoQuery(), PhotoReviewList.Similar, 10, CancellationToken.None);

        var copy = Assert.Single(copies.Groups).Photos;
        Assert.Equal(["lake", "lake sent"], copy.Select(member => member.Photo.Title));
        Assert.Equal(["Photos/2025", "Photos/Messages"], copy.Select(member => member.Folder));
        Assert.Equal([4000, 1600], copy.Select(member => member.Width));
        Assert.Null(copy[1].TakenAt);
        Assert.Equal(["lake again", "lake"], Assert.Single(shots.Groups).Photos.Select(member => member.Photo.Title));
    }

    [Fact]
    public async Task ADateSomeoneEnteredSurvivesReadingTheFileAgain() {
        var takenAt = new DateTime(1998, 8, 2, 15, 30, 0);
        Assert.Equal(1, await StoreAsync(store => store.SetTakenAtAsync([_ids["lake sent"]], takenAt, CancellationToken.None)));

        await using (var db = _database.CreateContext()) {
            await new LibraryScanPersistenceService(db).SavePhotoReadingAsync(
                _ids["lake sent"],
                new PhotoFileReading(
                    new PhotoMetadata { Taken = new PhotoCaptureTime(Noon, 0, PhotoDateSource.Embedded), CameraModel = "Camera" },
                    1600, 1200, null, "jpg"),
                CancellationToken.None);
        }

        await using var read = _database.CreateContext();
        var detail = await read.ImageDetails.FindAsync(_ids["lake sent"]);
        Assert.Equal((takenAt, PhotoDateSource.Manual, "Camera"), (detail!.TakenAtLocal, detail.DateSource, detail.CameraModel));
        Assert.Equal(0, (await CountsAsync())[PhotoReviewList.NoDate]);

        await StoreAsync(store => store.SetTakenAtAsync([_ids["lake sent"]], null, CancellationToken.None));
        await using var after = _database.CreateContext();
        var reset = await after.ImageDetails.FindAsync(_ids["lake sent"]);
        Assert.Equal((null, null, 0), (reset!.TakenAtLocal, reset.DateSource, reset.ReaderVersion));
    }

    [Fact]
    public async Task RatingSeveralPhotosIsOnlyTheRatersOpinionOfPhotosTheyMaySee() {
        var member = Guid.NewGuid();
        Guid[] photos = [_ids["lake"], _ids["shaken"]];
        await using (var db = _database.CreateContext()) {
            db.Users.Add(new UserRow {
                Id = member, Username = "member", NormalizedUsername = "member", DisplayName = "member",
                Role = UserRole.Member, Enabled = true, CreatedAt = Added, UpdatedAt = Added
            });
            db.UserEntityStates.Add(new UserEntityStateRow { UserId = member, EntityId = _ids["lake"], IsFavorite = true, RatingValue = 1 });
            await db.SaveChangesAsync();
        }

        Assert.Equal(2, await RateAsync(TestUserContext.Admin(), photos, 4));
        Assert.Equal(0, await RateAsync(TestUserContext.Member(Guid.NewGuid()), photos, 2));
        Assert.Equal(["lake:1", "lake:4", "shaken:4"], await RatingsAsync());

        Assert.Equal(2, await RateAsync(TestUserContext.MemberAs(member), photos, null));
        await using var read = _database.CreateContext();
        Assert.True((await read.UserEntityStates.FindAsync(member, _ids["lake"]))!.IsFavorite);
        Assert.Equal(["lake:", "lake:4", "shaken:4"], await RatingsAsync());
    }

    private async Task<int> RateAsync(ICurrentUserContext user, Guid[] photos, int? rating) {
        await using var db = _database.CreateContext();
        return await new EfPhotoRatingStore(db, user, new EfEntityLibraryVisibilityFilter(db, user))
            .SetAsync(photos, rating, CancellationToken.None);
    }

    private async Task<string[]> RatingsAsync() {
        await using var db = _database.CreateContext();
        var titles = _ids.ToDictionary(entry => entry.Value, entry => entry.Key);
        return (await db.UserEntityStates.AsNoTracking().ToArrayAsync())
            .Select(state => $"{titles[state.EntityId]}:{state.RatingValue}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private async Task<int> StoreAsync(Func<EfPhotoReviewStore, Task<int>> change) {
        await using var db = _database.CreateContext();
        return await change(new EfPhotoReviewStore(db));
    }

    private async Task MeasureAsync() {
        await using var db = _database.CreateContext();
        var persistence = new LibraryScanPersistenceService(db);
        await new PhotoAnalysisSweepJobHandler(
            NullLogger<PhotoAnalysisSweepJobHandler>.Instance,
            new MediaAssetGeneratorAdapter(null!, new AssetPathService(_data.FullName), null!),
            new PhotoAnalyzer(),
            persistence).HandleAsync(
                new JobContext(
                    new JobRunSnapshot(
                        Guid.NewGuid(), JobType.PhotoAnalysisSweep, JobRunStatus.Running, 0, null, "{}",
                        null, null, "Photos", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null),
                    new MergedImportTestSupport.RecordingJobQueue()),
                CancellationToken.None);
        Assert.Equal(0, await persistence.CountUnmeasuredPhotosAsync(CancellationToken.None));
    }

    private async Task<Dictionary<PhotoReviewList, int>> CountsAsync(params Guid[] excluded) {
        await using var db = _database.CreateContext();
        var response = await Reads(db).CountReviewListsAsync(new PhotoQuery { ExcludedPhotoIds = excluded }, CancellationToken.None);
        return response.Lists.ToDictionary(list => list.List, list => list.Count);
    }

    private async Task<string[]> TitlesAsync(PhotoReviewList list) {
        await using var db = _database.CreateContext();
        var page = await Reads(db).ListPhotosAsync(new PhotoQuery { ReviewList = list }, 0, 10, CancellationToken.None);
        return page.Items.Select(photo => photo.Title).ToArray();
    }

    private static EfEntityReadService Reads(PrismediaDbContext db) {
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }

    private void AddPhoto(
        PrismediaDbContext db,
        string title,
        string path,
        DateTime? takenAt,
        int scene,
        int width,
        float blur = 0,
        float moved = 0,
        bool screenshot = false) {
        var id = _ids[title] = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = EntityKind.Image.ToCode(), Title = title, CreatedAt = Added, UpdatedAt = Added
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = Library });
        db.ImageDetails.Add(new ImageDetailRow {
            EntityId = id,
            TakenAtLocal = takenAt ?? Noon.AddYears(1),
            DateSource = takenAt is null ? PhotoDateSource.FileModified : PhotoDateSource.Embedded,
            IsScreenshot = screenshot,
            ReadAt = Added
        });
        db.EntityTechnical.Add(new EntityTechnicalRow { EntityId = id, Width = width, Height = width * 3 / 4, UpdatedAt = Added });
        foreach (var (role, file) in new[] {
            (EntityFileRole.Source, $"/media/Photos/{path}"), (EntityFileRole.Thumbnail, $"/assets/{id}.jpg")
        }) {
            db.EntityFiles.Add(new EntityFileRow {
                Id = Guid.NewGuid(), EntityId = id, Role = role, Path = file, SizeBytes = width, CreatedAt = Added, UpdatedAt = Added
            });
        }
        Draw(new AssetPathService(_data.FullName).ImageThumbnailPath(id), scene, blur, moved);
    }

    /// <summary>Draws a thumbnail full of crisp shapes that differ by scene, optionally out of focus or with the camera moved.</summary>
    private static void Draw(string path, int scene, float blur, float moved) {
        var random = new Random(scene);
        using var bitmap = new SKBitmap(640, 480);
        using var canvas = new SKCanvas(bitmap);
        using var focus = blur > 0 ? SKImageFilter.CreateBlur(blur, blur) : null;
        using var layer = new SKPaint { ImageFilter = focus };
        canvas.Clear(new SKColor(90, 120, 150));
        canvas.SaveLayer(layer);
        canvas.Translate(moved, 0);
        for (var shape = 0; shape < 160; shape++) {
            using var paint = new SKPaint {
                Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)), IsAntialias = true
            };
            canvas.DrawRect(random.Next(640), random.Next(480), random.Next(10, 120), random.Next(10, 120), paint);
        }
        canvas.Restore();
        canvas.Flush();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var image = SKImage.FromBitmap(bitmap);
        using var file = File.Create(path);
        image.Encode(SKEncodedImageFormat.Jpeg, 80).SaveTo(file);
    }
}
