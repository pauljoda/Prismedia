using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Integrations;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;
using Prismedia.Infrastructure.Requests;

namespace Prismedia.Infrastructure.Tests.Requests;

/// <summary>
/// Covers the wanted-entity lifecycle behind request commits: skeleton creation (Wanted flag, provider
/// external id, rootless book detail), external-id-first and author-title dedupe, and the cancel-path
/// delete (including pruning an author placeholder that lost its last wanted book).
/// </summary>
public sealed class WantedEntityWriterTests {
    [Fact]
    public async Task ManagedComicIssueWriterKeepsExactLabelAndReusesTheWantedWork() {
        await using var db = CreateContext();
        var writer = new EfManagedComicIssueWriter(Writer(db), db);
        var series = new ExternalIdentity(ExternalIdProviders.ComicVine, "4050-1");
        var issue = new ExternalIdentity(ExternalIdProviders.ComicVine, "4000-2");

        var first = await writer.EnsureAsync(series, "Run", issue, "Half issue", "½", default);
        var replay = await writer.EnsureAsync(series, "Run", issue, "Half issue", "½", default);

        Assert.Equal(first, replay);
        Assert.False(first.HasFile);
        Assert.Equal(first.SeriesEntityId,
            (await db.Entities.AsNoTracking().SingleAsync(row => row.Id == first.IssueEntityId)).ParentEntityId);
        Assert.Equal("½", Assert.Single(await db.EntityPositions.AsNoTracking().ToArrayAsync()).Label);
        Assert.Equal(ComicInstallmentKind.Issue,
            (await db.ComicInstallmentDetails.AsNoTracking().SingleAsync(row => row.EntityId == first.IssueEntityId)).InstallmentKind);
        await Assert.ThrowsAsync<ArgumentException>(() => writer.EnsureAsync(
            series, "Run", issue, "Half issue", "0.5", default));
    }

    [Fact]
    public async Task ManagedComicIssueWriterCompletesAnExistingFilelessShell() {
        await using var db = CreateContext();
        var seriesId = AddEntity(db, EntityKind.ComicSeries.ToCode(), "Run", isWanted: true);
        var issueId = AddEntity(db, EntityKind.ComicInstallment.ToCode(), "Issue 13", isWanted: true,
            parentEntityId: seriesId);
        AddExternalId(db, seriesId, ExternalIdProviders.ComicVine, "4050-1");
        AddExternalId(db, issueId, ExternalIdProviders.ComicVine, "4000-13");
        await db.SaveChangesAsync();

        var result = await new EfManagedComicIssueWriter(Writer(db), db).EnsureAsync(
            new(ExternalIdProviders.ComicVine, "4050-1"), "Run",
            new(ExternalIdProviders.ComicVine, "4000-13"), "Issue 13", "13", default);

        Assert.Equal((seriesId, issueId, false), result);
        Assert.Equal(ComicInstallmentKind.Issue,
            (await db.ComicInstallmentDetails.AsNoTracking().SingleAsync(row => row.EntityId == issueId)).InstallmentKind);
    }

    [Fact]
    public async Task EnsureCreatesAWantedBookSkeletonWithProviderIdAndRootlessDetail() {
        await using var db = CreateContext();
        var writer = Writer(db);

        var result = await writer.EnsureAsync(EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, matchTitleKindWide: false, CancellationToken.None);

        Assert.True(result.Created);
        Assert.False(result.HasFile);
        var entity = await db.Entities.AsNoTracking().FirstAsync(row => row.Id == result.EntityId);
        Assert.True(entity.IsWanted);
        Assert.Equal(EntityKind.Book.ToCode(), entity.KindCode);
        var externalId = Assert.Single(await db.EntityExternalIds.AsNoTracking().Where(row => row.EntityId == result.EntityId).ToArrayAsync());
        Assert.Equal(("openlibrary", "W1"), (externalId.Provider, externalId.Value));
        // No library root: root-scoped stale cleanup must never remove a wanted placeholder.
        Assert.Null(await db.EntityLibraryRoots.AsNoTracking()
            .Where(row => row.EntityId == result.EntityId)
            .Select(row => row.LibraryRootId)
            .FirstOrDefaultAsync());
    }

    [Fact]
    public async Task EnsureReusesAnEntityMatchedByExternalIdAndReportsItsFile() {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.Book.ToCode(), "Elantris", isWanted: false);
        AddExternalId(db, entityId, "openlibrary", "W1");
        AddSourceFile(db, entityId, "/media/books/Elantris.epub");
        await db.SaveChangesAsync();
        var writer = Writer(db);

        var result = await writer.EnsureAsync(EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, matchTitleKindWide: false, CancellationToken.None);

        Assert.False(result.Created);
        Assert.True(result.HasFile);
        Assert.Equal(entityId, result.EntityId);
        Assert.Equal(1, await db.Entities.AsNoTracking().CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnsurePromotesAFilelessProviderEntityToWantedWhenItIsRequested(bool archived) {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.Book.ToCode(), "Elantris", isWanted: false);
        (await db.Entities.FindAsync(entityId))!.IsLibraryArchived = archived;
        AddExternalId(db, entityId, "openlibrary", "W1");
        await db.SaveChangesAsync();

        var result = await Writer(db).EnsureAsync(
            EntityKind.Book,
            new ExternalIdentity("openlibrary", "W1"),
            "Elantris",
            null,
            matchTitleKindWide: false,
            CancellationToken.None);

        Assert.False(result.Created);
        Assert.False(result.HasRequestedRendition);
        Assert.False((await db.Entities.AsNoTracking().SingleAsync(row => row.Id == entityId)).IsLibraryArchived);
        Assert.True(await db.Entities.AsNoTracking()
            .Where(row => row.Id == entityId)
            .Select(row => row.IsWanted)
            .SingleAsync());
    }

