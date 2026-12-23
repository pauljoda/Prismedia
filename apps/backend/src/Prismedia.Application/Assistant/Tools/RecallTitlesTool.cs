using System.ComponentModel;
using System.Text;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>One prior reply, one list within it, and a page of the original positions.</summary>
public sealed record RecallTitlesArgs(
    [property: Description("1 for the previous reply, 2 for the one before it, and so on.")] int TurnsBack = 1,
    [property: Description("One-based list number in that reply. Defaults to the last list.")] int? ListNumber = null,
    [property: Description("First original position to read, starting at 1. Up to 25 titles per call.")] int Start = 1);

/// <summary>Lets a follow-up refer to what was shown, even if shelf order has changed since then.</summary>
public sealed class RecallTitlesTool(IAssistantTitleRecall titles) : AssistantTool<RecallTitlesArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.RecallTitles;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;
    /// <inheritdoc />
    protected override string Description => "Read back the lists that lookups returned for an earlier reply, with ids, in their original order. Only needed for titles your reply left out: " +
        "the entity links in earlier replies already carry their ids.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(RecallTitlesArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (arguments.TurnsBack < 1 || arguments.TurnsBack > context.PriorRuns.Count)
            return AssistantToolOutcome.Failed("That reply is outside the available conversation history.");
        var lists = await titles.RecallAsync(context.PriorRuns[arguments.TurnsBack - 1], context.UserId, context.HideNsfw, cancellationToken);
        if (lists.Count == 0) return AssistantToolOutcome.Failed("No saved title list for that reply. Ask which titles the person meant.");
        var number = arguments.ListNumber ?? lists.Count;
        var inventory = string.Join(", ", lists.Select((list, index) => $"{index + 1}. {list.Tool} ({list.Items.Count})"));
        if (number < 1 || number > lists.Count) return AssistantToolOutcome.Failed($"Choose a list from {inventory}.");
        var items = lists[number - 1].Items;
        if (arguments.Start < 1 || arguments.Start > items.Count) return AssistantToolOutcome.Failed($"Choose a position from 1 to {items.Count}.");
        var end = Math.Min(items.Count, arguments.Start + 24);
        var text = new StringBuilder($"Lists in this reply: {inventory}. Reading list {number}, positions {arguments.Start} to {end} of {items.Count}.");
        for (var index = arguments.Start - 1; index < end; index++) {
            var item = items[index];
            text.AppendLine().Append(index + 1).Append(". ").Append(item is null ? "Unavailable" : GetEntityTool.Describe(item));
        }
        if (end < items.Count) text.AppendLine().Append($"For the next page use start {end + 1}. Do not treat this page as the whole list.");
        return new AssistantToolOutcome(text.ToString(), Output(new { count = items.Count, listNumber = number }));
    }
}
