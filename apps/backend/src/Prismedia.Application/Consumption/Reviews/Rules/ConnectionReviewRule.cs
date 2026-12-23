using Prismedia.Contracts.Consumption;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Consumption.Reviews;

/// <summary>Finds what several titles have in common. Counts titles, so one long series cannot decide it alone.</summary>
public abstract class ConnectionReviewRule(int leastConnections, int mostConnections, int leastTitles) : ActivityReviewRule {
    private const int ShownTitles = 4;

    /// <summary>The links this rule reads.</summary>
    protected abstract ActivityReviewLinks LinksOf(ActivityReviewFacts facts);

    /// <summary>The card for the strongest connections.</summary>
    protected abstract ActivityReviewCard Card(IReadOnlyList<ActivityReviewConnection> connections);

    /// <inheritdoc />
    public sealed override IEnumerable<ActivityReviewCard> Tell(ActivityReviewFacts facts) {
        var rank = facts.Ledger.Titles.Select((title, index) => (title, index)).ToDictionary(item => item.title.Entity.Id);
        var links = LinksOf(facts);
        var connections = links.Links
            .GroupBy(link => link.TargetId)
            .Select(target => (
                Target: links.Targets.GetValueOrDefault(target.Key),
                Titles: target.Where(link => facts.Ledger.Find(link.EntityId) is not null)
                    .Select(link => facts.Ledger.TitleOf(link.EntityId).Id)
                    .Distinct()
                    .Where(rank.ContainsKey)
                    .Select(id => rank[id])
                    .OrderBy(item => item.index)
                    .ToArray()))
            .Where(connection => connection.Target is not null && connection.Titles.Length >= leastTitles)
            .OrderByDescending(connection => connection.Titles.Length)
            .ThenByDescending(connection => connection.Titles.Sum(item => item.title.Amount(facts.Measure)))
            .ThenBy(connection => connection.Target!.Title, StringComparer.Ordinal)
            .ThenBy(connection => connection.Target!.Id)
            .Take(mostConnections)
            .Select(connection => new ActivityReviewConnection(
                connection.Target!.Id,
                connection.Titles.Length,
                connection.Titles.Take(ShownTitles).Select(item => item.title.Entity.Id).ToArray()))
            .ToArray();
        if (connections.Length >= leastConnections) yield return Card(connections);
    }
}
