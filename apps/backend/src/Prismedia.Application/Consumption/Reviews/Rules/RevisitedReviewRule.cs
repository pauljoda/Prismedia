using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>
/// Finds whole titles finished on more than one day. The title must also have been opened on as many days, so
/// a finish that was only toggled does not pass for another viewing.
/// </summary>
public sealed class RevisitedReviewRule : ActivityReviewRule {
    private const int LeastFinishes = 2;
    private const int MostEntries = 4;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var entries = facts.Ledger.Parts
            .Where(part => ActivityReviewLedger.Policy(part.Entity) is { CountsFinishes: true, IsWork: true })
            .Select(part => new ActivityReviewRevisit(part.Entity.Id, part.Days.Values.Count(day =>
                day.CountOf(ConsumptionEventKind.Completed) > 0 && (day.CountOf(ConsumptionEventKind.Accessed) > 0 || day.Seconds > 0))))
            .Where(entry => entry.FinishedDays >= LeastFinishes)
            .OrderByDescending(entry => entry.FinishedDays)
            .Take(MostEntries)
            .ToArray();
        if (entries.Length > 0) yield return new ActivityReviewRevisitedCard(entries);
    }
}
