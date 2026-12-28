using Prismedia.Application.Acquisition;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Acquisition;
using Prismedia.Contracts.Plugins;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Requests;

/// <summary>
/// Covers the registry-driven request commit — the Identify apply run on entities that don't exist on
/// disk yet, for every requestable kind: containers (author, artist) create the wanted grouping plus
/// picked works with one acquisition each; leaves (book, movie, album) create themselves; owned and
/// in-flight picks are skipped transparently; non-committable kinds (series) are refused.
/// </summary>
public sealed partial class RequestCommitServiceTests {
    private const string Provider = "openlibrary";

    [Fact]
    public async Task AuthorCommitCreatesTheWantedAuthorAndPickedBooksAndAcquiresEach() {
        var proposal = Container(EntityKind.Person, "Brandon Sanderson", "A1",
            Leaf(EntityKind.Book, "Elantris", "W1"), Leaf(EntityKind.Book, "Warbreaker", "W2"), Leaf(EntityKind.Book, "Skipped", "W3"));
        var (service, writer, acquisitions) = Service(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Author, $"{Provider}:A1", [$"{Provider}:W1", $"{Provider}:W2"]),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        Assert.NotNull(response!.ContainerEntityId);

        var author = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.BookAuthor);
        Assert.Equal("Brandon Sanderson", author.Title);
        Assert.True(author.MatchTitleKindWide);
        Assert.Null(author.ParentEntityId);

        var books = writer.Ensured.Where(call => call.Kind == EntityKind.Book).ToArray();
        Assert.Equal(["W1", "W2"], books.Select(call => call.ItemId).ToArray());
        Assert.All(books, call => Assert.Equal(response.ContainerEntityId, call.ParentEntityId));
        Assert.All(books, call => Assert.False(call.MatchTitleKindWide));

