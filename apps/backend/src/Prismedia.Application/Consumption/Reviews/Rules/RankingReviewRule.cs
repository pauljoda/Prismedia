using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Ranks each kind that has at least three entries, for the kinds that mattered most.</summary>
public sealed class RankingReviewRule : ActivityReviewRule {
    private const int LeastEntries = 3;
    private const int MostEntries = 5;
    private const int MostRankings = 5;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) => facts.Ledger.RankedKinds
        .Select(kind => {
            var measure = facts.RankingMeasure(kind);
            var entries = facts.Ledger.Ranking(kind, measure);
            return new ActivityReviewRankingCard(kind, measure, entries.Take(MostEntries).Select(entry => entry.Entry(measure)).ToArray(), entries.Count);
        })
        .Where(card => card.Count >= LeastEntries)
        .Take(MostRankings);
}
