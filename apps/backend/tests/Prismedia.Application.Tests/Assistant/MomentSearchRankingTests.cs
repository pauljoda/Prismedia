using Prismedia.Application.Assistant.Moments;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>
/// Guards deterministic moment ranking: rare terms that co-occur in dialogue outrank common ones,
/// theme-song lines and weak tails are dropped, and every candidate carries timed evidence.
/// </summary>
public sealed class MomentSearchRankingTests {
    private static readonly Guid Sick = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Beach = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Gym = Guid.Parse("00000000-0000-0000-0000-0000000000a3");

    [Fact]
    public void CoOccurringDialogueOutranksScatteredMentions() {
        var hits = Hits(
            [
                Cue(Sick, "pikachu", 600, "Pikachu, you're burning up!"),
                Cue(Sick, "fever", 612, "He has a fever. We need Nurse Joy."),
                Cue(Beach, "pikachu", 300, "Pikachu, look at the waves!"),
                Cue(Gym, "pikachu", 900, "Pikachu, use Thunderbolt!")
            ],
            []);

        var result = MomentSearchService.Rank(["pikachu", "fever"], hits, 5);

        Assert.Equal(Sick, result.Candidates[0].EntityId);
        Assert.Equal(595, result.Candidates[0].BestMomentSeconds!.Value, 0); // starts five seconds before the first matching line
        Assert.Contains(result.Candidates[0].Evidence, evidence => evidence.Kind == AssistantEvidenceKind.SubtitleCue.ToCode());
    }

    [Fact]
    public void DropsLinesRepeatedAcrossManyEpisodes() {
        const string theme = "I wanna be the very best";
        var hits = Hits(
            [Cue(Beach, "best", 10, theme), Cue(Gym, "best", 700, "You're the best trainer I know")],
            [],
            repeated: new HashSet<string> { MomentSearchService.NormalizeCue(theme) });

        var result = MomentSearchService.Rank(["best"], hits, 5);

        Assert.DoesNotContain(result.Candidates, candidate => candidate.EntityId == Beach);
        Assert.Equal(Gym, Assert.Single(result.Candidates).EntityId);
    }

    [Fact]
    public void OverviewEvidenceCountsWithoutSubtitles() {
        var hits = Hits([], [new MomentTextHit(Sick, AssistantEvidenceKind.Overview, "sick", "Pikachu falls sick and Ash rushes to the Pokémon Center.")]);

        var result = MomentSearchService.Rank(["sick"], hits, 5);

        var candidate = Assert.Single(result.Candidates);
        Assert.Equal(Sick, candidate.EntityId);
        Assert.Null(candidate.BestMomentSeconds);
    }

    [Fact]
    public void ReturnsNothingWithoutMatches() =>
        Assert.Empty(MomentSearchService.Rank(["pikachu"], Hits([], []), 5).Candidates);

    private static MomentCueHit Cue(Guid entity, string term, double start, string text) =>
        new(entity, Guid.NewGuid(), term, start, start + 3, text, "en", null);

    private static MomentSearchHits Hits(IReadOnlyList<MomentCueHit> cues, IReadOnlyList<MomentTextHit> texts, IReadOnlySet<string>? repeated = null) {
        var entities = new[] { Sick, Beach, Gym }.ToDictionary(
            id => id,
            id => new MomentEntityInfo(id, EntityKind.VideoEpisode.ToCode(), $"Episode {id.ToString()[^1]}", null, "Pocket Critters", 1, (int)(id.ToByteArray()[15] - 0xa0), true));
        return new MomentSearchHits(cues, texts, entities, 3, repeated ?? new HashSet<string>());
    }
}
