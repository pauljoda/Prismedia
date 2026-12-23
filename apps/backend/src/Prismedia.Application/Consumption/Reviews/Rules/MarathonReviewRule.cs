using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>
/// Finds the day the most parts of one title were taken in. It counts active time, never finishes, because
/// marking a whole season as watched is not a marathon.
/// </summary>
public sealed class MarathonReviewRule : ActivityReviewRule {
    private const int LeastParts = 4;
    private const double LeastSecondsPerPart = 5 * 60;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var best = facts.Ledger.Parts
            .Where(part => ActivityReviewLedger.Policy(part.Entity) is { CountsFinishes: true, IsWork: false })
            .SelectMany(part => part.Days.Select(day => (part.Entity, Title: facts.Ledger.TitleOf(part.Entity), Day: day.Key, day.Value.Seconds)))
            .Where(part => part.Title.Id != part.Entity.Id && part.Seconds >= LeastSecondsPerPart)
            .GroupBy(part => (part.Title.Id, part.Day))
            .Select(day => new ActivityReviewMarathonCard(day.Key.Id, day.First().Entity.Kind, day.Key.Day, day.Count(), day.Sum(part => part.Seconds)))
            .Where(day => day.PartCount >= LeastParts)
            .OrderByDescending(day => day.PartCount)
            .ThenByDescending(day => day.ActiveSeconds)
            .ThenBy(day => day.Day)
            .ThenBy(day => day.TitleId)
            .FirstOrDefault();
        if (best is not null) yield return best;
    }
}
