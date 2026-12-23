using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Adds up every review that has any activity.</summary>
public sealed class TotalReviewRule : ActivityReviewRule {
    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var total = facts.Ledger.Everything.Total;
        yield return new ActivityReviewTotalCard(
            total.Seconds,
            total.SecondsOf(ConsumptionActivityKind.Viewing),
            total.SecondsOf(ConsumptionActivityKind.Listening),
            total.SecondsOf(ConsumptionActivityKind.Reading),
            total.CountOf(ConsumptionEventKind.Accessed),
            total.CountOf(ConsumptionEventKind.Completed),
            total.CountOf(ConsumptionEventKind.Skipped),
            facts.Ledger.Titles.Count,
            facts.Ledger.ActiveDays.Count);
    }
}
