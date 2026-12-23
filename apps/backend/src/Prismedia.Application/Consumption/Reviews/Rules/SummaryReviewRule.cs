using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Closes every review that has any activity.</summary>
public sealed class SummaryReviewRule : ActivityReviewRule {
    private const int MostLeaders = 6;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        yield return new ActivityReviewSummaryCard(
            facts.Ledger.Amount,
            facts.Ledger.Titles.Count,
            facts.Ledger.ActiveDays.Count,
            facts.LongestRunLength,
            facts.Ledger.RankedKinds
                .Select(kind => facts.Ledger.Ranking(kind, facts.RankingMeasure(kind)).FirstOrDefault()?.Entity.Id)
                .OfType<Guid>()
                .Take(MostLeaders)
                .ToArray(),
            ArchetypeReviewRule.Find(facts)?.Archetype);
    }
}
