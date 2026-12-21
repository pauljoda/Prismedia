using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Moments;
using Prismedia.Application.Assistant.ProviderEpisodes;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

public sealed class ProviderEpisodeSearchTests {
    private static readonly Guid SeriesId = Guid.NewGuid();
    private static readonly Guid SeasonOneId = Guid.NewGuid();
    private static readonly Guid OwnedEpisodeId = Guid.NewGuid();
    private static readonly Guid WantedEpisodeId = Guid.NewGuid();

    [Fact]
    public async Task MissingMatchesAreReturnedAndOwnedMatchesAreOnlyCounted() {
        var reader = new FakeReader(
            new ProviderSeason(1, new ExternalIdentity("tvdb", "s1"), [
                new ProviderEpisode(1, 1, "Pikachu Catches a Cold", "Pikachu runs a fever.", "1998-04-01"),
                new ProviderEpisode(1, 2, "Fevered Dreams", "Everyone has fevers.", null),
                new ProviderEpisode(1, 3, "Beach Day", "Sun and sand.", null)
            ]),
            new ProviderSeason(2, new ExternalIdentity("tvdb", "s2"), [
                new ProviderEpisode(2, 1, "A Sick Day", "Pikachu stays in bed.", null)
            ]));
        var service = new ProviderEpisodeSearchService(reader, new Catalog());

        var search = await service.SearchAsync(SeriesId, ["fever", "sick"], null, hideNsfw: false, limit: 5, CancellationToken.None);

        Assert.Null(search.Error);
        var result = search.Result!;
        Assert.Equal(1, result.OwnedMatches);
        Assert.Equal(["S1E2", "S2E1"], result.Candidates.Select(item => $"S{item.SeasonNumber}E{item.EpisodeNumber}").Order());
        var wanted = Assert.Single(result.Candidates, item => item.SeasonNumber == 1);
        Assert.Equal(WantedEpisodeId, wanted.LocalEntityId);
        Assert.Equal(RequestMediaKind.Season.ToCode(), wanted.Request.Kind);
        Assert.Equal("s1", wanted.Request.Value);
        Assert.Null(Assert.Single(result.Candidates, item => item.SeasonNumber == 2).LocalEntityId);
    }

    [Fact]
    public async Task SeasonsMissingFromTheLibraryAreReadFirstAndExplicitSeasonsOnly() {
        var reader = new FakeReader();
        var service = new ProviderEpisodeSearchService(reader, new Catalog());

        await service.SearchAsync(OwnedEpisodeId, ["fever"], null, false, 5, CancellationToken.None);
        Assert.Equal(SeriesId, reader.SeriesId);
        Assert.Equal(0, reader.Priority!(7));
        Assert.Equal(1, reader.Priority(1));

        await service.SearchAsync(SeriesId, ["fever"], [3], false, 5, CancellationToken.None);
        Assert.Equal(0, reader.Priority!(3));
        Assert.Equal(int.MaxValue, reader.Priority(1));
    }

    [Theory]
    [InlineData("fevers", "Fever Pitch", 2)]
    [InlineData("nurse joy", "Visiting Nurse Joy", 3)]
    [InlineData("medicine", "Beach Day", 0)]
    public void MatcherFoldsSimpleInflections(string term, string title, double expected) =>
        Assert.Equal(expected, ProviderEpisodeMatcher.Score([term], title, null));

    private sealed class FakeReader(params ProviderSeason[] seasons) : IProviderEpisodeReader {
        public Guid? SeriesId { get; private set; }
        public Func<int, int>? Priority { get; private set; }

        public Task<ProviderSeriesEpisodes?> ReadAsync(Guid seriesId, Func<int, int> priority, int maxSeasons, bool hideNsfw,
            CancellationToken cancellationToken) {
            SeriesId = seriesId;
            Priority = priority;
            return Task.FromResult<ProviderSeriesEpisodes?>(new ProviderSeriesEpisodes("tvdb-plugin", seasons, []));
        }
    }

    private sealed class Catalog : IAssistantCatalogReader {
        public Task<IReadOnlyList<Guid>> VisibleAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<AssistantEntityFacts>> ReadContextAsync(IReadOnlyCollection<Guid> ids, bool hideNsfw, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static AssistantEntityFacts Facts(Guid id, EntityKind kind, string title, int? season = null, int? episode = null,
            bool owned = false, bool wanted = false, Guid? seriesId = null) =>
            new(id, kind.ToCode(), title, null, null, seriesId, null, season, episode, null, null, null, owned, wanted, 0, []);

        public Task<AssistantEntityFacts?> GetAsync(Guid entityId, bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult<AssistantEntityFacts?>(entityId == SeriesId ? Facts(SeriesId, EntityKind.VideoSeries, "Pocket Critters")
                : entityId == OwnedEpisodeId ? Facts(OwnedEpisodeId, EntityKind.VideoEpisode, "Owned", 1, 1, owned: true, seriesId: SeriesId)
                : null);

        public Task<IReadOnlyList<AssistantEntityFacts>> ListChildrenAsync(Guid entityId, bool hideNsfw, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AssistantEntityFacts>>(entityId == SeriesId
                ? [Facts(SeasonOneId, EntityKind.VideoSeason, "Season 1", season: 1)]
                : entityId == SeasonOneId
                    ? [Facts(OwnedEpisodeId, EntityKind.VideoEpisode, "Owned", 1, 1, owned: true),
                       Facts(WantedEpisodeId, EntityKind.VideoEpisode, "Wanted", 1, 2, wanted: true)]
                    : []);

        public Task<IReadOnlyList<(SubtitleCue Cue, string Language, string? Track)>> ReadCuesAsync(Guid entityId, double fromSeconds, double toSeconds,
            bool hideNsfw, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<(SubtitleCue, string, string?)>>([]);

        public Task<IReadOnlyList<AssistantEntityFacts>> FindTitlesAsync(string query, bool hideNsfw, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AssistantEntityFacts>>([]);
    }
}
