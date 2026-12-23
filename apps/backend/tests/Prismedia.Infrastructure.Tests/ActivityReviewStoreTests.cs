using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Consumption;
using Prismedia.Application.Consumption.Reviews;
using Prismedia.Application.Security;
using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Consumption;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>A review may only ever speak of what its own viewer did and may see.</summary>
public sealed class ActivityReviewStoreTests {
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-06-18T12:00:00Z");
    private static readonly ViewerCalendar Calendar = ViewerCalendar.For("UTC");

    [Fact]
    public async Task OnlyTheViewersOwnActivityIsReviewedEvenForAnAdmin() {
        await using var db = CreateContext();
        var own = Entity(db, EntityKind.Movie, "Own");
        var other = Entity(db, EntityKind.Movie, "Someone Else's");
        Play(db, own);
        Play(db, other, userId: Guid.NewGuid());
        Play(db, other, userId: null);
        await db.SaveChangesAsync();

        var review = await ReviewAsync(db, TestUserContext.Admin());

        Assert.Equal(["Own"], review.Titles.Select(title => title.Title));
        Assert.Equal(600, Assert.Single(review.Cards.OfType<ActivityReviewTotalCard>()).ActiveSeconds);
    }

    [Fact]
    public async Task HiddenTitlesPeopleAndTagsStayOutWhenTheViewerHidesThem() {
        await using var db = CreateContext();
        var hiddenPerson = Entity(db, EntityKind.Person, "Hidden Person", isNsfw: true);
        var hiddenTag = Entity(db, EntityKind.Tag, "Hidden Tag", isNsfw: true);
        var people = Enumerable.Range(1, 3).Select(index => Entity(db, EntityKind.Person, $"Person {index}")).Append(hiddenPerson).ToArray();
        var tags = Enumerable.Range(1, 3).Select(index => Entity(db, EntityKind.Tag, $"Tag {index}")).Append(hiddenTag).ToArray();
        for (var index = 0; index < 3; index++) {
            var movie = Entity(db, EntityKind.Movie, $"Movie {index}");
            Play(db, movie);
            foreach (var person in people) Link(db, movie, person, RelationshipKind.Credits, """{"role":"actor"}""");
            foreach (var tag in tags) Link(db, movie, tag, RelationshipKind.Tags);
        }
        Play(db, Entity(db, EntityKind.Movie, "Hidden Movie", isNsfw: true));
        Play(db, Entity(db, EntityKind.VideoEpisode, "Hidden Episode", parent: Entity(db, EntityKind.VideoSeries, "Hidden Series", isNsfw: true)));
        await db.SaveChangesAsync();

        var hidden = await ReviewAsync(db, TestUserContext.Admin(), hideNsfw: true);
        var shown = await ReviewAsync(db, TestUserContext.Admin(), hideNsfw: false);

        Assert.DoesNotContain(hidden.Titles, title => title.Title.StartsWith("Hidden", StringComparison.Ordinal));
        Assert.Equal(3, Assert.Single(hidden.Cards.OfType<ActivityReviewTotalCard>()).TitleCount);
        Assert.Equal(3, Assert.Single(hidden.Cards.OfType<ActivityReviewPeopleCard>()).People.Count);
        Assert.Contains(shown.Titles, title => title.Title == "Hidden Series");
        Assert.Equal(4, Assert.Single(shown.Cards.OfType<ActivityReviewTagsCard>()).Tags.Count);
    }

    [Fact]
    public async Task LibrariesTheViewerCannotOpenStayOutOfReviewsAndYears() {
        await using var db = CreateContext();
        var open = Library(db, "Open");
        var closed = Library(db, "Closed");
        Play(db, Entity(db, EntityKind.Book, "Open Book", library: open));
        Play(db, Entity(db, EntityKind.Book, "Closed Book", library: closed));
        Play(db, Entity(db, EntityKind.Book, "Closed Older Book", library: closed), at: Now.AddYears(-1));
        await db.SaveChangesAsync();
        var member = TestUserContext.Member(open);

        var review = await ReviewAsync(db, member);
        var years = await Service(db, member).GetYearsAsync(Calendar, hideNsfw: false, default);

        Assert.Equal(["Open Book"], review.Titles.Select(title => title.Title));
        Assert.Empty(years.Earlier);
        Assert.Equal([2025], (await Service(db, TestUserContext.Admin()).GetYearsAsync(Calendar, hideNsfw: false, default)).Earlier);
    }

