using System.Text.Json;

namespace Prismedia.Contracts.Assistant;

/// <summary>One title an assistant proposal would change.</summary>
/// <param name="EntityId">The Entity the action applies to.</param>
/// <param name="Kind">Entity kind code.</param>
/// <param name="Title">Display title at the time of the proposal.</param>
/// <param name="Detail">Short context such as the series and episode number.</param>
public sealed record AssistantProposalTarget(Guid EntityId, string Kind, string Title, string? Detail);

/// <summary>
/// The values an action applies. Only the fields its action uses are set.
/// </summary>
/// <param name="Watched">For <c>set-watched</c>: watched (true) or unwatched (false).</param>
/// <param name="Favorite">For <c>set-favorite</c>: add (true) or remove (false).</param>
/// <param name="Rating">For <c>rate</c>: stars 1 to 5, or null to clear.</param>
/// <param name="CollectionId">For <c>add-to-collection</c>: an existing collection of the person's.</param>
/// <param name="CollectionTitle">For <c>add-to-collection</c>: the collection's title, or the title of the one to create.</param>
/// <param name="Command">For <c>app-command</c>: the command to run.</param>
/// <param name="Series">The catalog scope to recheck before applying an episode request.</param>
/// <param name="Setting">A validated preference change, including its original value.</param>
public sealed record AssistantProposalValues(
    bool? Watched = null,
    bool? Favorite = null,
    int? Rating = null,
    Guid? CollectionId = null,
    string? CollectionTitle = null,
    AssistantAppCommand? Command = null,
    AssistantSettingChange? Setting = null,
    AssistantSeriesScope? Series = null, AssistantFileImport? Import = null);

/// <summary>One existing series and an optional season. Season zero explicitly selects specials.</summary>
public sealed record AssistantSeriesScope(Guid SeriesId, int? SeasonNumber);

/// <summary>A server preference preview. The same values guard approval and undo.</summary>
/// <param name="Key">Registry key.</param>
/// <param name="Group">Settings section.</param>
/// <param name="Description">Explanation from the settings registry.</param>
/// <param name="Before">Effective value when proposed.</param>
/// <param name="After">Validated replacement.</param>
/// <param name="BeforeLabel">Readable original value.</param>
/// <param name="AfterLabel">Readable replacement.</param>
/// <param name="ApplyHint">When the new preference takes effect, if relevant.</param>
public sealed record AssistantSettingChange(
    string Key, string Group, string Description, JsonElement Before, JsonElement After,
    string BeforeLabel, string AfterLabel, string? ApplyHint);

/// <summary>
/// One of the app's own commands, resolved and ready to run as the person who approves it.
/// </summary>
/// <param name="ActionId">The command's name in the app action catalog.</param>
/// <param name="Method">HTTP method, such as <c>PUT</c> or <c>DELETE</c>.</param>
/// <param name="Path">Resolved path and query string under <c>/api</c>.</param>
/// <param name="ActionSummary">What the app says the command does. Written by Prismedia, not the model.</param>
/// <param name="Body">JSON request body, if the command takes one.</param>
public sealed record AssistantAppCommand(string ActionId, string Method, string Path, string ActionSummary, JsonElement? Body);

/// <summary>One parameter an app command takes in its path or query string.</summary>
/// <param name="Name">Parameter name.</param>
/// <param name="Location">Code from <c>AssistantAppParameterLocation</c>.</param>
/// <param name="Type">JSON type: string, integer, number or boolean.</param>
/// <param name="Required">Whether it must be supplied.</param>
/// <param name="Values">Allowed values, when it is a closed set.</param>
public sealed record AssistantAppActionParameter(string Name, string Location, string Type, bool Required, IReadOnlyList<string>? Values);

/// <summary>
/// One command the app exposes, as the assistant sees it. The same command runs, with the same
/// permission checks, as when a screen in the app uses it.
/// </summary>
/// <param name="Id">Stable command name.</param>
/// <param name="Method">HTTP method.</param>
/// <param name="Route">Path template with <c>{name}</c> placeholders.</param>
/// <param name="Summary">What it does.</param>
/// <param name="Area">The app area it belongs to, such as Settings or Collections.</param>
/// <param name="AdminOnly">Only administrators may run it.</param>
/// <param name="NeedsRequestPermission">Only people allowed to request content may run it.</param>
/// <param name="Parameters">Path and query parameters.</param>
/// <param name="BodySchema">JSON schema of the request body, if it takes one.</param>
public sealed record AssistantAppAction(
    string Id,
    string Method,
    string Route,
    string Summary,
    string? Area,
    bool AdminOnly,
    bool NeedsRequestPermission,
    IReadOnlyList<AssistantAppActionParameter> Parameters,
    JsonElement? BodySchema);

/// <summary>Every app command the assistant may look up.</summary>
public sealed record AssistantAppActionCatalog(IReadOnlyList<AssistantAppAction> Actions);

/// <summary>
/// A change the assistant proposed. Nothing happens until the person who ran the chat approves
/// it, and approval applies it through the same checks an ordinary button goes through.
/// </summary>
/// <param name="Id">Proposal id.</param>
/// <param name="RunId">The run that proposed it.</param>
/// <param name="Action">Code from <c>AssistantActionKind</c>.</param>
/// <param name="Summary">One line describing the change.</param>
/// <param name="Targets">The titles it changes.</param>
/// <param name="Values">What it sets.</param>
/// <param name="Status">Code from <c>AssistantProposalStatus</c>.</param>
/// <param name="Result">What happened once decided, such as a failure reason.</param>
/// <param name="CanUndo">True when it was applied and Prismedia kept what it needs to reverse it.</param>
public sealed record AssistantProposalView(
    Guid Id,
    Guid RunId,
    string Action,
    string Summary,
    IReadOnlyList<AssistantProposalTarget> Targets,
    AssistantProposalValues Values,
    string Status,
    string? Result,
    bool CanUndo = false);

/// <summary>Approve or decline a proposal.</summary>
/// <param name="Approve">True applies the change; false declines it.</param>
public sealed record DecideAssistantProposalRequest(bool Approve);
