using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Security;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Collections;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Files;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Collections and device folders as the Photos page lists and opens them.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoAlbumPostgresTests : IAsyncLifetime {
    private static readonly DateTimeOffset Added = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Library = Guid.NewGuid();
    private static readonly Guid SomeoneElse = Guid.NewGuid();
    private PostgresTestDatabase _database = null!;
    private Guid[] _photos = [];
    private Guid _private;
    private Guid _film;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        AddUser(db, TestUserContext.UserId, "owner");
        AddUser(db, SomeoneElse, "someone-else");
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = Library,
            Path = "/media/Photos",
            Label = "Photos",
            CreatedAt = Added,
            UpdatedAt = Added
        });
        _photos = [
            AddPhoto(db, "one", "/media/Photos/Phones/Phone/one.jpg", day: 1),
            AddPhoto(db, "two", "/media/Photos/Phones/Phone/2024/two.jpg", day: 2),
            AddPhoto(db, "three", "/media/Photos/Phones/Phone two/three.jpg", day: 3),
            AddPhoto(db, "four", "/media/Photos/Elsewhere/four.jpg", day: 4)
        ];
        _private = AddPhoto(db, "private", "/media/Photos/Elsewhere/private.jpg", day: 5, nsfw: true);
        _film = AddEntity(db, EntityKind.Movie, "film");
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = _photos[0],
            IsFavorite = true,
            UpdatedAt = Added
        });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Fact]
    public async Task AlbumsAreTheCollectionsWithPhotosThatTheViewerMayOpen() {
        Guid album;
        Guid foreign;
        await using (var db = _database.CreateContext()) {
            album = AddCollection(db, "garden", [.. _photos, _private, _film]);
            AddCollection(db, "Best", [_photos[1]], mode: CollectionMode.Dynamic);
            AddCollection(db, "Empty", []);
            AddCollection(db, "Films", [_film]);
            AddCollection(db, "Hidden", [_photos[0]], nsfw: true);
            AddCollection(db, "Shared", [_photos[0]], owner: SomeoneElse, shared: true);
            foreign = AddCollection(db, "Foreign", [_photos[0]], owner: SomeoneElse);
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var albums = (await Reads(read).ListAlbumsAsync(hideNsfw: true, CancellationToken.None)).Albums;

        Assert.Equal(
            [
                ("Best", PhotoAlbumKind.Smart, 1, true),
                ("Empty", PhotoAlbumKind.Album, 0, true),
                ("garden", PhotoAlbumKind.Album, 4, true),
                ("Shared", PhotoAlbumKind.Album, 1, false)
            ],
            albums.Select(found => (found.Title, found.Kind, found.PhotoCount, found.CanEdit)));
        Assert.Equal(["one", "four", "three"], albums.Single(found => found.Id == album).Covers.Select(cover => cover.Title));
        Assert.Equal(["four", "three", "two", "one"], await PhotosInAsync(read, album));
        Assert.Empty(await PhotosInAsync(read, foreign));
        Assert.Null(await Reads(read).GetAlbumAsync(foreign, hideNsfw: true, CancellationToken.None));
    }

    [Fact]
    public async Task ADeviceFolderHoldsEverythingBelowItAndNothingBesideIt() {
        var backedUpAt = Added.AddDays(3);
        await using (var db = _database.CreateContext()) {
            var log = new EfPhotoBackupLog(db);
            await log.RecordAsync(Library, "Phones/Phone", null, CancellationToken.None);
            await log.RecordAsync(Library, "Phones/Phone", backedUpAt, CancellationToken.None);
            await log.RecordAsync(Library, "Phones/Phone", backedUpAt.AddDays(-1), CancellationToken.None);
            await log.RecordAsync(Library, "Phones/Nothing yet", null, CancellationToken.None);
        }

        await using var read = _database.CreateContext();
        var device = Assert.Single((await Reads(read).ListAlbumsAsync(hideNsfw: true, CancellationToken.None)).Albums);

        Assert.Equal(
            ("Phone", PhotoAlbumKind.Device, "Photos/Phones/Phone", backedUpAt, 2),
            (device.Title, device.Kind, device.Location, device.LastBackupAt, device.PhotoCount));
        Assert.Equal(["two", "one"], await PhotosInAsync(read, device.Id));
    }

    [Fact]
    public async Task RefreshingRulesKeepsWhatStillMatches() {
        Guid collection;
        await using (var db = _database.CreateContext()) {
            collection = AddCollection(db, "Smart", [_photos[0], _photos[1]], mode: CollectionMode.Hybrid);
            db.CollectionItemDetails.Add(Item(collection, _photos[2], 9, CollectionItemSource.Manual));
            await db.SaveChangesAsync();
        }

        Assert.True(await RefreshAsync(collection, _photos[1], _photos[2], _photos[3], _photos[3]));
        Assert.False(await RefreshAsync(collection, _photos[3], _photos[1]));

        await using var after = _database.CreateContext();
        var items = after.CollectionItemDetails
            .Where(item => item.CollectionEntityId == collection)
            .OrderBy(item => item.SortOrder)
            .Select(item => new { item.ItemEntityId, item.Source })
            .ToArray();
        Assert.Equal([_photos[1], _photos[2], _photos[3]], items.Select(item => item.ItemEntityId));
        Assert.Equal(CollectionItemSource.Manual, items[1].Source);
    }

    private async Task<bool> RefreshAsync(Guid collection, params Guid[] matches) {
        await using var db = _database.CreateContext();
        return await new CollectionRefreshPersistenceService(db).RefreshCollectionItemsAsync(
            collection,
            matches.Select(id => new CollectionRuleMatch(EntityKind.Image, id)).ToArray(),
            CancellationToken.None);
    }

    private static async Task<string[]> PhotosInAsync(PrismediaDbContext db, Guid album) =>
        (await Reads(db).ListPhotosAsync(new PhotoQuery { HideNsfw = true, AlbumId = album }, 0, 10, CancellationToken.None))
        .Items.Select(photo => photo.Title).ToArray();

    private static EfEntityReadService Reads(PrismediaDbContext db) {
        ICurrentUserContext user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }

    private static Guid AddCollection(
        PrismediaDbContext db,
        string title,
        Guid[] items,
        CollectionMode mode = CollectionMode.Manual,
        Guid? owner = null,
        bool shared = false,
        bool nsfw = false) {
        var id = AddEntity(db, EntityKind.Collection, title, nsfw);
        db.CollectionDetails.Add(new CollectionDetailRow {
            EntityId = id,
            OwnerUserId = owner ?? TestUserContext.UserId,
            IsShared = shared,
            Mode = mode
        });
        var source = mode == CollectionMode.Manual ? CollectionItemSource.Manual : CollectionItemSource.Dynamic;
        db.CollectionItemDetails.AddRange(items.Select((item, index) => Item(id, item, index, source)));
        return id;
    }

    private static CollectionItemDetailRow Item(Guid collection, Guid item, int order, CollectionItemSource source) => new() {
        Id = Guid.NewGuid(),
        CollectionEntityId = collection,
        ItemEntityId = item,
        Source = source,
        SortOrder = order,
        AddedAt = Added
    };

    private static Guid AddPhoto(PrismediaDbContext db, string title, string path, int day, bool nsfw = false) {
        var id = AddEntity(db, EntityKind.Image, title, nsfw);
        db.ImageDetails.Add(new ImageDetailRow { EntityId = id, TakenAtLocal = new DateTime(2024, 1, day), ReadAt = Added });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = id,
            Role = EntityFileRole.Source,
            Path = path,
            CreatedAt = Added,
            UpdatedAt = Added
        });
        return id;
    }

    private static Guid AddEntity(PrismediaDbContext db, EntityKind kind, string title, bool nsfw = false) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = kind.ToCode(),
            Title = title,
            IsNsfw = nsfw,
            CreatedAt = Added,
            UpdatedAt = Added
        });
        return id;
    }

    private static void AddUser(PrismediaDbContext db, Guid id, string name) =>
        db.Users.Add(new UserRow {
            Id = id,
            Username = name,
            NormalizedUsername = name,
            DisplayName = name,
            Role = UserRole.Admin,
            Enabled = true,
            CreatedAt = Added,
            UpdatedAt = Added
        });
}
