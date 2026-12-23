using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Shows the longest run of active days, from three days up.</summary>
public sealed class StreakReviewRule : ActivityReviewRule {
    private const int LeastDays = 3;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        if (facts.LongestRun is not { } run || facts.LongestRunLength < LeastDays) yield break;
        yield return new ActivityReviewStreakCard(
            run.First,
            run.Last,
            facts.LongestRunLength,
            facts.Ledger.ActiveDays.Count,
            facts.Ledger.ActiveDays.Select(day => new ActivityReviewDay(day.Day, day.Amount)).ToArray());
    }
}
