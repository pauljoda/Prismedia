using System.ComponentModel;
using System.Text;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Additional pages are available directly in the client without further model calls.</summary>
public sealed record ReadActivityArgs(
    [property: Description("Rolling days to include. Default 7, 1 for the last 24 hours, 0 for all retained history.")] int Days = 7,
    [property: Description("Optional source code. Omit to cover all sources.")] string? Source = null,
    [property: Description("Only applied changes and reversals. False includes checks and findings too.")] bool ChangesOnly = false,
    [property: Description("Rows to skip for a follow-up page. Start at zero.")] int Offset = 0);

/// <summary>Grounds answers about previous work in persisted receipts, independent of the open chat.</summary>
public sealed class ReadActivityTool(IAssistantActivityReader reader) : AssistantTool<ReadActivityArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ReadActivity;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;
    /// <inheritdoc />
    protected override string Description => "Read what AI changed or found across chats and background automation. Sources: " +
        string.Join(", ", Enum.GetValues<AssistantActivitySource>().Select(s => s.ToCode())) +
        ". Includes totals and a browsable list. No writes.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ReadActivityArgs arguments, AssistantToolContext context, CancellationToken token) {
        var query = new AssistantActivityQuery(arguments.Days, arguments.Source, arguments.ChangesOnly, arguments.Offset);
        if (!query.Valid) return AssistantToolOutcome.Failed("Use a listed source, 0–3650 days and a nonnegative offset.");
        var page = await reader.ReadAsync(query, context.HideNsfw, token);
        var text = new StringBuilder(page.IncludesBackground ? "Your own chat decisions and visible background work." : "Only your own chat decisions. Background work requires an administrator.");
        var window = page.Days == 0 ? "All retained records" : $"Last {page.Days} days";
        text.AppendLine($" {window} through {page.AsOf:u}. Latest decision per chat action. Changes include reversals.");
        foreach (var c in page.Counts) text.AppendLine($"{c.Source}: {c.Changes} changed or reversed of {c.Total} records.");
        text.AppendLine($"Matching rows: {page.Total}. Offset {page.Offset}. Showing {page.Items.Count}. Local inspections retain the latest finding. Assisted searches cover up to 30 days.");
        foreach (var row in page.Items) {
            var detail = Short(row.Detail);
            var target = row.EntityId is { } id ? $" | entity {id}" : "";
            text.AppendLine($"{row.At:u} {row.Source} {(row.Changed ? "change" : "activity")} | {Short(row.Title)} | {detail}{target}");
        }
        return new(text.ToString(), Output(page));

        static string Short(string value) => value.Length > 220 ? value[..220] + "…" : value;
    }
}
