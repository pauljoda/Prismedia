using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>
/// Sets the period against the one before it. Only when recording covered both, because a period that was half
/// recorded would make this one look like growth.
/// </summary>
public sealed class ComparisonReviewRule : ActivityReviewRule {
    private const double LeastSeconds = 30 * 60;
    private const double LeastCount = 10;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var previous = facts.Period.Previous(facts.Calendar);
        var least = facts.Measure == ActivityReviewMeasure.Time ? LeastSeconds : LeastCount;
        if (facts.PreviousAmount < least || !previous.IsCoveredSince(facts.Beginning.FirstDayOf(facts.Measure))) yield break;
        yield return new ActivityReviewComparisonCard(previous.FirstDay, previous.LastDay, facts.Ledger.Amount, facts.PreviousAmount);
    }
}
