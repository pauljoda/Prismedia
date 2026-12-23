using System.Text.Json;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A tool offered to the model: its call name, purpose and JSON Schema for arguments.</summary>
public sealed record AssistantToolSpec(string Name, string Description, JsonElement ParametersSchema);

/// <summary>One prior message in the model conversation.</summary>
public abstract record AssistantModelMessage;

/// <summary>Text from the person.</summary>
public sealed record AssistantUserMessage(string Text) : AssistantModelMessage;

/// <summary>Bounded, server-reencoded JPEG candidates in the same order as their accompanying evidence.</summary>
public abstract record AssistantImageMessage(string Text, IReadOnlyList<byte[]> Thumbnails) : AssistantModelMessage;

/// <summary>Plugin artwork, subject to the artwork permission.</summary>
public sealed record AssistantArtworkMessage(string Text, IReadOnlyList<byte[]> Thumbnails) : AssistantImageMessage(Text, Thumbnails);

/// <summary>Local video stills, subject to the separate video frames permission.</summary>
public sealed record AssistantFrameMessage(string Text, IReadOnlyList<byte[]> Thumbnails) : AssistantImageMessage(Text, Thumbnails);

/// <summary>A model reply, with any tool calls it made.</summary>
public sealed record AssistantReplyMessage(string Text, IReadOnlyList<AssistantToolCallRequest> ToolCalls) : AssistantModelMessage {
    /// <summary>State the provider sent with this reply, or null when it sent none.</summary>
    public AssistantReplyState? State { get; init; }
}

/// <summary>
/// Provider state behind one reply, returned with it for the rest of the turn. Only the adapter that made it
/// can read it. It can hold a model's private reasoning, so never store, show or log it.
/// </summary>
public abstract class AssistantReplyState;

/// <summary>A tool's observation returned to the model.</summary>
public sealed record AssistantToolResultMessage(string CallId, string ToolName, string Content) : AssistantModelMessage;

/// <summary>A tool call the model asked for. Arguments are untrusted until the tool validates them.</summary>
public sealed record AssistantToolCallRequest(string CallId, string Name, JsonElement Arguments);

/// <summary>One request to a chat model.</summary>
/// <param name="SystemPrompt">Instructions from Prismedia.</param>
/// <param name="Messages">Conversation so far.</param>
/// <param name="Tools">Tools the run may call.</param>
/// <param name="MaxOutputTokens">Upper bound on the visible reply. Adapters add room for thinking when the provider counts it.</param>
public sealed record AssistantModelRequest(
    string SystemPrompt,
    IReadOnlyList<AssistantModelMessage> Messages,
    IReadOnlyList<AssistantToolSpec> Tools,
    int MaxOutputTokens = 2048) {
    /// <summary>
    /// The model must write its answer now. Tools stay listed, because replies that used them are part of the
    /// messages, but the provider is told not to call any.
    /// </summary>
    public bool FinalAnswer { get; init; }
    /// <summary>Local accounting only. Never included in the provider payload.</summary>
    public AssistantWork? Work { get; init; }
    /// <summary>Optional link removed when the conversation is deleted.</summary>
    public Guid? ConversationId { get; init; }
}

/// <summary>An incremental update from a streaming model reply.</summary>
public abstract record AssistantModelUpdate;

/// <summary>More reply text.</summary>
public sealed record AssistantTextDelta(string Text) : AssistantModelUpdate;

/// <summary>A complete tool call.</summary>
public sealed record AssistantToolCallUpdate(AssistantToolCallRequest Call) : AssistantModelUpdate;

/// <summary>State to keep on this reply's <see cref="AssistantReplyMessage"/>. Sent only when the reply calls tools.</summary>
public sealed record AssistantReplyStateUpdate(AssistantReplyState State) : AssistantModelUpdate;

/// <summary>Token usage reported for the request.</summary>
public sealed record AssistantUsageUpdate(long InputTokens, long OutputTokens) : AssistantModelUpdate;

/// <summary>Why a provider ended a reply before the model finished it.</summary>
public enum AssistantEarlyStop {
    /// <summary>The reply, including any thinking, reached the output limit.</summary>
    OutputLimit,

    /// <summary>The model or the provider's safety filter declined to answer.</summary>
    Declined,

    /// <summary>The stream ended without the provider saying the reply was finished.</summary>
    Interrupted
}

/// <summary>The reply is incomplete. Sent last, so its text, tool calls and usage have already arrived.</summary>
public sealed record AssistantEarlyStopUpdate(AssistantEarlyStop Reason) : AssistantModelUpdate;

/// <summary>A configured chat model, behind Prismedia's own interface so any provider can serve it.</summary>
public interface IAssistantChatModel {
    /// <summary>Streams one reply. Tool calls are returned, never executed by the adapter.</summary>
    IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request, CancellationToken cancellationToken);
}

