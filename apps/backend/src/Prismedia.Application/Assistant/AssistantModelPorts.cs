using System.Text.Json;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A tool offered to the model: its call name, purpose and JSON Schema for arguments.</summary>
public sealed record AssistantToolSpec(string Name, string Description, JsonElement ParametersSchema);

/// <summary>One prior message in the model conversation.</summary>
public abstract record AssistantModelMessage;

/// <summary>Text from the person.</summary>
public sealed record AssistantUserMessage(string Text) : AssistantModelMessage;

/// <summary>A model reply, with any tool calls it made.</summary>
public sealed record AssistantReplyMessage(string Text, IReadOnlyList<AssistantToolCallRequest> ToolCalls) : AssistantModelMessage;

/// <summary>A tool's observation returned to the model.</summary>
public sealed record AssistantToolResultMessage(string CallId, string ToolName, string Content) : AssistantModelMessage;

/// <summary>A tool call the model asked for. Arguments are untrusted until the tool validates them.</summary>
public sealed record AssistantToolCallRequest(string CallId, string Name, JsonElement Arguments);

/// <summary>One request to a chat model.</summary>
/// <param name="SystemPrompt">Instructions from Prismedia.</param>
/// <param name="Messages">Conversation so far.</param>
/// <param name="Tools">Tools the run may call.</param>
/// <param name="MaxOutputTokens">Upper bound on the reply.</param>
public sealed record AssistantModelRequest(
    string SystemPrompt,
    IReadOnlyList<AssistantModelMessage> Messages,
    IReadOnlyList<AssistantToolSpec> Tools,
    int MaxOutputTokens = 2048);

/// <summary>An incremental update from a streaming model reply.</summary>
public abstract record AssistantModelUpdate;

/// <summary>More reply text.</summary>
public sealed record AssistantTextDelta(string Text) : AssistantModelUpdate;

/// <summary>A complete tool call.</summary>
public sealed record AssistantToolCallUpdate(AssistantToolCallRequest Call) : AssistantModelUpdate;

/// <summary>Token usage reported for the request.</summary>
public sealed record AssistantUsageUpdate(long InputTokens, long OutputTokens) : AssistantModelUpdate;

/// <summary>A configured chat model, behind Prismedia's own interface so any provider can serve it.</summary>
public interface IAssistantChatModel {
    /// <summary>Streams one reply. Tool calls are returned, never executed by the adapter.</summary>
    IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request, CancellationToken cancellationToken);
}

/// <summary>Identity and permissions of the provider serving a run.</summary>
/// <param name="ProviderId">Configured provider.</param>
/// <param name="ProviderName">Display name.</param>
/// <param name="Kind">Adapter family.</param>
/// <param name="Model">Chat model identifier.</param>
/// <param name="Egress">Data categories this provider may receive.</param>
public sealed record AssistantModelProfile(
    Guid ProviderId,
    string ProviderName,
    AssistantProviderKind Kind,
    string Model,
    IReadOnlySet<AssistantEgressCategory> Egress);

/// <summary>A provider's profile together with a ready client.</summary>
public sealed record ResolvedAssistantModel(AssistantModelProfile Profile, IAssistantChatModel Chat);

/// <summary>Builds model clients from saved provider configuration.</summary>
public interface IAssistantModelResolver {
    /// <summary>
    /// Returns the requested provider, or the default when <paramref name="providerId"/> is null.
    /// Returns null when no enabled provider exists; there is never an implicit fallback to another provider.
    /// </summary>
    Task<ResolvedAssistantModel?> ResolveAsync(Guid? providerId, CancellationToken cancellationToken);
}
