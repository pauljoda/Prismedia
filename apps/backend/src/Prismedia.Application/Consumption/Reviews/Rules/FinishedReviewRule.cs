using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Counts what was finished, once there are three. Each item counts once however often it was finished.</summary>
public sealed class FinishedReviewRule : ActivityReviewRule {
    private const int LeastFinished = 3;
    private const int WallSize = 18;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var finished = facts.Ledger.Parts
            .Where(part => ActivityReviewLedger.Policy(part.Entity).CountsFinishes && part.FinishedDays > 0)
            .ToArray();
        if (finished.Length < LeastFinished) yield break;

        var ids = finished.Select(part => part.Entity.Id).ToHashSet();
        yield return new ActivityReviewFinishedCard(
            finished.Length,
            finished.GroupBy(part => part.Entity.Kind)
                .Select(kind => new ActivityReviewFinishedKind(kind.Key, kind.Count()))
                .OrderByDescending(kind => kind.Count)
                .ThenBy(kind => kind.Kind)
                .ToArray(),
            facts.Ledger.Events.Reverse()
                .Where(row => row.Kind == ConsumptionEventKind.Completed && ids.Contains(row.EntityId))
                .Select(row => facts.Ledger.TitleOf(row.EntityId).Id)
                .Distinct()
                .Take(WallSize)
                .ToArray());
    }
}
