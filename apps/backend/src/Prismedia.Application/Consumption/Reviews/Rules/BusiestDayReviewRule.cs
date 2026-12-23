using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Picks out the fullest day once there are five active days to compare it with.</summary>
public sealed class BusiestDayReviewRule : ActivityReviewRule {
    private const int LeastDays = 5;
    private const int ShownTitles = 4;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var days = facts.Ledger.ActiveDays;
        if (days.Count < LeastDays) yield break;

        var amounts = days.Select(day => day.Amount).Order().ToArray();
        var typical = (amounts[(amounts.Length - 1) / 2] + amounts[amounts.Length / 2]) / 2;
        var (busiest, amount) = days.MaxBy(day => day.Amount);
        if (amount <= typical) yield break;

        var titles = facts.Ledger.TitlesBetween(busiest, busiest);
        yield return new ActivityReviewBusiestDayCard(
            busiest,
            amount,
            typical,
            titles.Count,
            titles.Take(ShownTitles).Select(title => title.Entity.Id).ToArray());
    }
}
