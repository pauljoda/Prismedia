using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Consumption;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Media;
using Prismedia.Contracts.Playback;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Consumption;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Entities.Mappers;
using Prismedia.Infrastructure.Entities.Thumbnails;
using Prismedia.Infrastructure.Media.Processing;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests;

public sealed class EfEntityReadServiceTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedSourcesFilterVisiblePlayableCreditsBeforeCountingAndPaging(bool postgres) {
        await using var database = postgres ? await PostgresTestDatabase.CreateAsync() : null;
        await using var db = database?.CreateContext() ?? CreateContext();
        var service = CreateService(db);
        var now = DateTimeOffset.UtcNow;

        void Credit(string name, EntityKind kind, bool hidden = false, bool hasSource = true) {
            var target = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Person.ToCode(), Title = name };
            var source = new EntityRow { Id = Guid.NewGuid(), KindCode = kind.ToCode(), Title = name, IsNsfw = hidden };
            db.Entities.AddRange(source, target);
            if (hasSource) db.EntityFiles.Add(File(source.Id, EntityFileRole.Source, $"/media/{source.Id}.mp4", now));
            foreach (var role in new[] { RelationshipKind.Cast, RelationshipKind.Related }) {
                db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
                    EntityId = source.Id, TargetEntityId = target.Id, TargetKindCode = target.KindCode,
                    RelationshipCode = role.ToCode()
                });
            }
        }

        Credit("A", EntityKind.Movie, hidden: true);
        Credit("B", EntityKind.Movie, hasSource: false);
        Credit("C", EntityKind.Image);
        Credit("D", EntityKind.Movie);
        Credit("E", EntityKind.Movie);
        await db.SaveChangesAsync();
        var query = new EntityListQuery {
            Kind = EntityKind.Person.ToCode(), LinkedSourceKinds = EntityKind.Movie.ToCode(),
            Limit = 1, HideNsfw = true
        };
        var page = await ((IEntityReadService)service).ListAsync(query, default);
        Assert.Equal(2, page.TotalCount);
        var first = Assert.Single(page.Items).Title;
        var next = await service.ListShelfAsync(query with { Cursor = page.NextCursor }, default);
        Assert.Equal(new[] { "D", "E" }, new[] { first, Assert.Single(next.Items).Title }.Order());
        Assert.Null(next.NextCursor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryRequiresEveryVisibleRelationAndAKnownRuntimeBeforePaging(bool postgres) {
        await using var database = postgres ? await PostgresTestDatabase.CreateAsync() : null;
        await using var db = database?.CreateContext() ?? CreateContext();
        var service = CreateService(db);
        var tag = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Tag.ToCode(), Title = "Animation" };
        var person = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Person.ToCode(), Title = "Director" };
        db.Entities.AddRange(tag, person);

        void Link(Guid source, EntityRow target, RelationshipKind relationship) {
            db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
                EntityId = source, TargetEntityId = target.Id, TargetKindCode = target.KindCode,
                RelationshipCode = relationship.ToCode()
            });
        }
        Guid Film(string title, double? runtime, int year, bool tagged = true) {
            var id = Guid.NewGuid();
            db.Entities.Add(new EntityRow {
                Id = id, KindCode = EntityKind.Movie.ToCode(), Title = title, CreatedAt = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero)
            });
            if (runtime is not null) db.EntityTechnical.Add(new EntityTechnicalRow { EntityId = id, DurationSeconds = runtime });
            if (tagged) Link(id, tag, RelationshipKind.Tags);
            Link(id, person, RelationshipKind.Cast);
            return id;
        }
        var shorter = Film("A short film", 12, 2010);
        var boundary = Film("Two hours", 7200, 2025);
        Film("Longer", 7200.1, 2026);
        Film("Unprobed", null, 2026);
        Film("No runtime", 0, 2026);
        var untagged = Film("Just the person", 60, 2026, tagged: false);
        Link(untagged, person, RelationshipKind.Related);
        await db.SaveChangesAsync();

        var filters = new EntityListQuery {
            RelationIds = [tag.Id, person.Id, tag.Id], DurationMaxSeconds = 7200, Limit = 1,
            HideNsfw = true, Sort = EntityListSort.Relevance
        };
        Task<EntityListResponse> Search(EntityListQuery query) =>
            ((IEntityReadService)service).ListAsync(query, default);
        var first = await Search(filters);
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(boundary, Assert.Single(first.Items).Id);
        var second = await Search(filters with { Cursor = first.NextCursor });
        Assert.Equal(shorter, Assert.Single(second.Items).Id);
        Assert.Null(second.NextCursor);
        Assert.Equal(boundary, Assert.Single((await service.ListShelfAsync(filters, default)).Items).Id);
        Assert.Empty((await Search(filters with { RelationIds = [person.Id, Guid.NewGuid()] })).Items);
        Assert.Empty((await Search(filters with { Query = "Longer" })).Items);
        tag.IsNsfw = true;
        await db.SaveChangesAsync();
        Assert.Equal(0, (await Search(filters)).TotalCount);
        var byPerson = await Search(filters with { RelationIds = [person.Id], Query = "Two hours" });
        Assert.DoesNotContain(tag.Title, Assert.Single(byPerson.Items).Genres ?? []);
        var unrestricted = await Search(filters with { HideNsfw = false });
        Assert.Equal(2, unrestricted.TotalCount);
        Assert.Contains(tag.Title, Assert.Single(unrestricted.Items).Genres ?? []);
        tag.IsLibraryArchived = true;
        await db.SaveChangesAsync();
        Assert.Equal(0, (await Search(filters with { HideNsfw = false })).TotalCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RelevanceRanksVisibleTitlesAndCurrentAliasesBeforePaging(bool postgres) {
        await using var database = postgres ? await PostgresTestDatabase.CreateAsync() : null;
        await using var db = database?.CreateContext() ?? CreateContext();
        var service = CreateService(db);
        EntityRow Add(string title) {
            var item = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Movie.ToCode(), Title = title };
            db.Entities.Add(item);
            return item;
        }

        for (var i = 0; i < 31; i++) Add($"Earlier {i} sandune");
        var exact = Add("Dune");
        var prefix = Add("Dune Part Two");
        var word = Add("Beyond-Dune");
        Add("Dune").IsNsfw = true;
        Add("Dune").IsLibraryArchived = true;
        var work = Add("Arrakis");
        const string provider = ExternalIdProviders.Tmdb;
        const string identity = "12345";
        var binding = new EntityProviderIdentityRow {
            EntityId = work.Id, PluginId = provider, IdentityNamespace = provider, IdentityValue = identity
        };
        db.EntityProviderIdentities.Add(binding);
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(), EntityId = work.Id, Provider = provider, Value = identity
        });
        foreach (var name in new[] { "Dune", "Dune Two" }) {
            db.EntityAlternativeTitles.Add(new EntityAlternativeTitleRow {
                EntityId = work.Id, PluginId = provider, IdentityNamespace = provider, IdentityValue = identity, Title = name
            });
        }
        await db.SaveChangesAsync();

        Task<EntityListResponse> Search(string? cursor = null) =>
            service.ListAsync(null, "  duNE  ", cursor, true, 30, default, sort: EntityListSort.Relevance);
        var first = await Search();
        Assert.Equal(35, first.TotalCount);
        Assert.Equal([exact.Id, work.Id, prefix.Id, word.Id], first.Items.Take(4).Select(item => item.Id));
        Assert.NotNull(first.NextCursor);
        var second = await Search(first.NextCursor);
        Assert.Null(second.NextCursor);
        Assert.Equal(35, first.Items.Concat(second.Items).Select(item => item.Id).Distinct().Count());

        var browse = await service.ListAsync(null, "dune", null, true, 30, default, sort: EntityListSort.Title);
        Assert.Equal(34, browse.TotalCount);
        binding.IdentityValue = "56789";
        await db.SaveChangesAsync();
        Assert.Equal(34, (await Search()).TotalCount);
        binding.IdentityValue = identity;
        db.EntityExternalIds.RemoveRange(await db.EntityExternalIds.ToArrayAsync());
        await db.SaveChangesAsync();
        Assert.Equal(34, (await Search()).TotalCount);
    }

    [Fact]
    public async Task RelevanceDistinguishesRemakesByFirstReleaseYearOnlyInSearch() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var original = Guid.NewGuid();
        var remake = Guid.NewGuid();
        var movie = EntityKind.Movie.ToCode();
        db.Entities.AddRange(
            new EntityRow { Id = original, KindCode = movie, Title = "Dune" },
            new EntityRow { Id = remake, KindCode = movie, Title = "Dune" });
        db.EntityDates.AddRange(
            new EntityDateRow { EntityId = original, Code = EntityDateType.Release.ToCode(), Value = "1984" },
            new EntityDateRow { EntityId = remake, Code = EntityDateType.Announcement.ToCode(), Value = "2016" },
            new EntityDateRow { EntityId = remake, Code = EntityDateType.Premiere.ToCode(), Value = "2021-09-03", SortableValue = new DateOnly(2021, 9, 3) },
            new EntityDateRow { EntityId = remake, Code = EntityDateType.PhysicalRelease.ToCode(), Value = "2022" });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var search = await service.ListAsync(movie, "Dune", null, true, 10, default, sort: EntityListSort.Relevance);
        Assert.Equal("1984", search.Items.Single(item => item.Id == original).Subtitle);
        Assert.Equal("2021", search.Items.Single(item => item.Id == remake).Subtitle);
        var browse = await service.ListAsync(movie, "Dune", null, true, 10, default);
        Assert.All(browse.Items, item => Assert.Null(item.Subtitle));
    }

    [Fact]
    public async Task RelevanceKeepsNestedGalleriesInDiscoveryAndRespectsDisabledLibraries() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var gallery = EntityKind.Gallery.ToCode();
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var root = Root(Guid.NewGuid(), enabled: true, DateTimeOffset.UtcNow);
        db.LibraryRoots.Add(root);
        db.Entities.AddRange(
            new EntityRow { Id = parent, KindCode = gallery, Title = "Albums" },
            new EntityRow { Id = child, KindCode = gallery, ParentEntityId = parent, Title = "King's Landing" });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = child, LibraryRootId = root.Id });
        await db.SaveChangesAsync();

        Task<EntityListResponse> Search() =>
            CreateService(db).ListAsync(gallery, "kings landing", null, true, 10, default, sort: EntityListSort.Relevance);
        Assert.Equal(child, Assert.Single((await Search()).Items).Id);
        Assert.Empty((await CreateService(db).ListAsync(gallery, "Landing", null, true, 10, default)).Items);

        root.Enabled = false;
        await db.SaveChangesAsync();
        var hidden = await Search();
        Assert.Empty(hidden.Items);
        Assert.Equal(0, hidden.TotalCount);
    }

    [Fact]
    public async Task RelevanceHandlesAccentsPunctuationAndStableTiesOnPostgres() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.Order().ToArray();
        foreach (var id in ids.Reverse()) {
            db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Movie.ToCode(), Title = "Amélie: Le-Film" });
        }
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var page = await service.ListAsync(null, "amelie le film", null, true, 1, default, sort: EntityListSort.Relevance);
        Assert.Equal(ids[0], Assert.Single(page.Items).Id);
        var next = await service.ListAsync(null, "amélie le film", page.NextCursor, true, 1, default, sort: EntityListSort.Relevance);
        Assert.Equal(ids[1], Assert.Single(next.Items).Id);
        var symbols = await service.ListAsync(null, "---", null, true, 1, default, sort: EntityListSort.Relevance);
        Assert.Empty(symbols.Items);
    }

    [Theory]
    [InlineData(1920, 808, MediaResolutionTier.FullHd)]
    [InlineData(1920, null, MediaResolutionTier.FullHd)]
    [InlineData(null, 1080, MediaResolutionTier.FullHd)]
    [InlineData(320, 240, MediaResolutionTier.Sd)]
    [InlineData(null, null, null)]
    [InlineData(0, 0, null)]
    public async Task ListAsyncProjectsTheSharedVideoResolutionTier(int? width, int? height, MediaResolutionTier? expected) {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.Movie.ToCode(), Title = "Source", CreatedAt = now, UpdatedAt = now });
        db.EntityTechnical.Add(new EntityTechnicalRow { EntityId = id, Width = width, Height = height, UpdatedAt = now });
        await db.SaveChangesAsync();
        var user = TestUserContext.Admin();
        var repository = new EfEntityRepository(db, user, EntityMappers.Kinds(db), EntityMappers.Capabilities(db, user));
        var service = new EfEntityReadService(db, user, repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
        var result = await service.ListAsync(EntityKind.Movie.ToCode(), null, null, null, null, CancellationToken.None);
        var metadata = Assert.Single(result.Items).Meta;
        if (expected is { } tier) Assert.Equal([new EntityThumbnailMeta(EntityThumbnailMetaIcons.Video, tier.ToCode())], metadata);
        else Assert.Empty(metadata);
    }

    [Fact]
    public async Task GetAsyncProjectsRelationshipCodesAndCreditsCapability() {
        await using var db = CreateContext();
        var videoId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var personId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var studioId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var tagId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = videoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Pilot",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = personId,
                KindCode = EntityKind.Person.ToCode(),
                Title = "Guest Actor",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = studioId,
                KindCode = EntityKind.Studio.ToCode(),
                Title = "HBO",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = tagId,
                KindCode = EntityKind.Tag.ToCode(),
                Title = "Mystery",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityRelationshipLinks.AddRange(
            new EntityRelationshipLinkRow {
                EntityId = videoId,
                RelationshipCode = "cast",
                Label = "Cast",
                TargetEntityId = personId,
                TargetKindCode = EntityKind.Person.ToCode(),
                SortOrder = 2,
                MetadataJson = """{"role":"guest","character":"Visitor"}""",
                CreatedAt = now
            },
            new EntityRelationshipLinkRow {
                EntityId = videoId,
                RelationshipCode = "studio",
                Label = "Studio",
                TargetEntityId = studioId,
                TargetKindCode = EntityKind.Studio.ToCode(),
                SortOrder = 0,
                CreatedAt = now
            },
            new EntityRelationshipLinkRow {
                EntityId = videoId,
                RelationshipCode = "tags",
                Label = "Tags",
                TargetEntityId = tagId,
                TargetKindCode = EntityKind.Tag.ToCode(),
                SortOrder = 1,
                CreatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var detail = Assert.IsType<EntityCard>(
            await service.GetAsync(videoId, hideNsfw: false, CancellationToken.None));

        var cast = Assert.Single(detail.Relationships, group => group.Code == RelationshipKind.Cast);
        Assert.Equal(EntityKind.Person, cast.Kind);
        Assert.Equal(personId, Assert.Single(cast.Entities).Id);
        Assert.Contains(detail.Relationships, group => group.Code == RelationshipKind.Studio && group.Kind == EntityKind.Studio);
        Assert.Contains(detail.Relationships, group => group.Code == RelationshipKind.Tags && group.Kind == EntityKind.Tag);
        var metadata = Assert.Single(Assert.Single(detail.Capabilities.OfType<CreditsCapability>()).Items);
        Assert.Equal(personId, metadata.PersonId);
        Assert.Equal("guest", metadata.Role);
        Assert.Equal("Visitor", metadata.Character);
    }

    [Fact]
    public async Task ListAsyncCanFilterToEntitiesThatReferenceATargetByRelationshipCode() {
        await using var db = CreateContext();
        var actorId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var matchedVideoId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var otherVideoId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var relatedVideoId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = matchedVideoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Linked Video",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = otherVideoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Unlinked Video",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = relatedVideoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Related Video",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = actorId,
                KindCode = EntityKind.Person.ToCode(),
                Title = "Guest Actor",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityRelationshipLinks.AddRange(
            new EntityRelationshipLinkRow {
                EntityId = matchedVideoId,
                RelationshipCode = "cast",
                Label = "Cast",
                TargetEntityId = actorId,
                TargetKindCode = EntityKind.Person.ToCode(),
                SortOrder = 0,
                CreatedAt = now
            },
            new EntityRelationshipLinkRow {
                EntityId = relatedVideoId,
                RelationshipCode = "related",
                Label = "Related",
                TargetEntityId = actorId,
                TargetKindCode = EntityKind.Person.ToCode(),
                SortOrder = 0,
                CreatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(
            EntityKind.Video.ToCode(),
            query: null,
            cursor: null,
            hideNsfw: null,
            limit: null,
            CancellationToken.None,
            referencedBy: actorId,
            relationshipCode: "cast");

        var item = Assert.Single(result.Items);
        Assert.Equal(matchedVideoId, item.Id);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task ListAsyncBookBrowseIncludesBooksParentedToAuthors() {
        await using var db = CreateContext();
        var authorId = Guid.Parse("aaaaaaaa-1111-4444-8888-aaaaaaaaaaaa");
        var parentedBookId = Guid.Parse("bbbbbbbb-1111-4444-8888-bbbbbbbbbbbb");
        var wantedBookId = Guid.Parse("cccccccc-1111-4444-8888-cccccccccccc");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = authorId,
                KindCode = EntityKind.BookAuthor.ToCode(),
                Title = "George R. R. Martin",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = parentedBookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "A Game of Thrones",
                ParentEntityId = authorId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = wantedBookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "The Anxious Generation",
                IsWanted = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookDetails.AddRange(
            new BookDetailRow { EntityId = parentedBookId, BookType = BookType.Book, Format = BookFormat.Epub },
            new BookDetailRow { EntityId = wantedBookId, BookType = BookType.Book, Format = BookFormat.Epub });
        await db.SaveChangesAsync();

        var result = await CreateService(db).ListAsync(EntityKind.Book.ToCode(), null, null, hideNsfw: true, null, CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.Contains(result.Items, item => item.Id == parentedBookId && item.ParentEntityId == authorId);
        Assert.Contains(result.Items, item => item.Id == wantedBookId && item.ParentEntityId is null);
    }

    [Fact]
    public async Task ListAsyncHidesWantedAudioTracksUnlessExplicitlyRequested() {
        await using var db = CreateContext();
        var playableTrackId = Guid.Parse("dddddddd-1111-4444-8888-dddddddddddd");
        var wantedTrackId = Guid.Parse("eeeeeeee-1111-4444-8888-eeeeeeeeeeee");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = playableTrackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Playable track",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = wantedTrackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Wanted track",
                IsWanted = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.AudioTrackDetails.AddRange(
            new AudioTrackDetailRow { EntityId = playableTrackId },
            new AudioTrackDetailRow { EntityId = wantedTrackId });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var ordinary = await service.ListAsync(
            EntityKind.AudioTrack.ToCode(),
            null,
            null,
            hideNsfw: true,
            null,
            CancellationToken.None);
        var explicitlyWanted = await service.ListAsync(
            EntityKind.AudioTrack.ToCode(),
            null,
            null,
            hideNsfw: true,
            null,
            CancellationToken.None,
            wanted: true);

        Assert.Equal(playableTrackId, Assert.Single(ordinary.Items).Id);
        Assert.Equal(wantedTrackId, Assert.Single(explicitlyWanted.Items).Id);
    }

    [Fact]
    public async Task ListAsyncSearchReturnsDirectMovieAndStandaloneVideoEntities() {
        await using var db = CreateContext();
        var movieId = Guid.Parse("aaaaaaaa-aaaa-4444-8888-aaaaaaaaaaaa");
        var videoId = Guid.Parse("bbbbbbbb-bbbb-4444-8888-bbbbbbbbbbbb");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = movieId,
                KindCode = EntityKind.Movie.ToCode(),
                Title = "Friendship",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = videoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Friendship",
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var searchResult = await service.ListAsync(null, "Friendship", null, null, null, CancellationToken.None);
        Assert.Equal(2, searchResult.TotalCount);
        Assert.Equal([movieId, videoId], searchResult.Items.Select(item => item.Id).Order().ToArray());

        var videoBrowseResult = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        var browsedItem = Assert.Single(videoBrowseResult.Items);
        Assert.Equal(videoId, browsedItem.Id);
        Assert.Null(browsedItem.ParentEntityId);
        Assert.Equal(1, videoBrowseResult.TotalCount);
    }

    [Fact]
    public async Task ListAsyncFiltersMultiplePlayableKindsWithoutHiddenLibraries() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var enabledRootId = Guid.Parse("11111111-aaaa-4444-8888-111111111111");
        var disabledRootId = Guid.Parse("22222222-aaaa-4444-8888-222222222222");
        var movieId = Guid.Parse("33333333-aaaa-4444-8888-333333333333");
        var videoId = Guid.Parse("55555555-aaaa-4444-8888-555555555555");
        var seriesId = Guid.Parse("66666666-aaaa-4444-8888-666666666666");
        var seasonId = Guid.Parse("77777777-aaaa-4444-8888-777777777777");
        var hiddenVideoId = Guid.Parse("88888888-aaaa-4444-8888-888888888888");
        var bookId = Guid.Parse("99999999-aaaa-4444-8888-999999999999");
        db.LibraryRoots.AddRange(
            Root(enabledRootId, enabled: true, now),
            Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow { Id = movieId, KindCode = EntityKind.Movie.ToCode(), Title = "Movie", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = videoId, KindCode = EntityKind.Video.ToCode(), Title = "Standalone Video", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = seriesId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Series", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = seasonId, KindCode = EntityKind.VideoSeason.ToCode(), Title = "Season", ParentEntityId = seriesId, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Hidden", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = bookId, KindCode = EntityKind.Book.ToCode(), Title = "Book", CreatedAt = now, UpdatedAt = now });
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = movieId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = videoId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = hiddenVideoId, LibraryRootId = disabledRootId  });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = movieId, ResumeSeconds = 10, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = videoId, ResumeSeconds = 20, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = seriesId, ResumeSeconds = 30, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = seasonId, ResumeSeconds = 40, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = hiddenVideoId, ResumeSeconds = 50, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = bookId, ProgressIndex = 1, ProgressTotal = 10, UpdatedAt = now });
        await db.SaveChangesAsync();

        var result = await CreateService(db).ListAsync(
            string.Join(',', [
                EntityKind.Movie.ToCode(),
                EntityKind.Video.ToCode(),
                EntityKind.VideoSeries.ToCode(),
                EntityKind.VideoSeason.ToCode(),
            ]),
            null,
            null,
            null,
            null,
            CancellationToken.None,
            status: "in-progress");

        Assert.Equal(4, result.TotalCount);
        Assert.Equal(
            [movieId, videoId, seriesId, seasonId],
            result.Items.Select(item => item.Id).Order().ToArray());
        Assert.DoesNotContain(result.Items, item => item.Id == hiddenVideoId);
        Assert.DoesNotContain(result.Items, item => item.Id == bookId);
    }

    [Fact]
    public async Task ListAsyncRelatedGridReturnsTheDirectMovieEntity() {
        await using var db = CreateContext();
        var tagId = Guid.Parse("11111111-aaaa-4444-8888-111111111111");
        var movieId = Guid.Parse("22222222-aaaa-4444-8888-222222222222");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = tagId,
                KindCode = EntityKind.Tag.ToCode(),
                Title = "Comedy",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = movieId,
                KindCode = EntityKind.Movie.ToCode(),
                Title = "Friendship",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
            EntityId = movieId,
            RelationshipCode = RelationshipKind.Tags.ToCode(),
            Label = "Tags",
            TargetEntityId = tagId,
            TargetKindCode = EntityKind.Tag.ToCode(),
            SortOrder = 0,
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(
            kind: null,
            query: null,
            cursor: null,
            hideNsfw: null,
            limit: null,
            CancellationToken.None,
            referencedBy: tagId,
            relationshipCode: RelationshipKind.Tags.ToCode());

        var item = Assert.Single(result.Items);
        Assert.Equal(movieId, item.Id);
        Assert.Equal(EntityKind.Movie, item.Kind);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task ListAsyncProjectsVideoTrickplayPlaylistAsSpriteHover() {
        await using var db = CreateContext();
        var videoId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = videoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Hoverable Video",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.AddRange(
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = videoId,
                Role = EntityFileRole.Thumbnail,
                Path = "/assets/videos/444/thumb.jpg",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = videoId,
                Role = EntityFileRole.Trickplay,
                Path = VideoPlaybackProtocol.TrickplayPlaylistPath(videoId, 320),
                MimeType = "application/vnd.apple.mpegurl",
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        var item = Assert.Single(result.Items);

        Assert.Equal(ThumbnailHoverKind.Sprite, item.HoverKind);
        Assert.Equal(VideoPlaybackProtocol.TrickplayPlaylistPath(videoId, 320), item.HoverUrl);
    }

    [Fact]
    public async Task ListAsyncPrefersCustomArtworkOverGeneratedThumbnails() {
        await using var db = CreateContext();
        var videoId = Guid.Parse("15151515-1515-1515-1515-151515151515");
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = videoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Custom Poster Video",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.AddRange(
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = videoId,
                Role = EntityFileRole.Thumbnail,
                Path = "/assets/videos/15151515/thumb.jpg",
                Source = "scan",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = videoId,
                Role = EntityFileRole.Poster,
                Path = "/assets/custom/artwork/15151515/poster.webp",
                Source = "custom",
                CreatedAt = now.AddSeconds(1),
                UpdatedAt = now.AddSeconds(1)
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        var item = Assert.Single(result.Items);

        Assert.Equal("/assets/custom/artwork/15151515/poster.webp", item.CoverUrl);
    }

    [Fact]
    public async Task ListAsyncUsesGeneratedThumbnailAfterSweepRemovesMissingArtworkRows() {
        var cacheRoot = CreateCacheRoot();
        try {
            await using var db = CreateContext();
            var videoId = Guid.Parse("15151515-aaaa-1515-1515-151515151515");
            var thumbPath = $"/assets/videos/{videoId}/thumb.jpg";
            var posterPath = $"/assets/custom/artwork/{videoId}/poster.webp";
            var now = DateTimeOffset.UtcNow;
            db.Entities.Add(new EntityRow {
                Id = videoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Stale Poster Video",
                CreatedAt = now,
                UpdatedAt = now
            });
            db.EntityFiles.AddRange(
                File(videoId, EntityFileRole.Thumbnail, thumbPath, now),
                File(videoId, EntityFileRole.Poster, posterPath, now.AddSeconds(1)));
            await db.SaveChangesAsync();
            WriteCacheFile(cacheRoot, thumbPath);

            // The read path trusts file rows; the background sweep removes rows whose generated
            // asset is missing on disk, so stale artwork stops being offered after one pass.
            await SweepAssetRowsAsync(db, cacheRoot);

            var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
            var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db), Assets(cacheRoot));

            var result = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
            var item = Assert.Single(result.Items);

            Assert.Equal(thumbPath, item.CoverUrl);
        } finally {
            DeleteDirectory(cacheRoot);
        }
    }

    [Fact]
    public async Task GetAsyncUsesGeneratedThumbnailAfterSweepRemovesMissingArtworkRows() {
        var cacheRoot = CreateCacheRoot();
        try {
            await using var db = CreateContext();
            var videoId = Guid.Parse("15151515-bbbb-1515-1515-151515151515");
            var thumbPath = $"/assets/videos/{videoId}/thumb.jpg";
            var posterPath = $"/assets/custom/artwork/{videoId}/poster.webp";
            var now = DateTimeOffset.UtcNow;
            db.Entities.Add(new EntityRow {
                Id = videoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Stale Detail Poster Video",
                CreatedAt = now,
                UpdatedAt = now
            });
            db.EntityFiles.AddRange(
                File(videoId, EntityFileRole.Thumbnail, thumbPath, now),
                File(videoId, EntityFileRole.Poster, posterPath, now.AddSeconds(1)));
            await db.SaveChangesAsync();
            WriteCacheFile(cacheRoot, thumbPath);

            await SweepAssetRowsAsync(db, cacheRoot);

            var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
            var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db), Assets(cacheRoot));

            var item = await service.GetAsync(videoId, hideNsfw: false, CancellationToken.None);
            var images = Assert.IsType<ImagesCapability>(Assert.Single(item!.Capabilities.OfType<ImagesCapability>()));

            Assert.Equal(thumbPath, images.CoverUrl);
            Assert.Equal(thumbPath, images.ThumbnailUrl);
            Assert.DoesNotContain(images.Items, image => image.Path == posterPath);
        } finally {
            DeleteDirectory(cacheRoot);
        }
    }

    [Fact]
    public async Task SeriesPosterWinsOverAChildCollageWhenOnlyThePosterIsRemote() {
        await using var db = CreateContext();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        const string poster = "https://example.com/show.jpg";
        db.Entities.Add(new EntityRow { Id = id, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Show",
            CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.AddRange(File(id, EntityFileRole.Poster, poster, now),
            File(id, EntityFileRole.GridThumbnail, AssetPathService.GridThumbnailUrl(id), now),
            File(id, EntityFileRole.GridThumbnail2x, AssetPathService.GridThumbnail2xUrl(id), now));
        await db.SaveChangesAsync();
        var item = Assert.Single((await CreateService(db).GetThumbnailsAsync([id], false, default)).Items);
        Assert.Equal(poster, item.CoverThumbUrl);
        Assert.Equal(poster, item.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncFallsBackToCoverWhenGridVariantsAreMissing() {
        await using var db = CreateContext();
        var movieId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000041");
        var poster = "/assets/plugins/artwork/movie/poster.jpg";
        var now = DateTimeOffset.UtcNow;

        db.Entities.Add(new EntityRow {
            Id = movieId,
            KindCode = EntityKind.Movie.ToCode(),
            Title = "Poster Only Movie",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.Add(File(movieId, EntityFileRole.Poster, poster, now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([movieId], hideNsfw: false, CancellationToken.None);

        var item = Assert.Single(response.Items);
        Assert.Equal(poster, item.CoverUrl);
        Assert.Equal(poster, item.CoverThumbUrl);
        Assert.Equal(poster, item.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncKeepsOriginalStudioArtworkInsteadOfRasterVariants() {
        await using var db = CreateContext();
        var studioId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000043");
        var logo = "/assets/plugins/artwork/studio/logo.svg";
        var grid = $"/assets/grid-thumbs/{studioId}.jpg";
        var grid2x = $"/assets/grid-thumbs/{studioId}@2x.jpg";
        var now = DateTimeOffset.UtcNow;

        db.Entities.Add(new EntityRow {
            Id = studioId,
            KindCode = EntityKind.Studio.ToCode(),
            Title = "Original Logo Studio",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.AddRange(
            File(studioId, EntityFileRole.Logo, logo, now),
            File(studioId, EntityFileRole.GridThumbnail, grid, now.AddSeconds(1)),
            File(studioId, EntityFileRole.GridThumbnail2x, grid2x, now.AddSeconds(2)));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([studioId], hideNsfw: false, CancellationToken.None);

        var item = Assert.Single(response.Items);
        Assert.Equal(logo, item.CoverUrl);
        Assert.Equal(logo, item.CoverThumbUrl);
        Assert.Null(item.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncProjectsEpisodesThatShareOneSourceInProviderOrder() {
        await using var db = CreateContext();
        var seriesId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var seasonId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var firstEpisodeId = Guid.Parse("10000000-0000-0000-0000-000000000003");
        var secondEpisodeId = Guid.Parse("10000000-0000-0000-0000-000000000004");
        var standaloneEpisodeId = Guid.Parse("10000000-0000-0000-0000-000000000005");
        const string sharedPath = "/media/Shows/Neighborhood/Season 7/Neighborhood - S07E02-E03.mkv";
        var now = DateTimeOffset.UtcNow;

        db.Entities.AddRange(
            new EntityRow { Id = seriesId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Neighborhood", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = seasonId, KindCode = EntityKind.VideoSeason.ToCode(), Title = "Season 7", ParentEntityId = seriesId, SortOrder = 7, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = firstEpisodeId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Friends Like", ParentEntityId = seasonId, SortOrder = 2, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = secondEpisodeId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Space Restaurant", ParentEntityId = seasonId, SortOrder = 3, CreatedAt = now.AddSeconds(1), UpdatedAt = now },
            new EntityRow { Id = standaloneEpisodeId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Miss Out", ParentEntityId = seasonId, SortOrder = 4, CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.AddRange(
            new EntityFileRow { Id = Guid.NewGuid(), EntityId = firstEpisodeId, Role = EntityFileRole.Source, Path = sharedPath, CreatedAt = now, UpdatedAt = now },
            new EntityFileRow { Id = Guid.NewGuid(), EntityId = secondEpisodeId, Role = EntityFileRole.Source, Path = sharedPath, CreatedAt = now, UpdatedAt = now },
            new EntityFileRow { Id = Guid.NewGuid(), EntityId = standaloneEpisodeId, Role = EntityFileRole.Source, Path = "/media/Shows/Neighborhood/Season 7/Neighborhood - S07E04.mkv", CreatedAt = now, UpdatedAt = now });
        db.EntityPositions.AddRange(
            new EntityPositionRow { EntityId = firstEpisodeId, Code = EntityPositionCodes.Episode, Value = 2, Label = "Episode 2", UpdatedAt = now },
            new EntityPositionRow { EntityId = secondEpisodeId, Code = EntityPositionCodes.Episode, Value = 3, Label = "Episode 3", UpdatedAt = now },
            new EntityPositionRow { EntityId = standaloneEpisodeId, Code = EntityPositionCodes.Episode, Value = 4, Label = "Episode 4", UpdatedAt = now });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [secondEpisodeId, standaloneEpisodeId, firstEpisodeId],
            hideNsfw: false,
            CancellationToken.None);

        var first = Assert.Single(response.Items, item => item.Id == firstEpisodeId);
        var second = Assert.Single(response.Items, item => item.Id == secondEpisodeId);
        Assert.Equal(
            [firstEpisodeId, secondEpisodeId],
            first.SharedSourceEpisodes.Select(episode => episode.Id).ToArray());
        Assert.Equal([2, 3], first.SharedSourceEpisodes.Select(episode => episode.EpisodeNumber).ToArray());
        Assert.Equal(first.SharedSourceEpisodes, second.SharedSourceEpisodes);
        Assert.Empty(Assert.Single(response.Items, item => item.Id == standaloneEpisodeId).SharedSourceEpisodes);
    }

    [Fact]
    public async Task GetThumbnailsAsyncFallsBackToCoverAfterSweepRemovesMissingGridVariantRows() {
        var cacheRoot = CreateCacheRoot();
        try {
            await using var db = CreateContext();
            var movieId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000042");
            var poster = "/assets/plugins/artwork/movie/poster.jpg";
            var grid = $"/assets/grid-thumbs/{movieId}.jpg";
            var grid2x = $"/assets/grid-thumbs/{movieId}@2x.jpg";
            var now = DateTimeOffset.UtcNow;

            db.Entities.Add(new EntityRow {
                Id = movieId,
                KindCode = EntityKind.Movie.ToCode(),
                Title = "Stale Grid Movie",
                CreatedAt = now,
                UpdatedAt = now
            });
            db.EntityFiles.AddRange(
                File(movieId, EntityFileRole.Poster, poster, now),
                File(movieId, EntityFileRole.GridThumbnail, grid, now.AddSeconds(1)),
                File(movieId, EntityFileRole.GridThumbnail2x, grid2x, now.AddSeconds(2)));
            await db.SaveChangesAsync();
            WriteCacheFile(cacheRoot, poster);

            await SweepAssetRowsAsync(db, cacheRoot);

            var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
            var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db), Assets(cacheRoot));

            var response = await service.GetThumbnailsAsync([movieId], hideNsfw: false, CancellationToken.None);

            var item = Assert.Single(response.Items);
            Assert.Equal(poster, item.CoverUrl);
            Assert.Equal(poster, item.CoverThumbUrl);
            Assert.Equal(poster, item.CoverThumb2xUrl);
        } finally {
            DeleteDirectory(cacheRoot);
        }
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesEpisodeRepresentativeAfterSweepRemovesMissingSeriesPoster() {
        var cacheRoot = CreateCacheRoot();
        try {
            await using var db = CreateContext();
            var seriesId = Guid.Parse("15151515-cccc-1515-1515-151515151515");
            var seasonId = Guid.Parse("15151515-dddd-1515-1515-151515151515");
            var episodeId = Guid.Parse("15151515-eeee-1515-1515-151515151515");
            var episodeThumb = $"/assets/videos/{episodeId}/thumb.jpg";
            var seriesPoster = $"/assets/plugins/artwork/{seriesId}/poster.jpg";
            var now = DateTimeOffset.UtcNow;
            db.Entities.AddRange(
                new EntityRow {
                    Id = seriesId,
                    KindCode = EntityKind.VideoSeries.ToCode(),
                    Title = "Series",
                    CreatedAt = now,
                    UpdatedAt = now
                },
                new EntityRow {
                    Id = seasonId,
                    KindCode = EntityKind.VideoSeason.ToCode(),
                    Title = "Season",
                    ParentEntityId = seriesId,
                    CreatedAt = now,
                    UpdatedAt = now
                },
                new EntityRow {
                    Id = episodeId,
                    KindCode = EntityKind.VideoEpisode.ToCode(),
                    Title = "Episode",
                    ParentEntityId = seasonId,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            db.EntityFiles.AddRange(
                File(seriesId, EntityFileRole.Poster, seriesPoster, now),
                File(episodeId, EntityFileRole.Thumbnail, episodeThumb, now));
            await db.SaveChangesAsync();
            WriteCacheFile(cacheRoot, episodeThumb);

            await SweepAssetRowsAsync(db, cacheRoot);

            var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
            var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db), Assets(cacheRoot));

            var result = await service.GetThumbnailsAsync([seriesId], hideNsfw: false, CancellationToken.None);
            var item = Assert.Single(result.Items);

            Assert.Equal(episodeThumb, item.CoverUrl);
        } finally {
            DeleteDirectory(cacheRoot);
        }
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesPersistedSeriesGridWithoutSamplingChildArtwork() {
        var cacheRoot = CreateCacheRoot();
        try {
            await using var db = CreateContext();
            var seriesId = Guid.NewGuid();
            var episodeId = Guid.NewGuid();
            var seriesGrid = AssetPathService.GridThumbnailUrl(seriesId);
            var seriesGrid2x = AssetPathService.GridThumbnail2xUrl(seriesId);
            var episodeCover = $"/assets/videos/{episodeId}/thumb.jpg";
            var now = DateTimeOffset.UtcNow;
            db.Entities.AddRange(
                new EntityRow {
                    Id = seriesId,
                    KindCode = EntityKind.VideoSeries.ToCode(),
                    Title = "Series",
                    CreatedAt = now,
                    UpdatedAt = now
                },
                new EntityRow {
                    Id = episodeId,
                    KindCode = EntityKind.VideoEpisode.ToCode(),
                    Title = "Episode",
                    ParentEntityId = seriesId,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            db.EntityFiles.AddRange(
                File(seriesId, EntityFileRole.GridThumbnail, seriesGrid, now),
                File(seriesId, EntityFileRole.GridThumbnail2x, seriesGrid2x, now),
                File(episodeId, EntityFileRole.Thumbnail, episodeCover, now));
            await db.SaveChangesAsync();
            WriteCacheFile(cacheRoot, seriesGrid);
            WriteCacheFile(cacheRoot, seriesGrid2x);
            WriteCacheFile(cacheRoot, episodeCover);

            var repository = new EfEntityRepository(
                db,
                TestUserContext.Admin(),
                EntityMappers.Kinds(db),
                EntityMappers.Capabilities(db, TestUserContext.Admin()));
            var service = new EfEntityReadService(
                db,
                TestUserContext.Admin(),
                repository,
                ThumbnailContributors.For(db),
                new EfEntityProgressTopologyResolver(db),
                Assets(cacheRoot));
            var result = await service.GetThumbnailsAsync(
                [seriesId],
                hideNsfw: false,
                CancellationToken.None);
            var item = Assert.Single(result.Items);

            Assert.Equal(seriesGrid2x, item.CoverUrl);
            Assert.Equal(seriesGrid, item.CoverThumbUrl);
            Assert.Equal(seriesGrid2x, item.CoverThumb2xUrl);
            Assert.Empty(item.HoverImages);

            var list = await service.ListAsync(
                EntityKind.VideoSeries.ToCode(),
                query: null,
                cursor: null,
                hideNsfw: false,
                limit: null,
                CancellationToken.None);
            var listItem = Assert.Single(list.Items);
            Assert.Equal(seriesGrid2x, listItem.CoverUrl);
            Assert.Equal(seriesGrid, listItem.CoverThumbUrl);
            Assert.Equal(seriesGrid2x, listItem.CoverThumb2xUrl);
        } finally {
            DeleteDirectory(cacheRoot);
        }
    }

    [Fact]
    public async Task ListAsyncPrefersLogoOverBackdropForThumbnailCover() {
        await using var db = CreateContext();
        var studioId = Guid.Parse("16161616-1616-1616-1616-161616161616");
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = studioId,
            KindCode = EntityKind.Studio.ToCode(),
            Title = "GameChops",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityFiles.AddRange(
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = studioId,
                Role = EntityFileRole.Backdrop,
                Path = "/assets/plugins/artwork/gamechops/banner.webp",
                Source = "custom",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = studioId,
                Role = EntityFileRole.Logo,
                Path = "/assets/plugins/artwork/gamechops/logo.webp",
                Source = "custom",
                CreatedAt = now.AddSeconds(1),
                UpdatedAt = now.AddSeconds(1)
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Studio.ToCode(), null, null, null, null, CancellationToken.None);
        var item = Assert.Single(result.Items);

        Assert.Equal("/assets/plugins/artwork/gamechops/logo.webp", item.CoverUrl);
    }

    [Fact]
    public async Task ListAsyncProjectsVideoTechnicalMetadataAsThumbnailMeta() {
        await using var db = CreateContext();
        var videoId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var now = DateTimeOffset.UtcNow;
        db.Entities.Add(new EntityRow {
            Id = videoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Probed Video",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = videoId,
            DurationSeconds = 596,
            Width = 3840,
            Height = 1920,
            BitRate = 8_000_000,
            Codec = "h264",
            Container = "matroska",
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        var item = Assert.Single(result.Items);

        Assert.Equal(
            [
                new EntityThumbnailMeta("duration", "09:56"),
                new EntityThumbnailMeta("video", "4K"),
                new EntityThumbnailMeta("video", "H264"),
                new EntityThumbnailMeta("video", "MATROSKA")
            ],
            item.Meta);
    }

    [Fact]
    public async Task GetThumbnailsAsyncProjectsAudioSectionAndAudioFamilyCodecMetadata() {
        await using var db = CreateContext();
        var albumId = Guid.Parse("99999999-9999-9999-9999-999999999991");
        var trackId = Guid.Parse("99999999-9999-9999-9999-999999999992");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow {
            EntityId = trackId,
            EmbeddedArtist = "Guest Artist",
            SectionLabel = "Disc 2"
        });
        db.EntityTechnical.AddRange(
            new EntityTechnicalRow {
                EntityId = albumId,
                DurationSeconds = 180,
                Codec = "aac",
                UpdatedAt = now
            },
            new EntityTechnicalRow {
                EntityId = trackId,
                DurationSeconds = 200,
                Codec = "flac",
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [albumId, trackId], hideNsfw: false, CancellationToken.None);

        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Track, "1"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Duration, "03:00"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Audio, "AAC")
            ],
            response.Items.Single(item => item.Id == albumId).Meta);
        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Disc, "Disc 2"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Person, "Guest Artist"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Duration, "03:20"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Audio, "FLAC")
            ],
            response.Items.Single(item => item.Id == trackId).Meta);
    }

    [Fact]
    public async Task GetAudioPlaybackItemsAsyncProjectsExactQueueDataInCallerOrder() {
        await using var db = CreateContext();
        var userId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var missingId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = firstId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Part One",
                SortOrder = 1,
                IsOrganized = true,
                CreatedAt = now.AddMinutes(-2),
                UpdatedAt = now
            },
            new EntityRow {
                Id = secondId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Playable Entity",
                SortOrder = 2,
                CreatedAt = now.AddMinutes(-1),
                UpdatedAt = now
            });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = firstId,
            DurationSeconds = 3_723.75,
            BitRate = 256_000,
            SampleRate = 48_000,
            Channels = 2,
            Codec = "aac",
            UpdatedAt = now
        });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow {
            EntityId = firstId,
            EmbeddedArtist = "Narrator",
            EmbeddedAlbum = "Novel",
            SectionLabel = "Disc 1"
        });
        db.EntityFiles.AddRange(
            File(firstId, EntityFileRole.Source, "/media/part-one.m4b", now),
            File(firstId, EntityFileRole.Waveform, "/assets/audio/part-one.json", now),
            File(secondId, EntityFileRole.Source, "/media/entity.m4a", now));
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = userId,
            EntityId = firstId,
            RatingValue = 4,
            AccessCount = 3,
            LastActiveAt = now,
            UpdatedAt = now
        });
        var openingId = Guid.NewGuid();
        var closingId = Guid.NewGuid();
        db.EntityMarkers.AddRange(
            new EntityMarkerRow {
                Id = closingId,
                EntityId = firstId,
                Title = "Closing",
                Seconds = 1_800,
                SourceIndex = 1,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityMarkerRow {
                Id = openingId,
                EntityId = firstId,
                Title = "Opening",
                Seconds = 0,
                EndSeconds = 1_790,
                SourceIndex = 0,
                CreatedAt = now,
                UpdatedAt = now
            },
            // A user timeline marker never splits the item into chapters.
            new EntityMarkerRow {
                Id = Guid.NewGuid(),
                EntityId = firstId,
                Title = "Favorite line",
                Seconds = 900,
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();
        var repository = new EfEntityRepository(
            db,
            TestUserContext.Admin(userId),
            EntityMappers.Kinds(db),
            EntityMappers.Capabilities(db, TestUserContext.Admin(userId)));
        var service = new EfEntityReadService(
            db,
            TestUserContext.Admin(userId),
            repository,
            ThumbnailContributors.For(db),
            new EfEntityProgressTopologyResolver(db));

        var response = await service.GetAudioPlaybackItemsAsync(
            [secondId, missingId, firstId],
            hideNsfw: false,
            CancellationToken.None);

        var first = Assert.Single(response);
        Assert.Equal(firstId, first.Id);
        Assert.True(first.HasSourceMedia);
        Assert.Equal(3_723.75, first.DurationSeconds);
        Assert.Equal(256_000, first.BitRate);
        Assert.Equal("Narrator", first.EmbeddedArtist);
        Assert.Equal("Disc 1", first.SectionLabel);
        Assert.Equal("/assets/audio/part-one.json", first.WaveformPath);
        Assert.Equal(4, first.Rating);
        Assert.Equal(3, first.AccessCount);
        Assert.Equal(
            new[] {
                new AudioPlaybackChapter(openingId, "Opening", 0, 1_790),
                new AudioPlaybackChapter(closingId, "Closing", 1_800, 3_723.75)
            },
            first.Chapters);
    }

    [Fact]
    public async Task ListAsyncReturnsOnlyTopLevelGalleriesForGalleryBrowse() {
        await using var db = CreateContext();
        var galleryId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var subgalleryId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = galleryId,
                KindCode = EntityKind.Gallery.ToCode(),
                Title = "Gallery",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = subgalleryId,
                KindCode = EntityKind.Gallery.ToCode(),
                Title = "A secondGallery",
                ParentEntityId = galleryId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Gallery.ToCode(), null, null, null, null, CancellationToken.None);
        var item = Assert.Single(result.Items);

        Assert.Equal(galleryId, item.Id);
        Assert.Equal(1, result.TotalCount);
    }

    [Fact]
    public async Task ListAsyncReturnsAlbumsIncludingThoseGroupedUnderAnArtist() {
        // Albums now nest under an artist grouping rather than under another album, so the audio
        // browse must surface every album — both loose albums and albums that have an artist.
        await using var db = CreateContext();
        var artistId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var looseAlbumId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var artistAlbumId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = artistId,
                KindCode = EntityKind.MusicArtist.ToCode(),
                Title = "Imagine Dragons",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = looseAlbumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Loose Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = artistAlbumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Evolve",
                ParentEntityId = artistId,
                SortOrder = 1,
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.AudioLibrary.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Equal(2, result.TotalCount);
        Assert.Contains(result.Items, item => item.Id == looseAlbumId);
        Assert.Contains(result.Items, item => item.Id == artistAlbumId);
    }

    [Fact]
    public async Task ListAsyncKeepsAudiobookTracksInsideTheirBookInsteadOfMusicLists() {
        await using var db = CreateContext();
        var bookId = Guid.Parse("11111111-aaaa-4444-8888-111111111111");
        var audiobookTrackId = Guid.Parse("22222222-aaaa-4444-8888-222222222222");
        var albumId = Guid.Parse("33333333-aaaa-4444-8888-333333333333");
        var musicTrackId = Guid.Parse("44444444-aaaa-4444-8888-444444444444");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = bookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Spoken Story",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = audiobookTrackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Book Chapter",
                ParentEntityId = bookId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Music Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = musicTrackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Music Chapter",
                ParentEntityId = albumId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookDetails.Add(new BookDetailRow { EntityId = bookId, BookType = BookType.Book });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.AddRange(
            new AudioTrackDetailRow { EntityId = audiobookTrackId },
            new AudioTrackDetailRow { EntityId = musicTrackId });
        db.EntityFiles.AddRange(
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = audiobookTrackId,
                Role = EntityFileRole.Source,
                Path = "/media/books/Spoken Story/01 Book Chapter.m4b",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityFileRow {
                Id = Guid.NewGuid(),
                EntityId = musicTrackId,
                Role = EntityFileRole.Source,
                Path = "/media/music/Album/01 Music Chapter.flac",
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var tracks = await service.ListAsync(
            EntityKind.AudioTrack.ToCode(),
            query: null,
            cursor: null,
            hideNsfw: false,
            limit: null,
            CancellationToken.None);
        var search = await service.ListAsync(
            kind: null,
            query: "Chapter",
            cursor: null,
            hideNsfw: false,
            limit: null,
            CancellationToken.None);
        var book = Assert.IsType<EntityCard>(await service.GetAsync(
            bookId, hideNsfw: false,
            CancellationToken.None));

        Assert.Equal(musicTrackId, Assert.Single(tracks.Items).Id);
        Assert.Equal(1, tracks.TotalCount);
        Assert.Equal(musicTrackId, Assert.Single(search.Items).Id);
        Assert.Equal(1, search.TotalCount);
        var audiobookTracks = Assert.Single(book.ChildrenByKind, group => group.Kind == EntityKind.AudioTrack);
        Assert.Equal(audiobookTrackId, Assert.Single(audiobookTracks.Entities).Id);
        var playback = Assert.Single(book.Capabilities.OfType<PlayableAudioCapability>());
        Assert.Equal(EntityKind.AudioTrack, playback.ItemKind);
        Assert.True(playback.PreservesQueueOrder);
        Assert.True(playback.SupportsPlaybackRate);
    }

    [Fact]
    public async Task ListAsyncUsesCollectionMemberArtworkAsFallbackCover() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var collectionId = Guid.Parse("11111111-aaaa-4444-8888-111111111111");
        var albumId = Guid.Parse("22222222-bbbb-4444-8888-222222222222");
        var trackId = Guid.Parse("33333333-cccc-4444-8888-333333333333");
        var secondTrackId = Guid.Parse("33333333-cccc-4444-8888-333333333334");
        var disabledRootId = Guid.Parse("44444444-dddd-4444-8888-444444444444");
        var hiddenVideoId = Guid.Parse("55555555-eeee-4444-8888-555555555555");

        db.LibraryRoots.Add(Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow {
                Id = collectionId,
                KindCode = EntityKind.Collection.ToCode(),
                Title = "Road Trip",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Opening Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = secondTrackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Closing Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = hiddenVideoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Hidden Video",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.CollectionDetails.Add(new CollectionDetailRow {
            EntityId = collectionId,
            OwnerUserId = TestUserContext.UserId,
            CoverMode = CollectionCoverMode.Mosaic
        });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.AddRange(
            new AudioTrackDetailRow { EntityId = trackId },
            new AudioTrackDetailRow { EntityId = secondTrackId });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = hiddenVideoId, LibraryRootId = disabledRootId  });
        db.CollectionItemDetails.AddRange(
            new CollectionItemDetailRow {
                Id = Guid.NewGuid(),
                CollectionEntityId = collectionId,
                ItemEntityId = hiddenVideoId,
                Source = CollectionItemSource.Manual,
                SortOrder = -1,
                AddedAt = now
            },
            new CollectionItemDetailRow {
                Id = Guid.NewGuid(),
                CollectionEntityId = collectionId,
                ItemEntityId = trackId,
                Source = CollectionItemSource.Manual,
                SortOrder = 0,
                AddedAt = now
            },
            new CollectionItemDetailRow {
                Id = Guid.NewGuid(),
                CollectionEntityId = collectionId,
                ItemEntityId = secondTrackId,
                Source = CollectionItemSource.Manual,
                SortOrder = 1,
                AddedAt = now
            });
        db.EntityFiles.AddRange(
            File(hiddenVideoId, EntityFileRole.Poster, "/assets/videos/hidden/poster.jpg", now),
            File(albumId, EntityFileRole.Cover, "/assets/audio-libraries/album/cover.jpg", now));
        await db.SaveChangesAsync();

        var result = await CreateService(db).ListAsync(
            EntityKind.Collection.ToCode(),
            query: null,
            cursor: null,
            hideNsfw: null,
            limit: null,
            CancellationToken.None);

        var collection = Assert.Single(result.Items);
        Assert.Equal(collectionId, collection.Id);
        Assert.Equal("/assets/audio-libraries/album/cover.jpg", collection.CoverUrl);
        var hover = Assert.Single(collection.HoverImages);
        Assert.Equal(trackId, hover.EntityId);
        Assert.Equal("/assets/audio-libraries/album/cover.jpg", hover.Path);
    }

    [Fact]
    public async Task CollectionArtworkFallsBackWhenConfiguredCoverIsHidden() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var collectionId = Guid.NewGuid();
        var configuredCoverId = Guid.NewGuid();
        var visibleMemberId = Guid.NewGuid();
        db.Entities.AddRange(
            new EntityRow {
                Id = collectionId,
                KindCode = EntityKind.Collection.ToCode(),
                Title = "Collection",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = configuredCoverId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Hidden configured cover",
                IsNsfw = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = visibleMemberId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Visible fallback",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.CollectionDetails.Add(new CollectionDetailRow {
            EntityId = collectionId,
            OwnerUserId = TestUserContext.UserId,
            CoverMode = CollectionCoverMode.Item,
            CoverItemEntityId = configuredCoverId
        });
        db.CollectionItemDetails.Add(new CollectionItemDetailRow {
            Id = Guid.NewGuid(),
            CollectionEntityId = collectionId,
            ItemEntityId = visibleMemberId,
            Source = CollectionItemSource.Manual,
            SortOrder = 0,
            AddedAt = now
        });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(),
            EntityId = visibleMemberId,
            Role = EntityFileRole.Cover,
            Path = "/assets/audio-libraries/fallback/cover.jpg",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).ListAsync(
            EntityKind.Collection.ToCode(),
            null,
            null,
            hideNsfw: true,
            null,
            CancellationToken.None);

        Assert.Equal("/assets/audio-libraries/fallback/cover.jpg", Assert.Single(result.Items).CoverUrl);
    }

    [Fact]
    public async Task ListAsyncShowsEveryPublishedBookAsItsOwnWork() {
        await using var db = CreateContext();
        var seriesId = Guid.Parse("aaaaaaaa-1111-1111-1111-111111111111");
        var childBookId = Guid.Parse("bbbbbbbb-2222-2222-2222-222222222222");
        var looseBookId = Guid.Parse("cccccccc-3333-3333-3333-333333333333");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = seriesId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Game of Thrones",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = childBookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "A Game of Thrones",
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = looseBookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Standalone",
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookDetails.AddRange(
            new BookDetailRow { EntityId = seriesId },
            new BookDetailRow { EntityId = childBookId, Format = BookFormat.Pdf },
            new BookDetailRow { EntityId = looseBookId, Format = BookFormat.Epub });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var result = await service.ListAsync(EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Equal(3, result.TotalCount);
        Assert.Equal(
            new[] { seriesId, childBookId, looseBookId }.Order(),
            result.Items.Select(item => item.Id).Order());
    }

    [Fact]
    public async Task DiscoveryKeepsNestedGalleriesWhileTheirTypedBrowseHidesThem() {
        await using var db = CreateContext();
        var galleryId = Guid.NewGuid();
        var nestedGalleryId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            Row(galleryId, EntityKind.Gallery, "Gallery"),
            Row(nestedGalleryId, EntityKind.Gallery, "Nested gallery", galleryId));
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var discovery = await service.ListAsync(null, "Nested", null, null, null, CancellationToken.None);
        var galleries = await service.ListAsync(EntityKind.Gallery.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Equal([nestedGalleryId], discovery.Items.Select(item => item.Id));
        Assert.DoesNotContain(galleries.Items, item => item.Id == nestedGalleryId);

        EntityRow Row(Guid id, EntityKind kind, string title, Guid? parentId = null) =>
            new() {
                Id = id,
                KindCode = kind.ToCode(),
                Title = title,
                ParentEntityId = parentId,
                CreatedAt = now,
                UpdatedAt = now
            };
    }

    [Fact]
    public async Task GetAsyncProjectsOnlyDirectBookChildren() {
        await using var db = CreateContext();
        var bookId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var volumeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var chapterId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = bookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "The Promised Neverland",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = volumeId,
                KindCode = EntityKind.BookVolume.ToCode(),
                Title = "Volume 01",
                ParentEntityId = bookId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = chapterId,
                KindCode = EntityKind.BookChapter.ToCode(),
                Title = "Chapter 1",
                ParentEntityId = volumeId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookDetails.Add(new BookDetailRow { EntityId = bookId });
        db.BookChapterDetails.Add(new BookChapterDetailRow { EntityId = chapterId });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var detail = Assert.IsAssignableFrom<IEntityCard>(
            await service.GetAsync(bookId, hideNsfw: false, CancellationToken.None));

        var volumes = Assert.Single(detail.ChildrenByKind);
        Assert.Equal(EntityKind.BookVolume, volumes.Kind);
        Assert.Equal(volumeId, Assert.Single(volumes.Entities).Id);
        Assert.DoesNotContain(detail.ChildrenByKind, group => group.Kind == EntityKind.BookChapter);
    }

    [Fact]
    public async Task GetAsyncProjectsOnlyDirectVolumeChildren() {
        await using var db = CreateContext();
        var bookId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var volumeId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var chapterId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = bookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Book",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = volumeId,
                KindCode = EntityKind.BookVolume.ToCode(),
                Title = "Volume 01",
                ParentEntityId = bookId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = chapterId,
                KindCode = EntityKind.BookChapter.ToCode(),
                Title = "Chapter 1",
                ParentEntityId = volumeId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.BookChapterDetails.Add(new BookChapterDetailRow { EntityId = chapterId });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var card = Assert.IsType<EntityCard>(await service.GetAsync(volumeId, hideNsfw: false, CancellationToken.None));

        var chapters = Assert.Single(card.ChildrenByKind);
        Assert.Equal(EntityKind.BookChapter, chapters.Kind);
        Assert.Equal(chapterId, Assert.Single(chapters.Entities).Id);
    }

    [Fact]
    public async Task GetAsyncHidesNsfwEntityAndFiltersHiddenChildrenWhenRequested() {
        await using var db = CreateContext();
        var bookId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var safeChapterId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var nsfwChapterId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = bookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Shared Book",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = safeChapterId,
                KindCode = EntityKind.BookChapter.ToCode(),
                Title = "Safe Chapter",
                ParentEntityId = bookId,
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = nsfwChapterId,
                KindCode = EntityKind.BookChapter.ToCode(),
                Title = "Hidden Chapter",
                ParentEntityId = bookId,
                SortOrder = 1,
                IsNsfw = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var hidden = await service.GetAsync(nsfwChapterId, hideNsfw: true, CancellationToken.None);
        var parent = Assert.IsType<EntityCard>(await service.GetAsync(bookId, hideNsfw: true, CancellationToken.None));

        Assert.Null(hidden);
        var children = Assert.Single(parent.ChildrenByKind);
        Assert.Equal(safeChapterId, Assert.Single(children.Entities).Id);
    }

    [Fact]
    public async Task GetAsyncOmitsBookProgressWhenCurrentChapterIsHidden() {
        await using var db = CreateContext();
        var bookId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var chapterId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = bookId,
                KindCode = EntityKind.Book.ToCode(),
                Title = "Visible Book",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = chapterId,
                KindCode = EntityKind.BookChapter.ToCode(),
                Title = "Hidden Chapter",
                ParentEntityId = bookId,
                SortOrder = 0,
                IsNsfw = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = bookId,
            ProgressCurrentEntityId = chapterId,
            ProgressUnit = "page",
            ProgressIndex = 5,
            ProgressTotal = 30,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var detail = Assert.IsAssignableFrom<IEntityCard>(
            await service.GetAsync(bookId, hideNsfw: true, CancellationToken.None));

        Assert.DoesNotContain(detail.Capabilities, capability => capability is ProgressCapability);
        Assert.Empty(detail.ChildrenByKind);
    }

    [Fact]
    public async Task GetAsyncFiltersHiddenRelationshipsWhenRequested() {
        await using var db = CreateContext();
        var videoId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var safePersonId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var nsfwPersonId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var now = DateTimeOffset.UtcNow;
        db.Entities.AddRange(
            new EntityRow {
                Id = videoId,
                KindCode = EntityKind.Video.ToCode(),
                Title = "Feature",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = safePersonId,
                KindCode = EntityKind.Person.ToCode(),
                Title = "Safe Person",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = nsfwPersonId,
                KindCode = EntityKind.Person.ToCode(),
                Title = "Hidden Person",
                IsNsfw = true,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityRelationshipLinks.AddRange(
            new EntityRelationshipLinkRow {
                EntityId = videoId,
                RelationshipCode = "cast",
                Label = "Cast",
                TargetEntityId = safePersonId,
                TargetKindCode = EntityKind.Person.ToCode(),
                SortOrder = 0,
                CreatedAt = now
            },
            new EntityRelationshipLinkRow {
                EntityId = videoId,
                RelationshipCode = "cast",
                Label = "Cast",
                TargetEntityId = nsfwPersonId,
                TargetKindCode = EntityKind.Person.ToCode(),
                SortOrder = 1,
                CreatedAt = now
            });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var detail = Assert.IsType<EntityCard>(
            await service.GetAsync(videoId, hideNsfw: true, CancellationToken.None));

        var cast = Assert.Single(detail.Relationships, group => group.Code == RelationshipKind.Cast);
        Assert.Equal(safePersonId, Assert.Single(cast.Entities).Id);
        Assert.DoesNotContain(
            Assert.Single(detail.Capabilities.OfType<CreditsCapability>()).Items,
            credit => credit.PersonId == nsfwPersonId);
    }

    [Fact]
    public async Task DisabledLibraryRootHidesDirectRootMediaFromListsDetailsAndThumbnails() {
        await using var db = CreateContext();
        var enabledRootId = Guid.Parse("11111111-0000-0000-0000-000000000001");
        var disabledRootId = Guid.Parse("11111111-0000-0000-0000-000000000002");
        var visibleVideoId = Guid.Parse("11111111-0000-0000-0000-000000000003");
        var hiddenVideoId = Guid.Parse("11111111-0000-0000-0000-000000000004");
        var rootlessTagId = Guid.Parse("11111111-0000-0000-0000-000000000005");
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            Root(enabledRootId, enabled: true, now),
            Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow { Id = visibleVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Shared Title", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Shared Title Hidden", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = rootlessTagId, KindCode = EntityKind.Tag.ToCode(), Title = "Rootless Tag", CreatedAt = now, UpdatedAt = now });
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = visibleVideoId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = hiddenVideoId, LibraryRootId = disabledRootId  });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var videos = await service.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);
        var search = await service.ListAsync(null, "Shared Title", null, null, null, CancellationToken.None);
        var hiddenCard = await service.GetAsync(hiddenVideoId, hideNsfw: false, CancellationToken.None);
        var hiddenDetail = await service.GetAsync(hiddenVideoId, hideNsfw: false, CancellationToken.None);
        var thumbnails = await service.GetThumbnailsAsync([visibleVideoId, hiddenVideoId, rootlessTagId], hideNsfw: false, CancellationToken.None);

        Assert.Equal(1, videos.TotalCount);
        Assert.Equal(visibleVideoId, Assert.Single(videos.Items).Id);
        Assert.Equal(1, search.TotalCount);
        Assert.Equal(visibleVideoId, Assert.Single(search.Items).Id);
        Assert.Null(hiddenCard);
        Assert.Null(hiddenDetail);
        Assert.Equal([visibleVideoId, rootlessTagId], thumbnails.Items.Select(item => item.Id).ToArray());

        db.LibraryRoots.Single(root => root.Id == disabledRootId).Enabled = true;
        await db.SaveChangesAsync();

        // Library visibility is memoized per request scope, so a fresh service models
        // the next request after the root was re-enabled.
        var freshService = CreateService(db);
        var reenabled = await freshService.ListAsync(EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None);

        Assert.Equal(2, reenabled.TotalCount);
        Assert.Equal([visibleVideoId, hiddenVideoId], reenabled.Items.Select(item => item.Id).Order().ToArray());
    }

    [Fact]
    public async Task RetainedRemovedEpisodesDoNotAppearInNormalChildLists() {
        await using var db = CreateContext();
        var parentId = Guid.NewGuid();
        var archivedId = Guid.NewGuid();
        var visibleId = Guid.NewGuid();
        db.Entities.AddRange(
            new EntityRow { Id = parentId, KindCode = EntityKind.VideoSeason.ToCode(), Title = "Season" },
            new EntityRow { Id = archivedId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Retained episode", ParentEntityId = parentId, IsLibraryArchived = true },
            new EntityRow { Id = visibleId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Available episode", ParentEntityId = parentId });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var children = await service.GetChildrenAsync([parentId], false, default);
        var references = await service.GetChildReferencesAsync([parentId], false, default);

        Assert.Equal(visibleId, Assert.Single(Assert.Single(children.Groups).Items).Id);
        Assert.Equal(visibleId, Assert.Single(Assert.Single(references.Groups).Items).Id);
        Assert.NotNull(await db.Entities.FindAsync(archivedId));
    }

    [Fact]
    public async Task GetChildrenAsyncBatchesParentsWithStableOrderingAndVisibility() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var emptyParentId = Guid.Parse("11111111-1000-0000-0000-000000000001");
        var populatedParentId = Guid.Parse("11111111-1000-0000-0000-000000000002");
        var hiddenParentId = Guid.Parse("11111111-1000-0000-0000-000000000003");
        var imageId = Guid.Parse("11111111-1000-0000-0000-000000000004");
        var firstVideoId = Guid.Parse("11111111-1000-0000-0000-000000000005");
        var secondVideoId = Guid.Parse("11111111-1000-0000-0000-000000000006");
        var hiddenChildId = Guid.Parse("11111111-1000-0000-0000-000000000007");
        var childOfHiddenParentId = Guid.Parse("11111111-1000-0000-0000-000000000008");
        db.Entities.AddRange(
            new EntityRow { Id = emptyParentId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Empty", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = populatedParentId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Populated", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenParentId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Hidden", IsNsfw = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = imageId, KindCode = EntityKind.Image.ToCode(), Title = "Image", ParentEntityId = populatedParentId, SortOrder = 9, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = firstVideoId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "First", ParentEntityId = populatedParentId, SortOrder = 1, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = secondVideoId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Second", ParentEntityId = populatedParentId, SortOrder = 2, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenChildId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Hidden child", ParentEntityId = populatedParentId, SortOrder = 0, IsNsfw = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = childOfHiddenParentId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Invisible subtree", ParentEntityId = hiddenParentId, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetChildrenAsync(
            [emptyParentId, populatedParentId, populatedParentId, hiddenParentId, Guid.NewGuid()],
            hideNsfw: true,
            CancellationToken.None);
        var references = await CreateService(db).GetChildReferencesAsync(
            [emptyParentId, populatedParentId, populatedParentId, hiddenParentId, Guid.NewGuid()],
            hideNsfw: true,
            CancellationToken.None);

        Assert.Equal([emptyParentId, populatedParentId], response.Groups.Select(group => group.ParentId));
        Assert.Empty(response.Groups[0].Items);
        Assert.Equal(
            [imageId, firstVideoId, secondVideoId],
            response.Groups[1].Items.Select(item => item.Id));
        Assert.Equal([emptyParentId, populatedParentId], references.Groups.Select(group => group.ParentId));
        Assert.Empty(references.Groups[0].Items);
        Assert.Equal(
            [
                (imageId, EntityKind.Image),
                (firstVideoId, EntityKind.VideoEpisode),
                (secondVideoId, EntityKind.VideoEpisode),
            ],
            references.Groups[1].Items.Select(item => (item.Id, item.Kind)));
    }

    [Fact]
    public async Task DisabledLibraryRootHidesInheritedAudioTrackAndDirectChildren() {
        await using var db = CreateContext();
        var enabledRootId = Guid.Parse("22222222-0000-0000-0000-000000000001");
        var disabledRootId = Guid.Parse("22222222-0000-0000-0000-000000000002");
        var artistId = Guid.Parse("22222222-0000-0000-0000-000000000003");
        var visibleAlbumId = Guid.Parse("22222222-0000-0000-0000-000000000004");
        var hiddenAlbumId = Guid.Parse("22222222-0000-0000-0000-000000000005");
        var visibleTrackId = Guid.Parse("22222222-0000-0000-0000-000000000006");
        var hiddenTrackId = Guid.Parse("22222222-0000-0000-0000-000000000007");
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            Root(enabledRootId, enabled: true, now),
            Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow { Id = artistId, KindCode = EntityKind.MusicArtist.ToCode(), Title = "Artist", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = visibleAlbumId, KindCode = EntityKind.AudioLibrary.ToCode(), Title = "Visible Album", ParentEntityId = artistId, SortOrder = 0, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenAlbumId, KindCode = EntityKind.AudioLibrary.ToCode(), Title = "Hidden Album", ParentEntityId = artistId, SortOrder = 1, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = visibleTrackId, KindCode = EntityKind.AudioTrack.ToCode(), Title = "Visible Track", ParentEntityId = visibleAlbumId, SortOrder = 0, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenTrackId, KindCode = EntityKind.AudioTrack.ToCode(), Title = "Hidden Track", ParentEntityId = hiddenAlbumId, SortOrder = 0, CreatedAt = now, UpdatedAt = now });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = artistId, LibraryRootId = enabledRootId });
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = visibleAlbumId, LibraryRootId = enabledRootId },
            new EntityLibraryRootRow { EntityId = hiddenAlbumId, LibraryRootId = disabledRootId });
        db.AudioTrackDetails.AddRange(
            new AudioTrackDetailRow { EntityId = visibleTrackId },
            new AudioTrackDetailRow { EntityId = hiddenTrackId });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var tracks = await service.ListAsync(EntityKind.AudioTrack.ToCode(), null, null, null, null, CancellationToken.None);
        var artist = Assert.IsType<EntityCard>(await service.GetAsync(artistId, hideNsfw: false, CancellationToken.None));

        Assert.Equal(1, tracks.TotalCount);
        Assert.Equal(visibleTrackId, Assert.Single(tracks.Items).Id);
        var albums = Assert.Single(artist.ChildrenByKind);
        Assert.Equal(EntityKind.AudioLibrary, albums.Kind);
        Assert.Equal(visibleAlbumId, Assert.Single(albums.Entities).Id);
    }

    [Fact]
    public async Task DisabledLibraryRootHidesRelationshipTargetsAndDirectMovies() {
        await using var db = CreateContext();
        var enabledRootId = Guid.Parse("33333333-0000-0000-0000-000000000001");
        var disabledRootId = Guid.Parse("33333333-0000-0000-0000-000000000002");
        var sourceVideoId = Guid.Parse("33333333-0000-0000-0000-000000000003");
        var relatedVisibleVideoId = Guid.Parse("33333333-0000-0000-0000-000000000004");
        var hiddenMovieId = Guid.Parse("33333333-0000-0000-0000-000000000005");
        var now = DateTimeOffset.UtcNow;
        db.LibraryRoots.AddRange(
            Root(enabledRootId, enabled: true, now),
            Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow { Id = sourceVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Source", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = relatedVisibleVideoId, KindCode = EntityKind.Video.ToCode(), Title = "Visible Related", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenMovieId, KindCode = EntityKind.Movie.ToCode(), Title = "Hidden Movie", CreatedAt = now, UpdatedAt = now });
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = sourceVideoId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = relatedVisibleVideoId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = hiddenMovieId, LibraryRootId = disabledRootId  });
        db.EntityRelationshipLinks.AddRange(
            Link(sourceVideoId, relatedVisibleVideoId, EntityKind.Video, now),
            Link(sourceVideoId, hiddenMovieId, EntityKind.Movie, now));
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var source = Assert.IsType<EntityCard>(
            await service.GetAsync(sourceVideoId, hideNsfw: false, CancellationToken.None));
        var movies = await service.ListAsync(EntityKind.Movie.ToCode(), null, null, null, null, CancellationToken.None);

        var related = Assert.Single(source.Relationships, group => group.Code == RelationshipKind.Related);
        Assert.Equal(relatedVisibleVideoId, Assert.Single(related.Entities).Id);
        Assert.Empty(movies.Items);
        Assert.Equal(0, movies.TotalCount);

        static EntityRelationshipLinkRow Link(Guid source, Guid target, EntityKind targetKind, DateTimeOffset at) =>
            new() {
                EntityId = source,
                RelationshipCode = RelationshipKind.Related.ToCode(),
                Label = "Related",
                TargetEntityId = target,
                TargetKindCode = targetKind.ToCode(),
                CreatedAt = at,
            };
    }

    [Fact]
    public async Task ListAsyncReturnsUnboundedTotalCountForFilteredEntities() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 5; index++) {
            db.Entities.Add(new EntityRow {
                Id = Guid.NewGuid(),
                KindCode = EntityKind.Video.ToCode(),
                Title = $"Video {index:00}",
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        // A non-matching entity must not be counted in the kind-scoped total.
        db.Entities.Add(new EntityRow {
            Id = Guid.NewGuid(),
            KindCode = EntityKind.Image.ToCode(),
            Title = "Stray image",
            CreatedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        var service = new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));

        var firstPage = await service.ListAsync(
            EntityKind.Video.ToCode(), query: null, cursor: null, hideNsfw: null, limit: 2, CancellationToken.None);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.NotNull(firstPage.NextCursor);
        Assert.Equal(5, firstPage.TotalCount);

        var secondPage = await service.ListAsync(
            EntityKind.Video.ToCode(), query: null, cursor: firstPage.NextCursor, hideNsfw: null, limit: 2, CancellationToken.None);
        Assert.Equal(2, secondPage.Items.Count);
        // Total is independent of cursor position — it always reflects the full filter match.
        Assert.Equal(5, secondPage.TotalCount);
    }

    [Fact]
    public async Task ListAsyncSortsByDateAddedDescendingThenAscending() {
        await using var db = CreateContext();
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var oldest = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var middle = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var newest = Guid.Parse("33333333-3333-3333-3333-333333333333");
        db.Entities.AddRange(
            new EntityRow { Id = oldest, KindCode = EntityKind.Video.ToCode(), Title = "Zeta", CreatedAt = baseTime, UpdatedAt = baseTime },
            new EntityRow { Id = middle, KindCode = EntityKind.Video.ToCode(), Title = "Alpha", CreatedAt = baseTime.AddHours(1), UpdatedAt = baseTime },
            new EntityRow { Id = newest, KindCode = EntityKind.Video.ToCode(), Title = "Mu", CreatedAt = baseTime.AddHours(2), UpdatedAt = baseTime });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var descending = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, sort: EntityListSort.DateAdded, sortDirection: EntitySortDirection.Descending);
        Assert.Equal(new[] { newest, middle, oldest }, descending.Items.Select(item => item.Id).ToArray());

        var ascending = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, sort: EntityListSort.DateAdded, sortDirection: EntitySortDirection.Ascending);
        Assert.Equal(new[] { oldest, middle, newest }, ascending.Items.Select(item => item.Id).ToArray());
    }

    [Fact]
    public async Task SavingAgainChangesFavoriteOrderButEditingAnExistingFavoriteDoesNot() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var legacy = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Movie.ToCode(), Title = "A" };
        var first = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Movie.ToCode(), Title = "B" };
        var second = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.Movie.ToCode(), Title = "C" };
        db.Entities.AddRange(legacy, first, second);
        var state = new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = first.Id };
        state.SetFavorite(true, now.AddDays(-1));
        state.SetFavorite(true, now.AddMinutes(1));
        db.UserEntityStates.AddRange(state,
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = second.Id, IsFavorite = true, FavoritedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = legacy.Id, IsFavorite = true });
        await db.SaveChangesAsync();
        var service = CreateService(db);
        var query = new EntityListQuery { Favorite = true, Sort = EntityListSort.FavoritedAt, SortDirection = EntitySortDirection.Descending };
        var page = await service.ListShelfAsync(query, default);
        Assert.Equal(new[] { second.Id, first.Id, legacy.Id }, page.Items.Select(item => item.Id));
        state.SetFavorite(false, now);
        Assert.Null(state.FavoritedAt);
        state.SetFavorite(true, now.AddMinutes(2));
        await db.SaveChangesAsync();
        Assert.Equal(first.Id, (await service.ListShelfAsync(query, default)).Items.First().Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryUsesOnlyVisiblePersonalSignalsAndAvailableUnratedSuggestions(bool postgres) {
        await using var database = postgres ? await PostgresTestDatabase.CreateAsync() : null;
        await using var db = database?.CreateContext() ?? CreateContext();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new UserRow { Id = TestUserContext.UserId, Username = "curator", NormalizedUsername = "curator",
            DisplayName = "Curator", Role = UserRole.Admin });
        EntityRow Add(string title, EntityKind kind = EntityKind.Movie, bool source = true, bool hidden = false) {
            var row = new EntityRow { Id = Guid.NewGuid(), KindCode = kind.ToCode(), Title = title, IsNsfw = hidden,
                CreatedAt = now, UpdatedAt = now };
            db.Entities.Add(row);
            if (source) db.EntityFiles.Add(File(row.Id, EntityFileRole.Source, $"/media/{row.Id}.mp4", now));
            return row;
        }
        void Link(EntityRow item, EntityRow subject) => db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
            EntityId = item.Id, TargetEntityId = subject.Id, TargetKindCode = subject.KindCode,
            RelationshipCode = (subject.KindCode == EntityKind.Tag.ToCode() ? RelationshipKind.Tags : RelationshipKind.Cast).ToCode()
        });
        var tag = Add("Adventure", EntityKind.Tag, false);
        var hiddenTag = Add("Hidden", EntityKind.Tag, false, true);
        var person = Add("Creator", EntityKind.Person, false);
        var seed = Add("Seed");
        // Two shared subjects must outrank a same-kind match on just one.
        var secondTag = Add("Travel", EntityKind.Tag, false);
        var closest = Add("Closest", EntityKind.Video);
        Link(seed, secondTag);
        Link(closest, secondTag);
        Link(closest, tag);
        var suggestion = Add("New");
        var known = Add("Rated");
        var old = Add("Revisit");
        var linked = Add("Another work");
        Link(linked, person);
        Link(seed, tag);
        Link(seed, hiddenTag);
        Link(Add("Private signal"), hiddenTag);
        Link(suggestion, tag);
        Link(known, tag);
        Link(Add("Hidden result", hidden: true), tag);
        Link(Add("Missing", source: false), tag);
        await db.SaveChangesAsync();
        var service = CreateService(db);
        Assert.Empty((await service.DiscoverAsync(true, default)).Shelves);
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = seed.Id, RatingValue = 5, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = known.Id, RatingValue = 1, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = person.Id, IsFavorite = true, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = old.Id, IsFavorite = true, LastAccessedAt = now.AddDays(-60), UpdatedAt = now });
        await db.SaveChangesAsync();
        var shelves = (await service.DiscoverAsync(true, default)).Shelves;
        Assert.Equal(new[] { "Because you liked Seed", "More from Creator", "Rediscover" }, shelves.Select(shelf => shelf.Title));
        Assert.Equal(new[] { closest.Id, suggestion.Id, linked.Id, old.Id }, shelves.SelectMany(shelf => shelf.Items).Select(item => item.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersonalShelvesAndHistoryRespectInheritedNsfwFlags(bool postgres) {
        await using var database = postgres ? await PostgresTestDatabase.CreateAsync() : null;
        await using var db = database?.CreateContext() ?? CreateContext();
        var now = DateTimeOffset.UtcNow;
        var userId = TestUserContext.UserId;
        db.Users.Add(new UserRow { Id = userId, Username = "viewer", NormalizedUsername = "viewer",
            DisplayName = "Viewer", Role = UserRole.Admin });
        var root = Root(Guid.NewGuid(), true, now);
        db.LibraryRoots.Add(root);
        var series = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.VideoSeries.ToCode(),
            Title = "Series", CreatedAt = now, UpdatedAt = now };
        var season = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.VideoSeason.ToCode(),
            ParentEntityId = series.Id, Title = "Season", CreatedAt = now, UpdatedAt = now };
        var episode = new EntityRow { Id = Guid.NewGuid(), KindCode = EntityKind.VideoEpisode.ToCode(),
            ParentEntityId = season.Id, Title = "Episode", CreatedAt = now, UpdatedAt = now };
        db.Entities.AddRange(series, season, episode);
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = series.Id, LibraryRootId = root.Id });
        db.EntityFiles.Add(File(episode.Id, EntityFileRole.Source, "/media/episode.mp4", now));
        db.UserEntityStates.Add(new UserEntityStateRow { UserId = userId, EntityId = episode.Id,
            IsFavorite = true, FavoritedAt = now.AddDays(-60), UpdatedAt = now });
        db.EntityConsumptionEvents.Add(new EntityConsumptionEventRow { Id = Guid.NewGuid(), EntityId = episode.Id,
            UserId = userId, Kind = ConsumptionEventKind.Accessed, OccurredAt = now, CreatedAt = now });
        await db.SaveChangesAsync();

        var reader = CreateService(db);
        var activity = new EfConsumptionStatisticsService(db, TestUserContext.Admin());
        async Task AssertVisible(bool hideNsfw, bool expected) {
            var favorites = await reader.ListShelfAsync(new EntityListQuery { Favorite = true, HideNsfw = hideNsfw }, default);
            Assert.Equal(expected, favorites.Items.Any(item => item.Id == episode.Id));
            var discovery = await reader.DiscoverAsync(hideNsfw, default);
            Assert.Equal(expected, discovery.Shelves.SelectMany(shelf => shelf.Items).Any(item => item.Id == episode.Id));
            var history = await activity.GetHistoryAsync(
                new ConsumptionHistoryQuery(now.AddHours(-1), now.AddHours(1), null, null, hideNsfw, null, 0, 1), default);
            Assert.Equal(expected, history.Items.Any(item => item.EntityId == episode.Id));
            if (postgres) Assert.Equal(expected, await activity.SetContinueDismissedAsync(episode.Id, now, hideNsfw, default));
        }

        await AssertVisible(hideNsfw: true, expected: true);
        series.IsNsfw = true;
        await db.SaveChangesAsync();
        await AssertVisible(hideNsfw: true, expected: false);
        await AssertVisible(hideNsfw: false, expected: true);
        series.IsNsfw = false;
        root.IsNsfw = true;
        await db.SaveChangesAsync();
        await AssertVisible(hideNsfw: true, expected: false);
        await AssertVisible(hideNsfw: false, expected: true);
    }

    [Fact]
    public async Task ListAsyncSortsByRatingPushingUnratedLast() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var unrated = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var lowRating = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var highRating = Guid.Parse("33333333-3333-3333-3333-333333333333");
        db.Entities.AddRange(
            new EntityRow { Id = unrated, KindCode = EntityKind.Video.ToCode(), Title = "Unrated", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = lowRating, KindCode = EntityKind.Video.ToCode(), Title = "Low", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = highRating, KindCode = EntityKind.Video.ToCode(), Title = "High", CreatedAt = now, UpdatedAt = now });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = lowRating, RatingValue = 2, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = highRating, RatingValue = 5, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var descending = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, sort: EntityListSort.Rating, sortDirection: EntitySortDirection.Descending);
        Assert.Equal(new[] { highRating, lowRating, unrated }, descending.Items.Select(item => item.Id).ToArray());
    }

    [Fact]
    public async Task ListAsyncRandomSortIsStableAcrossPagesForTheSameSeed() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 12; index++) {
            db.Entities.Add(new EntityRow {
                Id = Guid.Parse($"00000000-0000-0000-0000-0000000000{index:D2}"),
                KindCode = EntityKind.Video.ToCode(),
                Title = $"Video {index:00}",
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var firstPage = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, limit: 5, CancellationToken.None, sort: EntityListSort.Random, seed: 1234);
        var secondPage = await service.ListAsync(
            EntityKind.Video.ToCode(), null, firstPage.NextCursor, null, limit: 5, CancellationToken.None, sort: EntityListSort.Random, seed: 1234);
        var firstPageAgain = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, limit: 5, CancellationToken.None, sort: EntityListSort.Random, seed: 1234);

        // The same seed reproduces the same overall order, and paging never repeats a row.
        Assert.Equal(
            firstPage.Items.Select(item => item.Id),
            firstPageAgain.Items.Select(item => item.Id));
        Assert.Empty(firstPage.Items.Select(item => item.Id)
            .Intersect(secondPage.Items.Select(item => item.Id)));
        Assert.Equal(12, firstPage.TotalCount);

        // A different seed should generally produce a different ordering.
        var differentSeed = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, limit: 5, CancellationToken.None, sort: EntityListSort.Random, seed: 9999);
        Assert.NotEqual(
            firstPage.Items.Select(item => item.Id).ToArray(),
            differentSeed.Items.Select(item => item.Id).ToArray());
    }

    [Fact]
    public async Task ListAsyncFiltersByFavoriteOrganizedAndRatingBounds() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var favorite = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var organized = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var ratedThree = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var unrated = Guid.Parse("44444444-4444-4444-4444-444444444444");
        db.Entities.AddRange(
            new EntityRow { Id = favorite, KindCode = EntityKind.Video.ToCode(), Title = "Fav", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = organized, KindCode = EntityKind.Video.ToCode(), Title = "Org", IsOrganized = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = ratedThree, KindCode = EntityKind.Video.ToCode(), Title = "Three", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = unrated, KindCode = EntityKind.Video.ToCode(), Title = "None", CreatedAt = now, UpdatedAt = now });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = favorite, IsFavorite = true, RatingValue = 5, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = organized, RatingValue = 1, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = ratedThree, RatingValue = 3, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var favorites = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, favorite: true);
        Assert.Equal(favorite, Assert.Single(favorites.Items).Id);

        var organizedOnly = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, organized: true);
        Assert.Equal(organized, Assert.Single(organizedOnly.Items).Id);

        var atLeastThree = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, ratingMin: 3);
        Assert.Equal(
            new[] { favorite, ratedThree }.OrderBy(id => id),
            atLeastThree.Items.Select(item => item.Id).OrderBy(id => id));
        Assert.Equal(2, atLeastThree.TotalCount);

        var unratedOnly = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, unrated: true);
        Assert.Equal(unrated, Assert.Single(unratedOnly.Items).Id);
    }

    [Fact]
    public async Task ListAsyncFiltersByAdaptiveStatusForPlaybackAndProgress() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var watchedVideo = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var inProgressVideo = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var unwatchedVideo = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var readBook = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var inProgressBook = Guid.Parse("55555555-5555-5555-5555-555555555555");
        db.Entities.AddRange(
            new EntityRow { Id = watchedVideo, KindCode = EntityKind.Video.ToCode(), Title = "Watched", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = inProgressVideo, KindCode = EntityKind.Video.ToCode(), Title = "Watching", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = unwatchedVideo, KindCode = EntityKind.Video.ToCode(), Title = "Fresh", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = readBook, KindCode = EntityKind.Book.ToCode(), Title = "Read", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = inProgressBook, KindCode = EntityKind.Book.ToCode(), Title = "Reading", CreatedAt = now, UpdatedAt = now });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = watchedVideo, AccessCount = 1, CompletedAt = now, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = inProgressVideo, AccessCount = 0, ResumeSeconds = 42, UpdatedAt = now });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = readBook, ProgressUnit = "page", ProgressIndex = 30, ProgressTotal = 30, ProgressCompletedAt = now, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = inProgressBook, ProgressUnit = "page", ProgressIndex = 5, ProgressTotal = 30, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var watched = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, status: "watched");
        Assert.Equal(watchedVideo, Assert.Single(watched.Items).Id);

        var unwatched = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, status: "unwatched");
        Assert.Equal(unwatchedVideo, Assert.Single(unwatched.Items).Id);

        var watchingVideo = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None, status: "in-progress");
        Assert.Equal(inProgressVideo, Assert.Single(watchingVideo.Items).Id);

        var read = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, status: "read");
        Assert.Equal(readBook, Assert.Single(read.Items).Id);

        var reading = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, status: "in-progress");
        Assert.Equal(inProgressBook, Assert.Single(reading.Items).Id);
    }

    [Fact]
    public async Task ListAsyncIncludesPartialFirstEpisodeAsSeriesProgress() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seriesId = Guid.Parse("aaaaaaaa-1111-1111-1111-111111111111");
        var seasonId = Guid.Parse("aaaaaaaa-2222-2222-2222-222222222222");
        var episodeId = Guid.Parse("aaaaaaaa-3333-3333-3333-333333333333");
        db.Entities.AddRange(
            new EntityRow { Id = seriesId, KindCode = EntityKind.VideoSeries.ToCode(), Title = "Series", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = seasonId, KindCode = EntityKind.VideoSeason.ToCode(), Title = "Season", ParentEntityId = seriesId, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = episodeId, KindCode = EntityKind.VideoEpisode.ToCode(), Title = "Episode", ParentEntityId = seasonId, CreatedAt = now, UpdatedAt = now });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = episodeId,
            DurationSeconds = 100,
            UpdatedAt = now
        });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow {
                UserId = TestUserContext.UserId,
                EntityId = seriesId,
                ProgressCurrentEntityId = episodeId,
                ProgressUnit = ProgressUnit.Item.ToCode(),
                ProgressIndex = 0,
                ProgressTotal = 4,
                UpdatedAt = now
            },
            new UserEntityStateRow {
                UserId = TestUserContext.UserId,
                EntityId = episodeId,
                ResumeSeconds = 50,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var result = await CreateService(db).ListAsync(
            EntityKind.VideoSeries.ToCode(),
            null,
            null,
            null,
            null,
            CancellationToken.None,
            status: "in-progress");

        var thumbnail = Assert.Single(result.Items);
        Assert.Equal(seriesId, thumbnail.Id);
        Assert.Equal(0.125, thumbnail.Progress);
    }

    [Fact]
    public async Task ListAsyncUsesDirectMoviePlaybackForFiltersAndProgress() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var watchedMovie = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var unwatchedMovie = Guid.Parse("33333333-3333-3333-3333-333333333333");
        db.Entities.AddRange(
            new EntityRow { Id = watchedMovie, KindCode = EntityKind.Movie.ToCode(), Title = "Watched Movie", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = unwatchedMovie, KindCode = EntityKind.Movie.ToCode(), Title = "Fresh Movie", CreatedAt = now, UpdatedAt = now });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = watchedMovie,
            DurationSeconds = 200,
            UpdatedAt = now
        });
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = watchedMovie,
            ResumeSeconds = 50,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var played = await service.ListAsync(
            EntityKind.Movie.ToCode(), null, null, null, null, CancellationToken.None, engaged: true);
        var unplayed = await service.ListAsync(
            EntityKind.Movie.ToCode(), null, null, null, null, CancellationToken.None, engaged: false);
        var watchedThumbnail = Assert.Single(played.Items);

        Assert.Equal(watchedMovie, watchedThumbnail.Id);
        Assert.Equal(50, watchedThumbnail.ResumeSeconds);
        Assert.Equal(0.25, watchedThumbnail.Progress);
        Assert.Equal(unwatchedMovie, Assert.Single(unplayed.Items).Id);
    }

    [Fact]
    public async Task CompletedVideoDoesNotExposeItsRetainedResumePosition() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var videoId = Guid.Parse("99999999-9999-4999-8999-999999999999");
        db.Entities.Add(new EntityRow {
            Id = videoId,
            KindCode = EntityKind.Video.ToCode(),
            Title = "Completed Video",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId,
            EntityId = videoId,
            CompletionCount = 1,
            ResumeSeconds = 99,
            CompletedAt = now,
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var detail = Assert.IsType<EntityCard>(
            await service.GetAsync(videoId, hideNsfw: false, CancellationToken.None));
        var thumbnail = Assert.Single((await service.GetThumbnailsAsync(
            [videoId],
            hideNsfw: false,
            CancellationToken.None)).Items);

        Assert.Equal(0, Assert.Single(detail.Capabilities.OfType<ConsumptionCapability>()).ResumeSeconds);
        Assert.Null(thumbnail.ResumeSeconds);
    }

    [Fact]
    public async Task ListAsyncSortsByMostRecentEngagementForLastPlayed() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var playedToday = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var playedLastWeek = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var neverPlayed = Guid.Parse("33333333-3333-3333-3333-333333333333");
        db.Entities.AddRange(
            new EntityRow { Id = playedToday, KindCode = EntityKind.Video.ToCode(), Title = "Today", CreatedAt = now.AddYears(-1), UpdatedAt = now },
            new EntityRow { Id = playedLastWeek, KindCode = EntityKind.Video.ToCode(), Title = "Last Week", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = neverPlayed, KindCode = EntityKind.Video.ToCode(), Title = "Never", CreatedAt = now, UpdatedAt = now });
        db.UserEntityStates.AddRange(
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = playedToday, AccessCount = 1, LastActiveAt = now, UpdatedAt = now },
            new UserEntityStateRow { UserId = TestUserContext.UserId, EntityId = playedLastWeek, AccessCount = 1, LastActiveAt = now.AddDays(-7), UpdatedAt = now.AddDays(-7) });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var result = await service.ListAsync(
            EntityKind.Video.ToCode(), null, null, null, null, CancellationToken.None,
            sort: EntityListSort.LastActive, sortDirection: EntitySortDirection.Descending);

        // Most recently played first, then older, with the never-played entity sorted last.
        Assert.Equal([playedToday, playedLastWeek, neverPlayed], result.Items.Select(item => item.Id).ToArray());
    }

    [Fact]
    public async Task ListAsyncFiltersBooksByTypeAndFormat() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var genericPdf = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var genericEpub = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var novelEpub = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var novelPdf = Guid.Parse("44444444-4444-4444-4444-444444444444");
        db.Entities.AddRange(
            new EntityRow { Id = genericPdf, KindCode = EntityKind.Book.ToCode(), Title = "Reference PDF", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = genericEpub, KindCode = EntityKind.Book.ToCode(), Title = "Reference EPUB", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = novelEpub, KindCode = EntityKind.Book.ToCode(), Title = "Novel EPUB", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = novelPdf, KindCode = EntityKind.Book.ToCode(), Title = "Novel PDF", CreatedAt = now, UpdatedAt = now });
        db.BookDetails.AddRange(
            new BookDetailRow { EntityId = genericPdf, BookType = BookType.Book, Format = BookFormat.Pdf },
            new BookDetailRow { EntityId = genericEpub, BookType = BookType.Book, Format = BookFormat.Epub },
            new BookDetailRow { EntityId = novelEpub, BookType = BookType.Novel, Format = BookFormat.Epub },
            new BookDetailRow { EntityId = novelPdf, BookType = BookType.Novel, Format = BookFormat.Pdf });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        // Single type: only novels, regardless of format.
        var novels = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, bookType: "novel");
        Assert.Equal([novelEpub, novelPdf], novels.Items.Select(item => item.Id).Order().ToArray());
        Assert.Equal(2, novels.TotalCount);

        // Multiple types are OR-ed within the family.
        var booksAndNovels = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, bookType: "book,novel");
        Assert.Equal(4, booksAndNovels.TotalCount);

        // Single format: only PDFs.
        var pdfs = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, bookFormat: "pdf");
        Assert.Equal([genericPdf, novelPdf], pdfs.Items.Select(item => item.Id).Order().ToArray());

        // Type and format combine with AND across families.
        var novelPdfs = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None,
            bookType: "novel", bookFormat: "pdf");
        Assert.Equal(novelPdf, Assert.Single(novelPdfs.Items).Id);

        // Unknown codes are ignored, leaving the result unfiltered by that family.
        var unknown = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, bookType: "nonsense");
        Assert.Equal(4, unknown.TotalCount);
    }

    [Fact]
    public async Task ListAsyncProjectsBookTypeMetaForBookThumbnails() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var novelId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        db.Entities.Add(new EntityRow {
            Id = novelId,
            KindCode = EntityKind.Book.ToCode(),
            Title = "Novel",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.BookDetails.Add(new BookDetailRow {
            EntityId = novelId,
            BookType = BookType.Novel,
            Format = BookFormat.Epub
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var result = await service.ListAsync(
            EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None, bookType: "novel");
        var item = Assert.Single(result.Items);

        Assert.Contains(new EntityThumbnailMeta("book", "Novel"), item.Meta);
    }

    [Fact]
    public async Task ListAsyncFiltersByNsfwHasFileAndPlayedAcrossTheWholeSet() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;

        var sfwUnplayedNoFile = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var nsfwPlayedWithFile = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
        var sfwReadingNoFile = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");

        db.Entities.AddRange(
            new EntityRow { Id = sfwUnplayedNoFile, KindCode = EntityKind.Image.ToCode(), Title = "Alpha", IsNsfw = false, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = nsfwPlayedWithFile, KindCode = EntityKind.Image.ToCode(), Title = "Bravo", IsNsfw = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = sfwReadingNoFile, KindCode = EntityKind.Image.ToCode(), Title = "Charlie", IsNsfw = false, CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = nsfwPlayedWithFile, Role = EntityFileRole.Source, Path = "/m/b.jpg", CreatedAt = now, UpdatedAt = now,
        });
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId, EntityId = nsfwPlayedWithFile, AccessCount = 3, LastActiveAt = now, UpdatedAt = now });
        db.UserEntityStates.Add(new UserEntityStateRow {
            UserId = TestUserContext.UserId, EntityId = sfwReadingNoFile, ProgressIndex = 4, ProgressTotal = 10, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var kind = EntityKind.Image.ToCode();

        var onlyNsfw = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, nsfw: true);
        Assert.Equal(1, onlyNsfw.TotalCount);
        Assert.Equal(nsfwPlayedWithFile, Assert.Single(onlyNsfw.Items).Id);

        var notNsfw = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, nsfw: false);
        Assert.Equal(2, notNsfw.TotalCount);
        Assert.DoesNotContain(notNsfw.Items, item => item.Id == nsfwPlayedWithFile);

        var withFile = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, hasFile: true);
        Assert.Equal(nsfwPlayedWithFile, Assert.Single(withFile.Items).Id);

        var noFile = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, hasFile: false);
        Assert.Equal(2, noFile.TotalCount);

        // Played includes both playback engagement (Bravo) and started reading progress (Charlie).
        var played = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, engaged: true);
        Assert.Equal(2, played.TotalCount);
        Assert.DoesNotContain(played.Items, item => item.Id == sfwUnplayedNoFile);

        var unplayed = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, engaged: false);
        Assert.Equal(sfwUnplayedNoFile, Assert.Single(unplayed.Items).Id);
    }

    [Fact]
    public async Task ListAsyncProjectsSourceMediaAndFiltersByLatestAcquisitionStatus() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var downloaded = Guid.Parse("ac100000-0000-0000-0000-000000000001");
        var failed = Guid.Parse("ac100000-0000-0000-0000-000000000002");

        db.Entities.AddRange(
            new EntityRow { Id = downloaded, KindCode = EntityKind.Book.ToCode(), Title = "Downloaded", IsWanted = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = failed, KindCode = EntityKind.Book.ToCode(), Title = "Failed", IsWanted = false, CreatedAt = now, UpdatedAt = now });
        db.EntityFiles.AddRange(
            new EntityFileRow { Id = Guid.NewGuid(), EntityId = downloaded, Role = EntityFileRole.Cover, Path = "/covers/downloaded.jpg", CreatedAt = now, UpdatedAt = now },
            new EntityFileRow { Id = Guid.NewGuid(), EntityId = failed, Role = EntityFileRole.Source, Path = "/books/failed.epub", CreatedAt = now, UpdatedAt = now });
        db.Acquisitions.AddRange(
            new AcquisitionRow { Id = Guid.Parse("ac200000-0000-0000-0000-000000000001"), EntityId = downloaded, Status = AcquisitionStatus.Failed, Title = "Downloaded", ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now },
            new AcquisitionRow { Id = Guid.Parse("ac200000-0000-0000-0000-000000000002"), EntityId = downloaded, Status = AcquisitionStatus.Downloaded, Title = "Downloaded", ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now },
            new AcquisitionRow { Id = Guid.NewGuid(), EntityId = failed, Status = AcquisitionStatus.Failed, Title = "Failed", ExternalIdsJson = "{}", SourceUrlsJson = "[]", CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var result = await ((IEntityReadService)service).ListAsync(new EntityListQuery {
            Kind = EntityKind.Book.ToCode(),
            AcquisitionStatus = AcquisitionStatus.Downloaded,
        }, CancellationToken.None);

        var item = Assert.Single(result.Items);
        Assert.Equal(downloaded, item.Id);
        Assert.False(item.HasSourceMedia);
        Assert.Equal(AcquisitionStatus.Downloaded, item.LatestAcquisitionStatus);
        Assert.Equal(AcquisitionStatus.Downloaded, item.WantedStatus);

        var all = await service.ListAsync(EntityKind.Book.ToCode(), null, null, null, null, CancellationToken.None);
        var stored = Assert.Single(all.Items, candidate => candidate.Id == failed);
        Assert.True(stored.HasSourceMedia);
        Assert.Equal(AcquisitionStatus.Failed, stored.LatestAcquisitionStatus);
        Assert.Null(stored.WantedStatus);
    }

    [Fact]
    public async Task AcquisitionAvailabilityIncludesStructuralChildrenAndUpgradeWorkAcrossMediaKinds() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seriesId = Guid.Parse("a1100000-0000-0000-0000-000000000001");
        var seasonId = Guid.Parse("a1100000-0000-0000-0000-000000000002");
        var episodeId = Guid.Parse("a1100000-0000-0000-0000-000000000003");
        var unrelatedSeriesId = Guid.Parse("a1100000-0000-0000-0000-000000000004");
        var artistId = Guid.Parse("a1100000-0000-0000-0000-000000000005");
        var albumId = Guid.Parse("a1100000-0000-0000-0000-000000000006");
        var unrelatedArtistId = Guid.Parse("a1100000-0000-0000-0000-000000000007");
        db.Entities.AddRange(
            Entity(seriesId, EntityKind.VideoSeries, "Series", parentId: null),
            Entity(seasonId, EntityKind.VideoSeason, "Season", seriesId),
            Entity(episodeId, EntityKind.VideoEpisode, "Episode", seasonId),
            Entity(unrelatedSeriesId, EntityKind.VideoSeries, "Unrelated series", parentId: null),
            Entity(artistId, EntityKind.MusicArtist, "Artist", parentId: null),
            Entity(albumId, EntityKind.AudioLibrary, "Album", artistId),
            Entity(unrelatedArtistId, EntityKind.MusicArtist, "Unrelated artist", parentId: null));

        var seriesAcquisitionId = Guid.Parse("a1200000-0000-0000-0000-000000000001");
        var oldSeasonAcquisitionId = Guid.Parse("a1200000-0000-0000-0000-000000000002");
        var seasonAcquisitionId = Guid.Parse("a1200000-0000-0000-0000-000000000003");
        var episodeAcquisitionId = Guid.Parse("a1200000-0000-0000-0000-000000000004");
        db.Acquisitions.AddRange(
            Acquisition(seriesAcquisitionId, EntityKind.VideoSeries, AcquisitionStatus.Imported, seriesId, now.AddMinutes(-8)),
            Acquisition(oldSeasonAcquisitionId, EntityKind.VideoSeason, AcquisitionStatus.Pending, seasonId, now.AddMinutes(-7)),
            Acquisition(seasonAcquisitionId, EntityKind.VideoSeason, AcquisitionStatus.Failed, seasonId, now.AddMinutes(-6)),
            Acquisition(episodeAcquisitionId, EntityKind.VideoEpisode, AcquisitionStatus.Imported, episodeId, now.AddMinutes(-5)),
            Acquisition(Guid.Parse("a1200000-0000-0000-0000-000000000005"), EntityKind.VideoEpisode, AcquisitionStatus.Downloading, entityId: null, now.AddMinutes(-4), episodeAcquisitionId),
            Acquisition(Guid.Parse("a1200000-0000-0000-0000-000000000006"), EntityKind.VideoEpisode, AcquisitionStatus.Cancelled, entityId: null, now.AddMinutes(-3), episodeAcquisitionId),
            Acquisition(Guid.Parse("a1200000-0000-0000-0000-000000000007"), EntityKind.AudioLibrary, AcquisitionStatus.Downloaded, albumId, now.AddMinutes(-2)));
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var thumbnails = await service.GetThumbnailsAsync(
            [seriesId, artistId],
            hideNsfw: false,
            CancellationToken.None);
        var series = Assert.Single(thumbnails.Items, item => item.Id == seriesId);
        var artist = Assert.Single(thumbnails.Items, item => item.Id == artistId);

        Assert.Equal(AcquisitionStatus.Imported, series.LatestAcquisitionStatus);
        Assert.Equal(
            [AcquisitionStatus.Downloading, AcquisitionStatus.Imported, AcquisitionStatus.Failed, AcquisitionStatus.Cancelled],
            series.AcquisitionStatuses.OrderBy(status => status));
        Assert.Null(artist.LatestAcquisitionStatus);
        Assert.Equal([AcquisitionStatus.Downloaded], artist.AcquisitionStatuses);

        var downloadingSeries = await service.ListAsync(
            EntityKind.VideoSeries.ToCode(),
            null,
            null,
            false,
            limit: 1,
            CancellationToken.None,
            acquisitionStatus: AcquisitionStatus.Downloading);
        Assert.Equal(1, downloadingSeries.TotalCount);
        Assert.Equal(seriesId, Assert.Single(downloadingSeries.Items).Id);

        var failedSeries = await service.ListAsync(
            EntityKind.VideoSeries.ToCode(),
            null,
            null,
            false,
            limit: 1,
            CancellationToken.None,
            acquisitionStatus: AcquisitionStatus.Failed);
        Assert.Equal(seriesId, Assert.Single(failedSeries.Items).Id);

        var obsoleteSeasonState = await service.ListAsync(
            EntityKind.VideoSeries.ToCode(),
            null,
            null,
            false,
            limit: 1,
            CancellationToken.None,
            acquisitionStatus: AcquisitionStatus.Pending);
        Assert.Empty(obsoleteSeasonState.Items);

        var downloadedArtist = await service.ListAsync(
            EntityKind.MusicArtist.ToCode(),
            null,
            null,
            false,
            limit: 1,
            CancellationToken.None,
            acquisitionStatus: AcquisitionStatus.Downloaded);
        Assert.Equal(1, downloadedArtist.TotalCount);
        Assert.Equal(artistId, Assert.Single(downloadedArtist.Items).Id);

        EntityRow Entity(Guid id, EntityKind kind, string title, Guid? parentId) => new() {
            Id = id,
            KindCode = kind.ToCode(),
            Title = title,
            ParentEntityId = parentId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        static AcquisitionRow Acquisition(
            Guid id,
            EntityKind kind,
            AcquisitionStatus status,
            Guid? entityId,
            DateTimeOffset createdAt,
            Guid? upgradeOfAcquisitionId = null) => new() {
                Id = id,
                Kind = kind,
                Status = status,
                EntityId = entityId,
                UpgradeOfAcquisitionId = upgradeOfAcquisitionId,
                Title = kind.ToCode(),
                ExternalIdsJson = "{}",
                SourceUrlsJson = "[]",
                CreatedAt = createdAt,
                UpdatedAt = createdAt,
            };
    }

    [Fact]
    public async Task ListAsyncFiltersOrphanedTaxonomyAcrossTheWholeSet() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var referencedTag = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
        var orphanTag = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
        var videoId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000003");

        db.Entities.AddRange(
            new EntityRow { Id = referencedTag, KindCode = EntityKind.Tag.ToCode(), Title = "Used", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = orphanTag, KindCode = EntityKind.Tag.ToCode(), Title = "Unused", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = videoId, KindCode = EntityKind.Video.ToCode(), Title = "Film", CreatedAt = now, UpdatedAt = now });
        db.EntityRelationshipLinks.Add(new EntityRelationshipLinkRow {
            EntityId = videoId,
            RelationshipCode = "tags",
            Label = "Tags",
            TargetEntityId = referencedTag,
            TargetKindCode = EntityKind.Tag.ToCode(),
            CreatedAt = now,
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var kind = EntityKind.Tag.ToCode();

        var orphans = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, orphaned: true);
        Assert.Equal(orphanTag, Assert.Single(orphans.Items).Id);

        var referenced = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, orphaned: false);
        Assert.Equal(referencedTag, Assert.Single(referenced.Items).Id);
    }

    [Fact]
    public async Task ListAsyncSortsTaxonomyByReferenceCount() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var heavy = Guid.Parse("dddddddd-0000-0000-0000-000000000001"); // 2 references
        var light = Guid.Parse("dddddddd-0000-0000-0000-000000000002"); // 1 reference
        var none = Guid.Parse("dddddddd-0000-0000-0000-000000000003");  // 0 references
        var v1 = Guid.Parse("dddddddd-0000-0000-0000-000000000011");
        var v2 = Guid.Parse("dddddddd-0000-0000-0000-000000000012");

        db.Entities.AddRange(
            new EntityRow { Id = heavy, KindCode = EntityKind.Tag.ToCode(), Title = "Heavy", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = light, KindCode = EntityKind.Tag.ToCode(), Title = "Light", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = none, KindCode = EntityKind.Tag.ToCode(), Title = "None", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = v1, KindCode = EntityKind.Video.ToCode(), Title = "V1", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = v2, KindCode = EntityKind.Video.ToCode(), Title = "V2", CreatedAt = now, UpdatedAt = now });
        db.EntityRelationshipLinks.AddRange(Link(v1, heavy), Link(v2, heavy), Link(v1, light));
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var kind = EntityKind.Tag.ToCode();

        var desc = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, sort: EntityListSort.References, sortDirection: EntitySortDirection.Descending);
        Assert.Equal(new[] { heavy, light, none }, desc.Items.Select(item => item.Id).ToArray());

        var asc = await service.ListAsync(kind, null, null, null, null, CancellationToken.None, sort: EntityListSort.References, sortDirection: EntitySortDirection.Ascending);
        Assert.Equal(new[] { none, light, heavy }, asc.Items.Select(item => item.Id).ToArray());

        static EntityRelationshipLinkRow Link(Guid source, Guid target) =>
            new() {
                EntityId = source,
                RelationshipCode = "tags",
                Label = "Tags",
                TargetEntityId = target,
                TargetKindCode = EntityKind.Tag.ToCode(),
                CreatedAt = DateTimeOffset.UtcNow,
            };
    }

    [Fact]
    public async Task GetThumbnailsAsyncCountsVisibleVideoHierarchyWithoutWantedOrHiddenDescendants() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var enabledRootId = Guid.NewGuid();
        var disabledRootId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var visibleSeasonId = Guid.NewGuid();
        var nsfwSeasonId = Guid.NewGuid();
        var wantedSeasonId = Guid.NewGuid();
        var visibleEpisodeId = Guid.NewGuid();
        var directEpisodeId = Guid.NewGuid();
        var nsfwEpisodeId = Guid.NewGuid();
        var wantedEpisodeId = Guid.NewGuid();
        var hiddenLibraryEpisodeId = Guid.NewGuid();
        var episodeBelowHiddenSeasonId = Guid.NewGuid();

        db.LibraryRoots.AddRange(
            Root(enabledRootId, enabled: true, now),
            Root(disabledRootId, enabled: false, now));
        db.Entities.AddRange(
            Row(seriesId, EntityKind.VideoSeries.ToCode(), "Series", now),
            Row(visibleSeasonId, EntityKind.VideoSeason.ToCode(), "Season 1", now, seriesId),
            Row(nsfwSeasonId, EntityKind.VideoSeason.ToCode(), "Season 2", now, seriesId, isNsfw: true),
            Row(wantedSeasonId, EntityKind.VideoSeason.ToCode(), "Season 3", now, seriesId, isWanted: true),
            Row(visibleEpisodeId, EntityKind.VideoEpisode.ToCode(), "Episode 1", now, visibleSeasonId),
            Row(directEpisodeId, EntityKind.VideoEpisode.ToCode(), "Special", now, seriesId),
            Row(nsfwEpisodeId, EntityKind.VideoEpisode.ToCode(), "Hidden Episode", now, visibleSeasonId, isNsfw: true),
            Row(wantedEpisodeId, EntityKind.VideoEpisode.ToCode(), "Wanted Episode", now, visibleSeasonId, isWanted: true),
            Row(hiddenLibraryEpisodeId, EntityKind.VideoEpisode.ToCode(), "Disabled Library Episode", now, visibleSeasonId),
            Row(episodeBelowHiddenSeasonId, EntityKind.VideoEpisode.ToCode(), "Hidden Season Episode", now, nsfwSeasonId));
        db.EntityLibraryRoots.AddRange(
            new EntityLibraryRootRow { EntityId = visibleEpisodeId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = directEpisodeId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = nsfwEpisodeId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = wantedEpisodeId, LibraryRootId = enabledRootId  },
            new EntityLibraryRootRow { EntityId = hiddenLibraryEpisodeId, LibraryRootId = disabledRootId  },
            new EntityLibraryRootRow { EntityId = episodeBelowHiddenSeasonId, LibraryRootId = enabledRootId  });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [seriesId, visibleSeasonId],
            hideNsfw: true,
            CancellationToken.None);

        var series = response.Items.Single(item => item.Id == seriesId);
        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Season, "1"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Episode, "2")
            ],
            series.Meta);
        var season = response.Items.Single(item => item.Id == visibleSeasonId);
        Assert.Equal([new EntityThumbnailMeta(EntityThumbnailMetaIcons.Episode, "1")], season.Meta);

        static EntityRow Row(
            Guid id,
            string kind,
            string title,
            DateTimeOffset at,
            Guid? parentId = null,
            bool isNsfw = false,
            bool isWanted = false) =>
            new() {
                Id = id,
                KindCode = kind,
                Title = title,
                ParentEntityId = parentId,
                IsNsfw = isNsfw,
                IsWanted = isWanted,
                CreatedAt = at,
                UpdatedAt = at
            };
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesPersistedPageStatsAlongsideStructuralCounts() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var bookId = Guid.NewGuid();
        var volumeId = Guid.NewGuid();
        var nestedChapterId = Guid.NewGuid();
        var directChapterId = Guid.NewGuid();

        db.Entities.AddRange(
            Row(bookId, EntityKind.Book.ToCode(), "Book", now),
            Row(volumeId, EntityKind.BookVolume.ToCode(), "Volume 1", now, bookId),
            Row(nestedChapterId, EntityKind.BookChapter.ToCode(), "Nested Chapter", now, volumeId),
            Row(directChapterId, EntityKind.BookChapter.ToCode(), "Direct Chapter", now, bookId));
        db.BookDetails.Add(new BookDetailRow { EntityId = bookId, BookType = BookType.Book });
        db.EntityStats.AddRange(
            new EntityStatRow { EntityId = bookId, Code = EntityStatCodes.Pages, Value = 60, UpdatedAt = now },
            new EntityStatRow { EntityId = volumeId, Code = EntityStatCodes.Pages, Value = 40, UpdatedAt = now },
            new EntityStatRow { EntityId = nestedChapterId, Code = EntityStatCodes.Pages, Value = 40, UpdatedAt = now });
        db.EntityTechnical.Add(new EntityTechnicalRow { EntityId = bookId, DurationSeconds = 3600, UpdatedAt = now });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [bookId, volumeId, nestedChapterId],
            hideNsfw: true,
            CancellationToken.None);

        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Volume, "1"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Chapter, "2"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Page, "60"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Book, "Book"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Duration, "01:00")
            ],
            response.Items.Single(item => item.Id == bookId).Meta);
        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Chapter, "1"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Page, "40")
            ],
            response.Items.Single(item => item.Id == volumeId).Meta);
        Assert.Equal(
            [new EntityThumbnailMeta(EntityThumbnailMetaIcons.Page, "40")],
            response.Items.Single(item => item.Id == nestedChapterId).Meta);

        static EntityRow Row(
            Guid id,
            string kind,
            string title,
            DateTimeOffset at,
            Guid? parentId = null,
            bool isNsfw = false,
            bool isWanted = false) =>
            new() {
                Id = id,
                KindCode = kind,
                Title = title,
                ParentEntityId = parentId,
                IsNsfw = isNsfw,
                IsWanted = isWanted,
                CreatedAt = at,
                UpdatedAt = at
            };
    }

    [Fact]
    public async Task GetThumbnailsAsyncCountsRemainingStructuralAndMaterializedCollectionMembership() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var authorId = Guid.NewGuid();
        var bookId = Guid.NewGuid();
        var wantedBookId = Guid.NewGuid();
        var artistId = Guid.NewGuid();
        var albumId = Guid.NewGuid();
        var wantedAlbumId = Guid.NewGuid();
        var trackOneId = Guid.NewGuid();
        var trackTwoId = Guid.NewGuid();
        var wantedTrackId = Guid.NewGuid();
        var galleryId = Guid.NewGuid();
        var nestedGalleryId = Guid.NewGuid();
        var imageOneId = Guid.NewGuid();
        var imageTwoId = Guid.NewGuid();
        var nsfwImageId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();

        db.Entities.AddRange(
            Row(authorId, EntityKind.BookAuthor.ToCode(), "Author", now),
            Row(bookId, EntityKind.Book.ToCode(), "Published Book", now, authorId),
            Row(wantedBookId, EntityKind.Book.ToCode(), "Wanted Book", now, authorId, isWanted: true),
            Row(artistId, EntityKind.MusicArtist.ToCode(), "Artist", now),
            Row(albumId, EntityKind.AudioLibrary.ToCode(), "Album", now, artistId),
            Row(wantedAlbumId, EntityKind.AudioLibrary.ToCode(), "Wanted Album", now, artistId, isWanted: true),
            Row(trackOneId, EntityKind.AudioTrack.ToCode(), "Track 1", now, albumId),
            Row(trackTwoId, EntityKind.AudioTrack.ToCode(), "Track 2", now, albumId),
            Row(wantedTrackId, EntityKind.AudioTrack.ToCode(), "Wanted Track", now, albumId, isWanted: true),
            Row(galleryId, EntityKind.Gallery.ToCode(), "Gallery", now),
            Row(nestedGalleryId, EntityKind.Gallery.ToCode(), "Nested Gallery", now, galleryId),
            Row(imageOneId, EntityKind.Image.ToCode(), "Image 1", now, galleryId),
            Row(imageTwoId, EntityKind.Image.ToCode(), "Image 2", now, nestedGalleryId),
            Row(nsfwImageId, EntityKind.Image.ToCode(), "Hidden Image", now, galleryId, isNsfw: true),
            Row(collectionId, EntityKind.Collection.ToCode(), "Dynamic Collection", now));
        db.CollectionDetails.Add(new CollectionDetailRow {
            EntityId = collectionId,
            OwnerUserId = TestUserContext.UserId,
            Mode = CollectionMode.Dynamic
        });
        db.CollectionItemDetails.AddRange(
            Item(collectionId, bookId, CollectionItemSource.Dynamic, now),
            Item(collectionId, trackOneId, CollectionItemSource.Dynamic, now),
            Item(collectionId, nsfwImageId, CollectionItemSource.Dynamic, now),
            Item(collectionId, wantedTrackId, CollectionItemSource.Dynamic, now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [authorId, artistId, albumId, galleryId, collectionId, imageOneId],
            hideNsfw: true,
            CancellationToken.None);

        Assert.Equal(
            [new EntityThumbnailMeta(EntityThumbnailMetaIcons.Book, "1")],
            response.Items.Single(item => item.Id == authorId).Meta);
        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Album, "1"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Track, "2")
            ],
            response.Items.Single(item => item.Id == artistId).Meta);
        Assert.Equal(
            [new EntityThumbnailMeta(EntityThumbnailMetaIcons.Track, "2")],
            response.Items.Single(item => item.Id == albumId).Meta);
        Assert.Equal(
            [new EntityThumbnailMeta(EntityThumbnailMetaIcons.Image, "1")],
            response.Items.Single(item => item.Id == galleryId).Meta);
        Assert.Equal(
            [new EntityThumbnailMeta(EntityThumbnailMetaIcons.Collection, "2")],
            response.Items.Single(item => item.Id == collectionId).Meta);
        Assert.Empty(response.Items.Single(item => item.Id == imageOneId).Meta);

        static EntityRow Row(
            Guid id,
            string kind,
            string title,
            DateTimeOffset at,
            Guid? parentId = null,
            bool isNsfw = false,
            bool isWanted = false) =>
            new() {
                Id = id,
                KindCode = kind,
                Title = title,
                ParentEntityId = parentId,
                IsNsfw = isNsfw,
                IsWanted = isWanted,
                CreatedAt = at,
                UpdatedAt = at
            };

        static CollectionItemDetailRow Item(
            Guid collectionId,
            Guid itemId,
            CollectionItemSource source,
            DateTimeOffset at) =>
            new() {
                Id = Guid.NewGuid(),
                CollectionEntityId = collectionId,
                ItemEntityId = itemId,
                Source = source,
                AddedAt = at
            };
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesDirectMovieTechnicalMetadata() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var movieId = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = movieId,
            KindCode = EntityKind.Movie.ToCode(),
            Title = "Movie",
            CreatedAt = now,
            UpdatedAt = now
        });
        db.EntityTechnical.Add(new EntityTechnicalRow {
            EntityId = movieId,
            DurationSeconds = 596,
            Width = 3840,
            Height = 1920,
            Codec = "h264",
            Container = "matroska",
            UpdatedAt = now
        });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [movieId],
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(
            [
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Duration, "09:56"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Video, "4K"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Video, "H264"),
                new EntityThumbnailMeta(EntityThumbnailMetaIcons.Video, "MATROSKA")
            ],
            Assert.Single(response.Items).Meta);
    }

    [Fact]
    public async Task GetThumbnailsAsyncSurfacesReferenceCountsAndChipsForTaxonomy() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var tagId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
        var videoA = Guid.Parse("cccccccc-0000-0000-0000-000000000002");
        var videoB = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
        var galleryC = Guid.Parse("cccccccc-0000-0000-0000-000000000004");
        var hiddenVideo = Guid.Parse("cccccccc-0000-0000-0000-000000000005");
        var wantedGallery = Guid.Parse("cccccccc-0000-0000-0000-000000000006");

        db.Entities.AddRange(
            new EntityRow { Id = tagId, KindCode = EntityKind.Tag.ToCode(), Title = "Noir", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = videoA, KindCode = EntityKind.Video.ToCode(), Title = "A", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = videoB, KindCode = EntityKind.Video.ToCode(), Title = "B", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = galleryC, KindCode = EntityKind.Gallery.ToCode(), Title = "C", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = hiddenVideo, KindCode = EntityKind.Video.ToCode(), Title = "Hidden", IsNsfw = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = wantedGallery, KindCode = EntityKind.Gallery.ToCode(), Title = "Wanted", IsWanted = true, CreatedAt = now, UpdatedAt = now });
        db.EntityRelationshipLinks.AddRange(
            Link(videoA, tagId, "tags", now),
            // Same source under a second relationship code must still count once.
            Link(videoA, tagId, "featured", now),
            Link(videoB, tagId, "tags", now),
            Link(galleryC, tagId, "tags", now),
            Link(hiddenVideo, tagId, "tags", now),
            Link(wantedGallery, tagId, "tags", now));
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var response = await service.GetThumbnailsAsync([tagId, videoA], hideNsfw: true, CancellationToken.None);
        var tag = response.Items.Single(item => item.Id == tagId);
        var video = response.Items.Single(item => item.Id == videoA);

        // Distinct sources per kind, ordered by count descending.
        Assert.NotNull(tag.ReferenceCounts);
        Assert.Equal(
            new[] { (EntityKind.Video, 2), (EntityKind.Gallery, 1) },
            tag.ReferenceCounts!.Select(count => (count.Kind, count.Count)).ToArray());
        // Count chips derive from the same data using kind-mapped icons.
        Assert.Contains(new EntityThumbnailMeta(EntityThumbnailMetaIcons.Video, "2"), tag.Meta);
        Assert.Contains(new EntityThumbnailMeta(EntityThumbnailMetaIcons.Gallery, "1"), tag.Meta);
        // Media kinds carry no inbound-reference concept.
        Assert.Null(video.ReferenceCounts);

        static EntityRelationshipLinkRow Link(Guid source, Guid target, string code, DateTimeOffset at) =>
            new() {
                EntityId = source,
                RelationshipCode = code,
                Label = code,
                TargetEntityId = target,
                TargetKindCode = EntityKind.Tag.ToCode(),
                CreatedAt = at,
            };
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesAlbumCoverForAudioTrackWithoutOwnCover() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var albumId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var trackId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

        db.Entities.AddRange(
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = trackId });
        db.EntityFiles.Add(File(albumId, EntityFileRole.Cover, "/assets/audio-libraries/album/cover.jpg", now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([trackId], hideNsfw: false, CancellationToken.None);

        var track = Assert.Single(response.Items);
        Assert.Equal("/assets/audio-libraries/album/cover.jpg", track.CoverUrl);
    }

    [Fact]
    public async Task GetAsyncUsesAlbumCoverForAudioTrackWithoutOwnCover() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var albumId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");
        var trackId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000032");

        db.Entities.AddRange(
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = trackId });
        db.EntityFiles.Add(File(albumId, EntityFileRole.Cover, "/assets/audio-libraries/album/cover.jpg", now));
        await db.SaveChangesAsync();

        var detail = Assert.IsType<EntityCard>(
            await CreateService(db).GetAsync(trackId, hideNsfw: false, CancellationToken.None));

        var images = Assert.IsType<ImagesCapability>(Assert.Single(detail.Capabilities.OfType<ImagesCapability>()));
        Assert.Equal("/assets/audio-libraries/album/cover.jpg", images.CoverUrl);
        Assert.Equal("/assets/audio-libraries/album/cover.jpg", images.ThumbnailUrl);
        Assert.Empty(images.Items);
    }

    [Fact]
    public async Task GetAsyncUsesDefinitionApprovedParentCoverForVideoEpisode() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seriesId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000041");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000042");

        db.Entities.AddRange(
            new EntityRow {
                Id = seriesId,
                KindCode = EntityKind.VideoSeries.ToCode(),
                Title = "Series",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Episode",
                ParentEntityId = seriesId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = seriesId });
        db.EntityFiles.Add(File(seriesId, EntityFileRole.Cover, "/assets/series/show/cover.jpg", now));
        await db.SaveChangesAsync();

        var detail = Assert.IsType<EntityCard>(
            await CreateService(db).GetAsync(episodeId, hideNsfw: false, CancellationToken.None));

        var images = Assert.IsType<ImagesCapability>(Assert.Single(detail.Capabilities.OfType<ImagesCapability>()));
        Assert.Equal("/assets/series/show/cover.jpg", images.CoverUrl);
        Assert.Equal("/assets/series/show/cover.jpg", images.ThumbnailUrl);
        Assert.Empty(images.Items);
    }

    [Fact]
    public async Task GetThumbnailsAsyncKeepsAudioTrackOwnCoverBeforeAlbumCover() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var albumId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000011");
        var trackId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000012");

        db.Entities.AddRange(
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = trackId });
        db.EntityFiles.AddRange(
            File(albumId, EntityFileRole.Cover, "/assets/audio-libraries/album/cover.jpg", now),
            File(trackId, EntityFileRole.Cover, "/assets/audio-tracks/track/cover.jpg", now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([trackId], hideNsfw: false, CancellationToken.None);

        var track = Assert.Single(response.Items);
        Assert.Equal("/assets/audio-tracks/track/cover.jpg", track.CoverUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncLeavesAudioTrackWithoutAlbumCoverUncovered() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var albumId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000021");
        var trackId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000022");

        db.Entities.AddRange(
            new EntityRow {
                Id = albumId,
                KindCode = EntityKind.AudioLibrary.ToCode(),
                Title = "Album",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = trackId,
                KindCode = EntityKind.AudioTrack.ToCode(),
                Title = "Track",
                ParentEntityId = albumId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = albumId });
        db.AudioTrackDetails.Add(new AudioTrackDetailRow { EntityId = trackId });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([trackId], hideNsfw: false, CancellationToken.None);

        var track = Assert.Single(response.Items);
        Assert.Null(track.CoverUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncUsesSeasonArtworkVariantsForVideoEpisodeWithoutOwnCover() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000031");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000032");
        var seasonCover = "/assets/video-seasons/season/cover.jpg";
        var seasonGrid = "/assets/grid-thumbs/season.jpg";
        var seasonGrid2x = "/assets/grid-thumbs/season@2x.jpg";

        db.Entities.AddRange(
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Season One",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Pilot",
                ParentEntityId = seasonId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityFiles.AddRange(
            File(seasonId, EntityFileRole.Cover, seasonCover, now),
            File(seasonId, EntityFileRole.GridThumbnail, seasonGrid, now.AddSeconds(1)),
            File(seasonId, EntityFileRole.GridThumbnail2x, seasonGrid2x, now.AddSeconds(2)));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([episodeId], hideNsfw: false, CancellationToken.None);

        var episode = Assert.Single(response.Items);
        Assert.Equal("Pilot", episode.Title);
        Assert.Equal("Season One", episode.Subtitle);
        Assert.Equal(EntityKind.VideoSeason, episode.ParentKind);
        Assert.Equal(seasonCover, episode.CoverUrl);
        Assert.Equal(seasonGrid, episode.CoverThumbUrl);
        Assert.Equal(seasonGrid2x, episode.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncKeepsVideoEpisodeArtworkBeforeSeasonArtwork() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000041");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000042");
        var episodeCover = "/assets/video-episodes/pilot/cover.jpg";
        var episodeGrid = "/assets/grid-thumbs/pilot.jpg";
        var episodeGrid2x = "/assets/grid-thumbs/pilot@2x.jpg";

        db.Entities.AddRange(
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Season One",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Pilot",
                ParentEntityId = seasonId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityFiles.AddRange(
            File(seasonId, EntityFileRole.Cover, "/assets/video-seasons/season/cover.jpg", now),
            File(seasonId, EntityFileRole.GridThumbnail, "/assets/grid-thumbs/season.jpg", now.AddSeconds(1)),
            File(seasonId, EntityFileRole.GridThumbnail2x, "/assets/grid-thumbs/season@2x.jpg", now.AddSeconds(2)),
            File(episodeId, EntityFileRole.Cover, episodeCover, now.AddSeconds(3)),
            File(episodeId, EntityFileRole.GridThumbnail, episodeGrid, now.AddSeconds(4)),
            File(episodeId, EntityFileRole.GridThumbnail2x, episodeGrid2x, now.AddSeconds(5)));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([episodeId], hideNsfw: false, CancellationToken.None);

        var episode = Assert.Single(response.Items);
        Assert.Equal("Season One", episode.Subtitle);
        Assert.Equal(episodeCover, episode.CoverUrl);
        Assert.Equal(episodeGrid, episode.CoverThumbUrl);
        Assert.Equal(episodeGrid2x, episode.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncProjectsImmediateParentTitlesForSeriesHierarchy() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seriesId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000051");
        var seasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000052");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000053");

        db.Entities.AddRange(
            new EntityRow {
                Id = seriesId,
                KindCode = EntityKind.VideoSeries.ToCode(),
                Title = "Series Title",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Season One",
                ParentEntityId = seriesId,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Pilot",
                ParentEntityId = seasonId,
                CreatedAt = now,
                UpdatedAt = now
            });
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync(
            [seasonId, episodeId],
            hideNsfw: false,
            CancellationToken.None);

        Assert.Collection(
            response.Items,
            season => {
                Assert.Equal("Season One", season.Title);
                Assert.Equal("Series Title", season.Subtitle);
                Assert.Equal(EntityKind.VideoSeries, season.ParentKind);
            },
            episode => {
                Assert.Equal("Pilot", episode.Title);
                Assert.Equal("Season One", episode.Subtitle);
                Assert.Equal(EntityKind.VideoSeason, episode.ParentKind);
            });
    }

    [Fact]
    public async Task GetThumbnailsAsyncDoesNotExposeHiddenSeasonParentTitleOrArtwork() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var seasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000061");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000062");

        db.Entities.AddRange(
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Hidden Season",
                IsNsfw = true,
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Safe Episode",
                ParentEntityId = seasonId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityFiles.Add(File(seasonId, EntityFileRole.Cover, "/assets/video-seasons/hidden/cover.jpg", now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([episodeId], hideNsfw: true, CancellationToken.None);

        var episode = Assert.Single(response.Items);
        Assert.Null(episode.Subtitle);
        Assert.Null(episode.ParentKind);
        Assert.Null(episode.CoverUrl);
        Assert.Null(episode.CoverThumbUrl);
        Assert.Null(episode.CoverThumb2xUrl);
    }

    [Fact]
    public async Task GetThumbnailsAsyncDoesNotExposeSeasonArtworkForEpisodeInDisabledLibrary() {
        await using var db = CreateContext();
        var now = DateTimeOffset.UtcNow;
        var rootId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000071");
        var seasonId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000072");
        var episodeId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000073");

        db.LibraryRoots.Add(Root(rootId, enabled: false, now));
        db.Entities.AddRange(
            new EntityRow {
                Id = seasonId,
                KindCode = EntityKind.VideoSeason.ToCode(),
                Title = "Disabled Library Season",
                CreatedAt = now,
                UpdatedAt = now
            },
            new EntityRow {
                Id = episodeId,
                KindCode = EntityKind.VideoEpisode.ToCode(),
                Title = "Hidden Episode",
                ParentEntityId = seasonId,
                CreatedAt = now,
                UpdatedAt = now
            });
        db.EntityLibraryRoots.Add(new EntityLibraryRootRow { EntityId = episodeId, LibraryRootId = rootId  });
        db.EntityFiles.Add(File(seasonId, EntityFileRole.Cover, "/assets/video-seasons/disabled/cover.jpg", now));
        await db.SaveChangesAsync();

        var response = await CreateService(db).GetThumbnailsAsync([episodeId], hideNsfw: false, CancellationToken.None);

        Assert.Empty(response.Items);
    }

    private static string CreateCacheRoot() {
        var path = Path.Combine(Path.GetTempPath(), $"prismedia-read-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static AssetPathService Assets(string cacheRoot) =>
        new(Path.GetDirectoryName(cacheRoot) ?? cacheRoot, cacheRoot);

    private static void WriteCacheFile(string cacheRoot, string assetPath) {
        const string prefix = "/assets/";
        var relative = assetPath[prefix.Length..].Replace('/', Path.DirectorySeparatorChar);
        var path = Path.Combine(cacheRoot, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, [0xff, 0xd8, 0xff, 0xd9]);
    }

    private static void DeleteDirectory(string path) {
        if (Directory.Exists(path)) {
            Directory.Delete(path, recursive: true);
        }
    }

    private static EntityFileRow File(Guid entityId, EntityFileRole role, string path, DateTimeOffset at) =>
        new() {
            Id = Guid.NewGuid(),
            EntityId = entityId,
            Role = role,
            Path = path,
            CreatedAt = at,
            UpdatedAt = at
        };

    private static LibraryRootRow Root(Guid id, bool enabled, DateTimeOffset at) =>
        new() {
            Id = id,
            Path = $"/media/{id}",
            Label = id.ToString(),
            Enabled = enabled,
            CreatedAt = at,
            UpdatedAt = at
        };

    private static EfEntityReadService CreateService(PrismediaDbContext db) {
        var repository = new EfEntityRepository(db, TestUserContext.Admin(), EntityMappers.Kinds(db), EntityMappers.Capabilities(db, TestUserContext.Admin()));
        return new EfEntityReadService(db, TestUserContext.Admin(), repository, ThumbnailContributors.For(db), new EfEntityProgressTopologyResolver(db));
    }

    private static async Task SweepAssetRowsAsync(PrismediaDbContext db, string cacheRoot) =>
        await new EfEntityAssetRowSweeper(
                db,
                Assets(cacheRoot),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<EfEntityAssetRowSweeper>.Instance)
            .SweepAsync(CancellationToken.None);

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
