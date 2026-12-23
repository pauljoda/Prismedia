using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Tells what the period began with, once it is long and varied enough for a beginning to mean something.</summary>
public sealed class FirstReviewRule : ActivityReviewRule {
    private const int LeastDays = 14;
    private const int LeastTitles = 3;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        if (facts.Period.TotalDays < LeastDays || facts.Ledger.Titles.Count < LeastTitles) yield break;

        // A finish or a skip is not a beginning, so only an opening will do.
        if (facts.Ledger.Events.FirstOrDefault(row => row.Kind == ConsumptionEventKind.Accessed) is not { } first) yield break;
        var title = facts.Ledger.TitleOf(first.EntityId);
        var part = title.Id == first.EntityId ? null : facts.Ledger.Find(first.EntityId)?.Title;
        yield return new ActivityReviewFirstCard(title.Id, facts.Calendar.Local(first.At), part);
    }
}
