using System.ComponentModel;
using System.Text.Json;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant.Tools;

/// <summary>Arguments for <see cref="FindAppActionsTool"/>.</summary>
public sealed record FindAppActionsArgs(
    [property: Description("What the person wants to see or do, in a few words, for example \"subtitle language setting\" or \"delete collection\".")]
    string Query);

/// <summary>Arguments for <see cref="DescribeAppActionTool"/>.</summary>
public sealed record DescribeAppActionArgs([property: Description("Action id from find_app_actions.")] string ActionId);

/// <summary>Arguments for <see cref="ReadAppTool"/>.</summary>
public sealed record ReadAppArgs(
    [property: Description("Id of an action marked [read] in find_app_actions.")] string ActionId,
    [property: Description("Values for the action's route parameters, by name.")] IReadOnlyDictionary<string, JsonElement>? RouteValues = null,
    [property: Description("Values for the action's query parameters, by name.")] IReadOnlyDictionary<string, JsonElement>? Query = null,
    [property: Description("The JSON request body, for lookups whose describe_app_action result shows a body schema.")] JsonElement? Body = null);

/// <summary>Arguments for <see cref="ProposeAppActionTool"/>.</summary>
public sealed record ProposeAppActionArgs(
    [property: Description("Id of an action marked [change] in find_app_actions.")] string ActionId,
    [property: Description("One short sentence for the approval card saying exactly what will change, for example \"Turn on automatic subtitle downloads\".")]
    string Summary,
    [property: Description("Values for the action's route parameters, by name.")] IReadOnlyDictionary<string, JsonElement>? RouteValues = null,
    [property: Description("Values for the action's query parameters, by name.")] IReadOnlyDictionary<string, JsonElement>? Query = null,
    [property: Description("The JSON request body, matching the schema from describe_app_action. Read the current state first so unchanged fields keep their values.")]
    JsonElement? Body = null);

/// <summary>Base for tools over the app's own commands.</summary>
public abstract class AppActionTool<TArgs>(IAssistantAppGateway app) : AssistantTool<TArgs> where TArgs : class {
    /// <summary>Gateway to the app's commands.</summary>
    protected IAssistantAppGateway App { get; } = app;

    /// <summary>Finds an action the run's person may use.</summary>
    protected async Task<AssistantAppAction?> FindAsync(string id, AssistantToolContext context, CancellationToken cancellationToken) {
        var actions = await App.CatalogAsync(cancellationToken);
        var action = actions.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));
        return action is not null && AssistantAppActions.IsAvailable(action, context.Authority) ? action : null;
    }

    /// <summary>The failure for an unknown or unavailable action.</summary>
    protected static AssistantToolOutcome Unknown(string id) =>
        AssistantToolOutcome.Failed($"No action named {id} is available to this person. Use find_app_actions.");
}

/// <summary>Searches the app's own commands.</summary>
public sealed class FindAppActionsTool(IAssistantAppGateway app) : AppActionTool<FindAppActionsArgs>(app) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.FindAppActions;

    /// <inheritdoc />
    protected override string Description =>
        "Search everything the app can show or do: settings, libraries, collections, jobs, downloads, requests, users, plugins and more. " +
        "Use it when no other tool covers what the person asks. Actions marked [read] run with read_app and need no approval; " +
        "actions marked [change] become approval cards with propose_app_action.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(FindAppActionsArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var available = (await App.CatalogAsync(cancellationToken)).Where(action => AssistantAppActions.IsAvailable(action, context.Authority)).ToArray();
        var found = AssistantAppActions.Search(available, arguments.Query ?? string.Empty, 15);
        if (found.Count == 0) {
            var areas = available.Select(action => action.Area).OfType<string>().Distinct().Order(StringComparer.Ordinal);
            return new AssistantToolOutcome($"Nothing matched. Areas: {string.Join(", ", areas)}.", Output(Array.Empty<object>()));
        }
        var text = string.Join('\n', found.Select(AssistantAppActions.Line)) +
            "\nCall describe_app_action for parameters before calling read_app or propose_app_action.";
        return new AssistantToolOutcome(text, Output(found.Select(action => new { action.Id, action.Method, action.Summary, action.ReadOnly }).ToArray()));
    }
}

/// <summary>Reads one action's parameters and body schema.</summary>
public sealed class DescribeAppActionTool(IAssistantAppGateway app) : AppActionTool<DescribeAppActionArgs>(app) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.DescribeAppAction;

    /// <inheritdoc />
    protected override string Description => "Read an app action's route and query parameters and its request body schema.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(DescribeAppActionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var action = await FindAsync(arguments.ActionId, context, cancellationToken);
        if (action is null) return Unknown(arguments.ActionId);
        return new AssistantToolOutcome(AssistantAppActions.Describe(action), Output(new { action.Id, action.Method, action.Summary }));
    }
}

