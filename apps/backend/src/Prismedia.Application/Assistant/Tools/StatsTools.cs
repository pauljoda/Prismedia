using System.ComponentModel;
using System.Globalization;
using System.Text;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for <see cref="ReadStatsTool"/>.</summary>
public sealed record ReadStatsArgs(
    [property: Description("First day, as YYYY-MM-DD. Omit for 30 days before the last day.")] string? From = null,
    [property: Description("Last day, included, as YYYY-MM-DD. Omit for today.")] string? To = null,
    [property: Description("Only \"viewing\", \"listening\" or \"reading\". Omit for all three.")] string? Activity = null,
    [property: Description("What the top list shows: \"title\" adds episodes up by series and tracks by artist (default), \"item\" keeps single episodes and tracks, \"genre\" adds up by genre.")]
    string? GroupBy = null,
    [property: Description("How many entries in the top list, 1 to 25. Defaults to 10.")] int? Limit = null);

/// <summary>Answers how much and what the person watched, listened to and read.</summary>
public sealed class ReadStatsTool(IAssistantStatsReader stats, TimeProvider clock) : AssistantTool<ReadStatsArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ReadStats;

    /// <inheritdoc />
    protected override string Description =>
        "Total this person's own watching, listening and reading time over any dates, with the most-watched series, films, artists, books or " +
        "genres, and the same totals for the period just before for comparison. Use it for \"how much\", \"most watched\", \"most listened\" " +
        "and \"compared to last month\". For all time, start from 2000-01-01.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ReadStatsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        if (!TryDay(arguments.To, today, out var to)) return AssistantToolOutcome.Failed("to must be a date such as 2026-03-31.");
        if (to > today) to = today;
        if (!TryDay(arguments.From, to.AddDays(-29), out var from)) return AssistantToolOutcome.Failed("from must be a date such as 2026-03-01.");
        if (from > to) return AssistantToolOutcome.Failed("from must not be after to.");
        ConsumptionActivityKind? activity = null;
        if (!string.IsNullOrWhiteSpace(arguments.Activity)) {
            if (!arguments.Activity.TryDecodeAs<ConsumptionActivityKind>(out var chosen)) return AssistantToolOutcome.Failed("activity is viewing, listening or reading.");
            activity = chosen;
        }
        var group = AssistantStatsGroup.Title;
        if (!string.IsNullOrWhiteSpace(arguments.GroupBy) && !arguments.GroupBy.TryDecodeAs(out group)) return AssistantToolOutcome.Failed("groupBy is title, item or genre.");

        var limit = Math.Clamp(arguments.Limit ?? 10, 1, 25);
        // Days are saved in the viewer's own time zone, where it can already be tomorrow.
        var current = await stats.ReadAsync(from, to == today ? to.AddDays(1) : to, activity, group, limit, context.HideNsfw, cancellationToken);
        var days = to.DayNumber - from.DayNumber + 1;
        // An all-time question has no period before it.
        var before = days <= 366 * 3
            ? await stats.ReadAsync(from.AddDays(-days), from.AddDays(-1), activity, group, 1, context.HideNsfw, cancellationToken)
            : null;

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd} ({days} days): {Totals(current)}");
        if (before is not null) text.Append(CultureInfo.InvariantCulture, $"\nThe {days} days before that: {Totals(before)}");
        if (current.Top.Count > 0) {
            text.Append(CultureInfo.InvariantCulture, $"\nMost time by {group.ToCode()}:");
            foreach (var entry in current.Top) {
                text.Append(CultureInfo.InvariantCulture, $"\n{entry.Kind} \"{entry.Title}\" (id {entry.Id}): {Time(entry.Seconds)}");
                if (entry.Finished > 0) text.Append(CultureInfo.InvariantCulture, $", {entry.Finished} finished");
            }
        }
        if (group == AssistantStatsGroup.Genre) text.Append("\nA title with several genres counts toward each, so genres add up to more than the total.");
        return new AssistantToolOutcome(text.ToString(), Output(new { from, to, current, before }), TitleIds: current.Top.Select(entry => entry.Id).ToArray());
    }

    private static bool TryDay(string? text, DateOnly otherwise, out DateOnly day) {
        day = otherwise;
        // Models often send a full timestamp for a day.
        return string.IsNullOrWhiteSpace(text) || DateOnly.TryParseExact(text.Trim() is { Length: > 10 } longer ? longer[..10] : text.Trim(),
            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    private static string Totals(AssistantStats stats) {
        if (stats.TotalSeconds <= 0 && stats.Finished == 0) return "nothing recorded.";
        var parts = new List<string>();
        if (stats.ViewingSeconds > 0) parts.Add($"{Time(stats.ViewingSeconds)} watching");
        if (stats.ListeningSeconds > 0) parts.Add($"{Time(stats.ListeningSeconds)} listening");
        if (stats.ReadingSeconds > 0) parts.Add($"{Time(stats.ReadingSeconds)} reading");
        parts.Add($"{stats.Finished} finished");
        parts.Add($"active on {stats.ActiveDays} {(stats.ActiveDays == 1 ? "day" : "days")}");
        return string.Join(", ", parts) + ".";
    }

    private static string Time(double seconds) {
        var minutes = (int)Math.Round(seconds / 60);
        return minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
    }
}
