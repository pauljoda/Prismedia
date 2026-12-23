using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>What one period of a person's own watching, listening and reading adds up to.</summary>
/// <param name="ViewingSeconds">Time watching.</param>
/// <param name="ListeningSeconds">Time listening.</param>
/// <param name="ReadingSeconds">Time reading.</param>
/// <param name="Finished">Titles, episodes and tracks finished.</param>
/// <param name="ActiveDays">Days with any activity.</param>
/// <param name="Top">Biggest entries, most time first.</param>
public sealed record AssistantStats(
    double ViewingSeconds,
    double ListeningSeconds,
    double ReadingSeconds,
    int Finished,
    int ActiveDays,
    IReadOnlyList<AssistantStatsEntry> Top) {
    /// <summary>All time in the period.</summary>
    public double TotalSeconds => ViewingSeconds + ListeningSeconds + ReadingSeconds;
}

/// <summary>One title, show, artist, author or genre in the totals.</summary>
/// <param name="Id">Entity it stands for.</param>
/// <param name="Kind">Entity kind code.</param>
/// <param name="Title">Title or name.</param>
/// <param name="Seconds">Time spent.</param>
/// <param name="Finished">How many of its items were finished.</param>
public sealed record AssistantStatsEntry(Guid Id, string Kind, string Title, double Seconds, int Finished);

/// <summary>Adds up the current person's own activity, limited to what they may still see.</summary>
public interface IAssistantStatsReader {
    /// <summary>Totals the days from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    /// <param name="from">First day.</param>
    /// <param name="to">Last day.</param>
    /// <param name="activity">Only this kind of activity, or null for all of it.</param>
    /// <param name="group">How the top list is grouped.</param>
    /// <param name="limit">Most entries in the top list.</param>
    /// <param name="hideNsfw">Whether adult content is left out.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AssistantStats> ReadAsync(
        DateOnly from, DateOnly to, ConsumptionActivityKind? activity, AssistantStatsGroup group, int limit, bool hideNsfw, CancellationToken cancellationToken);
}
