using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

/// <summary>
/// Member library-access enforcement: a member sees only entities in granted roots,
/// hidden entities behave as missing, and per-user engagement never leaks across users.
/// </summary>
public sealed class UserLibraryVisibilityTests {
    private static readonly Guid GrantedRootId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");
    private static readonly Guid RestrictedRootId = Guid.Parse("aaaa0000-0000-0000-0000-000000000002");
    private static readonly Guid GrantedVideoId = Guid.Parse("bbbb0000-0000-0000-0000-000000000001");
    private static readonly Guid RestrictedVideoId = Guid.Parse("bbbb0000-0000-0000-0000-000000000002");
    private static readonly Guid GrantedWantedBookId = Guid.Parse("dddd0000-0000-0000-0000-000000000001");
    private static readonly Guid RestrictedWantedBookId = Guid.Parse("dddd0000-0000-0000-0000-000000000002");

    [Fact]
    public async Task MemberSeesOnlyGrantedRootsInListsDetailsAndVisibilityChecks() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var member = TestUserContext.Member(GrantedRootId);
        var service = CreateService(db, member);

        var list = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        Assert.Equal(GrantedVideoId, Assert.Single(list.Items).Id);

        Assert.NotNull(await service.GetAsync(GrantedVideoId, hideNsfw: false, CancellationToken.None));
        Assert.Null(await service.GetAsync(RestrictedVideoId, hideNsfw: false, CancellationToken.None));

