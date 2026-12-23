using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Names the leading title, and lets the viewer guess it when there are enough to choose from.</summary>
public sealed class FavoriteReviewRule : ActivityReviewRule {
    private const int ChoiceCount = 4;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var titles = facts.Ledger.Titles.Where(title => title.Amount(facts.Measure) > 0).ToArray();
        if (titles.Length == 0) yield break;

        // Listed by id, so the position of a choice says nothing about its rank.
        var choices = titles.Length < ChoiceCount ? [] : titles.Take(ChoiceCount).Select(title => title.Entity.Id).Order().ToArray();
        yield return new ActivityReviewFavoriteCard(
            titles[0].Entry(facts.Measure),
            titles[0].Amount(facts.Measure) / facts.Ledger.Amount,
            titles[0].FinishedDays,
            choices);
    }
}
