using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Names the tags the most titles carry, when at least three are on three or more.</summary>
public sealed class TagsReviewRule() : ConnectionReviewRule(leastConnections: 3, mostConnections: 6, leastTitles: 3) {
    /// <inheritdoc />
    protected override ActivityReviewLinks LinksOf(ActivityReviewFacts facts) => facts.Tags;

    /// <inheritdoc />
    protected override ActivityReviewCard Card(IReadOnlyList<ActivityReviewConnection> connections) => new ActivityReviewTagsCard(connections);
}
