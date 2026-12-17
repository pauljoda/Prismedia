using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Exercises the real schema, ancestor resolution, visibility and paged editor queries.</summary>
[Trait("Category", "PostgreSQL")]
public sealed class VisualFilterPostgresTests {
    private static readonly VisualFilterAdjustments Night = new(37, 6, -2, 0, 5, 10);
    private static readonly VisualFilterAdjustments Original = new(0, 0, 0, 0, 0, 0);

    [Fact]
    public async Task OverridesWinAsWholeProfilesEvenWhenNeutralAndDeletionRestoresTheCurrentParent() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var series = Add(db, EntityKind.VideoSeries);
        var season = Add(db, EntityKind.VideoSeason, series);
        var episode = Add(db, EntityKind.VideoEpisode, season, source: true);
        var direct = Add(db, EntityKind.VideoEpisode, series, source: true);
        var orphan = Add(db, EntityKind.VideoEpisode, source: true);
        var gallery = Add(db, EntityKind.Gallery);
        var image = Add(db, EntityKind.Image, gallery, source: true);
        var movie = Add(db, EntityKind.Movie, source: true);
        var tag = Add(db, EntityKind.Tag);
        await db.SaveChangesAsync();

        var admin = TestUserContext.Admin();
        var service = new VisualFilterService(Store(db, admin), admin);
        var viewer = TestUserContext.MemberAs(Guid.NewGuid());
        await using var other = database.CreateContext();
        var read = Store(other, viewer);
        Assert.Null(await service.SetAsync(tag, Night, false, default));
        Assert.Null((await read.GetAsync(episode, false, default))!.Effective);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new VisualFilterService(read, viewer).SetAsync(series, Night, false, default));

        await service.SetAsync(series, Night, false, default);
        Assert.Equal(series, (await read.GetAsync(direct, false, default))!.Inherited!.EntityId);
        Assert.Null((await read.GetAsync(orphan, false, default))!.Effective);
        Assert.Equal(orphan, (await service.SetAsync(orphan, Night, false, default))!.Effective!.EntityId);
        Assert.Equal(Night, (await read.GetAsync(episode, false, default))!.Effective!.Adjustments);
        var seasonProfile = Original with { Warmth = 20 };
        var local = await service.SetAsync(season, seasonProfile, false, default);
        Assert.Equal(series, local!.Inherited!.EntityId);
        Assert.Equal(seasonProfile, (await read.GetAsync(episode, false, default))!.Effective!.Adjustments);

        await service.SetAsync(episode, Original, false, default);
        var state = (await read.GetAsync(episode, false, default))!;
        Assert.False(state.CanEdit);
        Assert.Equal(Original, state.Effective!.Adjustments);
        Assert.Equal(season, state.Inherited!.EntityId);
        await service.SetAsync(season, null, false, default);
        var changed = Night with { Hue = -180 };
        await service.SetAsync(series, changed, false, default);
        Assert.Equal(Original, (await read.GetAsync(episode, false, default))!.Effective!.Adjustments);
        Assert.Equal(changed, (await service.SetAsync(episode, null, false, default))!.Effective!.Adjustments);

        Assert.Null((await read.GetAsync(movie, false, default))!.Effective);
        await service.SetAsync(movie, Night, false, default);
        await db.Entities.Where(row => row.Id == movie).ExecuteDeleteAsync();
        Assert.False(await db.EntityVisualFilters.AnyAsync(row => row.EntityId == movie));
        await service.SetAsync(gallery, Night, false, default);
        Assert.Equal(gallery, (await read.GetAsync(image, false, default))!.Effective!.EntityId);
        Assert.Equal(image, Assert.Single((await read.SourcesAsync(gallery, false, null, 0, 10, default))!.Items).EntityId);
        Assert.Empty(await db.UserEntityStates.ToArrayAsync());
    }

    [Fact]
    public async Task PreviewScopeExcludesUnavailableOrHiddenDescendantsAndReportsCloserOverrides() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var series = Add(db, EntityKind.VideoSeries);
        var season = Add(db, EntityKind.VideoSeason, series, title: "Winter");
        var episode = Add(db, EntityKind.VideoEpisode, season, source: true, title: "Snow");
        var direct = Add(db, EntityKind.VideoEpisode, series, source: true);
        var restricted = Add(db, EntityKind.VideoEpisode, season, source: true);
        var sensitive = Add(db, EntityKind.VideoEpisode, season, source: true, nsfw: true);
        var hiddenSeason = Add(db, EntityKind.VideoSeason, series, nsfw: true);
        var hiddenChild = Add(db, EntityKind.VideoEpisode, hiddenSeason, source: true);
        Add(db, EntityKind.VideoEpisode, season);
        Add(db, EntityKind.VideoEpisode, Add(db, EntityKind.VideoSeries), source: true);
        var granted = Root(db, "granted", episode, direct, sensitive, hiddenChild);
        Root(db, "private", restricted);
        await db.SaveChangesAsync();

        var admin = TestUserContext.Admin();
        var service = new VisualFilterService(Store(db, admin), admin);
        await service.SetAsync(season, Night, false, default);
        var store = Store(db, TestUserContext.Member(granted));
        Assert.Null(await store.GetAsync(restricted, false, default));
        Assert.Null(await store.GetAsync(hiddenChild, true, default));
        Assert.Null(await store.SourcesAsync(hiddenSeason, true, null, 0, 10, default));
        Assert.Null(await service.SetAsync(sensitive, Night, true, default));
        var page = (await store.SourcesAsync(series, true, null, 0, 1, default))!;
        Assert.Equal(2, page.Total);
        var first = Assert.Single(page.Items);
        Assert.Equal(direct, first.EntityId);
        Assert.False(first.HasOverride);
        Assert.Null(first.SeasonTitle);
        var next = Assert.Single((await store.SourcesAsync(series, true, null, 1, 1, default))!.Items);
        Assert.Equal(episode, next.EntityId);
        Assert.True(next.HasOverride);
        Assert.Equal("Winter", next.SeasonTitle);
        Assert.Equal(1, (await store.SourcesAsync(series, true, "WINTER", 0, 10, default))!.Total);
        Assert.Equal(4, (await store.SourcesAsync(series, false, null, 0, 10, default))!.Total);
        Assert.False(Assert.Single((await store.SourcesAsync(season, true, "snow", 0, 10, default))!.Items).HasOverride);
        await service.SetAsync(episode, Original, false, default);
        Assert.True(Assert.Single((await store.SourcesAsync(season, true, null, 0, 10, default))!.Items).HasOverride);
    }

    private static EfVisualFilterStore Store(PrismediaDbContext db, ICurrentUserContext user) =>
        new(db, user, new EfEntityLibraryVisibilityFilter(db, user));

    private static Guid Root(PrismediaDbContext db, string name, params Guid[] ids) {
        var id = Guid.NewGuid();
        db.LibraryRoots.Add(new LibraryRootRow { Id = id, Path = $"/sample/{name}", Label = name });
        foreach (var child in ids) db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = child, LibraryRootId = id });
        return id;
    }

    private static Guid Add(PrismediaDbContext db, EntityKind kind, Guid? parent = null, bool source = false,
        string title = "Sample", bool nsfw = false) {
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, Title = title, KindCode = kind.ToCode(), ParentEntityId = parent, IsNsfw = nsfw,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        if (source) db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = id, Role = EntityFileRole.Source,
            Path = $"/sample/{id}.mp4", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        });
        return id;
    }
}