    [Fact]
    public async Task OnlyPeopleOnScreenCountAsPeopleSeen() {
        await using var db = CreateContext();
        var people = Enumerable.Range(1, 3).Select(index => Entity(db, EntityKind.Person, $"Actor {index}")).ToArray();
        var director = Entity(db, EntityKind.Person, "Director");
        for (var index = 0; index < 4; index++) {
            var movie = Entity(db, EntityKind.Movie, $"Movie {index}");
            Play(db, movie);
            foreach (var person in people) Link(db, movie, person, RelationshipKind.Credits, """{"role":"actor"}""");
            Link(db, movie, director, RelationshipKind.Credits, """{"role":"director"}""");
        }
        await db.SaveChangesAsync();

        var card = Assert.Single((await ReviewAsync(db, TestUserContext.Admin())).Cards.OfType<ActivityReviewPeopleCard>());

        Assert.Equal(people.Order(), card.People.Select(person => person.TitleId).Order());
    }

    [Fact]
    public async Task ATitleIsKnownWhenAnyPartOfItWasOpenedBefore() {
        await using var db = CreateContext();
        var series = Entity(db, EntityKind.VideoSeries, "Series");
        var season = Entity(db, EntityKind.VideoSeason, "Season", parent: series);
        Play(db, Entity(db, EntityKind.VideoEpisode, "Earlier Episode", parent: season), at: Now.AddMonths(-6));
        await db.SaveChangesAsync();

        var known = await new EfActivityReviewStore(db, TestUserContext.Admin())
            .LoadKnownBeforeAsync(ActivityReviewPeriod.Between(Now.AddDays(-30), Now, Calendar), default);

        Assert.Contains(series, known);
    }

    private static ActivityReviewService Service(PrismediaDbContext db, ICurrentUserContext viewer) => new(new EfActivityReviewStore(db, viewer), new Clock());

    private static Task<ActivityReviewResponse> ReviewAsync(PrismediaDbContext db, ICurrentUserContext viewer, bool hideNsfw = false) =>
        Service(db, viewer).ReviewAsync(Now.AddDays(-30), Now, Calendar, new ActivityReviewFilter(null, null, hideNsfw), default);

    private static Guid Entity(PrismediaDbContext db, EntityKind kind, string title, bool isNsfw = false, Guid? parent = null, Guid? library = null) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow { Id = id, KindCode = kind.ToCode(), Title = title, IsNsfw = isNsfw, ParentEntityId = parent, CreatedAt = Now, UpdatedAt = Now });
        if (library is not null) db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = id, LibraryRootId = library });
        return id;
    }

    private static Guid Library(PrismediaDbContext db, string label) {
        var id = Guid.NewGuid();
        db.LibraryRoots.Add(new LibraryRootRow { Id = id, Path = $"/media/{label}", Label = label, Enabled = true, CreatedAt = Now, UpdatedAt = Now });
        return id;
    }

    private static void Play(PrismediaDbContext db, Guid entity, DateTimeOffset? at = null) => Play(db, entity, TestUserContext.UserId, at);

    private static void Play(PrismediaDbContext db, Guid entity, Guid? userId, DateTimeOffset? at = null) {
        var start = at ?? Now.AddDays(-2);
        db.EntityConsumptionEvents.Add(new EntityConsumptionEventRow {
            Id = Guid.NewGuid(), EntityId = entity, UserId = userId, Kind = ConsumptionEventKind.Accessed, OccurredAt = start, CreatedAt = start
        });
        db.EntityConsumptionDays.Add(new EntityConsumptionDayRow {
            Id = Guid.NewGuid(), EntityId = entity, UserId = userId, Kind = ConsumptionActivityKind.Viewing,
            ActivityDate = DateOnly.FromDateTime(start.UtcDateTime), DurationSeconds = 600
        });
    }

    private static void Link(PrismediaDbContext db, Guid entity, Guid target, RelationshipKind kind, string? metadata = null) =>
        db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
            EntityId = entity, TargetEntityId = target, RelationshipCode = kind.ToCode(), MetadataJson = metadata, CreatedAt = Now
        });

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class Clock : TimeProvider {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
