using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Opens every review that has any activity.</summary>
public sealed class OpeningReviewRule : ActivityReviewRule {
    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var kinds = facts.Ledger.Titles.GroupBy(title => title.Entity.Kind)
            .OrderByDescending(kind => kind.Sum(title => title.Amount(facts.Measure)))
            .ThenBy(kind => kind.Key)
            .Select(kind => kind.Key)
            .ToArray();
        yield return new ActivityReviewOpeningCard(kinds, facts.Ledger.Titles.Count);
    }
}
