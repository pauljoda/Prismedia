using Prismedia.Application.Collections;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Photos;
using Prismedia.Application.Places;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Contracts.Places;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Collections;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Media.Persistence;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Places;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// The map, the timeline, and albums have to agree on which photos belong to a place or trip, and a place
/// someone entered has to last.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoMapPostgresTests : IAsyncLifetime {
    private static readonly DateTimeOffset Added = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime TripStart = new(2025, 5, 12, 9, 0, 0);
    private static readonly Guid Library = Guid.NewGuid();
    private static readonly PlaceDirectory Places = new();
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
        for (var week = 0; week < 12; week++) {
            AddPhoto(db, $"home {week}", new DateTime(2025, 3, 1).AddDays(week * 7), 51.4552, -2.5967);
        }
        for (var shot = 0; shot < 6; shot++) AddPhoto(db, $"wanaka {shot}", TripStart.AddMinutes(shot), -44.70 + shot * 0.001, 169.14);
        for (var shot = 0; shot < 4; shot++) AddPhoto(db, $"oamaru {shot}", TripStart.AddDays(2).AddMinutes(shot), -45.0966, 170.9714);
        AddPhoto(db, "camera", TripStart.AddDays(2).AddMinutes(40), null, null);
        AddPhoto(db, "receipt", TripStart.AddDays(1), null, null, screenshot: true);
        AddPhoto(db, "undated", null, null, null, screenshot: true);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Fact]
    public async Task MarkersAndTheTimelineAgreeOnWhatAPlaceHolds() {
        await using var db = _database.CreateContext();
        var map = Map(db);
        var trip = new PhotoQuery { TakenFrom = new DateOnly(2025, 5, 12), TakenTo = new DateOnly(2025, 5, 14) };

        var overview = await map.GetOverviewAsync(trip, CancellationToken.None);
        Assert.Equal((10, 1, 14), (overview.PlacedCount, overview.UnplacedCount, overview.Days.Count));

        var markers = (await map.GetPlacesAsync(trip, 8, GeoArea.World, CancellationToken.None)).Places;
        Assert.Equal(["Wanaka", "Oamaru"], markers.Select(place => place.Name));
        Assert.Equal((6, new DateOnly(2025, 5, 12)), (markers[0].Count, markers[0].FirstDay));
        foreach (var marker in markers) {
            var area = new GeoArea(marker.Area.West, marker.Area.South, marker.Area.East, marker.Area.North);
            var listed = await Reads(db).ListPhotosAsync(trip with { Area = area }, 0, 50, CancellationToken.None);
            Assert.Equal(marker.Count, listed.TotalCount);
            Assert.Contains(listed.Items, photo => photo.Id == marker.Cover.Id);
        }

        var everywhere = await map.GetPlacesAsync(new PhotoQuery(), 1, GeoArea.World, CancellationToken.None);
        Assert.Equal(["Bristol", "Otago"], everywhere.Places.Select(place => place.Name).Order());
        Assert.Equal("Bristol", Assert.Single((await map.GetPlacesAsync(
            new PhotoQuery(), 1, new GeoArea(-20, 30, 20, 70), CancellationToken.None)).Places).Name);
    }

    [Fact]
    public async Task ATripIsSuggestedUntilItHasAnAlbumOrIsDismissed() {
        var trip = Assert.Single(await TripsAsync());
        Assert.Equal("Wanaka and Oamaru", trip.Name);
        Assert.Equal((new DateOnly(2025, 5, 12), new DateOnly(2025, 5, 14)), (trip.FirstDay, trip.LastDay));
        Assert.Equal(["Wanaka", "Oamaru"], trip.Stops.Select(stop => stop.Name));
        // The camera without a place came along; the screenshot is no memory of the trip.
        Assert.Equal((11, 4, null, false), (trip.Count, trip.Covers.Count, trip.AlbumId, trip.IsDismissed));

        await using (var db = _database.CreateContext()) {
            var dismissals = new EfPhotoTripStore(db, TestUserContext.Admin());
            await dismissals.SetDismissedAsync(trip.FirstDay, trip.LastDay, true, CancellationToken.None);
            Assert.True((await TripsAsync())[0].IsDismissed);
            await dismissals.SetDismissedAsync(trip.LastDay, trip.LastDay, false, CancellationToken.None);
            Assert.False((await TripsAsync())[0].IsDismissed);
        }

        Guid? album;
        await using (var db = _database.CreateContext()) {
            album = await Trips(db).MakeAlbumAsync(
                new PhotoTripAlbumRequest(trip.FirstDay, trip.LastDay, "South Island"), false, CancellationToken.None);
            Assert.Null(await Trips(db).MakeAlbumAsync(
                new PhotoTripAlbumRequest(new DateOnly(2024, 1, 1), new DateOnly(2024, 1, 3), "Nowhere"), false, CancellationToken.None));
        }
        await using var read = _database.CreateContext();
        Assert.Equal(11, (await Reads(read).GetAlbumAsync(album!.Value, false, CancellationToken.None))!.PhotoCount);
        Assert.Equal(album, (await TripsAsync())[0].AlbumId);
    }

    [Fact]
    public async Task ATownIsCalledWhatPeopleCallItEverywhere() {
        var wanaka = new PlaceName("Wanaka", "Otago", "New Zealand");
        Assert.Equal(new Town("Wanaka", "Otago", "New Zealand", false), (await TownAsync(0)));

        // The name of another town, which joins the two as if they had always been one.
        await RenameAsync(wanaka, "Oamaru");
        Assert.Equal(new Town("Oamaru", "Otago", "New Zealand", true), await TownAsync(0));
        Assert.Equal("Oamaru", Assert.Single(await TripsAsync()).Name);
        var joined = new PlaceName("Oamaru", "Otago", "New Zealand");

        await RenameAsync(joined, "The lakes");
        var trip = Assert.Single(await TripsAsync());
        Assert.Equal(("The lakes", false), (trip.Name, trip.IsRenamed));
        Assert.Equal(["The lakes", "The lakes"], trip.Stops.Select(stop => stop.Name));
        await using (var db = _database.CreateContext()) {
            var map = Map(db);
            Assert.Equal("The lakes", Assert.Single((await map.SearchPlacesAsync("the lak, ota", 5, CancellationToken.None)).Places).Name);
            Assert.Equal("The lakes", (await map.SuggestPlaceAsync(_ids["camera"], false, CancellationToken.None)).Place!.Name);
            var details = await Reads(db).GetAsync(_ids["wanaka 0"], false, CancellationToken.None);
            Assert.Equal("The lakes, Otago, New Zealand", details!.Capabilities.OfType<PhotoMetadataCapability>().Single().PlaceName);
            Assert.False(await Names(db).RenameAsync(wanaka, "Gone", CancellationToken.None));
        }

        await RenameAsync(new PlaceName("The lakes", "Otago", "New Zealand"), null);
        Assert.Equal(("Wanaka", "Oamaru"), ((await TownAsync(0))!.Name, (await TownAsync(1))!.Name));
        Assert.Equal("Wanaka and Oamaru", Assert.Single(await TripsAsync()).Name);
    }

    [Fact]
    public async Task ATripKeepsItsNameAsItGrows() {
        var trip = Assert.Single(await TripsAsync());
        await using (var db = _database.CreateContext()) {
            var store = new EfPhotoTripStore(db, TestUserContext.Admin());
            await store.SetNameAsync(trip.FirstDay, trip.LastDay, "Summer", CancellationToken.None);
            await store.SetNameAsync(trip.FirstDay, trip.LastDay, "Two lakes", CancellationToken.None);
            AddPhoto(db, "wanaka later", TripStart.AddDays(3), -44.70, 169.14);
            await db.SaveChangesAsync();
        }
        var grown = Assert.Single(await TripsAsync());
        Assert.Equal((new DateOnly(2025, 5, 15), "Two lakes", true), (grown.LastDay, grown.Name, grown.IsRenamed));

        await using var undo = _database.CreateContext();
        await new EfPhotoTripStore(undo, TestUserContext.Admin()).SetNameAsync(grown.FirstDay, grown.LastDay, null, CancellationToken.None);
        Assert.Equal(("Wanaka and Oamaru", false), ((await TripsAsync())[0].Name, (await TripsAsync())[0].IsRenamed));
    }

    [Fact]
    public async Task APlaceSomeoneEnteredSurvivesReadingTheFileAgain() {
        Assert.Equal(["camera"], await WithoutPlaceAsync());
        await using var db = _database.CreateContext();
        var suggestion = await Map(db).SuggestPlaceAsync(_ids["camera"], false, CancellationToken.None);
        Assert.Equal(("Oamaru", 37), (suggestion.Place!.Name, suggestion.MinutesApart));

        await new EfPhotoReviewStore(db).SetLocationAsync(
            [_ids["camera"]], new PhotoLocation(suggestion.Place.Latitude, suggestion.Place.Longitude, null), false, CancellationToken.None);
        await using (var scan = _database.CreateContext()) {
            await new LibraryScanPersistenceService(scan).SavePhotoReadingAsync(
                _ids["camera"], new PhotoFileReading(PhotoMetadata.Empty, 4000, 3000, null, "jpg"), CancellationToken.None);
        }
        Assert.Empty(await WithoutPlaceAsync());

        await using var undo = _database.CreateContext();
        await new EfPhotoReviewStore(undo).SetLocationAsync([_ids["camera"]], null, false, CancellationToken.None);
        var detail = await undo.ImageDetails.FindAsync(_ids["camera"]);
        Assert.Equal((null, false, 0), (detail!.Latitude, detail.IsPlaceManual, detail.ReaderVersion));
        Assert.Equal(["camera"], await WithoutPlaceAsync());
    }

    [Fact]
    public async Task PhotosFromACameraWithAWrongClockMoveTogetherOnceAndFindTheirPlace() {
        Guid[] selected = [_ids["camera"], _ids["receipt"], _ids["undated"]];
        var recorded = TripStart.AddDays(1);
        // Both were really taken while the phone was in Wanaka, a day and ten minutes earlier.
        var shift = TimeSpan.FromMinutes(-(24 * 60 + 10));

        await using (var db = _database.CreateContext()) {
            var before = await Map(db).DescribeSelectionAsync(selected, TimeSpan.Zero, false, CancellationToken.None);
            Assert.Equal((3, 2, recorded, 0, 0), (before.Count, before.DatedCount, before.FirstTakenAt, before.EnteredDateCount, before.PlacedCount));
            Assert.Null(before.Suggestion.Place);
            var moved = await Map(db).DescribeSelectionAsync([_ids["receipt"]], shift, false, CancellationToken.None);
            Assert.Equal(("Wanaka", 10), (moved.Suggestion.Place!.Name, moved.Suggestion.MinutesApart));
        }

        Assert.Equal(2, await StoreAsync(store => store.ShiftTakenAtAsync(selected, recorded, shift, CancellationToken.None)));
        // The same request again, as after a lost answer, has to leave the photos where they are.
        Assert.Null(await StoreAsync(store => store.ShiftTakenAtAsync(selected, recorded, shift, CancellationToken.None)));

        await using var read = _database.CreateContext();
        var after = await Map(read).DescribeSelectionAsync(selected, TimeSpan.Zero, false, CancellationToken.None);
        Assert.Equal((2, recorded + shift, 2), (after.DatedCount, after.FirstTakenAt, after.EnteredDateCount));
        var camera = await read.ImageDetails.FindAsync(_ids["camera"]);
        Assert.Equal((TripStart.AddDays(2).AddMinutes(40) + shift, PhotoDateSource.Manual), (camera!.TakenAtLocal, camera.DateSource));
        Assert.Null((await read.ImageDetails.FindAsync(_ids["undated"]))!.DateSource);
    }

    [Fact]
    public async Task FillingInAPlaceLeavesTheOnesPhotosAlreadyHave() {
        Guid[] selected = [_ids["camera"], _ids["oamaru 0"]];
        var bristol = new PhotoLocation(51.4552, -2.5967, null);

        Assert.Equal(1, await StoreAsync(async store => await store.SetLocationAsync(selected, bristol, true, CancellationToken.None)));
        await using (var db = _database.CreateContext()) {
            Assert.Equal(-45.0966, (await db.ImageDetails.FindAsync(_ids["oamaru 0"]))!.Latitude);
            Assert.Equal(bristol.Latitude, (await db.ImageDetails.FindAsync(_ids["camera"]))!.Latitude);
        }

        Assert.Equal(2, await StoreAsync(async store => await store.SetLocationAsync(selected, bristol, false, CancellationToken.None)));
        await using var read = _database.CreateContext();
        Assert.Equal(bristol.Latitude, (await read.ImageDetails.FindAsync(_ids["oamaru 0"]))!.Latitude);
    }

    private async Task<int?> StoreAsync(Func<EfPhotoReviewStore, Task<int?>> change) {
        await using var db = _database.CreateContext();
        return await change(new EfPhotoReviewStore(db));
    }

    private async Task<IReadOnlyList<PhotoTripSummary>> TripsAsync() {
        await using var db = _database.CreateContext();
        return (await Trips(db).ListAsync(false, CancellationToken.None)).Trips;
    }

    private async Task RenameAsync(PlaceName place, string? name) {
        await using var db = _database.CreateContext();
        Assert.True(await Names(db).RenameAsync(place, name, CancellationToken.None));
    }

    /// <summary>The town of a marker on the trip's map, which starts in Wanaka and goes on to Oamaru.</summary>
    private async Task<Town?> TownAsync(int marker) {
        await using var db = _database.CreateContext();
        var trip = new PhotoQuery { TakenFrom = new DateOnly(2025, 5, 12), TakenTo = new DateOnly(2025, 5, 14) };
        return (await Map(db).GetPlacesAsync(trip, 8, GeoArea.World, CancellationToken.None)).Places[marker].Town;
    }

    private async Task<string[]> WithoutPlaceAsync() {
        await using var db = _database.CreateContext();
        var page = await Reads(db).ListPhotosAsync(
            new PhotoQuery { ReviewList = PhotoReviewList.NoPlace }, 0, 10, CancellationToken.None);
        return page.Items.Select(photo => photo.Title).ToArray();
    }

    private static PhotoMapService Map(PrismediaDbContext db) => new(Reads(db), Names(db));

    private static PlaceNameService Names(PrismediaDbContext db) => new(Places, new EfTownNameStore(db));

    private static PhotoTripService Trips(PrismediaDbContext db) {
        var user = TestUserContext.Admin();
        return new PhotoTripService(Reads(db), Names(db), new EfPhotoTripStore(db, user),
            new CollectionCommandService(
                new CollectionCommandPersistence(
                    db, new EfEntityCatalogQuery(db, new EfEntityLibraryVisibilityFilter(db, user))),
                Reads(db),
                null!,
                new CollectionRefreshPersistenceService(db), user));
    }

    private static EfEntityReadService Reads(PrismediaDbContext db) {
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db),
            placeNames: Names(db));
    }

    private void AddPhoto(
        PrismediaDbContext db,
        string title,
        DateTime? takenAt,
        double? latitude,
        double? longitude,
        bool screenshot = false) {
        var id = _ids[title] = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = EntityKind.Image.ToCode(), Title = title, CreatedAt = Added, UpdatedAt = Added
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = Library });
        db.ImageDetails.Add(new ImageDetailRow {
            EntityId = id, TakenAtLocal = takenAt, DateSource = takenAt is null ? null : PhotoDateSource.Embedded,
            Latitude = latitude, Longitude = longitude, IsScreenshot = screenshot, ReadAt = Added
        });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source, Path = $"/media/Photos/{title}.jpg",
            CreatedAt = Added, UpdatedAt = Added
        });
    }
}
