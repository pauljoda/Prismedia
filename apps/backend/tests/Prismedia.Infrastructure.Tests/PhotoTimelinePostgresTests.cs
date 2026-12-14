using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Photos;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// The timeline and its photo pages are read separately and joined by position, so both must list the same
/// photos in the same order. These run the real queries and the triggers that track each photo's library.
/// </summary>
[Trait("Category", "PostgreSQL")]
public sealed class PhotoTimelinePostgresTests : IAsyncLifetime {
    private static readonly Guid Phone = Guid.NewGuid();
    private static readonly Guid Downloads = Guid.NewGuid();
    private static readonly DateTimeOffset Added = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() {
        _database = await PostgresTestDatabase.CreateAsync();
        await using var db = _database.CreateContext();
        db.Users.Add(new UserRow {
            Id = TestUserContext.UserId,
            Username = "viewer",
            NormalizedUsername = "viewer",
            DisplayName = "Viewer",
            Role = UserRole.Admin,
            Enabled = true,
            CreatedAt = Added,
            UpdatedAt = Added
        });
        AddLibrary(db, Phone, "Phone");
        AddLibrary(db, Downloads, "Downloads");
        AddPhoto(db, "late", Phone, new DateTime(2024, 8, 1, 23, 59, 59), 4000, 3000);
        AddPhoto(db, "early", Phone, new DateTime(2024, 8, 1, 0, 0, 0), 3000, 4000, rating: 4);
        AddPhoto(db, "loved", Phone, new DateTime(2024, 8, 1, 12, 0, 0), 100, 4000, favorite: true);
        AddPhoto(db, "next-day", Phone, new DateTime(2024, 8, 2, 0, 0, 0), 12000, 1000);
        AddPhoto(db, "year-before", Downloads, new DateTime(2023, 8, 1, 9, 0, 0), null, null);
        AddPhoto(db, "same-moment-added-later", Downloads, new DateTime(2023, 8, 1, 9, 0, 0), 200, 100, added: Added.AddDays(1));
        AddPhoto(db, "private", Phone, new DateTime(2022, 5, 5, 9, 0, 0), 100, 100, nsfw: true);
        AddPhoto(db, "undated", Downloads, null, 300, 200);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() {
        if (_database is not null) await _database.DisposeAsync();
    }

    [Fact]
    public async Task DaysFollowLocalDatesAndPagesMatchTheirPositions() {
        await using var db = _database.CreateContext();
        var query = new PhotoQuery { HideNsfw = true };

        var timeline = await Reads(db).GetTimelineAsync(query, CancellationToken.None);

        Assert.Equal(
            [(Day(2024, 8, 2), "500"), (Day(2024, 8, 1), "133,20,75"), (Day(2023, 8, 1), "200,100"), (null, "150")],
            timeline.Days.Select(day => (day.Date, string.Join(',', day.Shapes))));
        Assert.Equal(7, timeline.TotalCount);

        var first = await Reads(db).ListPhotosAsync(query, 0, 4, CancellationToken.None);
        var second = await Reads(db).ListPhotosAsync(query, 4, 4, CancellationToken.None);
        Assert.Equal(
            ["next-day", "late", "loved", "early", "same-moment-added-later", "year-before", "undated"],
            first.Items.Concat(second.Items).Select(photo => photo.Title));
        Assert.Equal((7, 7), (first.TotalCount, second.TotalCount));
    }

    [Fact]
    public async Task FiltersAndHiddenLibrariesApplyToEveryRead() {
        await using var db = _database.CreateContext();

        var phone = await Reads(db).GetTimelineAsync(new PhotoQuery { LibraryRootId = Phone }, CancellationToken.None);
        Assert.Equal([Day(2024, 8, 2), Day(2024, 8, 1), Day(2022, 5, 5)], phone.Days.Select(day => day.Date));

        var favorites = await Reads(db).ListPhotosAsync(new PhotoQuery { Favorite = true }, 0, 10, CancellationToken.None);
        Assert.Equal(("loved", 1), (Assert.Single(favorites.Items).Title, favorites.TotalCount));

        var member = Reads(db, TestUserContext.Member(Downloads));
        Assert.Equal(3, (await member.GetTimelineAsync(new PhotoQuery(), CancellationToken.None)).TotalCount);
        Assert.Equal(0, (await member.GetTimelineAsync(new PhotoQuery { LibraryRootId = Phone }, CancellationToken.None)).TotalCount);
        Assert.Empty((await member.GetDayCoversAsync(new PhotoQuery(), [Day(2024, 8, 1)!.Value], CancellationToken.None)).Covers);
    }

    [Fact]
    public async Task ListsNarrowToALibraryAndWhatHoldsSomethingFromIt() {
        await using var db = _database.CreateContext();
        AddEntity(db, EntityKind.Gallery, "camera roll", library: Phone);
        AddEntity(db, EntityKind.Gallery, "saved", library: Downloads);
        var series = AddEntity(db, EntityKind.VideoSeries, "series");
        AddEntity(db, EntityKind.VideoEpisode, "episode", AddEntity(db, EntityKind.VideoSeason, "season", series), Downloads);
        await db.SaveChangesAsync();

        Assert.Equal(["camera roll"], await TitlesAsync(EntityKind.Gallery, Phone));
        Assert.Equal(["same-moment-added-later", "undated", "year-before"], await TitlesAsync(EntityKind.Image, Downloads));
        Assert.Equal(["series"], await TitlesAsync(EntityKind.VideoSeries, Downloads));
        Assert.Empty(await TitlesAsync(EntityKind.VideoSeries, Phone));

        async Task<string[]> TitlesAsync(EntityKind kind, Guid library) => (await ((IEntityReadService)Reads(db)).ListAsync(
                new EntityListQuery { Kind = kind.ToCode(), LibraryRootId = library }, CancellationToken.None))
            .Items.Select(item => item.Title).ToArray();
    }

    [Fact]
    public async Task ADayIsRepresentedByAFavoriteThenTheHighestRatedThenTheLatest() {
        await using var db = _database.CreateContext();
        DateOnly[] days = [Day(2024, 8, 1)!.Value, Day(2024, 8, 2)!.Value, Day(2023, 8, 1)!.Value, Day(2020, 1, 1)!.Value];

        var covers = await Reads(db).GetDayCoversAsync(new PhotoQuery(), days, CancellationToken.None);

        Assert.Equal([(days[1], "next-day"), (days[0], "loved")], covers.Covers.Take(2).Select(cover => (cover.Date, cover.Photo.Title)));
        Assert.Equal(days[2], covers.Covers[2].Date);
        Assert.Equal(3, covers.Covers.Count);

        var unloved = db.UserEntityStates.Single(state => state.IsFavorite);
        unloved.IsFavorite = false;
        await db.SaveChangesAsync();
        covers = await Reads(db).GetDayCoversAsync(new PhotoQuery(), [days[0]], CancellationToken.None);
        Assert.Equal("early", Assert.Single(covers.Covers).Photo.Title);
    }

    private static DateOnly? Day(int year, int month, int day) => new DateOnly(year, month, day);

    private static void AddLibrary(PrismediaDbContext db, Guid id, string label) =>
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = id,
            Path = $"/media/{label}",
            Label = label,
            Enabled = true,
            Recursive = true,
            ScanImages = true,
            CreatedAt = Added,
            UpdatedAt = Added
        });

    private static Guid AddEntity(PrismediaDbContext db, EntityKind kind, string title, Guid? parent = null, Guid? library = null) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = kind.ToCode(), Title = title, ParentEntityId = parent, CreatedAt = Added, UpdatedAt = Added
        });
        if (library is { } root) db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = root });
        return id;
    }

    private static void AddPhoto(
        PrismediaDbContext db,
        string title,
        Guid library,
        DateTime? taken,
        int? width,
        int? height,
        bool nsfw = false,
        bool favorite = false,
        int? rating = null,
        DateTimeOffset? added = null) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = EntityKind.Image.ToCode(),
            Title = title,
            IsNsfw = nsfw,
            CreatedAt = added ?? Added,
            UpdatedAt = Added
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = library });
        db.EntityTechnical.Add(new EntityTechnicalRow { EntityId = id, Width = width, Height = height, UpdatedAt = Added });
        if (taken is not null) {
            db.ImageDetails.Add(new ImageDetailRow { EntityId = id, TakenAtLocal = taken });
        }
        if (favorite || rating is not null) {
            db.UserEntityStates.Add(new UserEntityStateRow {
                UserId = TestUserContext.UserId,
                EntityId = id,
                IsFavorite = favorite,
                RatingValue = rating,
                UpdatedAt = Added
            });
        }
    }

    private static EfEntityReadService Reads(PrismediaDbContext db, ICurrentUserContext? viewer = null) {
        var user = viewer ?? TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }
}