        Assert.Equal(2, response.Items.Count);
        Assert.All(response.Items, item => Assert.Equal(RequestCommitOutcome.Requested, item.Outcome));
        Assert.Equal(2, acquisitions.Created.Count);
        Assert.Equal(2, acquisitions.CreatedWithinEntityLifecycle.Count);
        Assert.All(acquisitions.Created, request => Assert.Equal("Brandon Sanderson", request.Author));
        Assert.All(acquisitions.Created, request => Assert.Equal(EntityKind.Book, request.Kind));
        Assert.Equal(
            response.Items.Select(item => item.EntityId).ToArray(),
            acquisitions.Created.Select(request => request.EntityId).ToArray());
    }

    [Fact]
    public async Task ChildSelectionPreservesOpaqueIdentityCaseAndColons() {
        var proposal = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Exact", "Work:AbC"),
            Leaf(EntityKind.Book, "Different case", "Work:aBc"));
        var (service, writer, acquisitions) = Service(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(
                RequestMediaKind.Author,
                $"{Provider}:A1",
                [$"{Provider}:Work:AbC"]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal("Work:AbC", Assert.Single(writer.Ensured, call => call.Kind == EntityKind.Book).ItemId);
        Assert.Equal("Exact", Assert.Single(acquisitions.Created).Title);
        Assert.Equal($"{Provider}:Work:AbC", Assert.Single(response!.Items).ExternalId);
    }

    [Fact]
    public async Task ArtistCommitCreatesTheWantedArtistAndAlbumAcquisitions() {
        var proposal = Container(EntityKind.MusicArtist, "Daft Punk", "MB1",
            Leaf(EntityKind.AudioLibrary, "Discovery", "R1"), Leaf(EntityKind.AudioLibrary, "Homework", "R2"));
        var (service, writer, acquisitions) = Service(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Artist, $"{Provider}:MB1", [$"{Provider}:R1"]),
            hideNsfw: false, CancellationToken.None);

        var artist = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.MusicArtist);
        Assert.True(artist.MatchTitleKindWide);
        var album = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.AudioLibrary);
        Assert.Equal("R1", album.ItemId);
        Assert.Equal(response!.ContainerEntityId, album.ParentEntityId);

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.AudioLibrary, created.Kind);
        Assert.Equal("Daft Punk", created.Author);
        Assert.Equal("Discovery", created.Title);
    }

    [Fact]
    public async Task MovieCommitCreatesAWantedMovieWithItsAcquisitionLinked() {
        var proposal = Leaf(EntityKind.Movie, "Dune: Part Two", "M1") with {
            Patch = Patch("Dune: Part Two", "M1") with { Credits = [new CreditPatch("Denis Villeneuve", "director", null, null)] }
        };
        var (service, writer, acquisitions) = Service(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Movie, $"{Provider}:M1", []),
            hideNsfw: false, CancellationToken.None);

        Assert.Null(response!.ContainerEntityId);
        var item = Assert.Single(response.Items);
        Assert.Equal(RequestCommitOutcome.Requested, item.Outcome);
        Assert.Equal(EntityKind.Movie, Assert.Single(writer.Ensured).Kind);

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.Movie, created.Kind);
        // No author concept for movies — the primary credit strengthens the release query instead.
        Assert.Equal("Denis Villeneuve", created.Author);
        Assert.Equal(item.EntityId, created.EntityId);
    }

    [Fact]
    public async Task SeriesCommitAcquiresSeasonPacksAndMaterializesEpisodePhantoms() {
        // The season node carries its episodes (a season lookup ships them); positions ride the patch.
        var episode1 = Leaf(EntityKind.VideoEpisode, "Pilot", "E1") with {
            Patch = Patch("Pilot", "E1", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 1 }),
        };
        var episode2 = Leaf(EntityKind.VideoEpisode, "Aftermath", "E2") with {
            Patch = Patch("Aftermath", "E2", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 2 }),
        };
        var season = Container(EntityKind.VideoSeason, "Season 1", "S1", episode1, episode2) with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var (service, writer, acquisitions) = Service(Container(EntityKind.VideoSeries, "Andor", "TV1", season));

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Series, $"{Provider}:TV1", [$"{Provider}:S1"]),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        // One acquisition: the season pack, searched with series context and its season number.
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.VideoSeason, created.Kind);
        Assert.Equal("Andor", created.Series);
        Assert.Null(created.Author);
        Assert.Equal(1, created.SeasonNumber);
        Assert.Null(created.EpisodeNumber);

        // The picked season's episodes materialize as wanted phantoms beneath it — never acquisitions.
        var seasonEntityId = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.VideoSeason);
        var episodes = writer.Ensured.Where(call => call.Kind == EntityKind.VideoEpisode).ToArray();
        Assert.Equal(["E1", "E2"], episodes.Select(call => call.ItemId).ToArray());
        Assert.All(episodes, call => Assert.Equal(
            FakeWantedEntityWriter.EntityIdFor("S1"), call.ParentEntityId));
    }

    [Fact]
    public async Task ExistingSeasonPickStillStartsAnAcquisitionAndMaterializesMissingEpisodes() {
        var episode1 = Leaf(EntityKind.VideoEpisode, "Pilot", "E1") with {
            Patch = Patch("Pilot", "E1", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 1 }),
        };
        var episode2 = Leaf(EntityKind.VideoEpisode, "Aftermath", "E2") with {
            Patch = Patch("Aftermath", "E2", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 2 }),
        };
        var season = Container(EntityKind.VideoSeason, "Season 1", "S1", episode1, episode2) with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(
            Container(EntityKind.VideoSeries, "Andor", "TV1", season));
        writer.ExistingWithFile.Add("S1"); // existing series/season folder with missing children
        writer.ExistingWithFile.Add("E1"); // episode already present; E2 is missing

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Series, $"{Provider}:TV1", [$"{Provider}:S1"], Preset: MonitorPreset.All),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.VideoSeason, created.Kind);
        Assert.Equal(FakeWantedEntityWriter.EntityIdFor("S1"), created.EntityId);
        Assert.Equal("Andor", created.Series);
        Assert.Equal(1, created.SeasonNumber);
        Assert.Single(monitors.AcquisitionMonitors);

        Assert.Contains(writer.Ensured, call => call.Kind == EntityKind.VideoEpisode && call.ItemId == "E2");
        Assert.Contains(writer.Applied, call =>
            call.EntityId == FakeWantedEntityWriter.EntityIdFor("S1") &&
            call.Proposal.Children.Any(child => child.Patch?.ExternalIds.GetValueOrDefault(Provider) == "E2") &&
            !call.Proposal.Children.Any(child => child.Patch?.ExternalIds.GetValueOrDefault(Provider) == "E1"));
    }

    [Fact]
    public async Task RequestingExistingOwnedSeasonStartsSeasonMonitorAndMaterializesMissingEpisodes() {
        var episode1 = Leaf(EntityKind.VideoEpisode, "Pilot", "E1") with {
            Patch = Patch("Pilot", "E1", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 1 }),
        };
        var episode2 = Leaf(EntityKind.VideoEpisode, "Aftermath", "E2") with {
            Patch = Patch("Aftermath", "E2", new Dictionary<string, int> { ["seasonNumber"] = 1, ["episodeNumber"] = 2 }),
        };
        var season = Container(EntityKind.VideoSeason, "Season 1", "S1", episode1, episode2) with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(
            Container(EntityKind.VideoSeries, "Andor", "TV1", season));
        var seriesId = FakeWantedEntityWriter.EntityIdFor("TV1");
        var seasonId = FakeWantedEntityWriter.EntityIdFor("S1");
        writer.Containers[seriesId] = new MonitorableEntity(seriesId, EntityKind.VideoSeries, "Andor", [new ExternalIdentity(Provider, "TV1")]);
        writer.Containers[seasonId] = new MonitorableEntity(
            seasonId, EntityKind.VideoSeason, "Season 1", [new ExternalIdentity(Provider, "S1")],
            HasSourceFile: true, ParentEntityId: seriesId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 });
        writer.ExistingWithFile.Add("E1");

        var response = await service.RequestEntityAsync(seasonId, hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(RequestCommitOutcome.Requested, Assert.Single(response!.Items).Outcome);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.VideoSeason, created.Kind);
        Assert.Equal(seasonId, created.EntityId);
        Assert.Equal("Andor", created.Series);
        Assert.Equal(1, created.SeasonNumber);
        Assert.Single(monitors.AcquisitionMonitors);
        Assert.Contains(writer.Ensured, call => call.Kind == EntityKind.VideoEpisode && call.ItemId == "E2" && call.ParentEntityId == seasonId);
    }

    [Fact]
    public async Task RequestMissingChildrenRequestsEachWantedEpisodeIndividually() {
        // A season pack imported with gaps: episodes 2 and 3 remain wanted phantoms under the season.
        // The fallback requests each as its own monitored episode acquisition from the entity graph.
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(Container(EntityKind.VideoSeries, "Andor", "TV1"));
        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var episode2 = Guid.NewGuid();
        var episode3 = Guid.NewGuid();
        writer.Containers[seriesId] = new MonitorableEntity(seriesId, EntityKind.VideoSeries, "Andor", []);
        writer.Containers[seasonId] = new MonitorableEntity(
            seasonId, EntityKind.VideoSeason, "Season 1", [new ExternalIdentity(Provider, "S1")],
            HasSourceFile: true, ParentEntityId: seriesId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 });
        writer.Containers[episode2] = new MonitorableEntity(
            episode2, EntityKind.VideoEpisode, "Aftermath", [], ParentEntityId: seasonId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1, [EntityPositionCodes.Episode] = 2 });
        writer.Containers[episode3] = new MonitorableEntity(
            episode3, EntityKind.VideoEpisode, "Reckoning", [], ParentEntityId: seasonId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1, [EntityPositionCodes.Episode] = 3 });
        writer.WantedChildren[seasonId] = [episode2, episode3];

        var (covered, missing) = await service.RequestMissingChildrenAsync(seasonId, CancellationToken.None);

        Assert.Equal(2, missing);
        Assert.Equal(2, covered);
        Assert.Equal(2, acquisitions.Created.Count);
        Assert.All(acquisitions.Created, request => Assert.Equal(EntityKind.VideoEpisode, request.Kind));
        Assert.All(acquisitions.Created, request => Assert.Equal("Andor", request.Series));
        Assert.All(acquisitions.Created, request => Assert.Equal(1, request.SeasonNumber));
        Assert.Equal([2, 3], acquisitions.Created.Select(request => request.EpisodeNumber).ToArray());
        Assert.Equal(2, monitors.AcquisitionMonitors.Count);
    }

    [Fact]
    public async Task MissingTracksInheritTheArtistOfADirectlyRequestedAlbum() {
        // An album requested on its own has no artist parent until its import creates one.
        var (service, writer, acquisitions, _) = ServiceWithMonitors(Container(EntityKind.VideoSeries, "Andor", "TV1"));
        var albumId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        writer.Containers[albumId] = new MonitorableEntity(albumId, EntityKind.AudioLibrary, "Mario & Chill 2", []);
        writer.Containers[trackId] = new MonitorableEntity(trackId, EntityKind.AudioTrack, "Luma", [], ParentEntityId: albumId);
        writer.WantedChildren[albumId] = [trackId];
        acquisitions.RequestedCreators[albumId] = "Helynt";

        await service.RequestMissingChildrenAsync(albumId, CancellationToken.None);

        var request = Assert.Single(acquisitions.Created);
        Assert.Equal("Helynt", request.Author);
        Assert.Equal("Mario & Chill 2", request.Series);
    }

    [Fact]
    public async Task RequestingAWantedSeriesRequestsItsWantedSeasons() {
        // A container phantom has no acquirable unit of its own: its "Search for release" requests
        // each still-wanted child instead (the series' unrequested seasons as season packs).
        var (service, writer, acquisitions, _) = ServiceWithMonitors(Container(EntityKind.VideoSeries, "Andor", "TV1"));
        var seriesId = Guid.NewGuid();
        var season1 = Guid.NewGuid();
        var season2 = Guid.NewGuid();
        writer.Containers[seriesId] = new MonitorableEntity(seriesId, EntityKind.VideoSeries, "Andor", [new ExternalIdentity(Provider, "TV1")]);
        writer.Containers[season1] = new MonitorableEntity(
            season1, EntityKind.VideoSeason, "Season 1", [], ParentEntityId: seriesId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 });
        writer.Containers[season2] = new MonitorableEntity(
            season2, EntityKind.VideoSeason, "Season 2", [], ParentEntityId: seriesId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 2 });
        writer.WantedChildren[seriesId] = [season1, season2];

        var response = await service.RequestEntityAsync(seriesId, hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(seriesId, response!.ContainerEntityId);
        Assert.Equal(2, response.Items.Count);
        Assert.Equal(2, acquisitions.Created.Count);
        Assert.All(acquisitions.Created, request => Assert.Equal(EntityKind.VideoSeason, request.Kind));
        Assert.All(acquisitions.Created, request => Assert.Equal("Andor", request.Series));
        Assert.Equal([1, 2], acquisitions.Created.Select(request => request.SeasonNumber).ToArray());
    }

    [Fact]
    public async Task RequestMissingChildrenCountsAnInFlightEpisodeAsCoveredWithoutDuplicating() {
        var (service, writer, acquisitions, _) = ServiceWithMonitors(Container(EntityKind.VideoSeries, "Andor", "TV1"));
        var seasonId = Guid.NewGuid();
        var episode2 = Guid.NewGuid();
        var episode3 = Guid.NewGuid();
        writer.Containers[seasonId] = new MonitorableEntity(
            seasonId, EntityKind.VideoSeason, "Season 1", [new ExternalIdentity(Provider, "S1")],
            HasSourceFile: true,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 });
        writer.Containers[episode2] = new MonitorableEntity(
            episode2, EntityKind.VideoEpisode, "Aftermath", [], ParentEntityId: seasonId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1, [EntityPositionCodes.Episode] = 2 });
        writer.Containers[episode3] = new MonitorableEntity(
            episode3, EntityKind.VideoEpisode, "Reckoning", [], ParentEntityId: seasonId,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1, [EntityPositionCodes.Episode] = 3 });
        writer.WantedChildren[seasonId] = [episode2, episode3];
        acquisitions.EntitiesWithAcquisitions.Add(episode2); // already chasing this gap

        var (covered, missing) = await service.RequestMissingChildrenAsync(seasonId, CancellationToken.None);

        Assert.Equal(2, missing);
        Assert.Equal(2, covered); // the in-flight episode counts as covered, not duplicated
        Assert.Equal([episode2], acquisitions.EnsuredOpenEntitySearches);
        Assert.Equal(episode3, Assert.Single(acquisitions.Created).EntityId);
    }

    [Fact]
    public async Task OwnedPickIsReportedAlreadyOwnedAndNeitherAppliedNorAcquired() {
        var proposal = Container(EntityKind.Person, "Author", "A1",
            Leaf(EntityKind.Book, "Owned", "W1"), Leaf(EntityKind.Book, "New", "W2"));
        var (service, writer, acquisitions, monitors, suppressions, _) = ServiceWithSuppressions(proposal);
        writer.ExistingWithFile.Add("W1");
        suppressions.Suppressed.Add($"{Provider}:W1");

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Author, $"{Provider}:A1", [$"{Provider}:W1", $"{Provider}:W2"]),
            hideNsfw: false, CancellationToken.None);

        Assert.Equal(
            [RequestCommitOutcome.AlreadyOwned, RequestCommitOutcome.Requested],
            response!.Items.Select(item => item.Outcome).ToArray());
        Assert.Equal("New", Assert.Single(acquisitions.Created).Title);

        // The explicit owned pick still becomes stable child monitor intent. It needs no acquisition,
        // but turning the parent off later must be able to distinguish this accepted child from an
        // incidental on-disk work.
        Assert.Contains(FakeWantedEntityWriter.EntityIdFor("W1"), monitors.EntityMonitors);
        Assert.Contains(
            (FakeWantedEntityWriter.EntityIdFor("W1"), new PluginIdentityRoute(Provider, new ExternalIdentity(Provider, "W1"))),
            writer.ProviderIdentityBindings);
        Assert.Contains($"{Provider}:W1", suppressions.Cleared);
        Assert.DoesNotContain($"{Provider}:W1", suppressions.Suppressed);

        // The owned work is excluded from the container apply so a request can't overwrite owned metadata.
        var applied = Assert.Single(writer.Applied);
        Assert.Equal("New", Assert.Single(applied.Proposal.Children).Patch.Title);
    }

    [Fact]
    public async Task AudiobookRequestStartsParallelAcquisitionForAnOwnedEbook() {
        var (service, writer, acquisitions) = Service(Leaf(EntityKind.Book, "Elantris", "W1"));
        writer.ExistingWithFile.Add("W1");
        writer.OwnedRenditions.Add(("W1", BookRendition.Ebook));

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Audiobook, $"{Provider}:W1", []),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.Requested, Assert.Single(response!.Items).Outcome);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.Book, created.Kind);
        Assert.Equal(BookRendition.Audiobook, created.BookRendition);
        Assert.Empty(writer.Applied); // Existing canonical Book metadata is not overwritten.
    }

    [Fact]
    public async Task AllPresetRecordsDirectMonitorIntentForAnOwnedChildWithoutAcquiringIt() {
        var proposal = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Already here", "W1"));
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        writer.ExistingWithFile.Add("W1");

        var response = await service.CommitAsync(
            new RequestCommitRequest(
                RequestMediaKind.Author,
                $"{Provider}:A1",
                [],
                Preset: MonitorPreset.All),
            hideNsfw: false,
            CancellationToken.None);

        var item = Assert.Single(response!.Items);
        Assert.Equal(RequestCommitOutcome.AlreadyOwned, item.Outcome);
        Assert.Empty(acquisitions.Created);
        Assert.Contains(item.EntityId!.Value, monitors.EntityMonitors);
        Assert.Contains(
            (item.EntityId.Value, new PluginIdentityRoute(Provider, new ExternalIdentity(Provider, "W1"))),
            writer.ProviderIdentityBindings);
        Assert.Contains(response.ContainerEntityId!.Value, monitors.EntityMonitors);
    }

    [Fact]
    public async Task InFlightWantedPickIsReportedAlreadyRequestedWithoutANewAcquisition() {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "InFlight", "W1"));
        var (service, writer, acquisitions) = Service(proposal);
        writer.ExistingWanted.Add("W1");
        acquisitions.EntitiesWithAcquisitions.Add(FakeWantedEntityWriter.EntityIdFor("W1"));

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Author, $"{Provider}:A1", [$"{Provider}:W1"]),
            hideNsfw: false, CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.AlreadyRequested, Assert.Single(response!.Items).Outcome);
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task SeriesVolumePicksBecomeStandaloneWantedBooksStampedWithTheSeries() {
        var proposal = Leaf(EntityKind.Book, "The Stormlight Archive", "W0") with {
            Children = [Leaf(EntityKind.Book, "The Way of Kings", "V1"), Leaf(EntityKind.Book, "Words of Radiance", "V2")]
        };
        var (service, writer, acquisitions) = Service(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Book, $"{Provider}:W0", [$"{Provider}:V2"]),
            hideNsfw: false, CancellationToken.None);

        var item = Assert.Single(response!.Items);
        Assert.Equal("Words of Radiance", item.Title);

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal("The Stormlight Archive", created.Series);
        Assert.Equal(item.EntityId, created.EntityId);

        // The volume is applied with its own child proposal, not the series root's.
        var applied = Assert.Single(writer.Applied);
        Assert.Equal("Words of Radiance", applied.Proposal.Patch.Title);
        Assert.Null(Assert.Single(writer.Ensured).ParentEntityId);
    }

    [Fact]
    public async Task CommitsAutoMonitorTheirAcquisitionsAndTheContainer() {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "New Book", "W1"));
        var (service, _, acquisitions, monitors) = ServiceWithMonitors(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Author, $"{Provider}:A1", [$"{Provider}:W1"]),
            hideNsfw: false, CancellationToken.None);

        // The requested pick is hands-off: its acquisition is monitored until acquired, and the author
        // container is monitored for new works so future releases keep appearing.
        Assert.Single(monitors.AcquisitionMonitors);
        Assert.Single(acquisitions.Created);
        Assert.Equal([response!.ContainerEntityId!.Value], monitors.EntityMonitors.ToArray());
    }

    [Fact]
    public async Task ContainerSyncStartsTheSameMonitoredAcquisitionAsADirectChildToggle() {
        var proposal = Container(EntityKind.Person, "Author", "A1",
            Leaf(EntityKind.Book, "Known", "W1"), Leaf(EntityKind.Book, "Brand New", "W2"));
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.DirectEntityIds.Add(authorEntityId);
        writer.ExistingWanted.Add("W1"); // already tracked from an earlier request
        acquisitions.EntitiesWithAcquisitions.Add(FakeWantedEntityWriter.EntityIdFor("W1"));

        var synced = await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        Assert.True(synced);
        // The default All policy materializes and monitors the missing work through the ordinary child path.
        Assert.Contains(writer.Ensured, call => call.ItemId == "W2");
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal((EntityKind.Book, "W2"), (created.Kind, created.IdentityValue));
        Assert.Single(monitors.AcquisitionMonitors);
    }

    [Fact]
    public async Task ContainerSyncDiscoversAWorkMissingFromTheInteractiveProposalCache() {
        var cached = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Known", "W1"));
        var fresh = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Known", "W1"),
            Leaf(EntityKind.Book, "Newly published", "W2"));
        var source = new FakeProposalSource(cached) { FreshProposal = fresh };
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var service = new RequestCommitService(
            source,
            new NullReviewSource(),
            writer,
            acquisitions,
            monitors,
            new FakeSuppressionStore(),
            new FakeEntityGiveUpService(writer));
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        writer.ExistingWanted.Add("W1");
        acquisitions.EntitiesWithAcquisitions.Add(FakeWantedEntityWriter.EntityIdFor("W1"));
        monitors.DirectEntityIds.Add(authorEntityId);

        Assert.True(await service.SyncContainerAsync(authorEntityId, CancellationToken.None));

        Assert.Contains(writer.Ensured, call => call.ItemId == "W2");
        Assert.Equal("W2", Assert.Single(acquisitions.Created).IdentityValue);
        Assert.Single(source.FreshExactRoutes);
        Assert.Empty(source.ExactRoutes);
    }

    [Fact]
    public async Task ContainerSyncWritesNothingWhenStoppingClaimWinsDuringProviderLookup() {
        var proposal = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Late work", "W2"));
        var source = new FakeProposalSource(proposal);
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var service = new RequestCommitService(
            source,
            new NullReviewSource(),
            writer,
            acquisitions,
            monitors,
            new FakeSuppressionStore(),
            new FakeEntityGiveUpService(writer));
        var entityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            entityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.DirectEntityIds.Add(entityId);
        source.AfterResolve = () => monitors.EntityStatuses[entityId] = MonitorStatus.Stopping;

        Assert.False(await service.SyncContainerAsync(entityId, CancellationToken.None));
        Assert.Empty(writer.Ensured);
        Assert.Empty(writer.Applied);
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task ContainerSyncRechecksSuppressionInsideTheMonitorMutationLease() {
        var proposal = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Removed while lookup ran", "W2"));
        var (service, writer, acquisitions, monitors, suppressions, _) = ServiceWithSuppressions(proposal);
        var entityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            entityId,
            EntityKind.BookAuthor,
            "Author",
            new ExternalIdentity(Provider, "A1"));
        monitors.DirectEntityIds.Add(entityId);
        monitors.BeforeEntityMutation = () => suppressions.Suppressed.Add($"{Provider}:W2");

        Assert.True(await service.SyncContainerAsync(entityId, CancellationToken.None));
        Assert.DoesNotContain(writer.Ensured, call => call.ItemId == "W2");
        Assert.Empty(acquisitions.Created);
        Assert.DoesNotContain(FakeWantedEntityWriter.EntityIdFor("W2"), monitors.EntityMonitors);
    }

    [Fact]
    public async Task ContainerSyncUsesPersistentIdentityNamespaceIndependentlyFromProposalPluginId() {
        var proposal = Rekey(
            Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Brand New", "W2")),
            identityNamespace: "tmdb",
            pluginId: "metadata-aggregator");
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId,
            EntityKind.BookAuthor,
            "Author",
            new ExternalIdentity("tmdb", "A1"),
            pluginId: "metadata-aggregator");
        monitors.DirectEntityIds.Add(authorEntityId);

        var synced = await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        Assert.True(synced);
        Assert.Contains(writer.Ensured, call => call.ItemId == "W2");
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(("tmdb", "W2"), (created.IdentityNamespace, created.IdentityValue));
    }

    [Fact]
    public async Task BoundContainerSyncKeepsTheExactPluginAndUsesDeclaredDescendantIdentityNamespaces() {
        var episode = Rekey(
            Leaf(EntityKind.VideoEpisode, "Episode 1", "TV1:1:1"),
            identityNamespace: "tmdbepisode",
            pluginId: "series-metadata");
        var season = Rekey(
            Container(EntityKind.VideoSeason, "Season 1", "TV1:1"),
            identityNamespace: "tmdbseason",
            pluginId: "series-metadata") with { Children = [episode] };
        var proposal = Rekey(
            Container(EntityKind.VideoSeries, "Series", "TV1"),
            identityNamespace: "tmdb",
            pluginId: "series-metadata") with { Children = [season] };
        var source = new FakeProposalSource(proposal);
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var service = new RequestCommitService(
            source,
            new NullReviewSource(),
            writer,
            acquisitions,
            monitors,
            new FakeSuppressionStore(),
            new FakeEntityGiveUpService(writer));
        var rootIdentity = new ExternalIdentity("tmdb", "TV1");
        var seriesEntityId = FakeWantedEntityWriter.EntityIdFor(rootIdentity.Value);
        writer.Container = new MonitorableEntity(
            seriesEntityId,
            EntityKind.VideoSeries,
            "Series",
            [rootIdentity],
            ProviderIdentity: new PluginIdentityRoute("series-metadata", rootIdentity));
        monitors.DirectEntityIds.Add(seriesEntityId);

        var synced = await service.SyncContainerAsync(seriesEntityId, CancellationToken.None);

        Assert.True(synced);
        Assert.Equal([new PluginIdentityRoute("series-metadata", rootIdentity)], source.FreshExactRoutes);
        Assert.Empty(source.ExactRoutes);
        Assert.Empty(source.IdentityOnlyLookups);
        Assert.DoesNotContain(writer.Ensured, call => call.Kind == EntityKind.VideoEpisode);
        Assert.Contains(writer.Ensured, call =>
            call.Kind == EntityKind.VideoSeason && call.ItemId == "TV1:1");
        var acquisition = Assert.Single(acquisitions.Created);
        Assert.Equal(EntityKind.VideoSeason, acquisition.Kind);
        Assert.Equal(("tmdbseason", "TV1:1"), (acquisition.IdentityNamespace, acquisition.IdentityValue));
        Assert.Single(monitors.AcquisitionMonitors);
    }

    [Theory]
    [InlineData(MonitorPreset.All)]
    [InlineData(MonitorPreset.Future)]
    public async Task ContainerSyncWithAnAutoMonitorPresetAcquiresNewWorks(MonitorPreset preset) {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Brand New", "W2"));
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.StoredPreset = preset;
        monitors.DirectEntityIds.Add(authorEntityId);

        var synced = await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        Assert.True(synced);
        // All and Future both auto-monitor future works through the generic child acquisition path.
        Assert.Contains(writer.Ensured, call => call.ItemId == "W2");
        Assert.Equal("W2", Assert.Single(acquisitions.Created).IdentityValue);
        Assert.Single(monitors.AcquisitionMonitors);
    }

    [Fact]
    public async Task FutureDiscoveryRecordsDirectMonitorIntentForAnOwnedChildWithoutAcquiringIt() {
        var proposal = Container(
            EntityKind.Person,
            "Author",
            "A1",
            Leaf(EntityKind.Book, "Already here", "W2"));
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        var ownedEntityId = FakeWantedEntityWriter.EntityIdFor("W2");
        writer.Container = MonitoredContainer(
            authorEntityId,
            EntityKind.BookAuthor,
            "Author",
            new ExternalIdentity(Provider, "A1"));
        writer.ExistingWithFile.Add("W2");
        monitors.StoredPreset = MonitorPreset.Future;
        monitors.DirectEntityIds.Add(authorEntityId);

        Assert.True(await service.SyncContainerAsync(authorEntityId, CancellationToken.None));

        Assert.Empty(acquisitions.Created);
        Assert.Contains(ownedEntityId, monitors.EntityMonitors);
        Assert.Contains(
            (ownedEntityId, new PluginIdentityRoute(Provider, new ExternalIdentity(Provider, "W2"))),
            writer.ProviderIdentityBindings);
        Assert.Contains(authorEntityId, monitors.EntityMonitors);
    }

    [Theory]
    [InlineData(MonitorPreset.Missing)]
    [InlineData(MonitorPreset.None)]
    public async Task ContainerSyncWithANonAutoMonitorPresetSkipsNewWorks(MonitorPreset preset) {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Brand New", "W2"));
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.StoredPreset = preset;
        monitors.DirectEntityIds.Add(authorEntityId);

        var synced = await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        // The container is still touched (kept alive) but a newly discovered work is never materialized.
        Assert.True(synced);
        Assert.DoesNotContain(writer.Ensured, call => call.Kind == EntityKind.Book);
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task ContainerSyncNeverRecordsAPresetOnTheMonitor() {
        // A sync must never clobber the preset an explicit request chose — it passes null through to the store.
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Brand New", "W2"));
        var (service, writer, _, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.StoredPreset = MonitorPreset.All;
        monitors.DirectEntityIds.Add(authorEntityId);

        await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        Assert.Null(Assert.Single(monitors.EntityMonitorPresets));
    }

    [Fact]
    public async Task ContainerCommitWithAPresetAndNoSelectionDerivesTheSelectionAndRecordsThePreset() {
        // Season 2 already owned; a Missing preset requests only the unowned seasons and records Missing on
        // the monitor so future syncs do not auto-monitor new seasons.
        var season1 = Container(EntityKind.VideoSeason, "Season 1", "S1") with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var season2 = Container(EntityKind.VideoSeason, "Season 2", "S2") with {
            Patch = Patch("Season 2", "S2", new Dictionary<string, int> { ["seasonNumber"] = 2 }),
        };
        var season3 = Container(EntityKind.VideoSeason, "Season 3", "S3") with {
            Patch = Patch("Season 3", "S3", new Dictionary<string, int> { ["seasonNumber"] = 3 }),
        };
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(
            Container(EntityKind.VideoSeries, "Andor", "TV1", season1, season2, season3));
        writer.ExistingWithFile.Add("S2"); // the library already owns season 2

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Series, $"{Provider}:TV1", [], Preset: MonitorPreset.Missing),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        // Missing derives every not-yet-owned season: S1 and S3 acquire, S2 is skipped as already owned.
        Assert.Equal([1, 3], acquisitions.Created.Select(request => request.SeasonNumber).ToArray());
        Assert.All(acquisitions.Created, request => Assert.Equal(EntityKind.VideoSeason, request.Kind));
        // The chosen preset sticks to the container monitor for future syncs.
        Assert.Equal(MonitorPreset.Missing, Assert.Single(monitors.EntityMonitorPresets));
    }

    [Fact]
    public async Task ContainerCommitWithAFuturePresetRequestsNothingNowButRecordsThePreset() {
        var season1 = Container(EntityKind.VideoSeason, "Season 1", "S1") with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var (service, _, acquisitions, monitors) = ServiceWithMonitors(
            Container(EntityKind.VideoSeries, "Andor", "TV1", season1));

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Series, $"{Provider}:TV1", [], Preset: MonitorPreset.Future),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        Assert.Empty(acquisitions.Created); // Future only establishes the container watch
        Assert.Equal(MonitorPreset.Future, Assert.Single(monitors.EntityMonitorPresets));
    }

    [Fact]
    public async Task ContainerCommitWithAnExplicitSelectionStillRecordsThePresetButKeepsTheSelection() {
        var season1 = Container(EntityKind.VideoSeason, "Season 1", "S1") with {
            Patch = Patch("Season 1", "S1", new Dictionary<string, int> { ["seasonNumber"] = 1 }),
        };
        var season2 = Container(EntityKind.VideoSeason, "Season 2", "S2") with {
            Patch = Patch("Season 2", "S2", new Dictionary<string, int> { ["seasonNumber"] = 2 }),
        };
        var (service, _, acquisitions, monitors) = ServiceWithMonitors(
            Container(EntityKind.VideoSeries, "Andor", "TV1", season1, season2));

        // An explicit pick of only S2 wins over the preset's derived selection; the preset is still recorded.
        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Series, $"{Provider}:TV1", [$"{Provider}:S2"], Preset: MonitorPreset.All),
            hideNsfw: false, CancellationToken.None);

        Assert.NotNull(response);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(2, created.SeasonNumber);
        Assert.Equal(MonitorPreset.All, Assert.Single(monitors.EntityMonitorPresets));
    }

    [Fact]
    public async Task RequestEntitySkipsNonPluginIdentifiersAndReusesTheEntity() {
        var proposal = Leaf(EntityKind.Book, "The Martian", "W1");
        var (service, writer, acquisitions, _) = ServiceWithMonitors(proposal);
        var phantomId = Guid.NewGuid();
        // The cascade stamps every provider identity, plugin or not — the isbn must be tried and skipped.
        writer.Container = new MonitorableEntity(
            phantomId, EntityKind.Book, "The Martian", [new ExternalIdentity("isbn13", "9780000000000"), new ExternalIdentity(Provider, "W1")]);

        var response = await service.RequestEntityAsync(phantomId, hideNsfw: true, CancellationToken.None);

        var item = Assert.Single(response!.Items);
        Assert.Equal(RequestCommitOutcome.Requested, item.Outcome);
        Assert.Equal($"{Provider}:W1", item.ExternalId);
        Assert.Single(acquisitions.Created);
    }

    [Theory]
    [InlineData(BookRendition.Ebook, BookRendition.Audiobook)]
    [InlineData(BookRendition.Audiobook, BookRendition.Ebook)]
    public async Task RequestEntityTargetsTheMissingBookRenditionOnTheExistingEntity(
        BookRendition ownedRendition,
        BookRendition requestedRendition) {
        var proposal = Leaf(EntityKind.Book, "A Game of Thrones", "W1");
        var (service, writer, acquisitions, _) = ServiceWithMonitors(proposal);
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.Book,
            "A Game of Thrones",
            [new ExternalIdentity(Provider, "W1")],
            HasSourceFile: true,
            HasEbookSource: ownedRendition == BookRendition.Ebook,
            HasAudiobookSource: ownedRendition == BookRendition.Audiobook);

        var response = await service.RequestEntityAsync(
            entityId,
            hideNsfw: true,
            CancellationToken.None,
            bookRendition: requestedRendition);

        var item = Assert.Single(response!.Items);
        Assert.Equal(RequestCommitOutcome.Requested, item.Outcome);
        Assert.Equal(entityId, item.EntityId);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(entityId, created.EntityId);
        Assert.Equal(requestedRendition, created.BookRendition);
    }

    [Fact]
    public async Task OneBookSubmissionKeepsRenditionTargetingAndPartialOutcomesSeparate() {
        var proposal = Leaf(EntityKind.Book, "Example Book", "W1");
        var (service, writer, acquisitions, _) = ServiceWithMonitors(proposal);
        var bookId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(
            bookId, EntityKind.Book, "Example Book", [new ExternalIdentity(Provider, "W1")],
            HasSourceFile: true, HasEbookSource: true, HasAudiobookSource: false);
        writer.ExistingWithFile.Add("W1");
        writer.OwnedRenditions.Add(("W1", BookRendition.Ebook));
        var ebookRoot = Guid.NewGuid();
        var audiobookRoot = Guid.NewGuid();

        var response = await service.RequestBookRenditionsAsync(
            new RequestBookRenditionsCommitRequest(bookId, [
                new BookRenditionRequestChoice(BookRendition.Ebook, ebookRoot),
                new BookRenditionRequestChoice(BookRendition.Audiobook, audiobookRoot)
            ]), hideNsfw: false, CancellationToken.None);

        Assert.Equal(bookId, Assert.Single(response!.BookRenditions!, result =>
            result.Rendition == BookRendition.Audiobook).Item!.EntityId);
        Assert.Equal(RequestCommitOutcome.AlreadyOwned, response.BookRenditions![0].Item!.Outcome);
        Assert.Equal(RequestCommitOutcome.Requested, response.BookRenditions[1].Item!.Outcome);
        Assert.Equal(audiobookRoot, Assert.Single(acquisitions.Created).TargetLibraryRootId);
        Assert.Equal(BookRendition.Audiobook, acquisitions.Created[0].BookRendition);
    }

    [Fact]
    public async Task BookSubmissionRetainsSuccessfulEbookWhenAudiobookAcquisitionFails() {
        var proposal = Leaf(EntityKind.Book, "Example Book", "W1");
        var (service, writer, acquisitions, _) = ServiceWithMonitors(proposal);
        var bookId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(
            bookId, EntityKind.Book, "Example Book", [new ExternalIdentity(Provider, "W1")],
            HasEbookSource: false, HasAudiobookSource: false);
        acquisitions.FailRendition = BookRendition.Audiobook;

        var response = await service.RequestBookRenditionsAsync(
            new RequestBookRenditionsCommitRequest(bookId, [
                new BookRenditionRequestChoice(BookRendition.Ebook),
                new BookRenditionRequestChoice(BookRendition.Audiobook)
            ]), hideNsfw: false, CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.Requested, response!.BookRenditions![0].Item!.Outcome);
        Assert.Null(response.BookRenditions[0].Error);
        Assert.Null(response.BookRenditions[1].Item);
        Assert.NotNull(response.BookRenditions[1].Error);
        Assert.Single(acquisitions.Created);
        Assert.Equal(BookRendition.Ebook, acquisitions.Created[0].BookRendition);
    }

    [Fact]
    public async Task RequestEntityUsesThePersistedPluginIdentityRouteWithoutSubstitution() {
        var identity = new ExternalIdentity(Provider, "W1");
        var source = new FakeProposalSource(Leaf(EntityKind.Book, "The Martian", identity.Value));
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var entityId = Guid.NewGuid();
        var route = new PluginIdentityRoute("books-metadata", identity);
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.Book,
            "The Martian",
            [new ExternalIdentity("isbn13", "9780000000000"), identity],
            ProviderIdentity: route);
        var service = new RequestCommitService(
            source,
            new NullReviewSource(),
            writer,
            acquisitions,
            new FakeMonitorStore(),
            new FakeSuppressionStore(),
            new FakeEntityGiveUpService(writer));

        var response = await service.RequestEntityAsync(
            entityId,
            hideNsfw: true,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(route, Assert.Single(source.ExactRoutes));
        Assert.Empty(source.IdentityOnlyLookups);
        Assert.Equal(identity.Namespace, Assert.Single(acquisitions.Created).IdentityNamespace);
    }

    [Fact]
    public async Task MissingPersistedPluginFallsBackToTheEntityGraphNotAnotherPlugin() {
        var source = new FakeProposalSource(Leaf(EntityKind.Book, "Different", "W2"));
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var entityId = Guid.NewGuid();
        var boundIdentity = new ExternalIdentity("stable-books", "W1");
        var route = new PluginIdentityRoute("removed-books-plugin", boundIdentity);
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.Book,
            "The Martian",
            [boundIdentity, new ExternalIdentity(Provider, "W2")],
            ProviderIdentity: route);
        var suppressions = new FakeSuppressionStore();
        var service = new RequestCommitService(
            source,
            new NullReviewSource(),
            writer,
            acquisitions,
            new FakeMonitorStore(),
            suppressions,
            new FakeEntityGiveUpService(writer));

        var response = await service.RequestEntityAsync(
            entityId,
            hideNsfw: true,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Equal(route, Assert.Single(source.ExactRoutes));
        Assert.Empty(source.IdentityOnlyLookups);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(boundIdentity.Namespace, created.IdentityNamespace);
        Assert.Equal(boundIdentity.Value, created.IdentityValue);
        Assert.Equal($"{boundIdentity.Namespace}:{boundIdentity.Value}", Assert.Single(suppressions.Cleared));
    }

    [Fact]
    public async Task CommitThreadsTheLibraryAndProfileChoicesToAcquisitionsAndTheContainerMonitor() {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Elantris", "W1"));
        var (service, _, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var rootId = Guid.NewGuid();
        var profileId = Guid.NewGuid();

        await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Author, $"{Provider}:A1", [$"{Provider}:W1"], rootId, profileId),
            hideNsfw: false, CancellationToken.None);

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(rootId, created.TargetLibraryRootId);
        Assert.Equal(profileId, created.ProfileId);

        // The choices stick to the container monitor so later phantom requests inherit them.
        var stored = Assert.Single(monitors.EntityMonitorTargetings);
        Assert.Equal(new AcquisitionTargeting(rootId, profileId), stored);
    }

    [Fact]
    public async Task RequestEntityInheritsTheFollowedContainersChoices() {
        var proposal = Leaf(EntityKind.Book, "New Work", "W9");
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(proposal);
        var parentId = Guid.NewGuid();
        var phantomId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            phantomId, EntityKind.Book, "New Work", [new ExternalIdentity(Provider, "W9")], ParentEntityId: parentId);
        monitors.StoredTargeting = new AcquisitionTargeting(Guid.NewGuid(), Guid.NewGuid());

        var response = await service.RequestEntityAsync(phantomId, hideNsfw: true, CancellationToken.None);

        Assert.NotNull(response);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(monitors.StoredTargeting.TargetLibraryRootId, created.TargetLibraryRootId);
        Assert.Equal(monitors.StoredTargeting.ProfileId, created.ProfileId);
    }

    [Fact]
    public async Task ContainerSyncNeverClobbersTheMonitorsStoredChoices() {
        var proposal = Container(EntityKind.Person, "Author", "A1", Leaf(EntityKind.Book, "Brand New", "W2"));
        var (service, writer, _, monitors) = ServiceWithMonitors(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.DirectEntityIds.Add(authorEntityId);

        await service.SyncContainerAsync(authorEntityId, CancellationToken.None);

        // A sync passes no targeting, so the store keeps whatever an explicit request stored earlier.
        var stored = Assert.Single(monitors.EntityMonitorTargetings);
        Assert.Null(stored);
    }

    [Fact]
    public async Task RequestEntityRefusesContainersAndUnknownEntities() {
        var (service, writer, _, _) = ServiceWithMonitors(Leaf(EntityKind.Book, "Book", "W1"));

        Assert.Null(await service.RequestEntityAsync(Guid.NewGuid(), hideNsfw: true, CancellationToken.None));

        // Containers are monitored/synced, not leaf-requested.
        var authorId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(authorId, EntityKind.BookAuthor, "Author", [new ExternalIdentity(Provider, "A1")]);
        Assert.Null(await service.RequestEntityAsync(authorId, hideNsfw: true, CancellationToken.None));
    }

    [Fact]
    public async Task ContainerSyncFailsCleanlyWhenTheEntityOrProviderIsGone() {
        var (service, writer, _, _) = ServiceWithMonitors(Container(EntityKind.Person, "Author", "A1"));

        // Entity gone entirely.
        Assert.False(await service.SyncContainerAsync(Guid.NewGuid(), CancellationToken.None));

        // Entity exists but carries no provider identity to re-resolve from.
        var entityId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.BookAuthor,
            "Author",
            [new ExternalIdentity(Provider, "A1")]);
        Assert.False(await service.SyncContainerAsync(entityId, CancellationToken.None));
    }

    [Fact]
    public async Task RemoveWantedDelegatesToDurableGiveUpAndCountsThePrunedEntity() {
        var (service, writer, acquisitions, _, suppressions, giveUp) = ServiceWithSuppressions(Leaf(EntityKind.Book, "Book", "W1"));
        var phantomId = Guid.NewGuid();
        var acquisitionId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            phantomId, EntityKind.Book, "The Martian", [new ExternalIdentity(Provider, "W1"), new ExternalIdentity("isbn13", "978")]);
        acquisitions.AcquisitionIdsByEntity[phantomId] = [acquisitionId];

        var outcome = await service.RemoveWantedAsync([phantomId], CancellationToken.None);

        Assert.Equal(1, outcome.Removed);
        Assert.Empty(outcome.Failures);
        Assert.Equal([phantomId], giveUp.Entities);
        Assert.Empty(suppressions.Suppressed);
        Assert.Empty(acquisitions.Deleted);
    }

    [Fact]
    public async Task RemoveWantedDoesNotCountAFailedDurableGiveUp() {
        var (service, writer, acquisitions, _, suppressions, giveUp) = ServiceWithSuppressions(
            Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.Book,
            "The Martian",
            [new ExternalIdentity(Provider, "W1")]);
        giveUp.FailedEntityIds.Add(entityId);

        var outcome = await service.RemoveWantedAsync([entityId], CancellationToken.None);

        Assert.Equal(0, outcome.Removed);
        var failure = Assert.Single(outcome.Failures);
        Assert.Equal(entityId, failure.EntityId);
        Assert.Equal("The download client is unavailable.", failure.Message);
        Assert.Equal([entityId], giveUp.Entities);
        Assert.NotNull(await writer.GetEntityAsync(entityId, CancellationToken.None));
        Assert.Empty(acquisitions.Deleted);
        Assert.Empty(suppressions.Suppressed);
    }

    [Fact]
    public async Task RemoveWantedCountsOnlyAnEntityActuallyPrunedByTheCoordinator() {
        var (service, writer, _, _, _, giveUp) = ServiceWithSuppressions(
            Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            entityId,
            EntityKind.Book,
            "The Martian",
            [new ExternalIdentity(Provider, "W1")]);
        giveUp.RetainedEntityIds.Add(entityId);

        var outcome = await service.RemoveWantedAsync([entityId], CancellationToken.None);

        Assert.Equal(0, outcome.Removed);
        Assert.Contains("gained files", Assert.Single(outcome.Failures).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([entityId], giveUp.Entities);
        Assert.NotNull(await writer.GetEntityAsync(entityId, CancellationToken.None));
    }

    [Fact]
    public async Task RemoveWantedSkipsOnDiskEntities() {
        var (service, writer, acquisitions, _, suppressions, giveUp) = ServiceWithSuppressions(Leaf(EntityKind.Book, "Book", "W1"));
        var ownedId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            ownedId, EntityKind.Book, "Owned", [new ExternalIdentity(Provider, "W1")], HasSourceFile: true);

        var outcome = await service.RemoveWantedAsync([ownedId], CancellationToken.None);

        Assert.Equal(0, outcome.Removed);
        Assert.Contains("files on disk", Assert.Single(outcome.Failures).Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(suppressions.Suppressed);
        Assert.Empty(acquisitions.Deleted);
        Assert.Empty(giveUp.Entities);
    }

    [Fact]
    public async Task SourceBackedLeafMaintenanceKeepsItsDirectMonitorActiveWithoutRequesting() {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            entityId, EntityKind.Book, "Owned book", [new ExternalIdentity(Provider, "W1")], HasSourceFile: true);
        monitors.DirectEntityIds.Add(entityId);

        Assert.True(await service.MaintainAsync(entityId, CancellationToken.None));
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task SourceBackedGraphAcquiredUnitMaintenanceRequestsItsMissingChildrenWithoutReacquiringTheUnit() {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(
            Leaf(EntityKind.VideoSeason, "Season 1", "S1"));
        var entityId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        writer.Container = new MonitorableEntity(
            entityId, EntityKind.VideoSeason, "Season 1", [], HasSourceFile: true,
            Positions: new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 });
        writer.Containers[episodeId] = new MonitorableEntity(
            episodeId,
            EntityKind.VideoEpisode,
            "Episode 2",
            [],
            HasSourceFile: false,
            ParentEntityId: entityId,
            Positions: new Dictionary<string, int> {
                [EntityPositionCodes.Season] = 1,
                [EntityPositionCodes.Episode] = 2
            });
        writer.WantedChildren[entityId] = [episodeId];
        monitors.DirectEntityIds.Add(entityId);

        Assert.True(await service.MaintainAsync(entityId, CancellationToken.None));
        var acquisition = Assert.Single(acquisitions.Created);
        Assert.Equal(episodeId, acquisition.EntityId);
        Assert.Equal(EntityKind.VideoEpisode, acquisition.Kind);
        Assert.Equal(2, acquisition.EpisodeNumber);
    }

    [Theory]
    [InlineData(null, BookRendition.Ebook)]
    [InlineData(BookRendition.Audiobook, BookRendition.Audiobook)]
    public async Task DirectTargetingUsesTheRequestedBookRendition(BookRendition? requested, BookRendition expected) {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(entityId, EntityKind.Book, "Wanted book", [new ExternalIdentity(Provider, "W1")]);
        monitors.DirectEntityIds.Add(entityId);
        monitors.RenditionTargetings[BookRendition.Ebook] = new(Guid.NewGuid(), Guid.NewGuid());
        monitors.RenditionTargetings[BookRendition.Audiobook] = new(Guid.NewGuid(), Guid.NewGuid());

        Assert.NotNull(await service.RequestEntityAsync(entityId, hideNsfw: true, CancellationToken.None,
            bookRendition: requested));

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(expected, created.BookRendition);
        Assert.Equal(monitors.RenditionTargetings[expected].ProfileId, created.ProfileId);
        Assert.Equal(monitors.RenditionTargetings[expected].TargetLibraryRootId, created.TargetLibraryRootId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DirectMonitorChoicesSurviveFilelessMaintenanceAndRecovery(bool graphMaintenance, bool hasParent) {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(entityId, EntityKind.Book, "Wanted book",
            [new ExternalIdentity(Provider, "W1")], ParentEntityId: hasParent ? Guid.NewGuid() : null);
        monitors.DirectEntityIds.Add(entityId);
        monitors.DirectTargeting = new AcquisitionTargeting(Guid.NewGuid(), Guid.NewGuid());
        monitors.StoredTargeting = new AcquisitionTargeting(Guid.NewGuid(), Guid.NewGuid());

        Assert.True(graphMaintenance ? await service.MaintainAsync(entityId, CancellationToken.None)
            : await service.RequestIfMonitoredAndFilelessAsync(entityId, CancellationToken.None));

        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(monitors.DirectTargeting.ProfileId, created.ProfileId);
        Assert.Equal(monitors.DirectTargeting.TargetLibraryRootId, created.TargetLibraryRootId);
    }

    [Fact]
    public async Task FilelessDirectlyMonitoredLeafRequestsItselfAndReusesTheNormalPipeline() {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(
            entityId, EntityKind.Book, "Wanted book", [new ExternalIdentity(Provider, "W1")], HasSourceFile: false);
        monitors.DirectEntityIds.Add(entityId);

        Assert.True(await service.RequestIfMonitoredAndFilelessAsync(entityId, CancellationToken.None));
        Assert.Equal(BookRendition.Ebook, Assert.Single(acquisitions.Created).BookRendition);
        Assert.Single(monitors.AcquisitionMonitors);
    }

    [Fact]
    public async Task NewlyCreatedAcquisitionIsRolledBackWhenStoppingClaimRejectsMonitorAttach() {
        var (service, writer, acquisitions, monitors) = ServiceWithMonitors(
            Leaf(EntityKind.Book, "Book", "W1"));
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        writer.Container = new MonitorableEntity(
            entityId, EntityKind.Book, "Wanted book", [new ExternalIdentity(Provider, "W1")]);
        monitors.ThrowStoppingOnStart = true;

        await Assert.ThrowsAsync<AcquisitionConfigurationException>(() =>
            service.RequestEntityAsync(entityId, hideNsfw: true, CancellationToken.None));

        Assert.Equal(acquisitions.CreatedIds, acquisitions.Deleted);
        Assert.Single(acquisitions.Deleted);
    }

    [Fact]
    public async Task ContainerSyncNeverResurrectsASuppressedWork() {
        var proposal = Container(EntityKind.Person, "Author", "A1",
            Leaf(EntityKind.Book, "Removed", "W1"), Leaf(EntityKind.Book, "Kept", "W2"));
        var (service, writer, _, monitors, suppressions, _) = ServiceWithSuppressions(proposal);
        var authorEntityId = FakeWantedEntityWriter.EntityIdFor("A1");
        writer.Container = MonitoredContainer(
            authorEntityId, EntityKind.BookAuthor, "Author", new ExternalIdentity(Provider, "A1"));
        monitors.DirectEntityIds.Add(authorEntityId);
        suppressions.Suppressed.Add($"{Provider}:W1"); // the user removed this work earlier

        Assert.True(await service.SyncContainerAsync(authorEntityId, CancellationToken.None));

        Assert.DoesNotContain(writer.Ensured, call => call.ItemId == "W1");
        Assert.Contains(writer.Ensured, call => call.ItemId == "W2");
    }

    [Fact]
    public async Task ExplicitRequestClearsTheSuppression() {
        var proposal = Leaf(EntityKind.Book, "The Martian", "W1");
        var (service, _, acquisitions, _, suppressions, _) = ServiceWithSuppressions(proposal);
        suppressions.Suppressed.Add($"{Provider}:W1");

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Book, $"{Provider}:W1", []), hideNsfw: false, CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.Requested, Assert.Single(response!.Items).Outcome);
        Assert.Contains($"{Provider}:W1", suppressions.Cleared);
        Assert.Single(acquisitions.Created);
    }

    [Fact]
    public async Task ClaimFirstExplicitRequestLeavesSuppressionAndCreatesNoOrphanAcquisition() {
        var proposal = Leaf(EntityKind.Book, "The Martian", "W1");
        var (service, _, acquisitions, monitors, suppressions, _) = ServiceWithSuppressions(proposal);
        var entityId = FakeWantedEntityWriter.EntityIdFor("W1");
        monitors.DirectEntityIds.Add(entityId);
        suppressions.Suppressed.Add($"{Provider}:W1");
        monitors.BeforeEntityIntentMutation = () =>
            monitors.EntityStatuses[entityId] = MonitorStatus.Stopping;

        await Assert.ThrowsAsync<AcquisitionConfigurationException>(() =>
            service.CommitAsync(
                new RequestCommitRequest(RequestMediaKind.Book, $"{Provider}:W1", []),
                hideNsfw: false,
                CancellationToken.None));

        Assert.Contains($"{Provider}:W1", suppressions.Suppressed);
        Assert.Empty(suppressions.Cleared);
        Assert.Empty(acquisitions.Created);
        Assert.Empty(acquisitions.CreatedIds);
        Assert.Empty(monitors.AcquisitionMonitors);
    }

    [Fact]
    public async Task ExplicitRequestClearsOnlyCanonicalPersistentIdentities() {
        var proposal = Leaf(EntityKind.Book, "The Martian", "W1") with {
            Patch = Patch("The Martian", "W1") with {
                ExternalIds = new Dictionary<string, string> {
                    [Provider] = "W1",
                    [" TMDB "] = " 603 ",
                    ["transient_locator"] = "https://example.test/items/603"
                }
            }
        };
        var (service, _, _, _, suppressions, _) = ServiceWithSuppressions(proposal);

        var response = await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Book, $"{Provider}:W1", []),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.Requested, Assert.Single(response!.Items).Outcome);
        Assert.Equal([$"{Provider}:W1", "tmdb:603"], suppressions.Cleared);
    }

    [Fact]
    public async Task ReviewedCommitRejectsRevisionDriftBeforeAnyWrite() {
        var identity = new ExternalIdentity("tmdb", "603");
        var proposal = Node("movie:603", "cinema-metadata", EntityKind.Movie, "The Matrix", identity);
        var current = Review(
            "cinema-metadata",
            RequestMediaKind.Movie,
            identity,
            proposal,
            [Target(proposal, RequestMediaKind.Movie, identity)]);
        var reviews = new FakeReviewSource(_ => current);
        var (service, writer, acquisitions, monitors, suppressions) = ReviewedService(proposal, reviews);

        await Assert.ThrowsAsync<RequestProposalChangedException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                "cinema-metadata",
                identity,
                ProposalRevision: new string('0', 64),
                SelectedProposalIds: [proposal.ProposalId]),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Single(reviews.ReviewCalls);
        Assert.Empty(writer.Ensured);
        Assert.Empty(writer.Applied);
        Assert.Empty(acquisitions.Created);
        Assert.Empty(monitors.EntityMonitors);
        Assert.Empty(monitors.AcquisitionMonitors);
        Assert.Empty(suppressions.Cleared);
    }

    [Fact]
    public async Task ReviewedMovieCommitsOnlyTheReviewedRootProposal() {
        var identity = new ExternalIdentity("tmdb", "Movie:603");
        var proposal = Node("movie:603", "cinema-metadata", EntityKind.Movie, "The Matrix", identity);
        var review = Review(
            "cinema-metadata",
            RequestMediaKind.Movie,
            identity,
            proposal,
            [Target(proposal, RequestMediaKind.Movie, identity)]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                "cinema-metadata",
                identity,
                review.Revision,
                [proposal.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        var wantedMovie = Assert.Single(writer.Ensured);
        Assert.Equal(EntityKind.Movie, wantedMovie.Kind);
        Assert.Equal("tmdb", wantedMovie.IdentityNamespace);
        Assert.Equal("Movie:603", wantedMovie.ItemId);
        Assert.Equal("tmdb", Assert.Single(acquisitions.Created).IdentityNamespace);
        Assert.Equal("tmdb:Movie:603", Assert.Single(response!.Items).ExternalId);
    }

    [Fact]
    public async Task ReviewedMovieCommitsTheCachedUserSelectionWithoutResolvingTheProviderAgain() {
        var identity = new ExternalIdentity("tmdb", "Movie:603");
        var person = Node(
            "person:director",
            "cinema-metadata",
            EntityKind.Person,
            "Selected Director",
            new ExternalIdentity("tmdb", "Person:1"));
        var reviewedProposal = Node(
            "movie:603",
            "cinema-metadata",
            EntityKind.Movie,
            "The Matrix",
            identity) with {
                Confidence = 1.000m,
                Patch = Patch("The Matrix", identity.Value) with {
                    Description = "Provider overview",
                    Tags = ["science-fiction", "cyberpunk"],
                    RetiredExternalIds = [new("tmdb", "Movie:1")]
                },
                Images = [
                    new ImageCandidate("poster", "https://images.test/poster.jpg", "tmdb", 2.2780m, null, 1000, 1500),
                    new ImageCandidate("backdrop", "https://images.test/backdrop.jpg", "tmdb", 1.2500m, null, 1920, 1080)
                ],
                Relationships = [person]
            };
        var review = Review(
            "cinema-metadata",
            RequestMediaKind.Movie,
            identity,
            reviewedProposal,
            [Target(reviewedProposal, RequestMediaKind.Movie, identity)]);
        var clientProposal = reviewedProposal with {
            Confidence = 1m,
            Images = [
                reviewedProposal.Images[0] with { Rank = 2.278m },
                reviewedProposal.Images[1] with { Rank = 1.25m }
            ]
        };
        var clientReview = review with { Proposal = clientProposal };
        var selectedProposal = clientProposal with {
            Patch = clientProposal.Patch with {
                Description = null,
                Tags = ["cyberpunk"]
            },
            Images = [clientProposal.Images[0]],
            Relationships = []
        };
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var (service, writer, _, _, _) = ReviewedService(reviewedProposal, reviews);

        await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                review.PluginId,
                identity,
                review.Revision,
                [reviewedProposal.ProposalId],
                Review: clientReview,
                Proposal: selectedProposal,
                SelectedFields: ["title", "tags", "images"],
                SelectedImages: new Dictionary<string, string?> {
                    ["poster"] = clientProposal.Images[0].Url
                }),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Empty(reviews.ReviewCalls);
        var applied = Assert.Single(writer.Applied).Proposal;
        Assert.Null(applied.Patch.Description);
        Assert.Equal(["cyberpunk"], applied.Patch.Tags);
        Assert.Equal([new ExternalIdentityRetirement("tmdb", "Movie:1")], applied.Patch.RetiredExternalIds);
        Assert.Equal("https://images.test/poster.jpg", Assert.Single(applied.Images).Url);
        Assert.Empty(applied.Relationships);
    }

    [Fact]
    public async Task ReviewedCommitAllowsDeselectingProviderIdentitiesAndTheirRetirements() {
        var identity = new ExternalIdentity("tmdb", "Movie:603");
        var proposal = Node("movie:603", "cinema-metadata", EntityKind.Movie, "The Matrix", identity);
        proposal = proposal with { Patch = proposal.Patch with { RetiredExternalIds = [new("tmdb", "Movie:1")] } };
        var review = Review("cinema-metadata", RequestMediaKind.Movie, identity, proposal,
            [Target(proposal, RequestMediaKind.Movie, identity)]);
        var selected = proposal with { Patch = proposal.Patch with { ExternalIds = new Dictionary<string, string>(), RetiredExternalIds = [] } };
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var (service, writer, _, _, _) = ReviewedService(proposal, reviews);

        await service.CommitReviewedAsync(new ReviewedRequestCommitRequest(RequestMediaKind.Movie, review.PluginId, identity,
            review.Revision, [proposal.ProposalId], Review: review, Proposal: selected,
            SelectedFields: [MetadataPatchField.Title.ToCode()], SelectedImages: new Dictionary<string, string?>()), false, CancellationToken.None);

        var applied = Assert.Single(writer.Applied).Proposal;
        Assert.Empty(applied.Patch.ExternalIds);
        Assert.Empty(applied.Patch.RetiredExternalIds);
    }

    [Fact]
    public async Task ReviewedCommitRejectsClientInjectedIdentityRetirement() {
        var identity = new ExternalIdentity("tmdb", "Movie:603");
        var reviewedProposal = Node(
            "movie:603",
            "cinema-metadata",
            EntityKind.Movie,
            "The Matrix",
            identity);
        var review = Review(
            "cinema-metadata",
            RequestMediaKind.Movie,
            identity,
            reviewedProposal,
            [Target(reviewedProposal, RequestMediaKind.Movie, identity)]);
        var injected = reviewedProposal with {
            Patch = reviewedProposal.Patch with {
                RetiredExternalIds = [new("tmdb", "Movie:1")]
            }
        };
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var (service, writer, _, _, _) = ReviewedService(reviewedProposal, reviews);

        await Assert.ThrowsAsync<RequestCommitValidationException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                review.PluginId,
                identity,
                review.Revision,
                [reviewedProposal.ProposalId],
                Review: review,
                Proposal: injected,
                SelectedFields: [MetadataPatchField.ExternalIds.ToCode()],
                SelectedImages: new Dictionary<string, string?>()),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Empty(writer.Applied);
    }

    [Fact]
    public async Task ReviewedMovieCommitsTheClientReviewAfterNullableCollectionsRoundTripAsEmpty() {
        var identity = new ExternalIdentity("tmdb", "Movie:603");
        var providerProposal = Node(
            "movie:603",
            "cinema-metadata",
            EntityKind.Movie,
            "The Matrix",
            identity) with { Candidates = null! };
        var providerReview = Review(
            "cinema-metadata",
            RequestMediaKind.Movie,
            identity,
            providerProposal,
            [Target(providerProposal, RequestMediaKind.Movie, identity)]);
        var clientProposal = providerProposal with { Candidates = [] };
        var clientReview = providerReview with { Proposal = clientProposal };
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var (service, writer, acquisitions, _, _) = ReviewedService(providerProposal, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                providerReview.PluginId,
                identity,
                providerReview.Revision,
                [clientProposal.ProposalId],
                Review: clientReview,
                Proposal: clientProposal,
                SelectedFields: ["title"],
                SelectedImages: new Dictionary<string, string?>()),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Empty(reviews.ReviewCalls);
        Assert.Equal(RequestCommitOutcome.Requested, Assert.Single(response!.Items).Outcome);
        Assert.Equal("The Matrix", Assert.Single(writer.Applied).Proposal.Patch.Title);
        Assert.Single(acquisitions.Created);
    }

    [Fact]
    public async Task ReviewedBookRequestsBothRenditionsAgainstOneWorkWithoutAnotherProviderReview() {
        var identity = new ExternalIdentity(Provider, "W1");
        var proposal = Node("book:W1", "books-metadata", EntityKind.Book, "Example Book", identity);
        var review = Review("books-metadata", RequestMediaKind.Book, identity, proposal,
            [Target(proposal, RequestMediaKind.Book, identity)]);
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);
        var bookId = FakeWantedEntityWriter.EntityIdFor(identity.Value);
        writer.Container = new MonitorableEntity(bookId, EntityKind.Book, "Example Book", [identity],
            HasEbookSource: false, HasAudiobookSource: false);

        var result = await service.CommitReviewedAsync(new ReviewedRequestCommitRequest(
            RequestMediaKind.Book, review.PluginId, identity, review.Revision,
            [proposal.ProposalId], Review: review, Proposal: proposal,
            SelectedFields: ["title"], SelectedImages: new Dictionary<string, string?>(),
            BookRenditions: [
                new BookRenditionRequestChoice(BookRendition.Ebook),
                new BookRenditionRequestChoice(BookRendition.Audiobook)
            ]), hideNsfw: false, CancellationToken.None);

        Assert.Empty(reviews.ReviewCalls);
        var outcomes = Assert.IsAssignableFrom<IReadOnlyList<BookRenditionCommitResult>>(result!.BookRenditions);
        Assert.Equal([BookRendition.Ebook, BookRendition.Audiobook],
            outcomes.Select(outcome => outcome.Rendition));
        Assert.True(outcomes[1].Item is not null, outcomes[1].Error);
        Assert.All(outcomes, outcome => Assert.Equal(bookId, outcome.Item!.EntityId));
        Assert.Equal([BookRendition.Ebook, BookRendition.Audiobook],
            acquisitions.Created.Select(created => created.BookRendition));
    }

    [Theory]
    [InlineData(RequestMediaKind.Audiobook, BookRendition.Ebook, BookRendition.Audiobook)]
    [InlineData(RequestMediaKind.Book, BookRendition.Audiobook, BookRendition.Ebook)]
    public async Task ReviewedBookCommitsTheMissingRenditionWhenTheOtherIsOwned(
        RequestMediaKind requestKind,
        BookRendition ownedRendition,
        BookRendition requestedRendition) {
        var identity = new ExternalIdentity("openlibrarywork", "OL257943W");
        var reviewedProposal = Node(
            "openlibrary:work:OL257943W:book",
            "openlibrary",
            EntityKind.Book,
            "A Game of Thrones",
            identity) with { TargetEntityId = Guid.NewGuid() };
        var refreshedProposal = reviewedProposal with { TargetEntityId = Guid.NewGuid() };
        var reviewed = Review(
            "openlibrary",
            requestKind,
            identity,
            reviewedProposal,
            [Target(reviewedProposal, requestKind, identity)]);
        var refreshed = Review(
            "openlibrary",
            requestKind,
            identity,
            refreshedProposal,
            [Target(refreshedProposal, requestKind, identity)]);
        var reviews = new FakeReviewSource(_ => refreshed);
        var (service, writer, acquisitions, _, _) = ReviewedService(refreshedProposal, reviews);
        writer.ExistingWithFile.Add(identity.Value);
        writer.OwnedRenditions.Add((identity.Value, ownedRendition));

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                requestKind,
                "openlibrary",
                identity,
                reviewed.Revision,
                [reviewedProposal.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        var item = Assert.Single(response!.Items);
        Assert.Equal(RequestCommitOutcome.Requested, item.Outcome);
        Assert.Equal(FakeWantedEntityWriter.EntityIdFor(identity.Value), item.EntityId);
        var created = Assert.Single(acquisitions.Created);
        Assert.Equal(requestedRendition, created.BookRendition);
        Assert.Equal(item.EntityId, created.EntityId);
        Assert.Empty(writer.Applied);
    }

    [Fact]
    public async Task ReviewedAuthorMapsOpaqueProposalIdToServerDerivedChildIdentity() {
        var rootIdentity = new ExternalIdentity("authors", "Author:A");
        var childIdentity = new ExternalIdentity("works", "Work:AbC");
        var unselectedIdentity = new ExternalIdentity("works", "Work:aBc");
        var selected = Node("book:Work:AbC", "books-metadata", EntityKind.Book, "Exact", childIdentity);
        var unselected = Node("book:Work:aBc", "books-metadata", EntityKind.Book, "Different case", unselectedIdentity);
        var proposal = Node(
            "author:Author:A",
            "books-metadata",
            EntityKind.Person,
            "Author",
            rootIdentity,
            selected,
            unselected);
        var review = Review(
            "books-metadata",
            RequestMediaKind.Author,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, rootIdentity),
                Target(selected, RequestMediaKind.Book, childIdentity),
                Target(unselected, RequestMediaKind.Book, unselectedIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Author,
                "books-metadata",
                rootIdentity,
                review.Revision,
                ["book:Work:AbC"]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Contains(writer.Ensured, call =>
            call.Kind == EntityKind.BookAuthor
            && call.IdentityNamespace == "authors"
            && call.ItemId == "Author:A");
        var book = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.Book);
        Assert.Equal("works", book.IdentityNamespace);
        Assert.Equal("Work:AbC", book.ItemId);
        var acquisition = Assert.Single(acquisitions.Created);
        Assert.Equal("works", acquisition.IdentityNamespace);
        Assert.Equal("Work:AbC", acquisition.IdentityValue);
        Assert.Equal("works:Work:AbC", Assert.Single(response!.Items).ExternalId);
    }

    [Fact]
    public async Task ReviewedOwnedChildBindsTheExactSelectedPluginRouteBeforeMonitoring() {
        var pluginId = "books-primary";
        var rootIdentity = new ExternalIdentity("shared-books", "Author:A");
        var childIdentity = new ExternalIdentity("shared-books", "Work:One");
        var child = Node("book:one", pluginId, EntityKind.Book, "Already here", childIdentity);
        var proposal = Node("author:one", pluginId, EntityKind.Person, "Author", rootIdentity, child);
        var review = Review(
            pluginId,
            RequestMediaKind.Author,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, rootIdentity),
                Target(child, RequestMediaKind.Book, childIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, monitors, _) = ReviewedService(proposal, reviews);
        var childEntityId = FakeWantedEntityWriter.EntityIdFor(childIdentity.Value);
        writer.ExistingWithFile.Add(childIdentity.Value);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Author,
                pluginId,
                rootIdentity,
                review.Revision,
                [child.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Equal(RequestCommitOutcome.AlreadyOwned, Assert.Single(response!.Items).Outcome);
        Assert.Empty(acquisitions.Created);
        Assert.Contains(childEntityId, monitors.EntityMonitors);
        Assert.Contains(
            (childEntityId, new PluginIdentityRoute(pluginId, childIdentity)),
            writer.ProviderIdentityBindings);
    }

    [Fact]
    public async Task OwnedChildCommitFailsWhenTheExactPluginRouteCannotBeBound() {
        var pluginId = "unavailable-books";
        var rootIdentity = new ExternalIdentity("shared-books", "Author:A");
        var childIdentity = new ExternalIdentity("shared-books", "Work:One");
        var child = Node("book:one", pluginId, EntityKind.Book, "Already here", childIdentity);
        var proposal = Node("author:one", pluginId, EntityKind.Person, "Author", rootIdentity, child);
        var review = Review(
            pluginId,
            RequestMediaKind.Author,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, rootIdentity),
                Target(child, RequestMediaKind.Book, childIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, monitors, suppressions) = ReviewedService(proposal, reviews);
        var childEntityId = FakeWantedEntityWriter.EntityIdFor(childIdentity.Value);
        writer.ExistingWithFile.Add(childIdentity.Value);
        writer.RejectProviderIdentityBindings = true;
        suppressions.Suppressed.Add($"{childIdentity.Namespace}:{childIdentity.Value}");

        var error = await Assert.ThrowsAsync<RequestCommitValidationException>(() =>
            service.CommitReviewedAsync(
                new ReviewedRequestCommitRequest(
                    RequestMediaKind.Author,
                    pluginId,
                    rootIdentity,
                    review.Revision,
                    [child.ProposalId]),
                hideNsfw: false,
                CancellationToken.None));

        Assert.Contains("exact plugin identity route", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(acquisitions.Created);
        Assert.DoesNotContain(childEntityId, monitors.EntityMonitors);
        Assert.Contains($"{childIdentity.Namespace}:{childIdentity.Value}", suppressions.Suppressed);
        Assert.DoesNotContain($"{childIdentity.Namespace}:{childIdentity.Value}", suppressions.Cleared);
    }

    [Theory]
    [InlineData("episode:one")]
    [InlineData("season:missing")]
    [InlineData("season:ONE")]
    public async Task ReviewedSeriesRejectsNestedUnknownAndWrongCaseSelections(string selectedProposalId) {
        var rootIdentity = new ExternalIdentity("tmdb", "series:1");
        var seasonIdentity = new ExternalIdentity("tvdb", "season:one");
        var episodeIdentity = new ExternalIdentity("episode-db", "episode:one");
        var episode = Node("episode:one", "series-metadata", EntityKind.VideoEpisode, "Pilot", episodeIdentity);
        var season = Node("season:one", "series-metadata", EntityKind.VideoSeason, "Season 1", seasonIdentity, episode);
        var proposal = Node("series:one", "series-metadata", EntityKind.VideoSeries, "Series", rootIdentity, season);
        var review = Review(
            "series-metadata",
            RequestMediaKind.Series,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Series, rootIdentity),
                Target(season, RequestMediaKind.Season, seasonIdentity),
                Target(episode, RequestMediaKind.Episode, episodeIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        await Assert.ThrowsAsync<RequestCommitValidationException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "series-metadata",
                rootIdentity,
                review.Revision,
                [selectedProposalId]),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Empty(writer.Ensured);
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task ReviewedCommitRejectsDuplicateSelectionBeforeProposalResolution() {
        var identity = new ExternalIdentity("tmdb", "603");
        var proposal = Node("movie:603", "cinema-metadata", EntityKind.Movie, "The Matrix", identity);
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Must not resolve invalid input."));
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        await Assert.ThrowsAsync<RequestCommitValidationException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Movie,
                "cinema-metadata",
                identity,
                new string('0', 64),
                [proposal.ProposalId, proposal.ProposalId]),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Empty(reviews.ReviewCalls);
        Assert.Empty(writer.Ensured);
        Assert.Empty(acquisitions.Created);
    }

    [Fact]
    public async Task ReviewedCommitRejectsSameKindTargetsWithDuplicateExternalIdentityBeforeWrites() {
        var rootIdentity = new ExternalIdentity("authors", "A1");
        var sharedIdentity = new ExternalIdentity("works", "W1");
        var first = Node("book:first", "books-metadata", EntityKind.Book, "First", sharedIdentity);
        var second = Node("book:second", "books-metadata", EntityKind.Book, "Second", sharedIdentity);
        var proposal = Node("author:one", "books-metadata", EntityKind.Person, "Author", rootIdentity, first, second);
        var review = Review(
            "books-metadata",
            RequestMediaKind.Author,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, rootIdentity),
                Target(first, RequestMediaKind.Book, sharedIdentity),
                Target(second, RequestMediaKind.Book, sharedIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, monitors, _) = ReviewedService(proposal, reviews);

        await Assert.ThrowsAsync<RequestCommitValidationException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Author,
                "books-metadata",
                rootIdentity,
                review.Revision,
                [first.ProposalId]),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Empty(writer.Ensured);
        Assert.Empty(acquisitions.Created);
        Assert.Empty(monitors.EntityMonitors);
    }

    [Fact]
    public async Task ReviewedCommitAllowsSameExternalIdentityAcrossDifferentEntityKinds() {
        var sharedIdentity = new ExternalIdentity("shared", "Item:1");
        var book = Node("book:one", "books-metadata", EntityKind.Book, "Book", sharedIdentity);
        var proposal = Node("author:one", "books-metadata", EntityKind.Person, "Author", sharedIdentity, book);
        var review = Review(
            "books-metadata",
            RequestMediaKind.Author,
            sharedIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, sharedIdentity),
                Target(book, RequestMediaKind.Book, sharedIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Author,
                "books-metadata",
                sharedIdentity,
                review.Revision,
                [book.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Contains(writer.Ensured, call => call.Kind == EntityKind.BookAuthor);
        Assert.Contains(writer.Ensured, call => call.Kind == EntityKind.Book);
        Assert.Single(acquisitions.Created);
    }

    [Fact]
    public async Task ReviewedAuthorDoesNotNestSiblingVolumesUnderSelectedBook() {
        var rootIdentity = new ExternalIdentity("authors", "A1");
        var bookIdentity = new ExternalIdentity("works", "W1");
        var volumeIdentity = new ExternalIdentity("works", "V2");
        var volume = Node("volume:2", "books-metadata", EntityKind.Book, "Volume Two", volumeIdentity);
        var book = Node("book:1", "books-metadata", EntityKind.Book, "Volume One", bookIdentity, volume);
        var proposal = Node("author:1", "books-metadata", EntityKind.Person, "Author", rootIdentity, book);
        var review = Review(
            "books-metadata",
            RequestMediaKind.Author,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Author, rootIdentity),
                Target(book, RequestMediaKind.Book, bookIdentity),
                Target(volume, RequestMediaKind.Book, volumeIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Author,
                "books-metadata",
                rootIdentity,
                review.Revision,
                [book.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Single(writer.Ensured, call => call.Kind == EntityKind.Book);
        Assert.DoesNotContain(writer.Ensured, call => call.ItemId == volumeIdentity.Value);
        Assert.Single(acquisitions.Created);
        Assert.Single(reviews.ReviewCalls);
    }

    [Fact]
    public async Task ReviewedArtistCommitsVisibleAlbumsWithoutSynchronouslyHydratingTracks() {
        var pluginId = "musicbrainz";
        var artistIdentity = new ExternalIdentity("musicbrainzartist", "Artist:One");
        var albumIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:One");
        var album = Node(
            "album:one",
            pluginId,
            EntityKind.AudioLibrary,
            "First Album",
            albumIdentity);
        var artist = Node(
            "artist:one",
            pluginId,
            EntityKind.MusicArtist,
            "Divide Music",
            artistIdentity,
            album);
        var review = Review(
            pluginId,
            RequestMediaKind.Artist,
            artistIdentity,
            artist,
            [
                Target(artist, RequestMediaKind.Artist, artistIdentity),
                Target(album, RequestMediaKind.Album, albumIdentity)
            ]);
        var reviews = new FakeReviewSource(request =>
            request.Kind == RequestMediaKind.Artist ? review : null);
        var (service, writer, acquisitions, _, _) = ReviewedService(artist, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Artist,
                pluginId,
                artistIdentity,
                review.Revision,
                [album.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Single(reviews.ReviewCalls);
        Assert.Equal(RequestMediaKind.Artist, reviews.ReviewCalls[0].Kind);
        Assert.Single(writer.Ensured, call => call.Kind == EntityKind.MusicArtist);
        Assert.Single(writer.Ensured, call => call.Kind == EntityKind.AudioLibrary);
        Assert.DoesNotContain(writer.Ensured, call => call.Kind == EntityKind.AudioTrack);
        Assert.Single(acquisitions.Created);
    }

    [Fact]
    public async Task ReviewedArtistRecordsAlbumMonitoringBeforeDeferredAcquisitions() {
        var pluginId = "musicbrainz";
        var artistIdentity = new ExternalIdentity("musicbrainzartist", "Artist:One");
        var firstIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:One");
        var secondIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:Two");
        var first = Node("album:one", pluginId, EntityKind.AudioLibrary, "First Album", firstIdentity) with {
            Images = [new ImageCandidate("cover", "https://images.test/first.jpg", pluginId, 1, null, 500, 500)]
        };
        var second = Node("album:two", pluginId, EntityKind.AudioLibrary, "Second Album", secondIdentity) with {
            Images = [new ImageCandidate("cover", "https://images.test/second.jpg", pluginId, 1, null, 500, 500)]
        };
        var artist = Node(
            "artist:one",
            pluginId,
            EntityKind.MusicArtist,
            "Divide Music",
            artistIdentity,
            first,
            second);
        var review = Review(
            pluginId,
            RequestMediaKind.Artist,
            artistIdentity,
            artist,
            [
                Target(artist, RequestMediaKind.Artist, artistIdentity),
                Target(first, RequestMediaKind.Album, firstIdentity),
                Target(second, RequestMediaKind.Album, secondIdentity)
            ]);
        var fanout = new FakeRequestAcquisitionFanoutScheduler();
        var (service, writer, acquisitions, monitors, _) = ReviewedService(
            artist,
            new FakeReviewSource(_ => review),
            fanout);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Artist,
                pluginId,
                artistIdentity,
                review.Revision,
                [first.ProposalId, second.ProposalId]),
            hideNsfw: true,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Empty(acquisitions.Created);
        Assert.All(response.Items, item => {
            Assert.Equal(RequestCommitOutcome.Requested, item.Outcome);
            Assert.Null(item.AcquisitionId);
        });
        Assert.Equal(
            response.Items.Select(item => item.EntityId!.Value).Append(response.ContainerEntityId!.Value).ToHashSet(),
            monitors.EntityMonitors.ToHashSet());
        Assert.All(
            response.Items.Select(item => item.EntityId!.Value),
            entityId => Assert.Equal(1, monitors.EntityMonitors.Count(candidate => candidate == entityId)));
        var scheduled = Assert.Single(fanout.Calls);
        Assert.Equal(response.ContainerEntityId, scheduled.ContainerEntityId);
        Assert.Equal(EntityKind.MusicArtist, scheduled.ContainerKind);
        Assert.Equal("Divide Music", scheduled.ContainerTitle);
        Assert.Equal(response.Items.Select(item => item.EntityId!.Value).ToHashSet(), scheduled.ChildEntityIds.ToHashSet());
        Assert.True(scheduled.HideNsfw);
        Assert.Empty(writer.Applied);
        var applied = Assert.Single(writer.DeferredArtworkApplied);
        var appliedAlbums = applied.Proposal.Children
            .Where(child => child.TargetKind == EntityKind.AudioLibrary)
            .ToArray();
        Assert.Equal(2, appliedAlbums.Length);
        Assert.All(appliedAlbums, child => Assert.NotNull(child.TargetEntityId));
        Assert.Equal(
            ["https://images.test/first.jpg", "https://images.test/second.jpg"],
            appliedAlbums.SelectMany(child => child.Images).Select(image => image.Url).ToArray());
        Assert.Equal(3, writer.ProviderIdentityBindings.Count);
    }

    [Fact]
    public async Task ReviewedArtistRepeatBatchesAlreadyRequestedAlbumsWithoutPerAlbumLifecycleWork() {
        var pluginId = "musicbrainz";
        var artistIdentity = new ExternalIdentity("musicbrainzartist", "Artist:One");
        var firstIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:One");
        var secondIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:Two");
        var first = Node("album:one", pluginId, EntityKind.AudioLibrary, "First Album", firstIdentity);
        var second = Node("album:two", pluginId, EntityKind.AudioLibrary, "Second Album", secondIdentity);
        var artist = Node(
            "artist:one",
            pluginId,
            EntityKind.MusicArtist,
            "Divide Music",
            artistIdentity,
            first,
            second);
        var review = Review(
            pluginId,
            RequestMediaKind.Artist,
            artistIdentity,
            artist,
            [
                Target(artist, RequestMediaKind.Artist, artistIdentity),
                Target(first, RequestMediaKind.Album, firstIdentity),
                Target(second, RequestMediaKind.Album, secondIdentity)
            ]);
        var fanout = new FakeRequestAcquisitionFanoutScheduler();
        var (service, writer, acquisitions, monitors, suppressions) = ReviewedService(
            artist,
            new FakeReviewSource(_ => review),
            fanout);
        writer.ExistingWanted.UnionWith([
            artistIdentity.Value,
            firstIdentity.Value,
            secondIdentity.Value
        ]);
        acquisitions.EntitiesWithAcquisitions.UnionWith([
            FakeWantedEntityWriter.EntityIdFor(firstIdentity.Value),
            FakeWantedEntityWriter.EntityIdFor(secondIdentity.Value)
        ]);
        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Artist,
                pluginId,
                artistIdentity,
                review.Revision,
                [first.ProposalId, second.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.All(response.Items, item => {
            Assert.Equal(RequestCommitOutcome.AlreadyRequested, item.Outcome);
            Assert.Null(item.AcquisitionId);
        });
        Assert.Empty(acquisitions.Created);
        var scheduled = Assert.Single(fanout.Calls);
        Assert.Equal(response.Items.Select(item => item.EntityId!.Value).ToHashSet(), scheduled.ChildEntityIds.ToHashSet());
        Assert.Empty(writer.Applied);
        var appliedReview = Assert.Single(writer.DeferredArtworkApplied);
        Assert.Equal(
            response.Items.Select(item => item.EntityId!.Value).ToHashSet(),
            appliedReview.Proposal.Children.Select(child => child.TargetEntityId!.Value).ToHashSet());
        Assert.Equal(3, writer.ProviderIdentityBindings.Count);
        Assert.Equal([response.ContainerEntityId!.Value], monitors.EntityLifecycleMutationIds);
        Assert.Equal(2, suppressions.Cleared.Distinct().Count());
    }

    [Fact]
    public async Task ReviewedSeriesHydratesEpisodePhantomsThroughSamePluginAndPerNodeIdentities() {
        var pluginId = "series-metadata";
        var seriesIdentity = new ExternalIdentity("tmdb", "Series:One");
        var seasonIdentity = new ExternalIdentity("tvdb", "Season:One");
        var episodeIdentity = new ExternalIdentity("episode-db", "Episode:One");
        var matchedLocalSeasonId = Guid.NewGuid();
        var seasonShell = Node(
            "season:one",
            pluginId,
            EntityKind.VideoSeason,
            "Season 1",
            seasonIdentity,
            new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 }) with {
                TargetEntityId = matchedLocalSeasonId
            };
        var series = Node("series:one", pluginId, EntityKind.VideoSeries, "Series", seriesIdentity, seasonShell);
        var episode = Node(
            "episode:one",
            pluginId,
            EntityKind.VideoEpisode,
            "Pilot",
            episodeIdentity,
            new Dictionary<string, int> { [EntityPositionCodes.Episode] = 1 });
        var hydratedSeason = Node(
            seasonShell.ProposalId,
            pluginId,
            EntityKind.VideoSeason,
            "Season 1",
            seasonIdentity,
            new Dictionary<string, int> { [EntityPositionCodes.Season] = 1 },
            episode) with { TargetEntityId = matchedLocalSeasonId };
        var submittedSeries = series with { Children = [hydratedSeason] };
        var submittedReview = Review(
            pluginId,
            RequestMediaKind.Series,
            seriesIdentity,
            submittedSeries,
            [
                Target(submittedSeries, RequestMediaKind.Series, seriesIdentity),
                Target(hydratedSeason, RequestMediaKind.Season, seasonIdentity, position: 1),
                Target(episode, RequestMediaKind.Episode, episodeIdentity, position: 1)
            ]);
        var reviews = new FakeReviewSource(_ => throw new InvalidOperationException("Provider review must not run."));
        var fanout = new FakeRequestAcquisitionFanoutScheduler();
        var (service, writer, acquisitions, _, _) = ReviewedService(submittedSeries, reviews, fanout);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                pluginId,
                seriesIdentity,
                submittedReview.Revision,
                [seasonShell.ProposalId],
                Review: submittedReview,
                Proposal: submittedSeries,
                SelectedFields: ["title"],
                SelectedImages: new Dictionary<string, string?>()),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.Empty(acquisitions.Created);
        Assert.Null(Assert.Single(response.Items).AcquisitionId);
        var scheduled = Assert.Single(fanout.Calls);
        Assert.Equal(response.ContainerEntityId, scheduled.ContainerEntityId);
        Assert.Equal([Assert.Single(response.Items).EntityId!.Value], scheduled.ChildEntityIds);
        Assert.False(scheduled.HydrateChildren);
        Assert.NotNull(scheduled.ReviewedProposal);
        var scheduledReview = scheduled.ReviewedProposal;
        Assert.Equal(response.ContainerEntityId, scheduledReview.TargetEntityId);
        var scheduledSeason = Assert.Single(scheduledReview.Children);
        Assert.Equal(
            FakeWantedEntityWriter.EntityIdFor("Episode:One"),
            Assert.Single(scheduledSeason.Children).TargetEntityId);
        var seasonRequest = Assert.Single(
            writer.EnsuredChildren,
            request => request.Kind == EntityKind.VideoSeason);
        Assert.Equal(matchedLocalSeasonId, seasonRequest.PreferredEntityId);
        Assert.Equal(1, seasonRequest.SiblingNumber);
        var episodeBatchRequest = Assert.Single(
            writer.EnsuredChildren,
            request => request.Kind == EntityKind.VideoEpisode);
        Assert.Equal("episode-db", episodeBatchRequest.Identity.Namespace);
        Assert.Equal("Episode:One", episodeBatchRequest.Identity.Value);
        Assert.Equal(1, episodeBatchRequest.SiblingNumber);
        var episodeCall = Assert.Single(writer.Ensured, call => call.Kind == EntityKind.VideoEpisode);
        Assert.Equal("episode-db", episodeCall.IdentityNamespace);
        Assert.Equal("Episode:One", episodeCall.ItemId);
        Assert.Equal(FakeWantedEntityWriter.EntityIdFor("Season:One"), episodeCall.ParentEntityId);
        var appliedRoot = Assert.Single(
            writer.DeferredArtworkApplied,
            call => call.EntityId == FakeWantedEntityWriter.EntityIdFor("Series:One"));
        var appliedSeason = Assert.Single(appliedRoot.Proposal.Children);
        Assert.DoesNotContain(
            appliedSeason.Children,
            child => !child.TargetKind.IsRelationship());
        Assert.DoesNotContain(
            writer.DeferredArtworkApplied,
            call => call.EntityId == FakeWantedEntityWriter.EntityIdFor("Season:One"));
        Assert.DoesNotContain(
            writer.Applied,
            call => call.EntityId == FakeWantedEntityWriter.EntityIdFor("Season:One"));
        Assert.Empty(reviews.ReviewCalls);
    }

    [Fact]
    public async Task BackgroundChildHydrationMaterializesAlbumTracksThroughItsPersistedPluginRoute() {
        var pluginId = "musicbrainz";
        var albumIdentity = new ExternalIdentity("musicbrainzreleasegroup", "Album:Hydrate");
        var firstTrackIdentity = new ExternalIdentity("musicbrainzrecording", "Track:One");
        var secondTrackIdentity = new ExternalIdentity("musicbrainzrecording", "Track:Two");
        var firstTrack = Node(
            "track:one",
            pluginId,
            EntityKind.AudioTrack,
            "First Track",
            firstTrackIdentity);
        var secondTrack = Node(
            "track:two",
            pluginId,
            EntityKind.AudioTrack,
            "Second Track",
            secondTrackIdentity);
        var album = Node(
            "album:hydrate",
            pluginId,
            EntityKind.AudioLibrary,
            "Hydrated Album",
            albumIdentity,
            firstTrack,
            secondTrack);
        var proposals = new FakeProposalSource(album) { FreshProposal = album };
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var suppressions = new FakeSuppressionStore();
        var service = new RequestCommitService(
            proposals,
            new NullReviewSource(),
            writer,
            acquisitions,
            monitors,
            suppressions,
            new FakeEntityGiveUpService(writer));
        var albumEntityId = FakeWantedEntityWriter.EntityIdFor(albumIdentity.Value);
        writer.Containers[albumEntityId] = new MonitorableEntity(
            albumEntityId,
            EntityKind.AudioLibrary,
            "Hydrated Album",
            [albumIdentity],
            ProviderIdentity: new PluginIdentityRoute(pluginId, albumIdentity));

        var result = await service.HydrateAsync(
            albumEntityId,
            hideNsfw: true,
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.True(result.Hydrated);
        Assert.Equal(
            new PluginIdentityRoute(pluginId, albumIdentity),
            Assert.Single(proposals.FreshExactRoutes));
        var tracks = writer.Ensured.Where(call => call.Kind == EntityKind.AudioTrack).ToArray();
        Assert.Equal(["Track:One", "Track:Two"], tracks.Select(call => call.ItemId).ToArray());
        Assert.All(tracks, call => Assert.Equal(albumEntityId, call.ParentEntityId));
        Assert.Contains(writer.Applied, call =>
            call.EntityId == albumEntityId && call.Proposal.Children.Count == 2);
    }

    [Fact]
    public async Task ReviewedSeriesDescendantLookupFailureLeavesNoPartialWrites() {
        var pluginId = "series-metadata";
        var seriesIdentity = new ExternalIdentity("tmdb", "Series:Preflight");
        var seasonIdentity = new ExternalIdentity("tvdb", "Season:Preflight");
        var season = Node("season:preflight", pluginId, EntityKind.VideoSeason, "Season 1", seasonIdentity);
        var series = Node("series:preflight", pluginId, EntityKind.VideoSeries, "Series", seriesIdentity, season);
        var seriesReview = Review(
            pluginId,
            RequestMediaKind.Series,
            seriesIdentity,
            series,
            [
                Target(series, RequestMediaKind.Series, seriesIdentity),
                Target(season, RequestMediaKind.Season, seasonIdentity)
            ]);
        var reviews = new FakeReviewSource(request =>
            request.Kind == RequestMediaKind.Series ? seriesReview : null);
        var (service, writer, acquisitions, monitors, suppressions) = ReviewedService(series, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                pluginId,
                seriesIdentity,
                seriesReview.Revision,
                [season.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.Null(response);
        Assert.Equal(2, reviews.ReviewCalls.Count);
        Assert.Empty(writer.Ensured);
        Assert.Empty(writer.Applied);
        Assert.Empty(acquisitions.Created);
        Assert.Empty(monitors.EntityMonitors);
        Assert.Empty(monitors.AcquisitionMonitors);
        Assert.Empty(suppressions.Cleared);
    }

    [Fact]
    public async Task ReviewedFuturePresetCreatesContainerMonitorWithoutAcquisitions() {
        var rootIdentity = new ExternalIdentity("tmdb", "Series:Future");
        var seasonIdentity = new ExternalIdentity("tmdb", "Series:Future:S1");
        var season = Node("season:1", "series-metadata", EntityKind.VideoSeason, "Season 1", seasonIdentity);
        var proposal = Node("series:future", "series-metadata", EntityKind.VideoSeries, "Series", rootIdentity, season);
        var review = Review(
            "series-metadata",
            RequestMediaKind.Series,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Series, rootIdentity),
                Target(season, RequestMediaKind.Season, seasonIdentity, position: 1)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, monitors, _) = ReviewedService(proposal, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "series-metadata",
                rootIdentity,
                review.Revision,
                SelectedProposalIds: [],
                Preset: MonitorPreset.Future),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response!.ContainerEntityId);
        Assert.Single(writer.Ensured, call => call.Kind == EntityKind.VideoSeries);
        Assert.DoesNotContain(writer.Ensured, call => call.Kind == EntityKind.VideoSeason);
        Assert.Empty(acquisitions.Created);
        Assert.Equal(MonitorPreset.Future, Assert.Single(monitors.EntityMonitorPresets));
    }

    [Theory]
    [InlineData(MonitorPreset.All)]
    [InlineData(MonitorPreset.Missing)]
    [InlineData(MonitorPreset.None)]
    public async Task ReviewedContainerWithNothingToRequestIsRejectedUnlessFollowingFutureItems(MonitorPreset preset) {
        var rootIdentity = new ExternalIdentity("tmdb", "Series:Empty");
        var proposal = Node("series:empty", "series-metadata", EntityKind.VideoSeries, "Series", rootIdentity);
        var review = Review(
            "series-metadata",
            RequestMediaKind.Series,
            rootIdentity,
            proposal,
            [Target(proposal, RequestMediaKind.Series, rootIdentity)]);
        var (service, writer, acquisitions, monitors, _) = ReviewedService(proposal, new FakeReviewSource(_ => review));

        await Assert.ThrowsAsync<RequestCommitValidationException>(() => service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "series-metadata",
                rootIdentity,
                review.Revision,
                SelectedProposalIds: [],
                Preset: preset),
            hideNsfw: false,
            CancellationToken.None));

        Assert.Empty(writer.Ensured);
        Assert.Empty(acquisitions.Created);
        Assert.Empty(monitors.EntityMonitors);
    }

    [Fact]
    public async Task ReviewedComicSeriesCommitsVolumesAndDirectInstallmentsWithoutInventingAVolume() {
        const string pluginId = "mangadex";
        var seriesIdentity = new ExternalIdentity("mangadex", "series-1");
        var volumeIdentity = new ExternalIdentity("mangadexvolume", "series-1:volume:4");
        var chapterIdentity = new ExternalIdentity("mangadexchapter", "chapter-83");
        var volume = Node(
            "comic-volume:4",
            pluginId,
            EntityKind.ComicVolume,
            "Volume 4",
            volumeIdentity,
            new Dictionary<string, int> { [EntityPositionCodes.Volume] = 4 });
        var chapter = Node(
            "comic-chapter:83",
            pluginId,
            EntityKind.ComicInstallment,
            "Chapter 83",
            chapterIdentity,
            new Dictionary<string, int> { [EntityPositionCodes.Chapter] = 83 });
        var series = Node(
            "comic-series:1",
            pluginId,
            EntityKind.ComicSeries,
            "Witch Hat Atelier",
            seriesIdentity,
            volume,
            chapter);
        var seriesReview = Review(
            pluginId,
            RequestMediaKind.ComicSeries,
            seriesIdentity,
            series,
            [
                Target(series, RequestMediaKind.ComicSeries, seriesIdentity),
                Target(volume, RequestMediaKind.ComicVolume, volumeIdentity, position: 4),
                Target(chapter, RequestMediaKind.ComicInstallment, chapterIdentity, position: 83)
            ]);
        var volumeReview = Review(
            pluginId,
            RequestMediaKind.ComicVolume,
            volumeIdentity,
            volume,
            [Target(volume, RequestMediaKind.ComicVolume, volumeIdentity, position: 4)]);
        var reviews = new FakeReviewSource(request => request.Kind switch {
            RequestMediaKind.ComicSeries => seriesReview,
            RequestMediaKind.ComicVolume => volumeReview,
            _ => null
        });
        var (service, writer, acquisitions, _, _) = ReviewedService(series, reviews);

        var response = await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.ComicSeries,
                pluginId,
                seriesIdentity,
                seriesReview.Revision,
                [volume.ProposalId, chapter.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        Assert.NotNull(response);
        var seriesId = FakeWantedEntityWriter.EntityIdFor(seriesIdentity.Value);
        Assert.Contains(writer.Ensured, call =>
            call.Kind == EntityKind.ComicVolume && call.ParentEntityId == seriesId);
        Assert.Contains(writer.Ensured, call =>
            call.Kind == EntityKind.ComicInstallment && call.ParentEntityId == seriesId);
        Assert.Collection(
            acquisitions.Created,
            collected => {
                Assert.Equal(EntityKind.ComicVolume, collected.Kind);
                Assert.Equal("Witch Hat Atelier", collected.Series);
                Assert.Equal(4, collected.VolumeNumber);
            },
            uncollected => {
                Assert.Equal(EntityKind.ComicInstallment, uncollected.Kind);
                Assert.Equal("Witch Hat Atelier", uncollected.Series);
                Assert.Null(uncollected.VolumeNumber);
            });
    }

    [Fact]
    public async Task ReviewedBookVolumeSelectionCreatesStandaloneWantedVolume() {
        var rootIdentity = new ExternalIdentity("openlibrary", "series:1");
        var volumeIdentity = new ExternalIdentity("openlibrary-work", "OL:Work:2");
        var volume = Node("volume:Two", "books-metadata", EntityKind.Book, "Volume Two", volumeIdentity);
        var proposal = Node("series:1", "books-metadata", EntityKind.Book, "Series", rootIdentity, volume);
        var review = Review(
            "books-metadata",
            RequestMediaKind.Book,
            rootIdentity,
            proposal,
            [
                Target(proposal, RequestMediaKind.Book, rootIdentity),
                Target(volume, RequestMediaKind.Book, volumeIdentity)
            ]);
        var reviews = new FakeReviewSource(_ => review);
        var (service, writer, acquisitions, _, _) = ReviewedService(proposal, reviews);

        await service.CommitReviewedAsync(
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Book,
                "books-metadata",
                rootIdentity,
                review.Revision,
                [volume.ProposalId]),
            hideNsfw: false,
            CancellationToken.None);

        var wantedVolume = Assert.Single(writer.Ensured);
        Assert.Null(wantedVolume.ParentEntityId);
        Assert.Equal("openlibrary-work", wantedVolume.IdentityNamespace);
        Assert.Equal("OL:Work:2", wantedVolume.ItemId);
        Assert.Equal("openlibrary-work", Assert.Single(acquisitions.Created).IdentityNamespace);
    }

    [Fact]
    public async Task MalformedOrUnresolvableExternalIdsReturnNull() {
        var (service, _, _) = Service(Leaf(EntityKind.Book, "Book", "W1"));

        Assert.Null(await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Book, "missing-separator", []), hideNsfw: false, CancellationToken.None));
        Assert.Null(await service.CommitAsync(
            new RequestCommitRequest(RequestMediaKind.Book, $"{Provider}:W404", []), hideNsfw: false, CancellationToken.None));
    }

    [Fact]
    public async Task GraphAcquisitionDerivesCreatorAndSeriesFromDefinitionOwnedAncestorRoles() {
        var (service, writer, acquisitions, _, _, _) = ServiceWithSuppressions(Leaf(EntityKind.Book, "Unused", "U1"));

        var authorId = Guid.NewGuid();
        var bookId = Guid.NewGuid();
        writer.Containers[bookId] = MonitoredContainer(
            bookId,
            EntityKind.Book,
            "Book",
            new ExternalIdentity(Provider, "B1")) with { ParentEntityId = authorId };
        writer.Containers[authorId] = new MonitorableEntity(
            authorId,
            EntityKind.BookAuthor,
            "Author",
            []);

        var artistId = Guid.NewGuid();
        var albumId = Guid.NewGuid();
        var trackId = Guid.NewGuid();
        writer.Containers[trackId] = MonitoredContainer(
            trackId,
            EntityKind.AudioTrack,
            "Track",
            new ExternalIdentity(Provider, "T1")) with { ParentEntityId = albumId };
        writer.Containers[albumId] = new MonitorableEntity(
            albumId,
            EntityKind.AudioLibrary,
            "Album",
            [],
            ParentEntityId: artistId);
        writer.Containers[artistId] = new MonitorableEntity(
            artistId,
            EntityKind.MusicArtist,
            "Artist",
            []);

        var seriesId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var episodeId = Guid.NewGuid();
        writer.Containers[episodeId] = MonitoredContainer(
            episodeId,
            EntityKind.VideoEpisode,
            "Episode",
            new ExternalIdentity(Provider, "E1")) with { ParentEntityId = seasonId };
        writer.Containers[seasonId] = new MonitorableEntity(
            seasonId,
            EntityKind.VideoSeason,
            "Season 1",
            [],
            ParentEntityId: seriesId);
        writer.Containers[seriesId] = new MonitorableEntity(
            seriesId,
            EntityKind.VideoSeries,
            "Series",
            []);

        await service.RequestEntityFromGraphAsync(
            bookId,
            hideNsfw: false,
            CancellationToken.None,
            bookRendition: BookRendition.Audiobook);
        await service.RequestEntityFromGraphAsync(trackId, hideNsfw: false, CancellationToken.None);
        await service.RequestEntityFromGraphAsync(episodeId, hideNsfw: false, CancellationToken.None);

        Assert.Collection(
            acquisitions.Created,
            book => {
                Assert.Equal(EntityKind.Book, book.Kind);
                Assert.Equal("Author", book.Author);
                Assert.Null(book.Series);
                Assert.Equal(BookRendition.Audiobook, book.BookRendition);
            },
            track => {
                Assert.Equal(EntityKind.AudioTrack, track.Kind);
                Assert.Equal("Artist", track.Author);
                Assert.Equal("Album", track.Series);
            },
            episode => {
                Assert.Equal(EntityKind.VideoEpisode, episode.Kind);
                Assert.Null(episode.Author);
                Assert.Equal("Series", episode.Series);
        });
    }

    [Fact]
    public async Task UnreleasedSeasonStartsEpisodeAcquisitionsInsteadOfAnImpossiblePackSearch() {
        var seasonId = Guid.NewGuid();
        var airedEpisodeId = Guid.NewGuid();
        var futureEpisodeId = Guid.NewGuid();
        var seriesId = Guid.NewGuid();
        var proposal = Leaf(EntityKind.VideoSeason, "Season 4", "S4");
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var service = new RequestCommitService(
            new FakeProposalSource(proposal),
            new NullReviewSource(),
            writer,
            acquisitions,
            monitors,
            new FakeSuppressionStore(),
            new FakeEntityGiveUpService(writer),
            releaseTiming: new FixedReleaseTimingService(new AcquisitionReleaseTimingDecision(
                false,
                EntityDateType.Air,
                SearchNotBefore: new DateOnly(2026, 9, 1),
                PreferChildAcquisitions: true)));
        writer.Containers[seasonId] = MonitoredContainer(
            seasonId,
            EntityKind.VideoSeason,
            "Season 4",
            new ExternalIdentity(Provider, "S4")) with { ParentEntityId = seriesId };
        writer.Containers[airedEpisodeId] = MonitoredContainer(
            airedEpisodeId,
            EntityKind.VideoEpisode,
            "Episode 1",
            new ExternalIdentity(Provider, "S4E1")) with { ParentEntityId = seasonId };
        writer.Containers[futureEpisodeId] = MonitoredContainer(
            futureEpisodeId,
            EntityKind.VideoEpisode,
            "Episode 2",
            new ExternalIdentity(Provider, "S4E2")) with { ParentEntityId = seasonId };
        writer.Containers[seriesId] = new MonitorableEntity(
            seriesId,
            EntityKind.VideoSeries,
            "Ted Lasso",
            []);
        writer.WantedChildren[seasonId] = [airedEpisodeId, futureEpisodeId];

        var response = await service.RequestEntityFromGraphAsync(
            seasonId,
            hideNsfw: false,
            CancellationToken.None,
            hydrateChildren: false);

        Assert.NotNull(response);
        Assert.Equal(2, response.Items.Count);
        Assert.All(acquisitions.Created, request => Assert.Equal(EntityKind.VideoEpisode, request.Kind));
        Assert.Equal(
            ["S4E1", "S4E2"],
            acquisitions.Created.Select(request => request.IdentityValue!).ToArray());
        Assert.DoesNotContain(acquisitions.Created, request => request.Kind == EntityKind.VideoSeason);
    }

    private static (RequestCommitService Service, FakeWantedEntityWriter Writer, FakeAcquisitionRequestService Acquisitions, FakeMonitorStore Monitors) ServiceWithMonitors(
        EntityMetadataProposal proposal) {
        var (service, writer, acquisitions, monitors, _, _) = ServiceWithSuppressions(proposal);
        return (service, writer, acquisitions, monitors);
    }

    private static (RequestCommitService Service, FakeWantedEntityWriter Writer, FakeAcquisitionRequestService Acquisitions, FakeMonitorStore Monitors, FakeSuppressionStore Suppressions, FakeEntityGiveUpService GiveUp) ServiceWithSuppressions(
        EntityMetadataProposal proposal) {
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var suppressions = new FakeSuppressionStore();
        var giveUp = new FakeEntityGiveUpService(writer);
        var proposals = new FakeProposalSource(proposal);
        var service = new RequestCommitService(proposals, new NullReviewSource(), writer, acquisitions, monitors, suppressions, giveUp);
        return (service, writer, acquisitions, monitors, suppressions, giveUp);
    }

    private static (RequestCommitService Service, FakeWantedEntityWriter Writer, FakeAcquisitionRequestService Acquisitions, FakeMonitorStore Monitors, FakeSuppressionStore Suppressions) ReviewedService(
        EntityMetadataProposal proposal,
        FakeReviewSource reviews,
        IRequestAcquisitionFanoutScheduler? fanout = null) {
        var writer = new FakeWantedEntityWriter();
        var acquisitions = new FakeAcquisitionRequestService();
        var monitors = new FakeMonitorStore();
        var suppressions = new FakeSuppressionStore();
        var service = new RequestCommitService(
            new FakeProposalSource(proposal),
            reviews,
            writer,
            acquisitions,
            monitors,
            suppressions,
            new FakeEntityGiveUpService(writer),
            fanout);
        return (service, writer, acquisitions, monitors, suppressions);
    }

    private static (RequestCommitService Service, FakeWantedEntityWriter Writer, FakeAcquisitionRequestService Acquisitions) Service(
        EntityMetadataProposal proposal) {
        var (service, writer, acquisitions, _) = ServiceWithMonitors(proposal);
        return (service, writer, acquisitions);
    }

    private static MonitorableEntity MonitoredContainer(
        Guid entityId,
        EntityKind kind,
        string title,
        ExternalIdentity identity,
        string? pluginId = null) =>
        new(
            entityId,
            kind,
            title,
            [identity],
            ProviderIdentity: new PluginIdentityRoute(pluginId ?? Provider, identity));

    private static EntityMetadataProposal Container(EntityKind kind, string title, string itemId, params EntityMetadataProposal[] works) =>
        new($"p-{itemId}", Provider, kind, null, null, Patch(title, itemId), [], works, [], null, []);

    private static EntityMetadataProposal Leaf(EntityKind kind, string title, string workId) =>
        new($"p-{workId}", Provider, kind, null, null, Patch(title, workId), [], [], [], null, []);

    private static EntityMetadataPatch Patch(string title, string workId, IReadOnlyDictionary<string, int>? positions = null) =>
        new(title, null, new Dictionary<string, string> { [Provider] = workId }, [], [], null, [],
            new Dictionary<string, string>(), new Dictionary<string, int>(), positions ?? new Dictionary<string, int>(), null);

    private static EntityMetadataProposal Node(
        string proposalId,
        string pluginId,
        EntityKind kind,
        string title,
        ExternalIdentity identity,
        params EntityMetadataProposal[] children) =>
        Node(proposalId, pluginId, kind, title, identity, new Dictionary<string, int>(), children);

    private static EntityMetadataProposal Node(
        string proposalId,
        string pluginId,
        EntityKind kind,
        string title,
        ExternalIdentity identity,
        IReadOnlyDictionary<string, int> positions,
        params EntityMetadataProposal[] children) =>
        new(
            proposalId,
            pluginId,
            kind,
            1,
            "external-id",
            new EntityMetadataPatch(
                title,
                null,
                new Dictionary<string, string> { [identity.Namespace] = identity.Value },
                [],
                [],
                null,
                [],
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                positions,
                null),
            [],
            children,
            [],
            null,
            []);

    private static RequestReviewTarget Target(
        EntityMetadataProposal proposal,
        RequestMediaKind kind,
        ExternalIdentity identity,
        EntityKind? entityKind = null,
        int? position = null) =>
        new(
            proposal.ProposalId,
            kind,
            entityKind ?? proposal.TargetKind,
            identity,
            Requestable: true,
            Position: position);

    private static RequestReviewResponse Review(
        string pluginId,
        RequestMediaKind kind,
        ExternalIdentity rootIdentity,
        EntityMetadataProposal proposal,
        IReadOnlyList<RequestReviewTarget> targets) =>
        new(
            pluginId,
            rootIdentity,
            proposal.TargetKind,
            kind,
            proposal,
            RequestProposalRevision.Compute(proposal),
            targets);

    private static EntityMetadataProposal Rekey(
        EntityMetadataProposal proposal,
        string identityNamespace,
        string pluginId) {
        var externalIds = proposal.Patch.ExternalIds.Values
            .Take(1)
            .ToDictionary(_ => identityNamespace, value => value, StringComparer.Ordinal);
        return proposal with {
            Provider = pluginId,
            Patch = proposal.Patch with { ExternalIds = externalIds },
            Children = proposal.Children.Select(child => Rekey(child, identityNamespace, pluginId)).ToArray()
        };
    }

    /// <summary>Resolves any node of the proposal tree by its provider item id — the shape of a plugin's per-item lookups.</summary>
    private sealed class FakeProposalSource(EntityMetadataProposal proposal) : IPluginRequestProposalSource {
        public List<PluginIdentityRoute> ExactRoutes { get; } = [];
        public List<PluginIdentityRoute> FreshExactRoutes { get; } = [];
        public List<ExternalIdentity> IdentityOnlyLookups { get; } = [];
        public Action? AfterResolve { get; set; }
        public string? IdentityOnlyPluginIdOverride { get; set; }
        public EntityMetadataProposal? FreshProposal { get; set; }

        public Task<RequestReviewResponse?> ResolveFreshReviewAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            CancellationToken cancellationToken) {
            FreshExactRoutes.Add(route);
            var resolved = FindByItemId(
                FreshProposal ?? proposal,
                route.Identity.Namespace,
                route.Identity.Value);
            AfterResolve?.Invoke();
            return Task.FromResult(resolved is null
                ? null
                : FreshReview(descriptor, route, resolved));
        }

        public Task<EntityMetadataProposal?> ResolveProposalAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) {
            ExactRoutes.Add(route);
            var resolved = FindByItemId(proposal, route.Identity.Namespace, route.Identity.Value);
            AfterResolve?.Invoke();
            return Task.FromResult(resolved);
        }

        public Task<EntityMetadataProposal?> ResolveFreshProposalAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) {
            FreshExactRoutes.Add(route);
            var resolved = FindByItemId(
                FreshProposal ?? proposal,
                route.Identity.Namespace,
                route.Identity.Value);
            AfterResolve?.Invoke();
            return Task.FromResult(resolved);
        }

        public Task<RoutedRequestProposal?> ResolveProposalAsync(
            RequestKindDescriptor descriptor,
            ExternalIdentity identity,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) {
            IdentityOnlyLookups.Add(identity);
            var resolved = FindByItemId(proposal, identity.Namespace, identity.Value);
            AfterResolve?.Invoke();
            return Task.FromResult(resolved is null
                ? null
                : new RoutedRequestProposal(
                    new PluginIdentityRoute(IdentityOnlyPluginIdOverride ?? resolved.Provider, identity),
                    resolved));
        }

        private static EntityMetadataProposal? FindByItemId(EntityMetadataProposal node, string providerId, string itemId) {
            if (node.Patch?.ExternalIds.GetValueOrDefault(providerId) == itemId) {
                return node;
            }

            foreach (var child in node.Children) {
                if (FindByItemId(child, providerId, itemId) is { } found) {
                    return found;
                }
            }

            return null;
        }

        private static RequestReviewResponse FreshReview(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            EntityMetadataProposal resolved) {
            var targets = new List<RequestReviewTarget>();
            AddTargets(resolved, descriptor, route.Identity, targets);
            return new RequestReviewResponse(
                route.PluginId,
                route.Identity,
                resolved.TargetKind,
                descriptor.Kind,
                resolved,
                RequestProposalRevision.Compute(resolved),
                targets);
        }

        private static void AddTargets(
            EntityMetadataProposal node,
            RequestKindDescriptor descriptor,
            ExternalIdentity identity,
            ICollection<RequestReviewTarget> targets) {
            targets.Add(Target(
                node,
                descriptor.Kind,
                identity,
                node.TargetKind,
                RequestProposalReading.ChildNumberOf(descriptor.Kind, node.Patch!)));
            var childDescriptor = RequestKindRegistry.ChildOf(descriptor);
            if (childDescriptor is null) {
                return;
            }

            foreach (var child in node.Children.Where(candidate => !candidate.TargetKind.IsRelationship())) {
                if (child.Patch is not { } patch) {
                    continue;
                }

                var externalId = patch.ExternalIds.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(externalId.Key) || string.IsNullOrWhiteSpace(externalId.Value)) {
                    continue;
                }

                AddTargets(
                    child,
                    childDescriptor,
                    new ExternalIdentity(externalId.Key, externalId.Value),
                    targets);
            }
        }
    }

    private sealed class NullReviewSource : IPluginRequestReviewSource {
        public Task<RequestReviewResponse?> ReviewAsync(
            RequestReviewRequest request,
            bool hideNsfw,
            CancellationToken cancellationToken) =>
            Task.FromResult<RequestReviewResponse?>(null);

    }

    private sealed class FakeReviewSource(
        Func<RequestReviewRequest, RequestReviewResponse?> resolve) : IPluginRequestReviewSource {
        public List<RequestReviewRequest> ReviewCalls { get; } = [];

        public Task<RequestReviewResponse?> ReviewAsync(
            RequestReviewRequest request,
            bool hideNsfw,
            CancellationToken cancellationToken) {
            ReviewCalls.Add(request);
            return Task.FromResult(resolve(request));
        }

    }

    private sealed class FakeWantedEntityWriter : IWantedEntityWriter {
        public sealed record EnsureCall(
            EntityKind Kind,
            string IdentityNamespace,
            string ItemId,
            string Title,
            Guid? ParentEntityId,
            bool MatchTitleKindWide);
        public sealed record ApplyCall(Guid EntityId, EntityMetadataProposal Proposal);

        public List<EnsureCall> Ensured { get; } = [];
        public List<WantedEntityEnsureRequest> EnsuredChildren { get; } = [];
        public List<ApplyCall> Applied { get; } = [];
        public List<ApplyCall> DeferredArtworkApplied { get; } = [];
        public List<(Guid EntityId, PluginIdentityRoute Route)> ProviderIdentityBindings { get; } = [];
        public bool RejectProviderIdentityBindings { get; set; }
        public HashSet<Guid> RemovedEntityIds { get; } = [];

        /// <summary>Item ids that resolve to an existing entity owning a real file.</summary>
        public HashSet<string> ExistingWithFile { get; } = [];
        public HashSet<(string ItemId, BookRendition Rendition)> OwnedRenditions { get; } = [];

        /// <summary>Item ids that resolve to an existing (fileless) wanted entity.</summary>
        public HashSet<string> ExistingWanted { get; } = [];

        /// <summary>Deterministic entity id per provider item id, so tests can pre-wire acquisition state.</summary>
        public static Guid EntityIdFor(string itemId) =>
            new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(itemId)));

        public Task<WantedEntityResult> EnsureAsync(EntityKind kind, ExternalIdentity identity, string title, Guid? parentEntityId, bool matchTitleKindWide, CancellationToken cancellationToken) {
            Ensured.Add(new EnsureCall(kind, identity.Namespace, identity.Value, title, parentEntityId, matchTitleKindWide));
            var hasFile = ExistingWithFile.Contains(identity.Value);
            var created = !hasFile && !ExistingWanted.Contains(identity.Value);
            return Task.FromResult(new WantedEntityResult(EntityIdFor(identity.Value), created, hasFile));
        }

        public Task<WantedEntityResult> EnsureAsync(
            EntityKind kind,
            ExternalIdentity identity,
            string title,
            Guid? parentEntityId,
            bool matchTitleKindWide,
            CancellationToken cancellationToken,
            BookRendition? bookRendition) {
            Ensured.Add(new EnsureCall(kind, identity.Namespace, identity.Value, title, parentEntityId, matchTitleKindWide));
            var hasFile = ExistingWithFile.Contains(identity.Value);
            var created = !hasFile && !ExistingWanted.Contains(identity.Value);
            var hasExplicitRenditions = OwnedRenditions.Any(owned => owned.ItemId == identity.Value);
            var ownsRequested = bookRendition is null || !hasExplicitRenditions
                ? hasFile
                : OwnedRenditions.Contains((identity.Value, bookRendition.Value));
            return Task.FromResult(new WantedEntityResult(
                EntityIdFor(identity.Value), created, hasFile, ownsRequested));
        }

        public async Task<IReadOnlyList<WantedEntityResult>> EnsureChildrenAsync(
            Guid parentEntityId,
            IReadOnlyList<WantedEntityEnsureRequest> requests,
            CancellationToken cancellationToken) {
            EnsuredChildren.AddRange(requests);
            var results = new List<WantedEntityResult>(requests.Count);
            foreach (var request in requests) {
                results.Add(await EnsureAsync(
                    request.Kind,
                    request.Identity,
                    request.Title,
                    parentEntityId,
                    matchTitleKindWide: false,
                    cancellationToken,
                    request.BookRendition));
            }

            return results;
        }

        public Task ApplyProposalAsync(Guid entityId, EntityMetadataProposal proposal, CancellationToken cancellationToken) {
            Applied.Add(new ApplyCall(entityId, proposal));
            return Task.CompletedTask;
        }

        public Task ApplyProposalWithDeferredArtworkAsync(
            Guid entityId,
            EntityMetadataProposal proposal,
            CancellationToken cancellationToken) {
            DeferredArtworkApplied.Add(new ApplyCall(entityId, proposal));
            return Task.CompletedTask;
        }

        public Task<bool> BindProviderIdentityAsync(
            Guid entityId,
            PluginIdentityRoute route,
            CancellationToken cancellationToken) {
            ProviderIdentityBindings.Add((entityId, route));
            return Task.FromResult(!RejectProviderIdentityBindings);
        }

        public Task<bool> DeleteIfWantedAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        /// <summary>Container refs returned by GetEntityAsync, for sync/entity-request tests.</summary>
        public Dictionary<Guid, MonitorableEntity> Containers { get; } = [];

        /// <summary>Legacy single container slot kept for simple sync tests.</summary>
        public MonitorableEntity? Container { get; set; }

        public Task<MonitorableEntity?> GetEntityAsync(Guid entityId, CancellationToken cancellationToken) {
            if (RemovedEntityIds.Contains(entityId)) {
                return Task.FromResult<MonitorableEntity?>(null);
            }

            if (Containers.TryGetValue(entityId, out var container)) {
                return Task.FromResult<MonitorableEntity?>(container);
            }

            return Task.FromResult(Container?.EntityId == entityId ? Container : null);
        }

        /// <summary>Wanted child ids per parent, for missing-children fallback tests.</summary>
        public Dictionary<Guid, IReadOnlyList<Guid>> WantedChildren { get; } = [];

        public Task<IReadOnlyList<Guid>> ListWantedChildIdsAsync(Guid parentEntityId, EntityKind childKind, CancellationToken cancellationToken) =>
            Task.FromResult(WantedChildren.GetValueOrDefault(parentEntityId, []));

        public Task<IReadOnlyList<Guid>> ListChildIdsAsync(Guid parentEntityId, EntityKind childKind, CancellationToken cancellationToken) =>
            Task.FromResult(WantedChildren.GetValueOrDefault(parentEntityId, []));
    }

    private sealed class FixedReleaseTimingService(AcquisitionReleaseTimingDecision decision)
        : IAcquisitionReleaseTimingService {
        public Task<AcquisitionReleaseTimingDecision> EvaluateAsync(
            Guid? entityId,
            Guid? profileId,
            EntityKind kind,
            CancellationToken cancellationToken) =>
            Task.FromResult(decision);
    }

    private sealed class FakeMonitorStore : Prismedia.Application.Acquisition.IMonitorStore {
        public List<Guid> AcquisitionMonitors { get; } = [];
        public List<Guid> EntityMonitors { get; } = [];
        public List<AcquisitionTargeting?> EntityMonitorTargetings { get; } = [];
        public List<MonitorPreset?> EntityMonitorPresets { get; } = [];
        public AcquisitionTargeting? StoredTargeting { get; set; }
        public AcquisitionTargeting? DirectTargeting { get; set; }
        public Dictionary<BookRendition, AcquisitionTargeting> RenditionTargetings { get; } = [];
        public HashSet<Guid> DirectEntityIds { get; } = [];
        public Dictionary<Guid, MonitorStatus> EntityStatuses { get; } = [];
        public List<Guid> EntityLifecycleMutationIds { get; } = [];
        public bool ThrowStoppingOnStart { get; set; }
        public Action? BeforeEntityMutation { get; set; }
        public Action? BeforeEntityIntentMutation { get; set; }

        /// <summary>Preset returned by GetPresetByEntityAsync, for sync-gating tests. Null models a monitor with no stored preset.</summary>
        public MonitorPreset? StoredPreset { get; set; }

        public Task<MonitorView> StartAsync(Guid acquisitionId, EntityKind kind, string title, string? author, CancellationToken cancellationToken) {
            if (ThrowStoppingOnStart) {
                throw new AcquisitionConfigurationException(
                    Prismedia.Contracts.System.ApiProblemCodes.AcquisitionInvalid,
                    "The Entity is being unmonitored.");
            }
            AcquisitionMonitors.Add(acquisitionId);
            return Task.FromResult(View(kind, title, acquisitionId: acquisitionId));
        }

        public Task<MonitorView> StartForEntityAsync(Guid entityId, EntityKind kind, string title, AcquisitionTargeting? targeting, MonitorPreset? preset, CancellationToken cancellationToken) {
            EntityMonitors.Add(entityId);
            EntityMonitorTargetings.Add(targeting);
            EntityMonitorPresets.Add(preset);
            DirectEntityIds.Add(entityId);
            return Task.FromResult(View(kind, title, entityId: entityId));
        }

        private static MonitorView View(
            EntityKind kind,
            string title,
            Guid? acquisitionId = null,
            Guid? entityId = null,
            MonitorStatus status = MonitorStatus.Active) =>
            new(Guid.NewGuid(), kind, acquisitionId, status, title, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, entityId);

        public Task<MonitorView?> GetByEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult<MonitorView?>(DirectEntityIds.Contains(entityId)
                ? View(
                    EntityKind.Book,
                    "Entity",
                    entityId: entityId,
                    status: EntityStatuses.GetValueOrDefault(entityId, MonitorStatus.Active)) with {
                    TargetLibraryRootId = DirectTargeting?.TargetLibraryRootId, ProfileId = DirectTargeting?.ProfileId
                }
                : null);

        public async Task<MonitorView?> GetByEntityAsync(Guid entityId, BookRendition? bookRendition, CancellationToken cancellationToken) {
            var view = await GetByEntityAsync(entityId, cancellationToken);
            return view is not null && bookRendition is { } rendition && RenditionTargetings.TryGetValue(rendition, out var targeting)
                ? view with { BookRendition = rendition, TargetLibraryRootId = targeting.TargetLibraryRootId, ProfileId = targeting.ProfileId }
                : view;
        }

        public async Task<bool> ExecuteIfActiveEntityMutationAsync(
            Guid entityId,
            Func<CancellationToken, Task> mutation,
            CancellationToken cancellationToken) {
            if (await GetByEntityAsync(entityId, cancellationToken) is not { Status: MonitorStatus.Active }) {
                return false;
            }

            BeforeEntityMutation?.Invoke();
            await mutation(cancellationToken);
            return true;
        }

        public async Task<bool> ExecuteIfEntityLifecycleMutableAsync(
            Guid entityId,
            Func<CancellationToken, Task> mutation,
            CancellationToken cancellationToken) {
            EntityLifecycleMutationIds.Add(entityId);
            BeforeEntityIntentMutation?.Invoke();
            if (await GetByEntityAsync(entityId, cancellationToken) is {
                    Status: MonitorStatus.Stopping or MonitorStatus.DeletingFiles
                }) {
                return false;
            }

            await mutation(cancellationToken);
            return true;
        }
        public Task<AcquisitionTargeting?> GetTargetingByEntityAsync(Guid entityId, CancellationToken cancellationToken) => Task.FromResult(StoredTargeting);
        public Task<MonitorPreset?> GetPresetByEntityAsync(Guid entityId, CancellationToken cancellationToken) => Task.FromResult(StoredPreset);
        public Task<bool> DeleteAsync(Guid monitorId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RetargetAsync(Guid fromAcquisitionId, Guid toAcquisitionId, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<bool> SetStatusAsync(Guid monitorId, MonitorStatus status, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<MonitorView>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Prismedia.Application.Acquisition.WantedPage> ListMissingAsync(int page, int pageSize, EntityKind? kind, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Prismedia.Application.Acquisition.WantedPage> ListCutoffUnmetAsync(int page, int pageSize, EntityKind? kind, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<MonitorView?> GetByAcquisitionAsync(Guid acquisitionId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Prismedia.Application.Acquisition.DueMonitor>> ListDueMonitorsAsync(int defaultIntervalMinutes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task MarkSearchedAsync(Guid monitorId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Guid?> CreateUpgradeChildAsync(Guid monitorId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ResolveUpgradeChildAsync(Guid childId, bool succeeded, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> HasActiveMonitorsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeAcquisitionRequestService : IAcquisitionRequestService {
        public List<AcquisitionCreateRequest> Created { get; } = [];
        public BookRendition? FailRendition { get; set; }
        public List<AcquisitionCreateRequest> CreatedWithinEntityLifecycle { get; } = [];
        public List<Guid> CreatedIds { get; } = [];
        public HashSet<Guid> EntitiesWithAcquisitions { get; } = [];
        public List<Guid> EnsuredOpenEntitySearches { get; } = [];
        public Dictionary<Guid, Guid[]> AcquisitionIdsByEntity { get; } = [];
        public Dictionary<Guid, string> RequestedCreators { get; } = [];

        public Task<string?> GetRequestedCreatorAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult(RequestedCreators.GetValueOrDefault(entityId));
        public List<Guid> Deleted { get; } = [];

        public Task<AcquisitionSummary> CreateAndSearchAsync(
            AcquisitionCreateRequest request,
            CancellationToken cancellationToken) =>
            CreateAsync(request);

        public Task<AcquisitionSummary> CreateAndSearchWithinEntityLifecycleAsync(
            AcquisitionCreateRequest request,
            CancellationToken cancellationToken) {
            CreatedWithinEntityLifecycle.Add(request);
            return CreateAsync(request);
        }

        private Task<AcquisitionSummary> CreateAsync(AcquisitionCreateRequest request) {
            if (FailRendition is not null && request.BookRendition == FailRendition) {
                throw new InvalidOperationException("The selected acquisition source is unavailable.");
            }
            Created.Add(request);
            var now = DateTimeOffset.UtcNow;
            var id = Guid.NewGuid();
            CreatedIds.Add(id);
            return Task.FromResult(new AcquisitionSummary(
                id, AcquisitionStatus.Pending, null, request.Title, request.Author, request.Series,
                request.Year, request.PosterUrl, null, now, now, request.Description, request.Kind, request.EntityId,
                BookRendition: request.BookRendition));
        }

        public Task<bool> AnyOpenForEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult(EntitiesWithAcquisitions.Contains(entityId));

        public Task<bool> EnsureOpenEntitySearchAsync(
            Guid entityId,
            BookRendition? bookRendition,
            CancellationToken cancellationToken) {
            if (!EntitiesWithAcquisitions.Contains(entityId)) {
                return Task.FromResult(false);
            }

            EnsuredOpenEntitySearches.Add(entityId);
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<Guid>> ListIdsForEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>(AcquisitionIdsByEntity.GetValueOrDefault(entityId) ?? []);

        public Task<AcquisitionReacquireEligibility> GetReacquireEligibilityAsync(
            Guid id,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AcquisitionReacquireEligibility(true));

        public Task<AcquisitionRemovalEligibility> GetRemovalEligibilityAsync(
            Guid id,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AcquisitionRemovalEligibility(true));

        public Task<bool> ClaimTeardownAsync(Guid id, AcquisitionTeardownIntent intent, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task ConfirmTransferRemovedAsync(Guid id, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<bool> CompleteTeardownAsync(Guid id, AcquisitionTeardownIntent intent, CancellationToken cancellationToken) =>
            DeleteAsync(id, cancellationToken);

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken, bool preserveWantedLoop = false) {
            Deleted.Add(id);
            return Task.FromResult(true);
        }

        public Task<bool> DeleteForUnmonitorAsync(Guid id, CancellationToken cancellationToken) =>
            DeleteAsync(id, cancellationToken);

        public Task<Guid?> ReacquireAsync(Guid id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed record FanoutCall(
        Guid ContainerEntityId,
        EntityKind ContainerKind,
        string ContainerTitle,
        IReadOnlyList<Guid> ChildEntityIds,
        AcquisitionTargeting Targeting,
        bool HideNsfw,
        bool HydrateChildren,
        EntityMetadataProposal? ReviewedProposal);

    private sealed class FakeRequestAcquisitionFanoutScheduler : IRequestAcquisitionFanoutScheduler {
        public List<FanoutCall> Calls { get; } = [];

        public Task<Guid?> ScheduleAsync(
            Guid containerEntityId,
            EntityKind containerKind,
            string containerTitle,
            IReadOnlyList<Guid> childEntityIds,
            AcquisitionTargeting targeting,
            bool hideNsfw,
            bool hydrateChildren,
            EntityMetadataProposal? reviewedProposal,
            CancellationToken cancellationToken) {
            Calls.Add(new FanoutCall(
                containerEntityId,
                containerKind,
                containerTitle,
                childEntityIds,
                targeting,
                hideNsfw,
                hydrateChildren,
                reviewedProposal));
            return Task.FromResult<Guid?>(null);
        }
    }

    private sealed class FakeEntityGiveUpService(FakeWantedEntityWriter writer) : IEntityGiveUpService {
        public List<Guid> Entities { get; } = [];
        public HashSet<Guid> FailedEntityIds { get; } = [];
        public HashSet<Guid> RetainedEntityIds { get; } = [];

        public Task<MonitorStopResult> GiveUpEntityAsync(Guid entityId, CancellationToken cancellationToken) {
            Entities.Add(entityId);
            if (FailedEntityIds.Contains(entityId)) {
                return Task.FromResult(new MonitorStopResult(
                    Found: true,
                    Stopped: false,
                    "The download client is unavailable."));
            }

            if (!RetainedEntityIds.Contains(entityId)) {
                writer.RemovedEntityIds.Add(entityId);
            }
            return Task.FromResult(new MonitorStopResult(Found: true, Stopped: true));
        }
    }

    private sealed class FakeSuppressionStore : IWantedSuppressionStore {
        public List<string> Suppressed { get; } = [];
        public List<string> Cleared { get; } = [];

        public Task SuppressAsync(IReadOnlyList<ExternalIdentity> identities, EntityKind kind, string title, CancellationToken cancellationToken) {
            Suppressed.AddRange(identities.Select(Key));
            return Task.CompletedTask;
        }

        public Task<IReadOnlySet<ExternalIdentity>> FilterSuppressedAsync(
            IReadOnlyList<ExternalIdentity> identities,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<ExternalIdentity>>(identities
                .Where(identity => Suppressed.Contains(Key(identity)))
                .ToHashSet());

        public Task ClearAsync(IReadOnlyList<ExternalIdentity> identities, CancellationToken cancellationToken) {
            foreach (var identity in identities) {
                var key = Key(identity);
                Cleared.Add(key);
                Suppressed.Remove(key);
            }

            return Task.CompletedTask;
        }

        private static string Key(ExternalIdentity identity) =>
            $"{identity.Namespace}:{identity.Value}";
    }
}