    [Fact]
    public async Task EnsureTreatsBookTextAndAudioAsIndependentOwnedRenditions() {
        await using var db = CreateContext();
        var bookId = AddEntity(db, EntityKind.Book.ToCode(), "Elantris", isWanted: false);
        var trackId = AddEntity(db, EntityKind.AudioTrack.ToCode(), "Chapter 1", isWanted: false, parentEntityId: bookId);
        AddExternalId(db, bookId, "openlibrary", "W1");
        AddSourceFile(db, bookId, "/media/books/Elantris.epub");
        AddSourceFile(db, trackId, "/media/books/Elantris/01.m4b");
        await db.SaveChangesAsync();

        var ebook = await Writer(db).EnsureAsync(
            EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, false,
            CancellationToken.None, BookRendition.Ebook);
        var audiobook = await Writer(db).EnsureAsync(
            EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, false,
            CancellationToken.None, BookRendition.Audiobook);

        Assert.True(ebook.HasRequestedRendition);
        Assert.True(audiobook.HasRequestedRendition);
        Assert.True(ebook.HasFile);
        Assert.True(audiobook.HasFile);
    }

    [Fact]
    public async Task AudioOnlyBookDoesNotSatisfyAnEbookRequest() {
        await using var db = CreateContext();
        var bookId = AddEntity(db, EntityKind.Book.ToCode(), "Elantris", isWanted: false);
        var trackId = AddEntity(db, EntityKind.AudioTrack.ToCode(), "Chapter 1", isWanted: false, parentEntityId: bookId);
        AddExternalId(db, bookId, "openlibrary", "W1");
        db.BookDetails.Add(new BookDetailRow {
            EntityId = bookId,
            BookType = BookType.Novel,
            Format = BookFormat.Audio
        });
        AddSourceFile(db, bookId, "/media/books/Elantris");
        AddSourceFile(db, trackId, "/media/books/Elantris/01.m4b");
        await db.SaveChangesAsync();

        var ebook = await Writer(db).EnsureAsync(
            EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, false,
            CancellationToken.None, BookRendition.Ebook);
        var audiobook = await Writer(db).EnsureAsync(
            EntityKind.Book, new ExternalIdentity("openlibrary", "W1"), "Elantris", null, false,
            CancellationToken.None, BookRendition.Audiobook);

        Assert.False(ebook.HasRequestedRendition);
        Assert.True(audiobook.HasRequestedRendition);
        Assert.True(ebook.HasFile);
    }

    [Fact]
    public async Task DirectMovieReportsOnDiskWhenItOwnsItsSourceFile() {
        await using var db = CreateContext();
        var movieId = AddEntity(db, EntityKind.Movie.ToCode(), "Dune", isWanted: false);
        AddExternalId(db, movieId, "tmdb", "M1");
        AddSourceFile(db, movieId, "/media/movies/Dune/Dune.mkv");
        await db.SaveChangesAsync();
        var writer = Writer(db);

        var result = await writer.EnsureAsync(
            EntityKind.Movie,
            new ExternalIdentity("tmdb", "M1"),
            "Dune",
            parentEntityId: null,
            matchTitleKindWide: false,
            CancellationToken.None);
        var monitorable = await writer.GetEntityAsync(movieId, CancellationToken.None);

        Assert.False(result.Created);
        Assert.Equal(movieId, result.EntityId);
        Assert.True(result.HasFile);
        Assert.True(monitorable?.HasSourceFile);
        Assert.Equal(1, await db.Entities.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task EnsureNormalizesTheExternalIdentityBeforeResolvingAndStamping() {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.Book.ToCode(), "Stored title", isWanted: false);
        AddExternalId(db, entityId, "openlibrary", "W1");
        await db.SaveChangesAsync();

        var result = await Writer(db).EnsureAsync(
            EntityKind.Book,
            new ExternalIdentity(" OpenLibrary ", " W1 "),
            "Different title",
            parentEntityId: null,
            matchTitleKindWide: false,
            CancellationToken.None);

        Assert.False(result.Created);
        Assert.Equal(entityId, result.EntityId);
        var identity = Assert.Single(await db.EntityExternalIds.AsNoTracking().ToArrayAsync());
        Assert.Equal(("openlibrary", "W1"), (identity.Provider, identity.Value));
    }

    [Fact]
    public async Task EnsureScopesAnExternalIdentityMatchToTheRequestedParent() {
        await using var db = CreateContext();
        var firstAuthorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "First author", isWanted: false);
        var secondAuthorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Second author", isWanted: false);
        var firstBookId = AddEntity(db, EntityKind.Book.ToCode(), "Same work", isWanted: false, parentEntityId: firstAuthorId);
        var secondBookId = AddEntity(db, EntityKind.Book.ToCode(), "Same work", isWanted: false, parentEntityId: secondAuthorId);
        AddExternalId(db, firstBookId, "openlibrary", "W1");
        AddExternalId(db, secondBookId, "openlibrary", "W1");
        await db.SaveChangesAsync();

        var result = await Writer(db).EnsureAsync(
            EntityKind.Book,
            new ExternalIdentity("openlibrary", "W1"),
            "Same work",
            secondAuthorId,
            matchTitleKindWide: false,
            CancellationToken.None);

        Assert.False(result.Created);
        Assert.Equal(secondBookId, result.EntityId);
    }

