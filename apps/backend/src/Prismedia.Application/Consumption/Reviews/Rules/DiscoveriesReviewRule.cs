using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Shows titles opened for the first time, when earlier history reaches back far enough to know.</summary>
public sealed class DiscoveriesReviewRule : ActivityReviewRule {
    private const int LeastNew = 3;
    private const int LeastTitles = 8;
    private const int ShownTitles = 6;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        if (facts.Ledger.Titles.Count < LeastTitles || facts.NewTitles is not { Count: >= LeastNew } found) yield break;
        yield return new ActivityReviewDiscoveriesCard(
            found.Count,
            facts.Ledger.Titles.Count,
            found.Take(ShownTitles).Select(title => title.Entity.Id).ToArray());
    }
}