/// <summary>Reads app state through a read-only action, as the person.</summary>
public sealed class ReadAppTool(IAssistantAppGateway app) : AppActionTool<ReadAppArgs>(app) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ReadApp;

    /// <inheritdoc />
    protected override string Description =>
        "Run an action marked [read] in find_app_actions and read its JSON response, with exactly the person's own access. " +
        "Lookups never need approval. Secrets are blanked.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Read;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ReadAppArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var action = await FindAsync(arguments.ActionId, context, cancellationToken);
        if (action is null) return Unknown(arguments.ActionId);
        if (!action.ReadOnly) {
            return AssistantToolOutcome.Failed($"{action.Id} changes something. Use propose_app_action so the person can approve it.");
        }
        var (path, error) = AssistantAppActions.BuildPath(action, arguments.RouteValues, arguments.Query, context.HideNsfw);
        if (path is null) return AssistantToolOutcome.Failed(error!);
        var input = arguments.Body is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } given ? given : (JsonElement?)null;
        if (action.BodySchema is not null && input is null) return AssistantToolOutcome.Failed("This lookup needs a request body. Call describe_app_action.");
        if (action.BodySchema is null) input = null;
        var response = await App.ReadAsync(action, path, AssistantAppActions.LimitBody(input, context.HideNsfw), cancellationToken);
        var body = AssistantAppActions.Shape(response.Body);
        var output = Output(new { action.Id, action.Summary, status = response.StatusCode });
        return response.StatusCode is >= 200 and < 300
            ? new AssistantToolOutcome(body, output)
            : new AssistantToolOutcome($"The app answered {response.StatusCode}: {body}", output, $"The app answered {response.StatusCode}.");
    }
}

/// <summary>Turns a changing app action into an approval card.</summary>
public sealed class ProposeAppActionTool(
    IAssistantAppGateway app,
    IAssistantCatalogReader catalog,
    IAssistantProposalStore proposals,
    IAssistantAvailability availability,
    TimeProvider clock) : AppActionTool<ProposeAppActionArgs>(app) {
    /// <inheritdoc />
    protected override AssistantToolKind Kind => AssistantToolKind.ProposeAppAction;

    /// <inheritdoc />
    protected override string Description =>
        "Propose running an app action marked [change]. The person sees an approval card with the " +
        "action and its exact request; it runs with their own permissions only if they approve. Read the current state first.";

    /// <inheritdoc />
    protected override AssistantToolRisk Risk => AssistantToolRisk.Command;

    /// <inheritdoc />
    protected override async Task<AssistantToolOutcome> RunAsync(ProposeAppActionArgs arguments, AssistantToolContext context, CancellationToken cancellationToken) {
        var action = await FindAsync(arguments.ActionId, context, cancellationToken);
        if (action is null) return Unknown(arguments.ActionId);
        if (action.ReadOnly) return AssistantToolOutcome.Failed($"{action.Id} only looks something up, so there is nothing to approve. Run it now with read_app.");
        if (arguments.Summary?.Trim() is not { Length: > 0 } summary) return AssistantToolOutcome.Failed("Give a one-sentence summary.");
        if (summary.Length > 160) summary = summary[..160];
        var (path, error) = AssistantAppActions.BuildPath(action, arguments.RouteValues, arguments.Query, context.HideNsfw);
        if (path is null) return AssistantToolOutcome.Failed(error!);
        JsonElement? body = arguments.Body is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } given ? given : null;
        if (action.BodySchema is not null && body is null) return AssistantToolOutcome.Failed("This action needs a request body. Call describe_app_action.");

        // Titles named in the path appear on the card with their artwork.
        var targets = new List<AssistantProposalTarget>();
        foreach (var value in arguments.RouteValues?.Values ?? []) {
            if (value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) &&
                await catalog.GetAsync(id, context.HideNsfw, cancellationToken) is { } facts) {
                targets.Add(new AssistantProposalTarget(facts.Id, facts.Kind, facts.Title, facts.SeriesTitle));
            }
        }

        if (action.Id == SeriesOptimizationService.ConfigureOperation) {
            SeriesOptimizationRequest? plan;
            try { plan = body?.Deserialize<SeriesOptimizationRequest>(AssistantJson.Options); }
            catch (JsonException) { return AssistantToolOutcome.Failed("Review the monitoring plan fields."); }
            if (plan is null || !targets.Any(item => item.Kind == EntityKind.VideoSeries.ToCode()) || context.HideNsfw && plan.ShowNsfw)
                return AssistantToolOutcome.Failed("Select a visible series and check the monitoring permissions.");
            if (plan.Enabled && !(await availability.ReadAsync(cancellationToken)).UpgradeReady)
                return AssistantToolOutcome.Failed("Choose an AI Upgrade model with metadata access in Settings › Assistant before setting up a plan.");
            body = JsonSerializer.SerializeToElement(plan, AssistantJson.Options);
            summary = !plan.Enabled ? "Pause AI Upgrade" : "Start AI Upgrade. "
                + (plan.RequestMissing ? "Automatically request missing wanted episodes. " : "")
                + (plan.Automatic ? "Automatically download and replace verified improvements based on your prompt. Keep originals for 30 days."
                    : plan.TargetHeight is { } height ? $"Automatically download and replace files below {height}p. Keep originals for 30 days." : "Keep existing files.")
                + (plan.IncludeLowBitrate ? " Also permit automatic replacement of unusually low-bitrate copies at the target resolution." : "")
                + ((plan.Automatic || plan.TargetHeight != null) && !string.IsNullOrWhiteSpace(plan.Tips) ? $" Standing request: {plan.Tips}" : "");
        }
        var command = new AssistantAppCommand(action.Id, action.Method, path, action.Summary, body);
        var proposal = new AssistantProposal(Guid.CreateVersion7(clock.GetUtcNow()), context.RunId, context.UserId, AssistantActionKind.AppCommand,
            summary, targets, new AssistantProposalValues(Command: command), AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(proposal, cancellationToken);
        var view = proposal.ToView();
        context.Proposed(view);
        return new AssistantToolOutcome(
            $"Approval card shown: {summary} ({action.Method} {path}). Nothing has changed yet; it runs only if the person approves.",
            Output(view));
    }
}