    [Fact]
    public async Task EnsureReportsAmbiguousIdentityWithoutFallingBackToTitleOrCreating() {
        await using var db = CreateContext();
        var firstId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Matching title", isWanted: false);
        var secondId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Other title", isWanted: false);
        AddExternalId(db, firstId, "openlibraryauthor", "A1");
        AddExternalId(db, secondId, "openlibraryauthor", "A1");
        await db.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<ExternalIdentityAmbiguityException>(() => Writer(db).EnsureAsync(
            EntityKind.BookAuthor,
            new ExternalIdentity("openlibraryauthor", "A1"),
            "Matching title",
            parentEntityId: null,
            matchTitleKindWide: true,
            CancellationToken.None));

        Assert.Equal(EntityKind.BookAuthor, exception.Kind);
        Assert.Equal(new HashSet<Guid> { firstId, secondId }, exception.Matches.Select(match => match.EntityId).ToHashSet());
        Assert.Equal(2, await db.Entities.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task EnsureBindsAnAuthorByTitleAndStampsTheProviderId() {
        // A scanned author folder has no provider ids yet; requesting that author must reuse the
        // existing entity (title match, authors only) and stamp the id for future id-first lookups.
        await using var db = CreateContext();
        var authorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Brandon Sanderson", isWanted: false);
        await db.SaveChangesAsync();
        var writer = Writer(db);

        var result = await writer.EnsureAsync(EntityKind.BookAuthor, new ExternalIdentity(" OpenLibrary ", " A1 "), "brandon sanderson", null, matchTitleKindWide: true, CancellationToken.None);

        Assert.False(result.Created);
        Assert.Equal(authorId, result.EntityId);
        var externalId = Assert.Single(await db.EntityExternalIds.AsNoTracking().Where(row => row.EntityId == authorId).ToArrayAsync());
        Assert.Equal(("openlibrary", "A1"), (externalId.Provider, externalId.Value));
    }

    [Fact]
    public async Task EnsureNeverClaimsABookByBareTitleAcrossTheLibrary() {
        await using var db = CreateContext();
        AddEntity(db, EntityKind.Book.ToCode(), "Common Title", isWanted: false);
        await db.SaveChangesAsync();
        var writer = Writer(db);

        var result = await writer.EnsureAsync(EntityKind.Book, new ExternalIdentity("openlibrary", "W9"), "Common Title", null, matchTitleKindWide: false, CancellationToken.None);

        Assert.True(result.Created);
        Assert.Equal(2, await db.Entities.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task EnsureCreatesWantedMusicSkeletonsWithTheirRootlessDetailRows() {
        await using var db = CreateContext();
        var writer = Writer(db);

        var artist = await writer.EnsureAsync(EntityKind.MusicArtist, new ExternalIdentity("musicbrainz", "MB1"), "Daft Punk", null, matchTitleKindWide: true, CancellationToken.None);
        var album = await writer.EnsureAsync(EntityKind.AudioLibrary, new ExternalIdentity("musicbrainz", "R1"), "Discovery", artist.EntityId, matchTitleKindWide: false, CancellationToken.None);

        Assert.False(await db.EntityLibraryRoots.AsNoTracking().AnyAsync(row => row.EntityId == artist.EntityId));
        Assert.False(await db.EntityLibraryRoots.AsNoTracking().AnyAsync(row => row.EntityId == album.EntityId));
        Assert.Equal(artist.EntityId, (await db.Entities.AsNoTracking().FirstAsync(row => row.Id == album.EntityId)).ParentEntityId);
    }

    [Fact]
    public async Task EnsureChildrenMaterializesReviewedAlbumsAsOneOrderedBatch() {
        await using var db = CreateContext();
        var artistId = AddEntity(db, EntityKind.MusicArtist.ToCode(), "Divide Music", isWanted: true);
        await db.SaveChangesAsync();
        var writer = Writer(db);
        var requests = new[] {
            new WantedEntityEnsureRequest(
                EntityKind.AudioLibrary,
                new ExternalIdentity("musicbrainzreleasegroup", "RG1"),
                "Same Title"),
            new WantedEntityEnsureRequest(
                EntityKind.AudioLibrary,
                new ExternalIdentity("musicbrainzreleasegroup", "RG2"),
                "Same Title"),
            new WantedEntityEnsureRequest(
                EntityKind.AudioLibrary,
                new ExternalIdentity("musicbrainzreleasegroup", "RG3"),
                "Third Album")
        };

        var created = await writer.EnsureChildrenAsync(artistId, requests, CancellationToken.None);
        var trackId = AddEntity(
            db,
            EntityKind.AudioTrack.ToCode(),
            "Track 1",
            isWanted: false,
            parentEntityId: created[0].EntityId);
        AddSourceFile(db, trackId, "/media/audio/Divide Music/Same Title/01.flac");
        await db.SaveChangesAsync();
        var reused = await writer.EnsureChildrenAsync(artistId, requests, CancellationToken.None);

        Assert.Equal(3, created.Count);
        Assert.All(created, result => Assert.True(result.Created));
        Assert.Equal(created.Select(result => result.EntityId), reused.Select(result => result.EntityId));
        Assert.All(reused, result => Assert.False(result.Created));
        Assert.True(reused[0].HasFile);
        Assert.False(reused[1].HasFile);
        Assert.False(reused[2].HasFile);
        Assert.Equal(3, created.Select(result => result.EntityId).Distinct().Count());
        Assert.Equal(0, await db.EntityLibraryRoots.AsNoTracking().CountAsync());
        var albums = await db.Entities.AsNoTracking()
            .Where(row => row.ParentEntityId == artistId)
            .ToArrayAsync();
        Assert.Equal(3, albums.Length);
        var createdIds = created.Select(result => result.EntityId).ToArray();
        var identities = await db.EntityExternalIds.AsNoTracking()
            .Where(row => createdIds.Contains(row.EntityId))
            .OrderBy(row => row.Value)
            .Select(row => row.Value)
            .ToArrayAsync();
        Assert.Equal(["RG1", "RG2", "RG3"], identities);
    }

    [Fact]
    public async Task EnsureChildrenReusesTheProviderMatchedLocalSeasonWhenItsFolderTitleIsNonCanonical() {
        await using var db = CreateContext();
        var seriesId = AddEntity(
            db,
            EntityKind.VideoSeries.ToCode(),
            "Daniel Tiger's Neighborhood",
            isWanted: false);
        var localSeasonId = AddEntity(
            db,
            EntityKind.VideoSeason.ToCode(),
            "Season 06",
            isWanted: false,
            parentEntityId: seriesId);
        AddExternalId(db, localSeasonId, "tmdbseason", "40050:6");
        await db.SaveChangesAsync();
        var writer = Writer(db);

        var result = Assert.Single(await writer.EnsureChildrenAsync(
            seriesId,
            [
                new WantedEntityEnsureRequest(
                    EntityKind.VideoSeason,
                    new ExternalIdentity("tmdb", "40050_s6"),
                    "Season 6",
                    PreferredEntityId: localSeasonId)
            ],
            CancellationToken.None));

        Assert.False(result.Created);
        Assert.Equal(localSeasonId, result.EntityId);
        Assert.Equal(2, await db.EntityExternalIds.AsNoTracking()
            .CountAsync(row => row.EntityId == localSeasonId));
        Assert.Single(await db.Entities.AsNoTracking()
            .Where(row =>
                row.ParentEntityId == seriesId
                && row.KindCode == EntityKind.VideoSeason.ToCode())
            .ToArrayAsync());
    }

    [Fact]
    public async Task EnsureChildrenMatchesZeroPaddedLocalSeasonTitleWithoutProviderBinding() {
        await using var db = CreateContext();
        var seriesId = AddEntity(
            db,
            EntityKind.VideoSeries.ToCode(),
            "Daniel Tiger's Neighborhood",
            isWanted: false);
        var localSeasonId = AddEntity(
            db,
            EntityKind.VideoSeason.ToCode(),
            "Season 06",
            isWanted: false,
            parentEntityId: seriesId);
        await db.SaveChangesAsync();

        var result = Assert.Single(await Writer(db).EnsureChildrenAsync(
            seriesId,
            [
                new WantedEntityEnsureRequest(
                    EntityKind.VideoSeason,
                    new ExternalIdentity("tmdb", "40050_s6"),
                    "Season 6")
            ],
            CancellationToken.None));

        Assert.False(result.Created);
        Assert.Equal(localSeasonId, result.EntityId);
        Assert.Single(await db.Entities.AsNoTracking()
            .Where(row =>
                row.ParentEntityId == seriesId
                && row.KindCode == EntityKind.VideoSeason.ToCode())
            .ToArrayAsync());
        Assert.Contains(await db.EntityExternalIds.AsNoTracking()
            .Where(row => row.EntityId == localSeasonId)
            .ToArrayAsync(), row => row.Provider == "tmdb" && row.Value == "40050_s6");
    }

    [Fact]
    public async Task EnsureChildrenReusesAnOwnedSeasonByNumberWhenItsNameAndIdentityDiffer() {
        await using var db = CreateContext();
        var seriesId = AddEntity(db, EntityKind.VideoSeries.ToCode(), "Harbor Tales", isWanted: false);
        var seasonId = AddEntity(
            db, EntityKind.VideoSeason.ToCode(), "Season 2", isWanted: false, parentEntityId: seriesId);
        AddPosition(db, seasonId, EntityPositionCodes.Season, 2);
        AddExternalId(db, seasonId, "tmdb", "900_s2");
        await db.SaveChangesAsync();

        var results = await Writer(db).EnsureChildrenAsync(
            seriesId,
            [
                SeasonRequest("900:1", "The Old Lighthouse", 1),
                SeasonRequest("900:2", "Storms over the Bay", 2)
            ],
            CancellationToken.None);

        Assert.True(results[0].Created);
        Assert.False(results[1].Created);
        Assert.Equal(seasonId, results[1].EntityId);
        Assert.Contains(await db.EntityExternalIds.AsNoTracking()
            .Where(row => row.EntityId == seasonId)
            .ToArrayAsync(), row => row.Provider == "tmdbseason" && row.Value == "900:2");
    }

    [Fact]
    public async Task EnsureChildrenReusesAnOwnedEpisodeByNumberAfterEveryTitleIsMatched() {
        await using var db = CreateContext();
        var (_, seasonId) = AddSeason(db);
        var renamedId = AddEpisode(db, seasonId, "The Fox Who Cried", 1);
        var reorderedId = AddEpisode(db, seasonId, "Low Tide", 2);
        await db.SaveChangesAsync();

        // The provider lists "Low Tide" third. Its title claims the local file before the second
        // request may fall back to that file's number.
        var results = await Writer(db).EnsureChildrenAsync(
            seasonId,
            [
                EpisodeRequest("900:1:1", "Who Answers the Fox? (101)", 1),
                EpisodeRequest("900:1:2", "High Tide", 2),
                EpisodeRequest("900:1:3", "Low Tide", 3)
            ],
            CancellationToken.None);

        Assert.Equal(renamedId, results[0].EntityId);
        Assert.True(results[0].HasFile);
        Assert.True(results[1].Created);
        Assert.Equal(reorderedId, results[2].EntityId);
    }

    [Fact]
    public async Task EnsureChildrenDoesNotReuseANumberThatIsIdentifiedAsAnotherEpisode() {
        await using var db = CreateContext();
        var (_, seasonId) = AddSeason(db);
        var otherId = AddEpisode(db, seasonId, "Low Tide", 2);
        AddExternalId(db, otherId, "tmdbepisode", "900:1:7");
        await db.SaveChangesAsync();

        var result = Assert.Single(await Writer(db).EnsureChildrenAsync(
            seasonId,
            [EpisodeRequest("900:1:2", "High Tide", 2)],
            CancellationToken.None));

        Assert.True(result.Created);
    }

    [Fact]
    public async Task EnsureChildrenPrefersTheOwnedSiblingWhenAnIdentityIsDuplicated() {
        await using var db = CreateContext();
        var (_, seasonId) = AddSeason(db);
        var wantedTwinId = AddEntity(
            db, EntityKind.VideoEpisode.ToCode(), "Low Tide", isWanted: true, parentEntityId: seasonId);
        var ownedId = AddEpisode(db, seasonId, "Low Water", 2);
        AddExternalId(db, wantedTwinId, "tmdbepisode", "900:1:2");
        AddExternalId(db, ownedId, "tmdbepisode", "900:1:2");
        await db.SaveChangesAsync();

        var results = await Writer(db).EnsureChildrenAsync(
            seasonId,
            [
                EpisodeRequest("900:1:2", "Low Tide", 2),
                EpisodeRequest("900:1:3", "High Tide", 3)
            ],
            CancellationToken.None);

        Assert.Equal(ownedId, results[0].EntityId);
        Assert.True(results[0].HasFile);
        Assert.True(results[1].Created);
    }

    [Fact]
    public async Task EnsureChildrenRecognizesOwnedEpisodesOnPostgres() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var (seriesId, seasonId) = AddSeason(db);
        var wantedTwinId = AddEntity(
            db, EntityKind.VideoEpisode.ToCode(), "Low Tide", isWanted: true, parentEntityId: seasonId);
        var duplicatedId = AddEpisode(db, seasonId, "Low Water", 1);
        var renamedId = AddEpisode(db, seasonId, "The Fox Who Cried", 2);
        AddExternalId(db, wantedTwinId, "tmdbepisode", "900:1:1");
        AddExternalId(db, duplicatedId, "tmdbepisode", "900:1:1");
        await db.SaveChangesAsync();

        var season = Assert.Single(await Writer(db).EnsureChildrenAsync(
            seriesId, [SeasonRequest("900:1", "The Old Lighthouse", 1)], CancellationToken.None));
        var episodes = await Writer(db).EnsureChildrenAsync(
            seasonId,
            [
                EpisodeRequest("900:1:1", "Low Tide", 1),
                EpisodeRequest("900:1:2", "Who Answers the Fox? (102)", 2)
            ],
            CancellationToken.None);

        Assert.Equal((seasonId, true), (season.EntityId, season.HasFile));
        Assert.Equal([duplicatedId, renamedId], episodes.Select(episode => episode.EntityId));
        Assert.All(episodes, episode => Assert.True(episode.HasFile));
    }

    [Fact]
    public async Task EnsureChildrenPromotesAFilelessProviderSeasonToVisibleWantedState() {
        await using var db = CreateContext();
        var seriesId = AddEntity(
            db,
            EntityKind.VideoSeries.ToCode(),
            "Daniel Tiger's Neighborhood",
            isWanted: false);
        var seasonId = AddEntity(
            db,
            EntityKind.VideoSeason.ToCode(),
            "Season 2",
            isWanted: false,
            parentEntityId: seriesId);
        AddExternalId(db, seasonId, "tmdb", "40050_s2");
        await db.SaveChangesAsync();

        var result = Assert.Single(await Writer(db).EnsureChildrenAsync(
            seriesId,
            [
                new WantedEntityEnsureRequest(
                    EntityKind.VideoSeason,
                    new ExternalIdentity("tmdb", "40050_s2"),
                    "Season 2",
                    PreferredEntityId: seasonId)
            ],
            CancellationToken.None));

        Assert.False(result.Created);
        Assert.False(result.HasRequestedRendition);
        Assert.True(await db.Entities.AsNoTracking()
            .Where(row => row.Id == seasonId)
            .Select(row => row.IsWanted)
            .SingleAsync());
    }

    [Fact]
    public async Task DeferredArtworkApplyPersistsReviewedAlbumUrlsWithoutDownloadingThem() {
        await using var db = CreateContext();
        var artistId = AddEntity(db, EntityKind.MusicArtist.ToCode(), "Divide Music", isWanted: true);
        var firstId = AddEntity(
            db,
            EntityKind.AudioLibrary.ToCode(),
            "First Album",
            isWanted: true,
            parentEntityId: artistId);
        var secondId = AddEntity(
            db,
            EntityKind.AudioLibrary.ToCode(),
            "Second Album",
            isWanted: true,
            parentEntityId: artistId);
        await db.SaveChangesAsync();
        var firstUrl = "https://images.test/first.jpg";
        var secondUrl = "https://images.test/second.jpg";
        var proposal = MetadataProposal(
            "artist",
            EntityKind.MusicArtist,
            "Divide Music",
            artistId,
            MetadataProposal(
                "first",
                EntityKind.AudioLibrary,
                "First Album",
                firstId,
                new ImageCandidate(
                    MediaImageKind.Cover.ToCode(), firstUrl, "musicbrainz", 1, null, 500, 500)),
            MetadataProposal(
                "second",
                EntityKind.AudioLibrary,
                "Second Album",
                secondId,
                new ImageCandidate(
                    MediaImageKind.Cover.ToCode(), secondUrl, "musicbrainz", 1, null, 500, 500)));

        await Writer(db).ApplyProposalWithDeferredArtworkAsync(
            artistId,
            proposal,
            CancellationToken.None);

        var artwork = await db.EntityFiles.AsNoTracking()
            .Where(file => file.Role == EntityFileRole.Cover)
            .OrderBy(file => file.Path)
            .ToArrayAsync();
        Assert.Equal(2, artwork.Length);
        Assert.Equal([firstUrl, secondUrl], artwork.Select(file => file.Path).ToArray());
        Assert.All(artwork, file => Assert.Equal(FileSourceKind.Custom.ToCode(), file.Source));
    }

    [Fact]
    public async Task DeferredArtworkApplyPersistsManagerPersonIdentityRoleAndHeadshot() {
        await using var db = CreateContext();
        var movieId = AddEntity(db, EntityKind.Movie.ToCode(), "Reviewed Movie", isWanted: true);
        await db.SaveChangesAsync();
        var headshot = "https://images.test/people/101.jpg";
        var person = new EntityMetadataProposal(
            "manager:person:101",
            "radarr",
            EntityKind.Person,
            null,
            "Connected catalog",
            new EntityMetadataPatch(
                "Lead Actor",
                null,
                new Dictionary<string, string> { [ExternalIdProviders.Tmdb] = "101" },
                ["https://www.themoviedb.org/person/101"],
                [],
                null,
                [],
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, int>(),
                null),
            [new ImageCandidate(MediaImageKind.Profile.ToCode(), headshot, "radarr", null, null, null, null)],
            [],
            []);
        var proposal = new EntityMetadataProposal(
            "manager:movie:19",
            "radarr",
            EntityKind.Movie,
            null,
            "Connected catalog",
            new EntityMetadataPatch(
                "Reviewed Movie",
                null,
                new Dictionary<string, string> { [ExternalIdProviders.Tmdb] = "19" },
                [],
                [],
                null,
                [new CreditPatch("Lead Actor", CreditRole.Actor.ToCode(), "Hero", 0)],
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, int>(),
                null),
            [],
            [],
            [],
            movieId,
            [person]);

        await Writer(db).ApplyProposalWithDeferredArtworkAsync(movieId, proposal, CancellationToken.None);

        var personId = await db.Entities.Where(row => row.KindCode == EntityKind.Person.ToCode()
            && row.Title == "Lead Actor").Select(row => row.Id).SingleAsync();
        var externalId = await db.EntityExternalIds.SingleAsync(row => row.EntityId == personId);
        Assert.Equal((ExternalIdProviders.Tmdb, "101"), (externalId.Provider, externalId.Value));
        var credit = await db.EntityRelationshipLinks.SingleAsync(row => row.EntityId == movieId
            && row.TargetEntityId == personId && row.RelationshipCode == RelationshipKind.Cast.ToCode());
        Assert.Contains($"\"role\":\"{CreditRole.Actor.ToCode()}\"", credit.MetadataJson ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Hero", credit.MetadataJson ?? string.Empty, StringComparison.Ordinal);
        var artwork = await db.EntityFiles.SingleAsync(row => row.EntityId == personId);
        Assert.Equal((EntityFileRole.Thumbnail, headshot, FileSourceKind.Custom.ToCode()),
            (artwork.Role, artwork.Path, artwork.Source));
    }

    [Fact]
    public async Task EnsureCreatesAWantedMovieWithoutADetailRow() {
        await using var db = CreateContext();

        var movie = await Writer(db).EnsureAsync(EntityKind.Movie, new ExternalIdentity("tmdb", "M1"), "Dune", null, matchTitleKindWide: false, CancellationToken.None);

        var entity = await db.Entities.AsNoTracking().FirstAsync(row => row.Id == movie.EntityId);
        Assert.True(entity.IsWanted);
        Assert.Equal(EntityKind.Movie.ToCode(), entity.KindCode);
    }

    [Fact]
    public async Task GetContainerReturnsCanonicalMonitorableIdentities() {
        await using var db = CreateContext();
        var authorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Author", isWanted: false);
        AddExternalId(db, authorId, "OpenLibraryWork", " W1 ");
        await db.SaveChangesAsync();

        var container = await Writer(db).GetEntityAsync(authorId, CancellationToken.None);

        var identity = Assert.Single(container!.ExternalIdentities);
        Assert.Equal(("openlibrarywork", "W1"), (identity.Namespace, identity.Value));
    }

    [Fact]
    public async Task BindProviderIdentitiesValidatesAndPersistsReviewedRoutesAsOneBoundedBatch() {
        await using var db = CreateContext();
        var artistIdentity = new ExternalIdentity("musicbrainzartist", "A1");
        var firstIdentity = new ExternalIdentity("musicbrainzreleasegroup", "RG1");
        var secondIdentity = new ExternalIdentity("musicbrainzreleasegroup", "RG2");
        var artistId = AddEntity(db, EntityKind.MusicArtist.ToCode(), "Artist", isWanted: true);
        var firstId = AddEntity(
            db,
            EntityKind.AudioLibrary.ToCode(),
            "First",
            isWanted: true,
            parentEntityId: artistId);
        var secondId = AddEntity(
            db,
            EntityKind.AudioLibrary.ToCode(),
            "Second",
            isWanted: true,
            parentEntityId: artistId);
        AddExternalId(db, artistId, artistIdentity.Namespace, artistIdentity.Value);
        AddExternalId(db, firstId, firstIdentity.Namespace, firstIdentity.Value);
        AddExternalId(db, secondId, secondIdentity.Namespace, secondIdentity.Value);
        await db.SaveChangesAsync();
        var routes = new Dictionary<Guid, PluginIdentityRoute> {
            [artistId] = new("musicbrainz", artistIdentity),
            [firstId] = new("musicbrainz", firstIdentity),
            [secondId] = new("musicbrainz", secondIdentity)
        };
        var router = new ConfiguredIdentityRouter(routes.Values.ToArray());

        var bound = await Writer(db, router).BindProviderIdentitiesAsync(routes, CancellationToken.None);

        Assert.True(bound.SetEquals(routes.Keys));
        Assert.Equal(2, router.CallCount);
        var persisted = await db.EntityProviderIdentities.AsNoTracking()
            .OrderBy(row => row.IdentityValue)
            .ToArrayAsync();
        Assert.Equal(3, persisted.Length);
        Assert.All(persisted, row => Assert.Equal("musicbrainz", row.PluginId));
        Assert.Equal(["A1", "RG1", "RG2"], persisted.Select(row => row.IdentityValue).ToArray());
    }

    [Fact]
    public async Task DeleteIfWantedPrunesAnOrphanedWantedArtistLikeAnAuthor() {
        await using var db = CreateContext();
        var artistId = AddEntity(db, EntityKind.MusicArtist.ToCode(), "Artist", isWanted: true);
        var albumId = AddEntity(db, EntityKind.AudioLibrary.ToCode(), "Album", isWanted: true, parentEntityId: artistId);
        await db.SaveChangesAsync();

        Assert.True(await Writer(db).DeleteIfWantedAsync(albumId, CancellationToken.None));

        Assert.Empty(await db.Entities.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task DeleteIfWantedRemovesTheWantedBookAndPrunesItsOrphanedWantedAuthor() {
        await using var db = CreateContext();
        var authorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Author", isWanted: true);
        var bookId = AddEntity(db, EntityKind.Book.ToCode(), "Book", isWanted: true, parentEntityId: authorId);
        await db.SaveChangesAsync();

        Assert.True(await Writer(db).DeleteIfWantedAsync(bookId, CancellationToken.None));

        Assert.Empty(await db.Entities.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task DeleteIfWantedKeepsAnAuthorThatStillHasOtherChildren() {
        await using var db = CreateContext();
        var authorId = AddEntity(db, EntityKind.BookAuthor.ToCode(), "Author", isWanted: true);
        var bookId = AddEntity(db, EntityKind.Book.ToCode(), "Book 1", isWanted: true, parentEntityId: authorId);
        AddEntity(db, EntityKind.Book.ToCode(), "Book 2", isWanted: true, parentEntityId: authorId);
        await db.SaveChangesAsync();

        Assert.True(await Writer(db).DeleteIfWantedAsync(bookId, CancellationToken.None));

        Assert.Equal(2, await db.Entities.AsNoTracking().CountAsync()); // author + remaining book
    }

    [Fact]
    public async Task DeleteIfWantedRefusesAnImportedOrNonWantedEntity() {
        await using var db = CreateContext();
        var importedId = AddEntity(db, EntityKind.Book.ToCode(), "Imported", isWanted: true);
        AddSourceFile(db, importedId, "/media/books/Imported.epub"); // the import won the race
        var ordinaryId = AddEntity(db, EntityKind.Book.ToCode(), "Ordinary", isWanted: false);
        await db.SaveChangesAsync();
        var writer = Writer(db);

        Assert.False(await writer.DeleteIfWantedAsync(importedId, CancellationToken.None));
        Assert.False(await writer.DeleteIfWantedAsync(ordinaryId, CancellationToken.None));
        Assert.Equal(2, await db.Entities.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task BindProviderIdentitySelectsTheExactPluginWhenTwoPluginsShareANamespace() {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.Book.ToCode(), "Owned title", isWanted: false);
        var identity = new ExternalIdentity("shared-books", "W1");
        AddExternalId(db, entityId, identity.Namespace, identity.Value);
        await db.SaveChangesAsync();
        var router = new ConfiguredIdentityRouter(
            new PluginIdentityRoute("alpha-books", identity),
            new PluginIdentityRoute("zeta-books", identity));

        var bound = await Writer(db, router).BindProviderIdentityAsync(
            entityId,
            new PluginIdentityRoute("zeta-books", identity),
            CancellationToken.None);

        Assert.True(bound);
        var persisted = Assert.Single(await db.EntityProviderIdentities.AsNoTracking().ToArrayAsync());
        Assert.Equal(("zeta-books", identity.Namespace, identity.Value),
            (persisted.PluginId, persisted.IdentityNamespace, persisted.IdentityValue));
        var entity = await db.Entities.AsNoTracking().SingleAsync(row => row.Id == entityId);
        Assert.Equal("Owned title", entity.Title);
        Assert.False(entity.IsWanted);
    }

    [Fact]
    public async Task BindProviderIdentityRejectsUnroutableOrUnownedIdentityWithoutPersisting() {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.Book.ToCode(), "Owned title", isWanted: false);
        var ownedIdentity = new ExternalIdentity("shared-books", "W1");
        var foreignIdentity = new ExternalIdentity("shared-books", "W2");
        AddExternalId(db, entityId, ownedIdentity.Namespace, ownedIdentity.Value);
        await db.SaveChangesAsync();
        var writer = Writer(
            db,
            new ConfiguredIdentityRouter(new PluginIdentityRoute("alpha-books", ownedIdentity)));

        Assert.False(await writer.BindProviderIdentityAsync(
            entityId,
            new PluginIdentityRoute("untrusted-books", ownedIdentity),
            CancellationToken.None));
        Assert.False(await writer.BindProviderIdentityAsync(
            entityId,
            new PluginIdentityRoute("alpha-books", foreignIdentity),
            CancellationToken.None));
        Assert.Empty(await db.EntityProviderIdentities.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task GetContainerCarriesAStalePersistedProviderBindingWithoutRetargeting() {
        await using var db = CreateContext();
        var entityId = AddEntity(db, EntityKind.VideoSeries.ToCode(), "Series", isWanted: false);
        AddExternalId(db, entityId, "tmdb", "82728");
        await db.SaveChangesAsync();
        var bindings = new EfEntityProviderIdentityStore(db, TimeProvider.System);
        await bindings.SetAsync(
            entityId,
            "tmdb",
            new ExternalIdentity("tmdb", "82728"),
            CancellationToken.None);
        await db.SaveChangesAsync();

        var rawIdentity = await db.EntityExternalIds.SingleAsync(row => row.EntityId == entityId);
        rawIdentity.Value = "99999";
        await db.SaveChangesAsync();
        var router = new ConfiguredIdentityRouter(
            new PluginIdentityRoute("replacement-plugin", new ExternalIdentity("tmdb", "99999")));

        var container = await Writer(db, router).GetEntityAsync(entityId, CancellationToken.None);

        Assert.NotNull(container);
        Assert.Equal(
            new PluginIdentityRoute("tmdb", new ExternalIdentity("tmdb", "82728")),
            container.ProviderIdentity);
        Assert.Equal([new ExternalIdentity("tmdb", "99999")], container.ExternalIdentities);
        Assert.Equal(0, router.CallCount);
    }

    private static WantedEntityWriter Writer(
        PrismediaDbContext db,
        IPluginIdentityRouter? identityRouter = null) =>
        new(
            db,
            new EntityMetadataApplyService(db, new PluginArtworkServiceOptions(Path.GetTempPath())),
            new EfEntityExternalIdentityStore(db, TimeProvider.System),
            new EfEntityProviderIdentityStore(db, TimeProvider.System),
            identityRouter ?? new EmptyIdentityRouter(),
            new EfEntityHierarchyReader(db),
            new EfEntitySourceOwnershipProjection(db));

    private sealed class EmptyIdentityRouter : IPluginIdentityRouter {
        public Task<IReadOnlyList<PluginIdentityRoute>> ResolveAsync(
            string entityKindCode,
            IdentifyAction action,
            IReadOnlyList<ExternalIdentity> identities,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PluginIdentityRoute>>([]);
    }

    private sealed class ConfiguredIdentityRouter(params PluginIdentityRoute[] routes) : IPluginIdentityRouter {
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<PluginIdentityRoute>> ResolveAsync(
            string entityKindCode,
            IdentifyAction action,
            IReadOnlyList<ExternalIdentity> identities,
            CancellationToken cancellationToken) {
            CallCount++;
            var requested = identities.ToHashSet();
            return Task.FromResult<IReadOnlyList<PluginIdentityRoute>>(
                routes.Where(route => requested.Contains(route.Identity)).ToArray());
        }
    }

    private static Guid AddEntity(PrismediaDbContext db, string kindCode, string title, bool isWanted, Guid? parentEntityId = null) {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        db.Entities.Add(new EntityRow {
            Id = id, KindCode = kindCode, Title = title, ParentEntityId = parentEntityId,
            IsWanted = isWanted, CreatedAt = now, UpdatedAt = now
        });
        return id;
    }

    private static void AddExternalId(PrismediaDbContext db, Guid entityId, string provider, string value) =>
        db.EntityExternalIds.Add(new EntityExternalIdRow {
            Id = Guid.NewGuid(), EntityId = entityId, Provider = provider, Value = value, Url = null, CreatedAt = DateTimeOffset.UtcNow
        });

    private static (Guid SeriesId, Guid SeasonId) AddSeason(PrismediaDbContext db) {
        var seriesId = AddEntity(db, EntityKind.VideoSeries.ToCode(), "Harbor Tales", isWanted: false);
        var seasonId = AddEntity(
            db, EntityKind.VideoSeason.ToCode(), "Season 1", isWanted: false, parentEntityId: seriesId);
        AddPosition(db, seasonId, EntityPositionCodes.Season, 1);
        return (seriesId, seasonId);
    }

    private static Guid AddEpisode(PrismediaDbContext db, Guid seasonId, string title, int number) {
        var id = AddEntity(db, EntityKind.VideoEpisode.ToCode(), title, isWanted: false, parentEntityId: seasonId);
        AddPosition(db, id, EntityPositionCodes.Episode, number);
        AddSourceFile(db, id, $"/media/video/Harbor Tales/Season 1/S01E{number:00}.mkv");
        return id;
    }

    private static void AddPosition(PrismediaDbContext db, Guid entityId, string code, int value) =>
        db.EntityPositions.Add(new EntityPositionRow {
            EntityId = entityId, Code = code, Value = value, UpdatedAt = DateTimeOffset.UtcNow
        });

    private static WantedEntityEnsureRequest SeasonRequest(string value, string title, int number) =>
        new(EntityKind.VideoSeason, new ExternalIdentity("tmdbseason", value), title, SiblingNumber: number);

    private static WantedEntityEnsureRequest EpisodeRequest(string value, string title, int number) =>
        new(EntityKind.VideoEpisode, new ExternalIdentity("tmdbepisode", value), title, SiblingNumber: number);

    private static void AddSourceFile(PrismediaDbContext db, Guid entityId, string path) {
        var now = DateTimeOffset.UtcNow;
        db.EntityFiles.Add(new EntityFileRow {
            Id = Guid.NewGuid(), EntityId = entityId, Role = EntityFileRole.Source, Path = path, CreatedAt = now, UpdatedAt = now
        });
    }

    private static EntityMetadataProposal MetadataProposal(
        string proposalId,
        EntityKind kind,
        string title,
        Guid targetEntityId,
        params object[] childrenOrImages) =>
        new(
            proposalId,
            "musicbrainz",
            kind,
            1,
            "external-id",
            new EntityMetadataPatch(
                title,
                null,
                new Dictionary<string, string>(),
                [],
                [],
                null,
                [],
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, int>(),
                null),
            childrenOrImages.OfType<ImageCandidate>().ToArray(),
            childrenOrImages.OfType<EntityMetadataProposal>().ToArray(),
            [],
            targetEntityId,
            []);

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