        var checker = new EfEntityVisibilityChecker(service);
        Assert.True(await checker.IsVisibleAsync(GrantedVideoId, CancellationToken.None));
        Assert.False(await checker.IsVisibleAsync(RestrictedVideoId, CancellationToken.None));
    }

    /// <summary>
    /// Files, pages, streams and mutations are guarded by the checker alone, so an account that may
    /// not see NSFW items must be refused there even when the library itself is granted.
    /// </summary>
    [Fact]
    public async Task NsfwCeilingHidesFlaggedItemsAndTheirDescendantsInsideGrantedLibraries() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var (series, episode) = await SeedFlaggedSeriesAsync(db, GrantedRootId);
        var service = CreateService(db, TestUserContext.MemberWithoutNsfw(GrantedRootId));
        var checker = new EfEntityVisibilityChecker(service);

        Assert.True(await checker.IsVisibleAsync(GrantedVideoId, CancellationToken.None));
        Assert.False(await checker.IsVisibleAsync(series, CancellationToken.None));
        Assert.False(await checker.IsVisibleAsync(episode, CancellationToken.None));

        // Direct reads by id answer like the catalog, which already hides everything beneath a flag.
        Assert.Null(await service.GetAsync(series, hideNsfw: true, CancellationToken.None));
        Assert.Null(await service.GetAsync(episode, hideNsfw: true, CancellationToken.None));
        Assert.Equal(GrantedVideoId, Assert.Single((await service.GetThumbnailsAsync(
            [GrantedVideoId, series, episode], hideNsfw: true, CancellationToken.None)).Items).Id);

        var allowed = new EfEntityVisibilityChecker(CreateService(db, TestUserContext.Member(GrantedRootId)));
        Assert.True(await allowed.IsVisibleAsync(series, CancellationToken.None));
        Assert.True(await allowed.IsVisibleAsync(episode, CancellationToken.None));
    }

    /// <summary>Background work has no account, so the ceiling must not stop it.</summary>
    [Fact]
    public async Task SystemWorkStillReachesFlaggedItems() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var (_, episode) = await SeedFlaggedSeriesAsync(db, GrantedRootId);
        var system = new CurrentUserContextHolder();
        system.SetSystem();

        Assert.True(await new EfEntityVisibilityChecker(CreateService(db, system))
            .IsVisibleAsync(episode, CancellationToken.None));
    }

    [Fact]
    public async Task ResolvedMemberScopeKeepsPhysicalOwnershipFilteringInTheDatabaseQuery() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var filter = new EfEntityLibraryVisibilityFilter(db, TestUserContext.Member(GrantedRootId));
        Assert.True(await filter.RequiresCurrentUserVisibilityAsync(CancellationToken.None));

        var lateRestrictedVideoId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = lateRestrictedVideoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Late restricted video",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = lateRestrictedVideoId,
            LibraryRootId = RestrictedRootId
        });
        await db.SaveChangesAsync();

        var visibleIds = await filter.ApplyCurrentUserVisibility(
                db.Entities.AsNoTracking(),
                EntityKind.Video.ToCode())
            .Select(entity => entity.Id)
            .ToArrayAsync();

        Assert.DoesNotContain(lateRestrictedVideoId, visibleIds);
    }

    [Fact]
    public async Task ExplicitMemberVisibilityFiltersGrantedRestrictedAndDisabledRoots() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var memberId = Guid.NewGuid();
        var disabledRootId = Guid.NewGuid();
        var disabledVideoId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.Add(new LibraryRootRow {
            Id = disabledRootId,
            Path = "/media/disabled",
            Label = "Disabled",
            Enabled = false,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Entities.Add(new EntityRow {
            Id = disabledVideoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Disabled",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow {
            EntityId = disabledVideoId,
            LibraryRootId = disabledRootId
        });
        db.UserLibraryAccess.Add(new UserLibraryAccessRow {
            UserId = memberId,
            LibraryRootId = GrantedRootId,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var filter = new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin());
        var visibleIds = await filter.FilterVisibleIdsAsync(
            [GrantedVideoId, RestrictedVideoId, disabledVideoId],
            memberId,
            UserRole.Member,
            CancellationToken.None);

        Assert.Equal([GrantedVideoId], visibleIds.Order().ToArray());
    }

    [Fact]
    public async Task MemberMixedKindListsKeepRootlessTaxonomyAndExcludeRestrictedMedia() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var rootlessTagId = Guid.Parse("bbbb0000-0000-0000-0000-000000000003");
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = rootlessTagId,
            KindCode = EntityKind.Tag.ToCode(),
            Title = "Shared taxonomy",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();
        var service = CreateService(db, TestUserContext.Member(GrantedRootId));

        var list = await service.ListAsync(null, null, null, null, null, CancellationToken.None);

        Assert.Equal(2, list.TotalCount);
        Assert.Equal(
            [GrantedVideoId, rootlessTagId],
            list.Items.Select(item => item.Id).Order().ToArray());
    }

    [Fact]
    public async Task AdminSeesEveryRootWithoutAccessRows() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var service = CreateService(db, TestUserContext.Admin());

        var list = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Equal(2, list.TotalCount);
    }

    [Fact]
    public async Task MemberSeesWantedEntitiesOnlyWhenTheirProfilesTargetGrantedLibraries() {
        await using var db = CreateContext();
        await SeedTwoProfileTargetedWantedBooksAsync(db);
        var service = CreateService(db, TestUserContext.Member(GrantedRootId));

        var list = await service.ListAsync(
            EntityKind.Book.ToCode(),
            null,
            null,
            null,
            null,
            CancellationToken.None,
            wanted: true);

        Assert.Equal(GrantedWantedBookId, Assert.Single(list.Items).Id);
        Assert.NotNull(await service.GetAsync(GrantedWantedBookId, hideNsfw: false, CancellationToken.None));
        Assert.Null(await service.GetAsync(RestrictedWantedBookId, hideNsfw: false, CancellationToken.None));

        var checker = new EfEntityVisibilityChecker(service);
        Assert.False(await checker.IsVisibleAsync(RestrictedWantedBookId, CancellationToken.None));
    }

    [Fact]
    public async Task MemberCannotSeeOrphanedWantedEntityWhenDefaultProfileTargetsRestrictedLibrary() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            new LibraryRootRow {
                Id = GrantedRootId,
                Path = "/media/movies",
                Label = "Movies",
                Enabled = true,
                ScanVideos = true,
                ScanImages = false,
                ScanAudio = false,
                ScanBooks = false,
                CreatedAt = now,
                UpdatedAt = now
            },
            new LibraryRootRow {
                Id = RestrictedRootId,
                Path = "/media/books",
                Label = "Books",
                Enabled = true,
                ScanVideos = false,
                ScanImages = false,
                ScanAudio = false,
                ScanBooks = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookAcquisitionProfiles.Add(new BookAcquisitionProfileRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.Book,
            DisplayName = "Default Books",
            IsDefault = true,
            TargetLibraryRootId = RestrictedRootId,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Entities.Add(new EntityRow {
            Id = RestrictedWantedBookId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "The Anxious Generation",
            IsWanted = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.BookDetails.Add(new BookDetailRow { EntityId = RestrictedWantedBookId });
        await db.SaveChangesAsync();
        var service = CreateService(db, TestUserContext.Member(GrantedRootId));

        var list = await service.ListAsync(
            EntityKind.Book.ToCode(),
            null,
            null,
            null,
            null,
            CancellationToken.None,
            wanted: true);

        Assert.Empty(list.Items);
        Assert.Null(await service.GetAsync(RestrictedWantedBookId, hideNsfw: false, CancellationToken.None));
    }

    [Fact]
    public async Task DefaultProfileVisibilityIncludesEveryRequestKindInTheProfileFamily() {
        await using var db = CreateContext();
        var wantedTrackId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            new LibraryRootRow {
                Id = GrantedRootId,
                Path = "/media/granted",
                Label = "Granted",
                Enabled = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            new LibraryRootRow {
                Id = RestrictedRootId,
                Path = "/media/audio",
                Label = "Audio",
                Enabled = true,
                ScanAudio = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookAcquisitionProfiles.Add(new BookAcquisitionProfileRow {
            Id = Guid.NewGuid(),
            Kind = EntityKind.AudioLibrary,
            DisplayName = "Default Audio",
            IsDefault = true,
            TargetLibraryRootId = RestrictedRootId,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.Entities.Add(new EntityRow {
            Id = wantedTrackId,
            KindCode = EntityKind.AudioTrack.ToCode(),
            Title = "Future Track",
            IsWanted = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = wantedTrackId });
        await db.SaveChangesAsync();
        var service = CreateService(db, TestUserContext.Member(GrantedRootId));

        var list = await service.ListAsync(
            EntityKind.AudioTrack.ToCode(),
            null,
            null,
            null,
            null,
            CancellationToken.None,
            wanted: true);

        Assert.Empty(list.Items);
    }

    [Fact]
    public void ResolvedVisibilityQueryDoesNotRepeatRequestTargetJoins() {
        var options = new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseNpgsql("Host=localhost;Database=prismedia;Username=prismedia;Password=prismedia")
            .Options;
        using var db = new PrismediaDbContext(options);
        var hidden = EfEntityLibraryVisibilityFilter.BuildHiddenEntityIdsQuery(
            db,
            [RestrictedRootId],
            [RestrictedWantedBookId]);

        var sql = db.Entities
            .Where(entity => !hidden.Contains(entity.Id))
            .ToQueryString();

        Assert.Contains("entity_library_roots", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("acquisitions", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("monitors", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("book_acquisition_profiles", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RequestTargetsTranslateToOneGroupedPostgresQuery() {
        var options = new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseNpgsql("Host=localhost;Database=prismedia;Username=prismedia;Password=prismedia")
            .Options;
        using var db = new PrismediaDbContext(options);

        var sql = EfEntityLibraryVisibilityFilter.BuildRequestTargetVisibilityQuery(
                db,
                [RestrictedRootId])
            .ToQueryString();

        Assert.Contains("acquisitions", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("monitors", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UNION ALL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("GROUP BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, sql.Split("FROM acquisitions", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, sql.Split("FROM monitors", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task EngagementStateIsIsolatedPerUser() {
        await using var db = CreateContext();
        await SeedTwoRootedVideosAsync(db);
        var otherUserId = Guid.Parse("cccc0000-0000-0000-0000-000000000009");
        var now = DateTimeOffset.UtcNow;
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = otherUserId,
            EntityId = GrantedVideoId,
            IsFavorite = true,
            AccessCount = 5,
            LastActiveAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        // The test user has no state of their own: the other user's favorites and
        // playback must not surface.
        var service = CreateService(db, TestUserContext.Admin());
        var favorites = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, favorite: true);
        var thumbnails = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Empty(favorites.Items);
        Assert.All(thumbnails.Items, item => Assert.False(item.IsFavorite));
        Assert.All(thumbnails.Items, item => Assert.Null(item.AccessCount));
    }

    [Fact]
    public async Task CollectionsAreVisibleOnlyToTheirOwnerUnlessShared() {
        await using var db = CreateContext();
        var ownerUserId = TestUserContext.UserId;
        var otherUserId = Guid.Parse("cccc0000-0000-4000-8000-000000000010");
        var ownedPrivateId = SeedCollection(db, "Mine", ownerUserId, isShared: false);
        var otherPrivateId = SeedCollection(db, "Theirs", otherUserId, isShared: false);
        var sharedId = SeedCollection(db, "Shared", otherUserId, isShared: true);
        await db.SaveChangesAsync();
        var service = CreateService(db, TestUserContext.Admin(ownerUserId));

        var list = await service.ListAsync(
            EntityKind.Collection.ToCode(),
            null,
            null,
            null,
            null,
            CancellationToken.None);
        var thumbnails = await service.GetThumbnailsAsync(
            [ownedPrivateId, otherPrivateId, sharedId],
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(new[] { ownedPrivateId, sharedId }.Order(), list.Items.Select(item => item.Id).Order());
        Assert.Equal(new[] { ownedPrivateId, sharedId }.Order(), thumbnails.Items.Select(item => item.Id).Order());
        Assert.NotNull(await service.GetAsync(
            ownedPrivateId, hideNsfw: false,
            CancellationToken.None));
        Assert.Null(await service.GetAsync(
            otherPrivateId, hideNsfw: false,
            CancellationToken.None));
        var checker = new EfEntityVisibilityChecker(service);
        Assert.True(await checker.IsVisibleAsync(ownedPrivateId, CancellationToken.None));
        Assert.True(await checker.IsVisibleAsync(sharedId, CancellationToken.None));
        Assert.False(await checker.IsVisibleAsync(otherPrivateId, CancellationToken.None));
        var shared = Assert.IsType<EntityCard>(
            await service.GetAsync(
                sharedId, hideNsfw: false,
                CancellationToken.None));
        var configuration = Assert.Single(shared.Capabilities.OfType<CollectionConfigurationCapability>());
        Assert.True(configuration.IsShared);
        Assert.False(configuration.CanEdit);
    }

    private static EfEntityReadService CreateService(PrismediaDbContext db, ICurrentUserContext user) {
        var kindMappers = EntityMappers.Kinds(db, user);
        var repository = new EfEntityRepository(db, user, kindMappers, EntityMappers.Capabilities(db, user));
        return new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }

    /// <summary>Seeds a flagged series whose unflagged episode lives in an ordinary library.</summary>
    private static async Task<(Guid Series, Guid Episode)> SeedFlaggedSeriesAsync(PrismediaDbContext db, Guid rootId) {
        var (series, season, episode) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = series, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Flagged series",
                IsNsfw = true, CreatedAt = now, UpdatedAt = now
            },
            new EntityRow {
                Id = season, KindCode = EntityKind.VideoSeason.ToCode(), Title = "Season",
                ParentEntityId = series, CreatedAt = now, UpdatedAt = now
            },
            new EntityRow {
                Id = episode, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Episode",
                ParentEntityId = season, CreatedAt = now, UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = episode, LibraryRootId = rootId });
        await db.SaveChangesAsync();
        return (series, episode);
    }

    private static Guid SeedCollection(
        PrismediaDbContext db,
        string title,
        Guid ownerUserId,
        bool isShared) {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = id,
            KindCode = EntityKind.Collection.ToCode(),
            Title = title,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.CollectionDetails.Add(new CollectionDetailRow {
            EntityId = id,
            OwnerUserId = ownerUserId,
            IsShared = isShared,
        });
        return id;
    }

    private static async Task SeedTwoRootedVideosAsync(PrismediaDbContext db) {
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            new LibraryRootRow { Id = GrantedRootId, Path = "/media/a", Label = "A", Enabled = true, CreatedAt = now, UpdatedAt = now },
            new LibraryRootRow { Id = RestrictedRootId, Path = "/media/b", Label = "B", Enabled = true, CreatedAt = now, UpdatedAt = now });
        db.Entities.AddRange(
            new EntityRow { Id = GrantedVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Granted", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = RestrictedVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Restricted", CreatedAt = now, UpdatedAt = now });
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = GrantedVideoId, LibraryRootId = GrantedRootId  },
            new EntityLibraryRootRow { EntityId = RestrictedVideoId, LibraryRootId = RestrictedRootId  });
        await db.SaveChangesAsync();
    }

    private static async Task SeedTwoProfileTargetedWantedBooksAsync(PrismediaDbContext db) {
        var now = DateTimeOffset.UtcNow;
        var grantedProfileId = Guid.Parse("eeee0000-0000-0000-0000-000000000001");
        var restrictedProfileId = Guid.Parse("eeee0000-0000-0000-0000-000000000002");
        db.LibraryRoots.AddRange(
            new LibraryRootRow { Id = GrantedRootId, Path = "/media/books-a", Label = "Books A", Enabled = true, CreatedAt = now, UpdatedAt = now },
            new LibraryRootRow { Id = RestrictedRootId, Path = "/media/books-b", Label = "Books B", Enabled = true, CreatedAt = now, UpdatedAt = now });
        db.BookAcquisitionProfiles.AddRange(
            new BookAcquisitionProfileRow {
                Id = grantedProfileId,
                Kind = EntityKind.Book,
                DisplayName = "Granted books",
                TargetLibraryRootId = GrantedRootId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new BookAcquisitionProfileRow {
                Id = restrictedProfileId,
                Kind = EntityKind.Book,
                DisplayName = "Restricted books",
                TargetLibraryRootId = RestrictedRootId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.Entities.AddRange(
            new EntityRow { Id = GrantedWantedBookId, KindCode = EntityKind.Book.ToCode(), Title = "Granted wanted", IsWanted = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = RestrictedWantedBookId, KindCode = EntityKind.Book.ToCode(), Title = "Restricted wanted", IsWanted = true, CreatedAt = now, UpdatedAt = now });
        db.BookDetails.AddRange(
            new BookDetailRow { EntityId = GrantedWantedBookId },
            new BookDetailRow { EntityId = RestrictedWantedBookId });
        db.Acquisitions.AddRange(
            new AcquisitionRow {
                Id = Guid.NewGuid(),
                EntityId = GrantedWantedBookId,
                ProfileId = grantedProfileId,
                Kind = EntityKind.Book,
                Title = "Granted wanted",
                CreatedAt = now,
                UpdatedAt = now
            },
            new AcquisitionRow {
                Id = Guid.NewGuid(),
                EntityId = RestrictedWantedBookId,
                ProfileId = restrictedProfileId,
                Kind = EntityKind.Book,
                Title = "Restricted wanted",
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();
    }

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase($"user-visibility-{Guid.NewGuid():N}")
            .Options);
}
