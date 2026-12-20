using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;

namespace Prismedia.Application.Tests.Assistant;

public sealed class SeriesAssessmentTests {
    private static readonly SeriesOptimizationRequest Plan = new(true, false, 1080, null, null, null);
    private readonly List<AssistantEpisodeSnapshot> episodes = [];
    private readonly Dictionary<Guid, EpisodeState> facts = [];

    private Guid Add(int number, int rate = 5000000, int season = 1, int height = 1080, double runtime = 1400,
        string language = "english", bool missing = false, string codec = "avc") {
        var id = Guid.NewGuid();
        episodes.Add(new(id, $"Episode {number}", season, number, false, false, missing, missing ? 0 : 1, false, "2000-01-01", []));
        facts[id] = new(missing ? null : height, null, false, false, Media: missing ? null :
            new(1920, height, codec, 24, runtime, rate, 1, [language], 2, 1));
        return id;
    }

    private SeriesAssessment Assess(SeriesOptimizationRequest plan) {
        AssistantSeriesSnapshot series = new("Series", episodes);
        var report = new AssistantSeriesReview(null!, TimeProvider.System).Evaluate(series, new(Guid.NewGuid(), null), true);
        return SeriesAssessmentService.Evaluate(plan, series, report, facts);
    }

    [Fact]
    public void WeakCopySearchRequiresComparablePeersAndExplicitPermissionAtTheTarget() {
        var weak = Add(1, 800000);
        Add(2);
        Add(3);
        Add(4, codec: "hevc");
        Add(5, season: 2);
        var allowed = Plan with { IncludeLowBitrate = true };
        Assert.DoesNotContain(Assess(allowed).Episodes, item => item.Episode.CanSearch);
        Add(6);
        var preview = Assess(Plan);
        var anomaly = Assert.Single(preview.Episodes, item => item.CanIncludeLowBitrate);
        Assert.Equal(weak, anomaly.Episode.EpisodeId);
        Assert.False(anomaly.Episode.CanSearch);
        Assert.Equal(weak, Assert.Single(Assess(allowed).Episodes, item => item.Episode.CanSearch).Episode.EpisodeId);
        Assert.DoesNotContain(Assess(allowed with { TargetHeight = 720 }).Episodes, item => item.Episode.CanSearch);
        facts[weak] = facts[weak] with { Restored = true };
        Assert.DoesNotContain(Assess(allowed).Episodes, item => item.Episode.CanSearch);
    }

    [Fact]
    public void SeparatesRequestsSearchesAndEvidenceThatNeedsHumanReview() {
        Add(1);
        Add(2);
        Add(3);
        var odd = Add(4, runtime: 480, language: "japanese");
        var below = Add(5, height: 720);
        Add(6, missing: true);
        Add(7, season: 0, height: 720);
        var paused = Add(8, height: 720);
        facts[paused] = facts[paused] with { Paused = true };
        var preview = Assess(Plan);
        var warning = Assert.Single(preview.Episodes, item => item.Episode.EpisodeId == odd);
        Assert.True(warning.NeedsReview);
        Assert.Contains(warning.Episode.Reasons, reason => reason.Contains("runtime", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(warning.Episode.Reasons, reason => reason.Contains("english"));
        Assert.Equal(below, Assert.Single(preview.Episodes, item => item.Episode.CanSearch).Episode.EpisodeId);
        Assert.DoesNotContain(preview.Episodes, item => item.Episode.CanRequest);
        Assert.Single(Assess(Plan with { RequestMissing = true }).Episodes, item => item.Episode.CanRequest);
        Assert.DoesNotContain(Assess(Plan with { TargetHeight = null }).Episodes, item => item.Outstanding);
    }
}