/// <summary>How a chosen model is called.</summary>
/// <param name="ReasoningEffort">Reasoning effort, or null for the model default.</param>
/// <param name="MaxOutputTokens">Longest reply, or null for Prismedia's default.</param>
public sealed record AssistantModelSettings(AssistantReasoningEffort? ReasoningEffort, int? MaxOutputTokens) {
    /// <summary>Model defaults.</summary>
    public static AssistantModelSettings Default { get; } = new(null, null);
}

/// <summary>Identity and permissions of the provider serving a run.</summary>
/// <param name="ProviderId">Configured provider.</param>
/// <param name="ProviderName">Display name.</param>
/// <param name="Kind">Adapter family.</param>
/// <param name="Model">Model identifier.</param>
/// <param name="Egress">Data categories this provider may receive.</param>
public sealed record AssistantModelProfile(
    Guid ProviderId,
    string ProviderName,
    AssistantProviderKind Kind,
    string Model,
    IReadOnlySet<AssistantEgressCategory> Egress) {
    /// <summary>Configuration revision for binding interactive sharing consent to a connection.</summary>
    public DateTimeOffset ConfigurationRevision { get; init; }
}

/// <summary>A provider's profile together with a ready client.</summary>
public sealed record ResolvedAssistantModel(AssistantModelProfile Profile, IAssistantChatModel Chat);

/// <summary>Builds model clients from the saved provider connections and model choices.</summary>
public interface IAssistantModelResolver {
    /// <summary>
    /// Returns the model chosen for <paramref name="role"/>, or its fallback role's when it has none.
    /// Returns null when nothing is chosen or the provider is disabled; there is never an implicit
    /// fallback to another provider.
    /// </summary>
    Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, CancellationToken cancellationToken);

    /// <summary>
    /// Returns <paramref name="selection"/>'s model with the reply length set for <paramref name="role"/>,
    /// or null when its provider is gone or disabled.
    /// </summary>
    Task<ResolvedAssistantModel?> ResolveAsync(AssistantModelRole role, AssistantModelSelection selection, CancellationToken cancellationToken);
}

/// <summary>A specific model chosen for a conversation instead of the role's default.</summary>
public sealed record AssistantModelSelection(Guid ProviderId, string Model, AssistantReasoningEffort? ReasoningEffort);

/// <summary>Models offered in the chat model menu besides the chat default.</summary>
public interface IAssistantChatModelOptionStore {
    /// <summary>Offered models in menu order.</summary>
    Task<IReadOnlyList<(Guid ProviderId, string Model)>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Replaces the offered models.</summary>
    Task ReplaceAsync(IReadOnlyList<(Guid ProviderId, string Model)> models, CancellationToken cancellationToken);
}

/// <summary>The model chosen for one kind of work.</summary>
public sealed record AssistantModelAssignment(
    AssistantModelRole Role,
    Guid ProviderId,
    string Model,
    AssistantReasoningEffort? ReasoningEffort,
    int? MaxOutputTokens);

/// <summary>Persistence of model choices per kind of work.</summary>
public interface IAssistantModelAssignmentStore {
    /// <summary>All saved choices.</summary>
    Task<IReadOnlyList<AssistantModelAssignment>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Saves the choice for its role, replacing any earlier one.</summary>
    Task SaveAsync(AssistantModelAssignment assignment, CancellationToken cancellationToken);

    /// <summary>Removes the choice for <paramref name="role"/>.</summary>
    Task ClearAsync(AssistantModelRole role, CancellationToken cancellationToken);
}

/// <summary>Reads what a provider offers.</summary>
public interface IAssistantModelCatalog {
    /// <summary>
    /// Lists the provider's models with their capabilities. Cached briefly; <paramref name="refresh"/>
    /// reads again. Returns null when the provider does not exist.
    /// </summary>
    Task<AssistantModelCatalogView?> GetAsync(Guid providerId, bool refresh, CancellationToken cancellationToken);

    /// <summary>Spending on the provider account, or null when the provider does not report it.</summary>
    Task<AssistantProviderAccountView?> GetAccountAsync(Guid providerId, CancellationToken cancellationToken);
}

/// <summary>Connects an OpenRouter account by sign-in (OAuth with PKCE), so no key is pasted.</summary>
public interface IOpenRouterConnector {
    /// <summary>Starts a connection and returns OpenRouter's approval page.</summary>
    OpenRouterConnectionStart Start(Uri? callbackUrl);

    /// <summary>
    /// Exchanges the approval code for a key. Returns null when <paramref name="state"/> is unknown or
    /// expired; throws when OpenRouter refuses the code.
    /// </summary>
    Task<string?> ExchangeAsync(string state, string code, CancellationToken cancellationToken);
}
