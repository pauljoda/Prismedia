using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Assistant;

/// <summary>
/// What the person was looking at when they sent a message. It is shown to them as a removable
/// chip and frozen into the run when the message is sent.
/// </summary>
/// <param name="EntityId">The Entity on screen, if any.</param>
/// <param name="Route">The app path, for example <c>/videos/…</c>.</param>
/// <param name="PositionSeconds">Playback position when a video was playing.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssistantContextRef(Guid? EntityId, string? Route, double? PositionSeconds);

/// <summary>Sends one chat message and starts a run that answers it.</summary>
/// <param name="ConversationId">Existing conversation to continue; null starts a new one.</param>
/// <param name="Text">The message.</param>
/// <param name="Context">What was on screen, if the person kept the context chip.</param>
/// <param name="ShowNsfw">The browser's current adult-content mode. The account ceiling still applies.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SendAssistantMessageRequest(Guid? ConversationId, string Text, AssistantContextRef? Context, bool ShowNsfw);

/// <summary>A conversation in the person's history list.</summary>
public sealed record AssistantConversationSummary(Guid Id, string Title, DateTimeOffset UpdatedAt);

/// <summary>
/// One message in the shape the AI SDK <c>UIMessage</c> uses, so web and native clients render
/// history and live streams from the same parts.
/// </summary>
/// <param name="Id">Message identifier.</param>
/// <param name="Role"><c>user</c> or <c>assistant</c>.</param>
/// <param name="Parts">Ordered message parts: text, tool calls, and Prismedia data parts.</param>
/// <param name="RunId">Run that produced an assistant message.</param>
/// <param name="RunStatus">Code from <c>AssistantRunStatus</c> for that run.</param>
public sealed record AssistantUiMessage(string Id, string Role, IReadOnlyList<JsonElement> Parts, Guid? RunId, string? RunStatus);

/// <summary>A conversation with its messages, oldest first.</summary>
public sealed record AssistantConversationDetail(Guid Id, string Title, IReadOnlyList<AssistantUiMessage> Messages);

/// <summary>Records a person's decision on a proposed action.</summary>
/// <param name="Approve">True to approve, false to reject.</param>
/// <param name="ConfirmationToken">Token from the proposal; a stale token is refused.</param>
/// <param name="Reason">Optional note recorded with the decision.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DecideAssistantProposalRequest(bool Approve, string ConfirmationToken, string? Reason);

/// <summary>Whether the assistant can use a model, for any signed-in person.</summary>
/// <param name="ModelConfigured">True when an enabled provider exists.</param>
/// <param name="ProviderName">Name of the default provider.</param>
/// <param name="Model">Its chat model.</param>
/// <param name="IndexedSubtitleTracks">Subtitle tracks searchable by moment search.</param>
public sealed record AssistantStatus(bool ModelConfigured, string? ProviderName, string? Model, int IndexedSubtitleTracks);

/// <summary>A direct moment search without a conversation.</summary>
/// <param name="Question">Free-text description; used when <paramref name="Terms"/> is empty.</param>
/// <param name="Terms">Explicit terms or phrases.</param>
/// <param name="ScopeEntityId">Optional series, season or Entity to search within.</param>
/// <param name="ShowNsfw">The browser's adult-content mode; the account ceiling still applies.</param>
/// <param name="Limit">Most candidates, 1 to 25.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MomentSearchRequest(string? Question, IReadOnlyList<string>? Terms, Guid? ScopeEntityId, bool ShowNsfw, int? Limit);

/// <summary>Asks a series' metadata provider for missing episodes that match a described moment.</summary>
/// <param name="SeriesId">Series, or one of its seasons or episodes.</param>
/// <param name="Question">Free-text description; used when <paramref name="Terms"/> is empty.</param>
/// <param name="Terms">Explicit terms or phrases.</param>
/// <param name="SeasonNumbers">Seasons to check; empty checks seasons missing from the library first.</param>
/// <param name="ShowNsfw">The browser's adult-content mode; the account ceiling still applies.</param>
/// <param name="Limit">Most candidates, 1 to 25.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProviderEpisodeSearchRequest(
    Guid SeriesId, string? Question, IReadOnlyList<string>? Terms, IReadOnlyList<int>? SeasonNumbers, bool ShowNsfw, int? Limit);
