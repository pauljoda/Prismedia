using System.Text.Json;
using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Assistant;

/// <summary>
/// Library context chosen for a message, in the order shown in the composer.
/// </summary>
/// <param name="EntityId">The first Entity, typically the open page or the first search result selected.</param>
/// <param name="Route">The app path, for example <c>/videos/…</c>.</param>
/// <param name="PositionSeconds">Playback position for the first Entity only.</param>
/// <param name="AdditionalEntityIds">Other library items selected for this message, in order.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssistantContextRef(Guid? EntityId, string? Route, double? PositionSeconds, Guid[]? AdditionalEntityIds = null);

/// <summary>Sends one chat message and starts a run that answers it.</summary>
/// <param name="ConversationId">Existing conversation to continue; null starts a new one.</param>
/// <param name="Text">The message.</param>
/// <param name="Context">The library items the person chose to include.</param>
/// <param name="ShowNsfw">The browser's current adult-content mode. The account ceiling still applies.</param>
/// <param name="Model">The model to answer with; null uses the conversation's last choice, or the default.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SendAssistantMessageRequest(Guid? ConversationId, string Text, AssistantContextRef? Context, bool ShowNsfw,
    AssistantModelChoice? Model = null, bool Extended = false, AssistantAttachment[]? Attachments = null);

/// <summary>A model chosen for a conversation.</summary>
/// <param name="ProviderId">Provider connection.</param>
/// <param name="Model">Model identifier at that provider.</param>
/// <param name="ReasoningEffort">Reasoning effort code, or null for the default.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssistantModelChoice(Guid ProviderId, string Model, string? ReasoningEffort);

/// <summary>Answers the conversation's last message again, optionally with new text or another model.</summary>
/// <param name="Text">Replacement text for the last message, or null to keep it.</param>
/// <param name="Model">The model to answer with; null keeps the conversation's choice.</param>
/// <param name="ShowNsfw">The browser's current adult-content mode.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RetryAssistantMessageRequest(string? Text, AssistantModelChoice? Model, bool ShowNsfw);

/// <summary>Renames a conversation.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RenameAssistantConversationRequest(string Title);

/// <summary>A model people can choose in chat.</summary>
/// <param name="ProviderId">Provider connection.</param>
/// <param name="ProviderName">Its display name.</param>
/// <param name="Model">Model identifier.</param>
/// <param name="Name">Display name.</param>
/// <param name="Capabilities">Capability codes, when known.</param>
/// <param name="ReasoningEfforts">Reasoning effort codes it accepts.</param>
/// <param name="ContextLength">Context size in tokens, if known.</param>
/// <param name="PromptPricePerMillion">US dollars per million input tokens, if known.</param>
/// <param name="CompletionPricePerMillion">US dollars per million output tokens, if known.</param>
/// <param name="IsDefault">Whether this is the chat model from Assistant settings.</param>
public sealed record AssistantChatModelOption(
    Guid ProviderId,
    string ProviderName,
    string Model,
    string Name,
    IReadOnlyList<string> Capabilities,
    IReadOnlyList<string> ReasoningEfforts,
    int? ContextLength,
    decimal? PromptPricePerMillion,
    decimal? CompletionPricePerMillion,
    bool IsDefault,
    bool CapabilitiesKnown = true, bool? UsesChatGptPlan = null, bool AllowsAttachments = false);

/// <summary>Models people can choose in chat, default first.</summary>
/// <param name="Options">Choices.</param>
/// <param name="DefaultReasoningEffort">Reasoning effort code set for the default chat model, if any.</param>
public sealed record AssistantChatModelsView(IReadOnlyList<AssistantChatModelOption> Options, string? DefaultReasoningEffort);

/// <summary>One model offered in chat.</summary>
public sealed record AssistantChatModelRef(Guid ProviderId, string Model);

/// <summary>Replaces the models offered in chat besides the default.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAssistantChatModelsRequest(IReadOnlyList<AssistantChatModelRef> Models);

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
/// <param name="Model">The model chosen for the conversation, or null for the default.</param>
public sealed record AssistantConversationDetail(Guid Id, string Title, IReadOnlyList<AssistantUiMessage> Messages, AssistantModelChoice? Model);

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

/// <summary>Usage for replaced replies. Missing rates or unreported calls make the subtotal partial.</summary>
public sealed record AssistantSpend(long InputTokens, long OutputTokens, decimal KnownUsd, bool Incomplete, bool UsesChatGptPlan = false, int? ModelCalls = null, long? PlanTokens = null);

/// <summary>One tool step without the private arguments or results.</summary>
public sealed record AssistantTaskStep(string Tool, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, bool Failed);

/// <summary>One private task with its budget, live progress and outstanding decisions.</summary>
public sealed record AssistantTaskView(Guid RunId, Guid ConversationId, string Title, string Prompt, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, int PendingApprovals, int ModelCalls, int MaxModelCalls,
    int MaxToolCalls, long MaxTokens, int MaxMinutes, IReadOnlyList<AssistantTaskStep> Steps);
