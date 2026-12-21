using Prismedia.Application.Assistant;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Settings;
using Prismedia.Contracts.Acquisition;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Acquisition;

/// <summary>
/// Pins that the search runner threads the blocklist into the decision engine: a blocklisted release
/// is rejected while a non-blocklisted one in the same batch stays accepted. Guards against silently
/// dropping the blocklist argument back to its default.
/// </summary>
public sealed class AcquisitionSearchRunnerTests {
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AssistedRetryHonorsMonitorAuthorityAndReleaseRules(bool current, bool acceptedNormally) {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Final Message", null, EntityKind.VideoEpisode,
            Guid.NewGuid(), Series: "Primary Series", SeasonNumber: 2, EpisodeNumber: 1, AbsoluteEpisodeNumber: 83);
        var release = new IndexerRelease("Primary Series - 83 1080p WEB-DL", 500_000_000, 20, 2,
            DownloadProtocol.Torrent, "https://download.test/release", null, "good", null, null, null);
        var policy = new TvAcquisitionPolicyModule();
        var results = new Dictionary<string, IReadOnlyList<IndexerRelease>> {
            [RetryFinder.Query] = [release, release with { InfoHash = "blocked", Title = "Primary Series - 83 720p WEB-DL" }]
        };
        if (acceptedNormally) results[policy.BuildQueries(input).First()] = [release];
        var client = new QueryAwareIndexerSearchClient(results);
        var finder = new RetryFinder(current);
        var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(), new FakeClientFactory(client),
            new FakeProfileStore(), new FakeBlocklistStore(ReleaseIdentity.For("blocked", null, null)),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent), new FakeIndexerStatusStore(),
            new IndexerQueryWindow(), Policies(policy), Settings(), finder: finder);
        var monitor = Guid.NewGuid();
        await runner.RunAsync(input, default);
        await runner.RunAsync(input, default, customQuery: "my choice", contentMonitorId: monitor);
        Assert.DoesNotContain(RetryFinder.Query, client.Queries);
        var outcome = await runner.RunAsync(input, default, contentMonitorId: monitor);
        Assert.Equal(acceptedNormally ? 0 : 1, client.Queries.Count(q => q == RetryFinder.Query));
        if (!current) Assert.Empty(outcome.Candidates);
        else Assert.Equal("good", Assert.Single(outcome.Candidates, c => c.Accepted).Release.InfoHash);
    }

    [Fact]
    public void SongRetriesKeepRecordingWordsAndSeasonChecksOnlyFlagEvidence() {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "The Northern Lights", "The Quiet Orchestra", EntityKind.AudioTrack, Series: "Winter");
        var tried = new MusicAcquisitionPolicyModule().BuildQueries(input);
        var queries = ContentSearchStrategy.Options(input, tried);
        Assert.NotEmpty(queries);
        Assert.All(queries, q => {
            Assert.Contains("Northern", q);
            Assert.DoesNotContain(q, tried);
        });
        InspectedEpisode[] season = [new(1, 1360, false), new(2, 1360, false), new(2, 1365, false), new(3, 1360, false),
            new(4, 1360, false), new(6, 991, false)];
        var result = ContentInspection.Season(season);
        Assert.Contains("E02 has 2 entries", result);
        Assert.Contains("E06 runs 16:31", result);
        Assert.Contains("No attached E05", result);
        Assert.DoesNotContain("E05", ContentInspection.Season([.. season, new(7, 2700, true)]));
    }

    [Fact]
    public void AlternateEpisodeQueriesKeepTheSeriesAndAvoidTriedNumbering() {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Final Message", null, EntityKind.VideoEpisode,
            Guid.NewGuid(), Series: "Primary Series", SeasonNumber: 2, EpisodeNumber: 1, AbsoluteEpisodeNumber: 83);
        var options = ContentSearchStrategy.Options(input, ["Primary.Series.S02E01"]);
        Assert.Contains("Primary Series 2x01", options);
        Assert.Contains("Primary Series 083", options);
        Assert.DoesNotContain("Primary Series S02E01", options);
        Assert.DoesNotContain("Primary Series", options);
        Assert.DoesNotContain(input.Title, options);
    }

    [Fact]
    public void GenericEpisodeLabelsAreNotIndependentAbsoluteNumberEvidence() {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Episode 2149", null, EntityKind.VideoEpisode,
            Guid.NewGuid(), Series: "Primary Series", SeasonNumber: 17, EpisodeNumber: 54);
        Assert.DoesNotContain(ContentSearchStrategy.Options(input, []), q => q.Contains("2149"));
        Assert.Contains("Primary Series 2149", ContentSearchStrategy.Options(input with { AbsoluteEpisodeNumber = 2149 }, []));
    }

    [Fact]
    public void RetryEvidenceCountsDistinctNewReleasesAndKeepsCompilationsForReview() {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Winter Song", "Harbor Band", EntityKind.AudioTrack,
            Guid.NewGuid(), Series: "Night Sky");
        var track = new IndexerRelease("Harbor Band - Anthology - 203 Winter Song.mp3", 5_000_000, 10, 2,
            DownloadProtocol.Torrent, "https://download.test/release", null, "track", null, null, null);
        var candidate = new ScoredRelease(track, null, "Index", false, 0, [ReleaseRejectionReason.TitleMismatch]);
        var other = candidate with { Release = track with { InfoHash = "other", Title = "Other Band - Winter Song.mp3" } };
        var result = ContentSearchStrategy.Measure(input, [other], [other, candidate, candidate], false);
        Assert.Equal(1, result.NewReleases);
        Assert.Equal(1, result.PossibleRecordings);
        Assert.False(result.Found);
        Assert.Equal(0, ContentSearchStrategy.Measure(input, [], [candidate with {
            Release = track with { Title = "Harbor Band - Anthology - 203 Winter Song (Live).mp3" } }], false).PossibleRecordings);
        Assert.Equal(1, ContentSearchStrategy.Measure(input with { Author = "Harbor‐Band" }, [], [candidate with {
            Release = track with { Title = "(VBR) - \"Harbor-Band - Anthology - 203 Winter Song.mp3\"" } }], false).PossibleRecordings);
        Assert.Equal(0, ContentSearchStrategy.Measure(input, [], [other], false).PossibleRecordings);
        Assert.Equal(0, ContentSearchStrategy.Measure(input, [], [candidate with {
            Rejections = [ReleaseRejectionReason.TitleMismatch, ReleaseRejectionReason.Blocklisted] }], false).PossibleRecordings);
    }

    private sealed class RetryFinder(bool current) : IContentFinder {
        public const string Query = "alternate title";
        public Task<ContentRetry?> PlanAsync(Guid monitorId, AcquisitionSearchInput input, IReadOnlyCollection<string> tried,
            IReadOnlyList<ScoredRelease> rejected, CancellationToken token) =>
            Task.FromResult<ContentRetry?>(new(monitorId, input.Id, input.EntityId!.Value, Guid.NewGuid(), Guid.NewGuid(), Query));
        public Task<bool> CompleteAsync(ContentRetry retry, ContentSearchEvidence evidence, CancellationToken token) =>
            Task.FromResult(current);
    }

    [Fact]
    public async Task QueryLimitedIndexerIsReportedAsSkippedWithoutAHealthFailure() {
        var id = Guid.NewGuid();
        var window = new IndexerQueryWindow();
        Assert.True(window.TryRecordQuery(id, 1));
        var client = new FakeIndexerSearchClient([]);
        var statuses = new FakeIndexerStatusStore();
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(Config(id, IndexerKind.Prowlarr, "Limited", priority: 25) with { QueryLimitPerHour = 1 }),
            new FakeClientFactory(client), new FakeProfileStore(), new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent), statuses, window,
            Policies(new BookAcquisitionPolicyModule()), Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book),
            CancellationToken.None,
            customQuery: "Book");

        Assert.True(Assert.Single(outcome.Errors).WasSkipped);
        Assert.Empty(statuses.Failures);
        Assert.Empty(client.Queries);
    }

    [Theory]
    [InlineData(BookRendition.Ebook)]
    [InlineData(BookRendition.Audiobook)]
    public async Task PublicationRenditionReachesEveryIndexerQuery(BookRendition rendition) {
        var client = new FakeIndexerSearchClient([]);
        var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(), new FakeClientFactory(client),
            new FakeProfileStore(), new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Soulseek), new FakeIndexerStatusStore(),
            new IndexerQueryWindow(), Policies(new BookAcquisitionPolicyModule()), Settings());
        await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book,
            BookRendition: rendition), default);
        Assert.NotEmpty(client.Queries);
        Assert.All(client.Queries, query => Assert.Equal(rendition, query.BookRendition));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AccentFallbackRunsOnlyAfterAnEmptyAutomaticDecisionSet(bool primaryAccepted, bool custom) {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Season 2", null, EntityKind.VideoSeason,
            Series: "Café", SeasonNumber: 2);
        var release = new IndexerRelease("Cafe Season 2 1080p WEB-DL", 500_000_000, 20, 2,
            DownloadProtocol.Torrent, "https://download.test/pack", null, "pack", null, null, null);
        var policy = new TvAcquisitionPolicyModule();
        var primaryQueries = policy.BuildQueries(input);
        var foldedQueries = policy.BuildQueries(input with { Series = "Cafe" });
        var results = primaryQueries.ToDictionary(query => query, _ => (IReadOnlyList<IndexerRelease>)(primaryAccepted ? [release] : []));
        foreach (var query in foldedQueries) results[query] = [release];
        results["chosen query"] = [release];
        var client = new QueryAwareIndexerSearchClient(results);
        var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(), new FakeClientFactory(client),
            new FakeProfileStore(), new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent), new FakeIndexerStatusStore(),
            new IndexerQueryWindow(), Policies(policy), Settings());
        var outcome = await runner.RunAsync(input, default, customQuery: custom ? "chosen query" : null);
        Assert.True(Assert.Single(outcome.Candidates).Accepted);
        Assert.Equal(custom ? ["chosen query"] : primaryAccepted ? primaryQueries : primaryQueries.Concat(foldedQueries).ToArray(), client.Queries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormalWorkNamesShareOneRankedDecisionSetAndPreserveCustomQueries(bool custom) {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Final Message", null, EntityKind.VideoEpisode,
            Series: "Primary Series", SeasonNumber: 2, EpisodeNumber: 1, AbsoluteEpisodeNumber: 83) {
            AlternativeWorkTitles = ["Romanized Series", "Romanized.Series"]
        };
        var lower = new IndexerRelease("Primary Series - 83 720p WEB-DL", 500_000_000, 20, 2,
            DownloadProtocol.Torrent, "https://download.test/lower", null, "lower", null, null, null);
        var higher = lower with { Title = "Romanized Series - 83 1080p WEB-DL", InfoHash = "higher" };
        var policy = new TvAcquisitionPolicyModule();
        var primaryQueries = policy.BuildQueries(input);
        var aliasQueries = policy.BuildQueries(input with { Series = "Romanized Series" });
        var results = primaryQueries.ToDictionary(query => query, _ => (IReadOnlyList<IndexerRelease>)[lower]);
        foreach (var query in aliasQueries) results[query] = [higher];
        results["chosen query"] = [lower, higher];
        var client = new QueryAwareIndexerSearchClient(results);
        var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(), new FakeClientFactory(client),
            new FakeProfileStore(), new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent), new FakeIndexerStatusStore(),
            new IndexerQueryWindow(), Policies(policy), Settings());
        var outcome = await runner.RunAsync(input, default, customQuery: custom ? "chosen query" : null);
        Assert.Equal(2, outcome.Candidates.Count);
        Assert.All(outcome.Candidates, candidate => Assert.True(candidate.Accepted));
        Assert.Equal("higher", outcome.Candidates[0].Release.InfoHash);
        Assert.Equal(custom ? ["chosen query"] : primaryQueries.Concat(aliasQueries).Distinct().ToArray(), client.Queries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormalBookNameIsSearchedOnlyWhenTheCanonicalNameHasNoAcceptedRelease(bool primaryAccepted) {
        var input = new AcquisitionSearchInput(Guid.NewGuid(), "Original Title", "Ada Writer", EntityKind.Book,
            BookRendition: BookRendition.Ebook) { AlternativeWorkTitles = ["Translated Title"] };
        var policy = new BookAcquisitionPolicyModule();
        var primaryQueries = policy.BuildQueries(input);
        var alternativeQueries = policy.BuildQueries(input with { Title = "Translated Title" });
        var primary = new IndexerRelease("Ada Writer Original Title EPUB", 5_000_000, 10, 2,
            DownloadProtocol.Torrent, "https://download.test/primary", null, "primary", null, null, null);
        var alternative = primary with { Title = "Ada Writer Translated Title EPUB", InfoHash = "alternative" };
        var results = primaryQueries.ToDictionary(query => query,
            _ => (IReadOnlyList<IndexerRelease>)(primaryAccepted ? [primary] : []));
        foreach (var query in alternativeQueries) results[query] = [alternative];
        var client = new QueryAwareIndexerSearchClient(results);
        var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(), new FakeClientFactory(client),
            new FakeProfileStore(), new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent), new FakeIndexerStatusStore(),
            new IndexerQueryWindow(), Policies(policy), Settings());

        var outcome = await runner.RunAsync(input, default);

        Assert.Single(outcome.Candidates, candidate => candidate.Accepted);
        Assert.Equal(primaryAccepted ? primaryQueries : primaryQueries.Concat(alternativeQueries).ToArray(), client.Queries);
    }

    [Fact]
    public async Task ObservedSeasonCoverageFiltersAutomaticSearchAndReopensWhenUpgradesAreEnabled() {
        var root = Directory.CreateTempSubdirectory("prismedia-search-coverage-");
        try {
            var owned = Path.Combine(root.FullName, "Show.S01E01E02.mkv");
            await File.WriteAllTextAsync(owned, "owned");
            var profiles = new FakeProfileStore();
            var known = new IndexerRelease("Show S01 720p WEB-DL", 1_000_000_000, 20, 2, DownloadProtocol.Torrent,
                "http://dl", null, "known", null, null, null);
            var unknown = known with { Title = "Show S01 1080p WEB-DL", InfoHash = "unknown" };
            var admission = new TvPayloadAdmission(new RecordedCoverage(ReleaseIdentity.For("known", null, null)),
                new CoverageTargets(root.FullName, owned), profiles);
            var runner = new AcquisitionSearchRunner(new FakeIndexerConfigStore(),
                new FakeClientFactory(new FakeIndexerSearchClient([known, unknown])), profiles,
                new FakeBlocklistStore("unrelated"), new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
                new FakeIndexerStatusStore(), new IndexerQueryWindow(), Policies(new TvAcquisitionPolicyModule()), Settings(), admission);
            var input = new AcquisitionSearchInput(Guid.NewGuid(), "Season 1", null, EntityKind.VideoSeason,
                Guid.NewGuid(), Series: "Show", SeasonNumber: 1);

            var outcome = await runner.RunAsync(input, CancellationToken.None);
            var rejected = Assert.Single(outcome.Candidates, candidate => !candidate.Accepted);
            Assert.Equal("known", rejected.Release.InfoHash);
            Assert.Contains(ReleaseRejectionReason.NotAnUpgrade, rejected.Rejections);
            Assert.DoesNotContain(ReleaseRejectionReason.Blocklisted, rejected.Rejections);
            Assert.Equal("unknown", Assert.Single(outcome.Candidates, candidate => candidate.Accepted).Release.InfoHash);

            profiles.Upgrades = true;
            Assert.All((await runner.RunAsync(input, CancellationToken.None)).Candidates, candidate => Assert.True(candidate.Accepted));
        } finally { root.Delete(true); }
    }

    [Fact]
    public void PersistedCandidatesKeepQualityAheadOfProtocolPreferenceForAutomation() {
        var torrent = new AcquisitionCandidateRef(Guid.NewGuid(), "Torrent", "Indexer", "torrent", DownloadProtocol.Torrent, 100);
        var usenet = new AcquisitionCandidateRef(Guid.NewGuid(), "Usenet", "Indexer", null, DownloadProtocol.Usenet, 1);

        var ordered = AcquisitionProtocolPreference.Order(
                [torrent, usenet],
                DownloadProtocol.Usenet,
                candidate => candidate.Protocol,
                candidate => candidate.Score)
            .ToArray();

        Assert.Equal([torrent.CandidateId, usenet.CandidateId], ordered.Select(candidate => candidate.CandidateId));
        Assert.Equal(100, torrent.Score); // Preference ordering must not distort the user-visible score.
    }

    [Fact]
    public async Task RejectsBlocklistedReleaseAndKeepsCleanOneAccepted() {
        var blocked = new IndexerRelease("Blocked Book (epub)", 5_000_000, 80, 4, DownloadProtocol.Torrent, "http://dl", "magnet:?b", "blockedhash", "http://info", null, null);
        var clean = new IndexerRelease("Clean Book (epub)", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://dl", "magnet:?c", "cleanhash", "http://info", null, null);

        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(new FakeIndexerSearchClient([blocked, clean])),
            new FakeProfileStore(),
            new FakeBlocklistStore(ReleaseIdentity.For("blockedhash", null, null)),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", null, EntityKind.Book), CancellationToken.None);

        var blockedResult = outcome.Candidates.Single(candidate => candidate.Release.Title == "Blocked Book (epub)");
        var cleanResult = outcome.Candidates.Single(candidate => candidate.Release.Title == "Clean Book (epub)");
        Assert.False(blockedResult.Accepted);
        Assert.Contains(ReleaseRejectionReason.Blocklisted, blockedResult.Rejections);
        Assert.True(cleanResult.Accepted);
    }

    [Fact]
    public async Task ResultsIncludeOnlyProtocolsBackedByEnabledDownloadClients() {
        var usenet = new IndexerRelease("Usenet Book (epub)", 5_000_000, null, null, DownloadProtocol.Usenet, "http://dl/nzb", null, null, null, null, null);
        var torrent = new IndexerRelease("Torrent Book (epub)", 5_000_000, 20, 2, DownloadProtocol.Torrent, "http://dl/torrent", "magnet:?x", "hash", null, null, null);

        async Task<IReadOnlyList<ScoredRelease>> SearchWith(params DownloadProtocol[] protocols) {
            var client = new FakeIndexerSearchClient([usenet, torrent]);
            var runner = new AcquisitionSearchRunner(
                new FakeIndexerConfigStore(),
                new FakeClientFactory(client),
                new FakeProfileStore(),
                new FakeBlocklistStore("unrelated"),
                new FakeDownloadClientConfigStore(protocols),
                new FakeIndexerStatusStore(),
                new IndexerQueryWindow(),
                Policies(new BookAcquisitionPolicyModule()),
                Settings());
            var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", null, EntityKind.Book), CancellationToken.None);
            Assert.All(client.Queries, query => Assert.Equal(protocols, query.Protocols));
            return outcome.Candidates;
        }

        var torrentOnly = await SearchWith(DownloadProtocol.Torrent);
        Assert.Equal([DownloadProtocol.Torrent], torrentOnly.Select(candidate => candidate.Release.Protocol));

        var usenetOnly = await SearchWith(DownloadProtocol.Usenet);
        Assert.Equal([DownloadProtocol.Usenet], usenetOnly.Select(candidate => candidate.Release.Protocol));

        var both = await SearchWith(DownloadProtocol.Torrent, DownloadProtocol.Usenet);
        Assert.Equal(2, both.Count);
        Assert.Contains(both, candidate => candidate.Release.Protocol == DownloadProtocol.Torrent);
        Assert.Contains(both, candidate => candidate.Release.Protocol == DownloadProtocol.Usenet);

        var noClients = await SearchWith();
        Assert.Empty(noClients);
    }

    [Fact]
    public async Task DefaultUsenetPreferenceSearchesBroaderRungsBeforeFallingBackToTorrent() {
        var torrent = new IndexerRelease("Author - Book (epub)", 5_000_000, 20, 2, DownloadProtocol.Torrent, "http://dl/torrent", "magnet:?x", "hash", null, null, null);
        var usenet = new IndexerRelease("Author - Book (epub)", 5_000_000, null, null, DownloadProtocol.Usenet, "http://dl/nzb", null, null, null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book Author"] = [torrent],
            ["Book"] = [usenet]
        });
        var runner = Runner(client, Settings(), DownloadProtocol.Torrent, DownloadProtocol.Usenet);

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book), CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries);
        Assert.Equal(DownloadProtocol.Usenet, outcome.Candidates.First(candidate => candidate.Accepted).Release.Protocol);
    }

    [Fact]
    public async Task PreferredProtocolFallsBackOnlyAfterItsQueryLadderHasNoAcceptableRelease() {
        var torrent = new IndexerRelease("Author - Book (epub)", 5_000_000, 20, 2, DownloadProtocol.Torrent, "http://dl/torrent", "magnet:?x", "hash", null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book Author"] = [torrent],
            ["Book"] = []
        });
        var runner = Runner(client, Settings(), DownloadProtocol.Torrent, DownloadProtocol.Usenet);

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book), CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries);
        Assert.Equal(DownloadProtocol.Torrent, outcome.Candidates.First(candidate => candidate.Accepted).Release.Protocol);
    }

    [Fact]
    public async Task SoleEnabledProtocolOverridesAnUnavailableStoredPreference() {
        var torrent = new IndexerRelease("Author - Book (epub)", 5_000_000, 20, 2, DownloadProtocol.Torrent, "http://dl/torrent", "magnet:?x", "hash", null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book Author"] = [torrent]
        });
        var runner = Runner(client, Settings(DownloadProtocol.Usenet), DownloadProtocol.Torrent);

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book), CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries);
        Assert.Equal(DownloadProtocol.Torrent, Assert.Single(outcome.Candidates).Release.Protocol);
    }

    [Fact]
    public async Task QueryLadderFallsThroughToTheBroaderRungWhenNothingAcceptableIsFound() {
        // The context-rich rung ("Book Author") returns nothing; the bare-title rung finds the release.
        var release = new IndexerRelease("Author - Book (epub)", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://dl", "magnet:?c", "hash", "http://info", null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book"] = [release],
        });

        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book), CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries.ToArray());
        Assert.Single(outcome.Candidates, candidate => candidate.Accepted);
    }

    [Fact]
    public async Task QueryLadderGloballyComparesEveryRungBeforeChoosing() {
        var narrow = new IndexerRelease("Author - Book (mobi)", 5_000_000, 6, 3, DownloadProtocol.Torrent, "http://dl/narrow", "magnet:?narrow", "narrow", "http://info/narrow", null, null);
        var broad = new IndexerRelease("Author - Book (epub)", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://dl/broad", "magnet:?broad", "broad", "http://info/broad", null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book Author"] = [narrow],
            ["Book"] = [broad],
        });

        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book), CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries.ToArray());
        Assert.Equal(broad.Title, outcome.Candidates.First(candidate => candidate.Accepted).Release.Title);
        Assert.Contains(outcome.Candidates, candidate => candidate.Release.InfoHash == narrow.InfoHash);
    }

    [Fact]
    public async Task QueryLadderDeduplicatesTheSameReleaseAcrossRungs() {
        var release = new IndexerRelease("Author - Book (epub)", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://dl", "magnet:?c", "same-hash", "http://info", null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Book Author"] = [release],
            ["Book"] = [release],
        });
        var runner = Runner(client, Settings(), DownloadProtocol.Torrent);

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book),
            CancellationToken.None);

        Assert.Equal(["Book Author", "Book"], client.Queries);
        Assert.Single(outcome.Candidates);
    }

    [Fact]
    public async Task EpisodeTitleQueryRunsOnlyAfterExactUnitQueriesFindNothingAcceptable() {
        var wrongSeason = new IndexerRelease(
            "Sesame.Street.S52.COMPLETE.720p.HMAX.WEBRip.x264-GalaxyTV",
            5_000_000_000, 20, 2, DownloadProtocol.Torrent,
            "http://dl/wrong", "magnet:?wrong", "wrong-season", null, null, null);
        var titleOnly = new IndexerRelease(
            "Sesame Street Episode 0131 720p",
            500_000_000, 10, 2, DownloadProtocol.Torrent,
            "http://dl/title", "magnet:?title", "title-only", null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Sesame Street S02E01"] = [wrongSeason],
            ["Sesame Street 2x01"] = [wrongSeason],
            ["Sesame Street Episode 131"] = [titleOnly]
        });
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new TvAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(
                Guid.NewGuid(), "Episode 131", null, EntityKind.VideoEpisode,
                Series: "Sesame Street", SeasonNumber: 2, EpisodeNumber: 1, AbsoluteEpisodeNumber: 131),
            CancellationToken.None);

        Assert.Equal(
            ["Sesame Street S02E01", "Sesame Street 2x01", "Sesame Street Episode 131", "Sesame Street 131"],
            client.Queries);
        Assert.Equal(titleOnly.Title, outcome.Candidates.First(candidate => candidate.Accepted).Release.Title);
        Assert.False(outcome.Candidates.Single(candidate => candidate.Release.Title == wrongSeason.Title).Accepted);
    }

    [Fact]
    public async Task AbsoluteEpisodeQueryFindsAndAcceptsAnArchiveStyleSingleFileRelease() {
        var absoluteOnly = new IndexerRelease(
            "Sesame Street 1316 Season 11 720p",
            500_000_000, 10, 2, DownloadProtocol.Torrent,
            "http://dl/absolute", "magnet:?absolute", "absolute", null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Sesame Street 1316"] = [absoluteOnly]
        });
        var runner = Runner(client, Settings(), DownloadProtocol.Torrent);

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(
                Guid.NewGuid(), "A Visit from Sally Ride", null, EntityKind.VideoEpisode,
                Series: "Sesame Street", SeasonNumber: 11, EpisodeNumber: 95,
                AbsoluteEpisodeNumber: 1316),
            CancellationToken.None);

        Assert.Equal([
            "Sesame Street S11E95",
            "Sesame Street 11x95",
            "Sesame Street A Visit from Sally Ride",
            "Sesame Street 1316"
        ], client.Queries);
        Assert.Equal(absoluteOnly.Title, Assert.Single(outcome.Candidates, candidate => candidate.Accepted).Release.Title);
    }

    [Fact]
    public async Task EpisodeTitleQueryIsSkippedWhenAnExactUnitReleaseIsAcceptable() {
        var exact = new IndexerRelease(
            "Sesame Street S02E01 720p",
            500_000_000, 10, 2, DownloadProtocol.Torrent,
            "http://dl/exact", "magnet:?exact", "exact", null, null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["Sesame Street S02E01"] = [exact]
        });
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new TvAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(
                Guid.NewGuid(), "Episode 131", null, EntityKind.VideoEpisode,
                Series: "Sesame Street", SeasonNumber: 2, EpisodeNumber: 1, AbsoluteEpisodeNumber: 131),
            CancellationToken.None);

        Assert.Equal(["Sesame Street S02E01", "Sesame Street 2x01"], client.Queries);
        Assert.Equal(exact.Title, outcome.Candidates.First(candidate => candidate.Accepted).Release.Title);
    }

    [Fact]
    public async Task DuplicateReleaseKeepsTheAcceptedParsingBeforeIndexerPriority() {
        var preferredId = Guid.NewGuid();
        var acceptedId = Guid.NewGuid();
        var client = new ConnectionAwareIndexerSearchClient(new Dictionary<Guid, IReadOnlyList<IndexerRelease>> {
            [preferredId] = [new IndexerRelease("Wrong Work (epub)", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://wrong", null, "same-hash", null, null, null)],
            [acceptedId] = [new IndexerRelease("Author - Book (epub)", 5_000_000, 20, 3, DownloadProtocol.Torrent, "http://accepted", null, "same-hash", null, null, null)],
        });
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(
                Config(preferredId, IndexerKind.Prowlarr, "Preferred indexer", priority: 1),
                Config(acceptedId, IndexerKind.Prowlarr, "Accepted indexer", priority: 25)),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book),
            CancellationToken.None);

        var candidate = Assert.Single(outcome.Candidates);
        Assert.True(candidate.Accepted);
        Assert.Equal(acceptedId, candidate.IndexerConfigId);
    }

    [Fact]
    public async Task HealthyIndexerTimeoutKeepsFallbackWithoutOpeningBackoff() {
        var prowlarrId = Guid.NewGuid();
        var soulseekId = Guid.NewGuid();
        var soulseek = new FakeIndexerSearchClient([
            new IndexerRelease(
                "Music / Pharrell Williams / Double Life (From Despicable Me 4) OPUS [Soulseek peer]",
                7_000_000,
                null,
                null,
                DownloadProtocol.Soulseek,
                "slskd:locator",
                null,
                null,
                null,
                null,
                null)
        ], IndexerKind.Slskd);
        var timedOut = new TimedOutIndexerSearchClient(healthy: true);
        var statuses = new FakeIndexerStatusStore();
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(
                Config(prowlarrId, IndexerKind.Prowlarr, "Prowlarr", priority: 10),
                Config(soulseekId, IndexerKind.Slskd, "Soulseek", priority: 25)),
            new FakeClientFactory(timedOut, soulseek),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent, DownloadProtocol.Soulseek),
            statuses,
            new IndexerQueryWindow(),
            Policies(new MusicAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(
                Guid.NewGuid(),
                "Double Life (From \"Despicable Me 4\")",
                "Pharrell Williams",
                EntityKind.AudioLibrary),
            CancellationToken.None);

        Assert.Single(outcome.Errors, error => error.IndexerId == prowlarrId);
        Assert.Empty(statuses.Failures);
        Assert.Equal([prowlarrId], statuses.Cleared);
        Assert.Single(outcome.Candidates, candidate => candidate.Accepted && candidate.Release.Protocol == DownloadProtocol.Soulseek);
        Assert.Equal(1, timedOut.SearchCount);
        Assert.Equal(2, soulseek.SearchCount);
    }

    [Fact]
    public async Task UnhealthyIndexerTimeoutStillOpensBackoff() {
        var prowlarrId = Guid.NewGuid();
        var timedOut = new TimedOutIndexerSearchClient(healthy: false);
        var statuses = new FakeIndexerStatusStore();
        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(Config(prowlarrId, IndexerKind.Prowlarr, "Prowlarr", priority: 10)),
            new FakeClientFactory(timedOut),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            statuses,
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book),
            CancellationToken.None);

        Assert.Single(outcome.Errors, error => error.IndexerId == prowlarrId);
        Assert.Single(statuses.Failures, failure => failure.IndexerConfigId == prowlarrId);
        Assert.Empty(statuses.Cleared);
    }

    [Fact]
    public async Task CallerCancellationStillCancelsTheWholeSearch() {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var runner = Runner(new CallerCancelledIndexerSearchClient(), Settings(), DownloadProtocol.Torrent);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", null, EntityKind.Book),
            cancellation.Token));
    }

    [Fact]
    public async Task CustomSearchUsesOnlyTheReviewedTerm() {
        var release = new IndexerRelease("The exact release", 5_000_000, 60, 3, DownloadProtocol.Torrent, "http://dl", "magnet:?c", "hash", "http://info", null, null);
        var client = new QueryAwareIndexerSearchClient(new Dictionary<string, IReadOnlyList<IndexerRelease>>(StringComparer.OrdinalIgnoreCase) {
            ["author preferred translation"] = [release],
        });
        var runner = Runner(client, Settings(), DownloadProtocol.Torrent);

        await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book),
            CancellationToken.None,
            customQuery: "  author preferred translation  ");

        Assert.Equal(["author preferred translation"], client.Queries);
    }

    [Fact]
    public void QueryLadderBuildsContextRichRungsPerKind() {
        var policies = Policies(
            new BookAcquisitionPolicyModule(),
            new MovieAcquisitionPolicyModule(),
            new MusicAcquisitionPolicyModule(),
            new TvAcquisitionPolicyModule());
        var book = new AcquisitionSearchInput(Guid.NewGuid(), "Book", "Author", EntityKind.Book);
        var album = new AcquisitionSearchInput(Guid.NewGuid(), "Discovery", "Daft Punk", EntityKind.AudioLibrary);
        var series = new AcquisitionSearchInput(Guid.NewGuid(), "Game of Thrones", null, EntityKind.VideoSeries);
        var movie = new AcquisitionSearchInput(Guid.NewGuid(), "Dune", null, EntityKind.Movie, Year: 2021);
        var movieWithoutYear = new AcquisitionSearchInput(Guid.NewGuid(), "Dune", null, EntityKind.Movie);

        Assert.Equal(["Book Author", "Book"],
            policies.Get(book.Kind).BuildQueries(book).ToArray());
        Assert.Equal(["Daft Punk Discovery", "Discovery"],
            policies.Get(album.Kind).BuildQueries(album).ToArray());
        Assert.Equal(["Game of Thrones complete", "Game of Thrones"],
            policies.Get(series.Kind).BuildQueries(series).ToArray());
        // Movies lead with the year when it is known, and collapse to one rung when it isn't.
        Assert.Equal(["Dune 2021", "Dune"],
            policies.Get(movie.Kind).BuildQueries(movie).ToArray());
        Assert.Equal(["Dune"],
            policies.Get(movieWithoutYear.Kind).BuildQueries(movieWithoutYear).ToArray());
    }

    [Fact]
    public async Task ProperPolicyFromSettingsReachesScoring() {
        // A movie search with two same-quality releases — one a PROPER — under a DoNotPrefer override: the
        // revision boost is suppressed, so the higher-seeded plain release wins. Proves the app setting is
        // decoded and threaded into the pure scoring functions via the rules.
        var proper = new IndexerRelease("Movie 1080p BluRay PROPER", 5_000_000_000, 50, 5, DownloadProtocol.Torrent, "http://dl", null, "properhash", "http://i", null, null);
        var plain = new IndexerRelease("Movie 1080p BluRay", 5_000_000_000, 900, 5, DownloadProtocol.Torrent, "http://dl", null, "plainhash", "http://i", null, null);

        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(new FakeIndexerSearchClient([proper, plain])),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new MovieAcquisitionPolicyModule()),
            Settings(ProperDownloadPolicy.DoNotPrefer));

        var outcome = await runner.RunAsync(new AcquisitionSearchInput(Guid.NewGuid(), "Movie", null, EntityKind.Movie), CancellationToken.None);

        // DoNotPrefer drops the proper's revision boost, so seeders break the same-quality tie for the plain release.
        Assert.Equal("Movie 1080p BluRay", outcome.Candidates.First(c => c.Accepted).Release.Title);
    }

    [Fact]
    public async Task SearchRejectsASubtitledSpinOffAndPicksTheExactSeriesTitle() {
        var exact = new IndexerRelease("How.Its.Made.S02.720p.HDTV", 5_000_000_000, 2, 2, DownloadProtocol.Torrent, "http://dl", null, "exact", "http://i", null, null);
        var subtitle = new IndexerRelease("How.Its.Made.Cars.S02.1080p.WEB-DL", 5_000_000_000, 900, 20, DownloadProtocol.Torrent, "http://dl", null, "subtitle", "http://i", null, null);

        var runner = new AcquisitionSearchRunner(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(new FakeIndexerSearchClient([subtitle, exact])),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(DownloadProtocol.Torrent),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new TvAcquisitionPolicyModule()),
            Settings());

        var outcome = await runner.RunAsync(
            new AcquisitionSearchInput(Guid.NewGuid(), "Season 2", null, EntityKind.VideoSeason, Series: "How it's Made", SeasonNumber: 2),
            CancellationToken.None);

        // The spin-off names a DIFFERENT work, so it is rejected outright (not merely outranked) —
        // otherwise it would win the auto-pick whenever the exact title is absent or lower quality.
        Assert.Equal(exact.Title, outcome.Candidates[0].Release.Title);
        Assert.True(outcome.Candidates[0].Accepted);
        var spinOff = outcome.Candidates.Single(candidate => candidate.Release.Title == subtitle.Title);
        Assert.False(spinOff.Accepted);
        Assert.Contains(ReleaseRejectionReason.TitleMismatch, spinOff.Rejections);
    }

    /// <summary>Builds a real SettingsService over an in-memory override map; an unset AcquisitionDownloadPropers defaults to prefer-and-upgrade.</summary>
    private static SettingsService Settings(ProperDownloadPolicy? policy = null) => Settings(null, policy);

    private static SettingsService Settings(DownloadProtocol preferredProtocol, ProperDownloadPolicy? policy = null) =>
        Settings((DownloadProtocol?)preferredProtocol, policy);

    private static SettingsService Settings(DownloadProtocol? preferredProtocol, ProperDownloadPolicy? policy) {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        if (policy is { } chosen) {
            overrides[AppSettings.Acquisition.DownloadPropers.Key] = System.Text.Json.JsonSerializer.Serialize(chosen.ToCode());
        }
        if (preferredProtocol is { } preferred) {
            overrides[AppSettings.Acquisition.PreferredProtocol.Key] = System.Text.Json.JsonSerializer.Serialize(preferred.ToCode());
        }

        return new SettingsService(new FakeSettingsPersistence(overrides));
    }

    private static AcquisitionSearchRunner Runner(
        IIndexerSearchClient client,
        SettingsService settings,
        params DownloadProtocol[] protocols) =>
        new(
            new FakeIndexerConfigStore(),
            new FakeClientFactory(client),
            new FakeProfileStore(),
            new FakeBlocklistStore("unrelated"),
            new FakeDownloadClientConfigStore(protocols),
            new FakeIndexerStatusStore(),
            new IndexerQueryWindow(),
            Policies(new BookAcquisitionPolicyModule()),
            settings);

    private static AcquisitionPolicyRegistry Policies(params IAcquisitionPolicyModule[] modules) {
        // The production registry now verifies complete definition-family coverage at construction.
        // Tests override only the family under examination and inherit the real modules for the rest.
        var suppliedFamilies = modules
            .Select(AcquisitionStrategyRegistration.FamilyOf)
            .ToHashSet();
        IAcquisitionPolicyModule[] defaults = [
            new BookAcquisitionPolicyModule(),
            new MovieAcquisitionPolicyModule(),
            new MusicAcquisitionPolicyModule(),
            new TvAcquisitionPolicyModule()
        ];
        return new AcquisitionPolicyRegistry([
            .. modules,
            .. defaults.Where(module => !suppliedFamilies.Contains(AcquisitionStrategyRegistration.FamilyOf(module)))
        ]);
    }

    private sealed class FakeSettingsPersistence(IReadOnlyDictionary<string, string> overrides) : ISettingsPersistence {
        public Task<IReadOnlyDictionary<string, string>> LoadSettingOverridesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(overrides);
        public Task SaveSettingOverrideAsync(string key, string valueJson, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SaveSettingOverridesAsync(IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task ReplaceSettingOverridesAsync(IReadOnlyDictionary<string, string> upserts, IReadOnlyCollection<string> deletes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteSettingOverrideAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<LibraryRoot>> ListLibraryRootsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LibraryRoot?> GetLibraryRootAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LibraryRoot> AddLibraryRootAsync(LibraryRoot state, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<LibraryRoot> SaveLibraryRootAsync(LibraryRoot state, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteLibraryRootAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class QueryAwareIndexerSearchClient(IReadOnlyDictionary<string, IReadOnlyList<IndexerRelease>> byQuery) : IIndexerSearchClient {
        public List<string> Queries { get; } = [];
        public IndexerKind Kind => IndexerKind.Prowlarr;
        public Task<IReadOnlyList<IndexerRelease>> SearchAsync(IndexerConnection connection, IndexerQuery query, CancellationToken cancellationToken) {
            Queries.Add(query.Text);
            return Task.FromResult(byQuery.GetValueOrDefault(query.Text) ?? []);
        }
        public Task<IndexerConnectionTest> TestAsync(IndexerConnection connection, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class ConnectionAwareIndexerSearchClient(
        IReadOnlyDictionary<Guid, IReadOnlyList<IndexerRelease>> byConnection) : IIndexerSearchClient {
        public IndexerKind Kind => IndexerKind.Prowlarr;
        public Task<IReadOnlyList<IndexerRelease>> SearchAsync(
            IndexerConnection connection,
            IndexerQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(byConnection.GetValueOrDefault(connection.Id) ?? []);
        public Task<IndexerConnectionTest> TestAsync(
            IndexerConnection connection,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static IndexerConfigDetail Config(
        Guid id,
        IndexerKind kind,
        string name,
        int priority) =>
        new(id, kind, name, "http://x", true, priority, [], true, "key");

    private sealed class FakeIndexerConfigStore : IIndexerConfigStore {
        private readonly IReadOnlyList<IndexerConfigDetail> _configs;

        public FakeIndexerConfigStore(params IndexerConfigDetail[] configs) {
            _configs = configs.Length > 0
                ? configs
                : [Config(Guid.NewGuid(), IndexerKind.Prowlarr, "Indexer", priority: 25)];
        }

        public Task<IReadOnlyList<IndexerConfigDetail>> ListDetailsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_configs);

        public Task<IReadOnlyList<IndexerConfigSummary>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IndexerConfigDetail?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IndexerConfigSummary> SaveAsync(IndexerConfigSaveCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeClientFactory : IIndexerSearchClientFactory {
        private readonly IReadOnlyDictionary<IndexerKind, IIndexerSearchClient> _clients;

        public FakeClientFactory(params IIndexerSearchClient[] clients) {
            _clients = clients.ToDictionary(client => client.Kind);
        }

        public IIndexerSearchClient Get(IndexerKind kind) => _clients[kind];
    }

    private sealed class FakeIndexerSearchClient(
        IReadOnlyList<IndexerRelease> releases,
        IndexerKind kind = IndexerKind.Prowlarr) : IIndexerSearchClient {
        public int SearchCount { get; private set; }
        public IndexerKind Kind => kind;
        public List<IndexerQuery> Queries { get; } = [];
        public Task<IReadOnlyList<IndexerRelease>> SearchAsync(IndexerConnection connection, IndexerQuery query, CancellationToken cancellationToken) {
            SearchCount++;
            Queries.Add(query);
            return Task.FromResult(releases);
        }
        public Task<IndexerConnectionTest> TestAsync(IndexerConnection connection, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TimedOutIndexerSearchClient(bool healthy) : IIndexerSearchClient {
        public int SearchCount { get; private set; }
        public IndexerKind Kind => IndexerKind.Prowlarr;

        public Task<IReadOnlyList<IndexerRelease>> SearchAsync(
            IndexerConnection connection,
            IndexerQuery query,
            CancellationToken cancellationToken) {
            SearchCount++;
            return Task.FromException<IReadOnlyList<IndexerRelease>>(
                new TaskCanceledException("The configured HttpClient.Timeout elapsed."));
        }

        public Task<IndexerConnectionTest> TestAsync(IndexerConnection connection, CancellationToken cancellationToken) =>
            Task.FromResult(new IndexerConnectionTest(healthy, healthy ? "Healthy" : "Unavailable"));
    }

    private sealed class CallerCancelledIndexerSearchClient : IIndexerSearchClient {
        public IndexerKind Kind => IndexerKind.Prowlarr;

        public Task<IReadOnlyList<IndexerRelease>> SearchAsync(
            IndexerConnection connection,
            IndexerQuery query,
            CancellationToken cancellationToken) {
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The cancelled token should have thrown.");
        }

        public Task<IndexerConnectionTest> TestAsync(IndexerConnection connection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeProfileStore : IBookAcquisitionProfileStore {
        public bool Upgrades { get; set; }
        public Task<bool> GetAutoUpgradeAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => Task.FromResult(Upgrades);
        public Task<BookAcquisitionRules> GetRulesAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => Task.FromResult(BookAcquisitionRules.Default);
        public Task<BookImportProfile?> GetImportProfileAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> GetAutoPickAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> GetAutoRedownloadAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetDownloadCategoryAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<BookAcquisitionProfileView>> ListAsync(
            bool hideNsfw,
            IReadOnlySet<Guid>? allowedRootIds,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BookAcquisitionProfileView?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<BookAcquisitionProfileView> SaveAsync(BookAcquisitionProfileSaveCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordedCoverage(string identity) : ITvPayloadObservationStore {
        public Task RecordAsync(Guid acquisitionId, TvPayloadObservation observation, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<TvPayloadObservation>> ListAsync(AcquisitionSearchInput input, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TvPayloadObservation>>([new(identity, DateTimeOffset.UtcNow, [new("Show.S01E01E02.mkv", 1000)])]);
    }

    private sealed class CoverageTargets(string root, string owned) : IImportTargetIndex {
        public Task<TvSeriesDiskLayout?> GetTvLayoutAsync(Guid entityId, CancellationToken cancellationToken) =>
            Task.FromResult<TvSeriesDiskLayout?>(new(entityId, root, new Dictionary<int, TvSeasonDiskLayout> {
                [1] = new(Guid.NewGuid(), root, new Dictionary<int, string> { [1] = owned, [2] = owned })
            }));
        public Task<IReadOnlyList<TvEpisodeTitle>> GetSeasonEpisodeTitlesAsync(Guid entityId, int seasonNumber, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TvEpisodeTitle>>([new(1, "First Story"), new(2, "Second Story")]);
        public Task<MovieDiskTarget?> GetMovieTargetAsync(Guid entityId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AlbumDiskTarget?> GetAlbumTargetAsync(Guid entityId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeBlocklistStore(string identity) : IAcquisitionBlocklistStore {
        public Task<IReadOnlySet<string>> GetIdentitiesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { identity });
        public Task AddAsync(BlocklistAddRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<AcquisitionBlocklistEntry>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeIndexerStatusStore : IIndexerStatusStore {
        public List<(Guid IndexerConfigId, string Message)> Failures { get; } = [];
        public List<Guid> Cleared { get; } = [];

        public Task<IReadOnlyDictionary<Guid, IndexerHealth>> GetAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, IndexerHealth>>(new Dictionary<Guid, IndexerHealth>());
        public Task RecordFailureAsync(Guid indexerConfigId, string message, CancellationToken cancellationToken) {
            Failures.Add((indexerConfigId, message));
            return Task.CompletedTask;
        }
        public Task RecordSuccessAsync(Guid indexerConfigId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ClearAsync(Guid indexerConfigId, CancellationToken cancellationToken) {
            Cleared.Add(indexerConfigId);
            return Task.CompletedTask;
        }
    }

    /// <summary>Supplies only the enabled-protocol set the runner consults; everything else is unused by the search path.</summary>
    private sealed class FakeDownloadClientConfigStore(params DownloadProtocol[] protocols) : IDownloadClientConfigStore {
        public Task<IReadOnlyList<DownloadProtocol>> GetEnabledProtocolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DownloadProtocol>>(protocols);
        public Task<IReadOnlyList<DownloadClientSummary>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DownloadClientDetail>> ListDetailsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DownloadClientDetail?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DownloadClientDetail?> GetDefaultAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DownloadClientDetail?> GetDefaultAsync(DownloadProtocol protocol, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DownloadClientDetail>> ListEnabledAsync(DownloadProtocol protocol, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DownloadClientSummary> SaveAsync(DownloadClientSaveCommand command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
