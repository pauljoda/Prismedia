using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Names the people seen in the most titles, when at least three were seen in two or more.</summary>
public sealed class PeopleReviewRule() : ConnectionReviewRule(leastConnections: 3, mostConnections: 5, leastTitles: 2) {
    /// <inheritdoc />
    protected override ActivityReviewLinks LinksOf(ActivityReviewFacts facts) => facts.Cast;

    /// <inheritdoc />
    protected override ActivityReviewCard Card(IReadOnlyList<ActivityReviewConnection> connections) => new ActivityReviewPeopleCard(connections);
}
