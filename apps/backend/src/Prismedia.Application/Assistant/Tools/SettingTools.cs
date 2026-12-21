using System.ComponentModel;
using System.Text.Json;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Search terms for a server preference.</summary>
public sealed record FindSettingsArgs([property: Description("A setting key or a short phrase such as 'scan interval' or 'subtitle downloads'.")] string Query);

/// <summary>One preference and a proposed value in its native JSON type.</summary>
public sealed record ProposeSettingArgs(
    [property: Description("The exact key from the settings search.")] string Key,
    [property: Description("The new value in the setting's JSON type. For a reset, use the returned default value.")] JsonElement Value);

/// <summary>Registry-backed rules shared by discovery, previews and decisions.</summary>
internal static class AssistantSettings {
    // Free text currently means server paths and executable names. Never send these to the model.
    internal static bool Available(SettingDefinition definition) => definition != AppSettings.Assistant.Enabled && definition.Type is
        SettingValueType.Boolean or SettingValueType.Integer or SettingValueType.Decimal or SettingValueType.Select
        or SettingValueType.StringList or SettingValueType.StringMap or SettingValueType.WeightedTermList;

    internal static IEnumerable<SettingDefinition> Search(string query) {
        var terms = AssistantAppActions.Words(query).Where(term => term.Length > 2).Distinct().Take(12).ToArray();
        return AppSettingsRegistry.Definitions.Where(Available)
            .Select(setting => (setting, score: Score(setting, query, terms)))
            .Where(match => match.score > 0)
            .OrderByDescending(match => match.score)
            .Take(4)
            .Select(match => match.setting);
    }

    private static int Score(SettingDefinition setting, string query, string[] terms) {
        if (setting.Key.Equals(query, StringComparison.OrdinalIgnoreCase)) return int.MaxValue;
        var names = AssistantAppActions.Words($"{setting.Key} {setting.Label}").ToHashSet();
        var context = AssistantAppActions.Words($"{setting.GroupLabel} {setting.Description}").ToHashSet();
        return terms.Sum(term => names.Contains(term) ? 5
            : names.Any(name => name.StartsWith(term, StringComparison.Ordinal) || term.StartsWith(name, StringComparison.Ordinal)) ? 3
            : context.Contains(term) ? 1 : 0);
    }

    internal static string Label(SettingDefinition definition, JsonElement value) => value.ValueKind switch {
        JsonValueKind.True => "On",
        JsonValueKind.False => "Off",
        JsonValueKind.String => definition.Options.FirstOrDefault(option => option.Value == value.GetString())?.Label ?? value.ToString(),
        JsonValueKind.Array when definition.Type == SettingValueType.StringList => value.GetArrayLength() == 0
            ? "None" : string.Join(", ", value.EnumerateArray().Select(item => item.GetString())),
        JsonValueKind.Array when definition.Type == SettingValueType.WeightedTermList => value.GetArrayLength() == 0
            ? "None" : string.Join(", ", AppSettings.Subtitles.PreferredLanguages.Read(value)
                .Select(item => $"{item.Term} {item.Weight:+0;-0;0}")),
        JsonValueKind.Object when definition.Type == SettingValueType.StringMap => value.EnumerateObject().Any()
            ? string.Join(", ", value.EnumerateObject().Select(entry =>
                $"{(EntityKindRegistry.TryDescribe(entry.Name, out var kind) ? kind.DisplayName : entry.Name)} → {entry.Value.GetString()}"))
            : "Automatic",
        _ => value.ToString()
    };

    internal static async Task<string?> SaveAsync(
        IConditionalSettingWriter writer, AssistantSettingChange change, bool reverse, CancellationToken cancellationToken) {
        var definition = AppSettingsRegistry.Find(change.Key);
        if (definition is null || !Available(definition)) return "This setting is no longer available in chat.";
        var from = definition.Validate(reverse ? change.After : change.Before);
        var to = definition.Validate(reverse ? change.Before : change.After);
        if (!from.IsValid || !to.IsValid) return "This setting has changed. Ask for a new preview.";
        string? Override(JsonElement value) => JsonElement.DeepEquals(value, definition.DefaultValue) ? null : value.GetRawText();
        return await writer.TryReplaceAsync(change.Key, Override(from.Value), Override(to.Value), cancellationToken)
            ? null : "This setting changed since the card was made. Your newer value was kept. Ask for a fresh preview.";
    }
}

/// <summary>Looks up a few relevant settings without returning the server configuration to the model.</summary>
public sealed class FindSettingsTool(SettingsService settings) : AssistantTool<FindSettingsArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.FindSettings;
    /// <inheritdoc />
    protected override bool AdminOnly => true;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;
    /// <inheritdoc />
    protected override string Description => "Find server preferences, current and default values, constraints and choices. Use before proposing a preference change.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(FindSettingsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var matches = AssistantSettings.Search(arguments.Query?.Trim() ?? string.Empty).ToArray();
        if (matches.Length == 0) return new AssistantToolOutcome("No matching preference. Try shorter keywords. Server paths are managed in Settings.", Output(Array.Empty<string>()));
        var values = await settings.PreviewValuesAsync(matches, cancellationToken);
        var results = matches.Select(match => new {
            match.Key, match.Label, match.Description,
            current = values[match.Key], match.DefaultValue, match.Constraints,
            choices = match.Options.Select(option => new { option.Value, option.Label })
        });
        return new AssistantToolOutcome(AssistantAppActions.Shape(Output(results).GetRawText()), Output(matches.Select(match => match.Label)));
    }
}

/// <summary>Builds an approval card from current, validated values. The model cannot supply the card text.</summary>
public sealed class ProposeSettingTool(SettingsService settings, IAssistantProposalStore proposals, TimeProvider clock)
    : AssistantTool<ProposeSettingArgs> {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ProposeSetting;
    /// <inheritdoc />
    protected override bool AdminOnly => true;
    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Command;
    /// <inheritdoc />
    protected override string Description => "Prepare one preference change for approval. Does not save until approved. Use the exact setting key and a valid value.";

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ProposeSettingArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        if (AppSettingsRegistry.Find(arguments.Key ?? string.Empty) is not { } definition || !AssistantSettings.Available(definition))
            return AssistantToolOutcome.Failed("That preference is unavailable in chat. Search for the setting or use Settings.");
        if (arguments.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return AssistantToolOutcome.Failed("Supply a value.");
        var next = definition.Validate(arguments.Value);
        if (!next.IsValid) return AssistantToolOutcome.Failed(next.Error ?? "Invalid preference value.");
        var current = (await settings.PreviewValuesAsync([definition], cancellationToken))[definition.Key];
        var before = AssistantSettings.Label(definition, current);
        if (JsonElement.DeepEquals(current, next.Value))
            return new AssistantToolOutcome($"{definition.Label} is already {before}. No approval needed.", Output(new { definition.Label }));
        var change = new AssistantSettingChange(definition.Key, definition.GroupLabel, definition.Description, current, next.Value,
            before, AssistantSettings.Label(definition, next.Value), definition.ApplyHint);
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId,
            AssistantActionKind.SetSetting, definition.Label, [], new AssistantProposalValues(Setting: change), AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        var view = proposal.ToView();
        context.Proposed(view);
        return new AssistantToolOutcome($"Awaiting approval for {definition.Label}: {before} → {change.AfterLabel}. Nothing changed yet.", Output(view));
    }
}
