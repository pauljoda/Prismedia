using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Shows when things are started, once there are enough starts on enough days to call it a habit.</summary>
public sealed class RhythmReviewRule : ActivityReviewRule {
    private const int LeastOpens = 20;
    private const int LeastDays = 7;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        if (facts.Ledger.Everything.Total.CountOf(ConsumptionEventKind.Accessed) < LeastOpens || facts.OpenedDays < LeastDays) yield break;

        var hours = Enumerable.Range(0, 24).Select(hour => facts.DaysByHour.TryGetValue(hour, out var days) ? days.Count : 0).ToArray();
        var weekdays = Enum.GetValues<DayOfWeek>()
            .Select(weekday => facts.Ledger.ActiveDays.Where(day => day.Day.DayOfWeek == weekday).Sum(day => day.Amount))
            .ToArray();
        yield return new ActivityReviewRhythmCard(hours, Array.IndexOf(hours, hours.Max()), weekdays, Array.IndexOf(weekdays, weekdays.Max()));
    }
}
