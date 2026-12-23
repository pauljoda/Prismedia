using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Shows how the period went when at least three of its steps had activity.</summary>
public sealed class TimelineReviewRule : ActivityReviewRule {
    private const int LeastSteps = 3;

    /// <inheritdoc />
    public override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var steps = facts.Period.Steps().Select(step => new ActivityReviewStep(
            step.FirstDay,
            step.LastDay,
            facts.Ledger.Everything.Amount(facts.Measure, step.FirstDay, step.LastDay),
            facts.Ledger.TitlesBetween(step.FirstDay, step.LastDay).FirstOrDefault()?.Entity.Id)).ToArray();
        if (steps.Count(step => step.Amount > 0) < LeastSteps) yield break;

        yield return new ActivityReviewTimelineCard(facts.Period.Span, steps, Array.IndexOf(steps, steps.MaxBy(step => step.Amount)));
    }
}
