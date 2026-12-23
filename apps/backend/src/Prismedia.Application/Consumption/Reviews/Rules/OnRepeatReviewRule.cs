using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Finds the song played most on one day.</summary>
public sealed class OnRepeatReviewRule : ActivityReviewRule {
    private const int LeastPlays = 5;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var best = facts.Ledger.Parts
            .Where(part => ActivityReviewLedger.Policy(part.Entity).CountsPlays)
            .SelectMany(part => part.Days.Select(day => new ActivityReviewOnRepeatCard(
                part.Entity.Id,
                day.Key,
                day.Value.CountOf(ConsumptionEventKind.Accessed),
                part.Total.CountOf(ConsumptionEventKind.Accessed))))
            .Where(day => day.PlayCount >= LeastPlays)
            .OrderByDescending(day => day.PlayCount)
            .ThenByDescending(day => day.TotalPlayCount)
            .ThenBy(day => day.Day)
            .ThenBy(day => day.TitleId)
            .FirstOrDefault();
        if (best is not null) yield return best;
    }
}
