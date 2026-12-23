using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Names the habit that stands out most, once there is a week of days and more than a couple of titles.</summary>
public sealed class ArchetypeReviewRule : ActivityReviewRule {
    private const int LeastDays = 7;
    private const int LeastTitles = 3;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        if (Find(facts) is { } card) yield return card;
    }

    /// <summary>The habit of a period, or null when there is too little to call one.</summary>
    internal static ActivityReviewArchetypeCard? Find(ActivityReviewFacts facts) {
        // A habit needs everything that was done, so a review of one kind of event has none.
        if (facts.Filter.EventKind is not null
            || facts.Ledger.ActiveDays.Count < LeastDays
            || facts.Ledger.Titles.Count < LeastTitles) return null;

        return ActivityReviewHabit.All
            .Select(habit => habit.Measure(facts))
            .Where(habit => habit.Strength >= 0)
            .OrderByDescending(habit => habit.Strength)
            .ThenBy(habit => habit.Card.Archetype)
            .Select(habit => habit.Card)
            .FirstOrDefault() ?? ActivityReviewHabit.MainPastime(facts);
    }
}
