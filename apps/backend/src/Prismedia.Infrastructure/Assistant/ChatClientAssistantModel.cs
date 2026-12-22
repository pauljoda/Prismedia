using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Microsoft.Extensions.AI;
using OpenAI;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>
/// Adapts any <see cref="IChatClient"/> to Prismedia's model port. Tool calls are returned to the
/// agent loop, never invoked here, so permission, approval and budget checks always run first.
/// </summary>
/// <param name="client">Provider client.</param>
/// <param name="settings">Reasoning effort and reply length chosen for this kind of work.</param>
/// <param name="thinkingRoom">Output tokens allowed on top of the reply, for a provider whose limit also covers hidden thinking.</param>
/// <param name="returnsThinking">Whether the provider expects its thinking back with tool results.</param>
public sealed class ChatClientAssistantModel(IChatClient client, AssistantModelSettings settings, int thinkingRoom = 0,
    bool returnsThinking = false) : IAssistantChatModel {
    /// <summary>
    /// Current Claude models think by default and count it toward the output limit, even though it is
    /// never returned. This is a ceiling: only tokens the model writes are billed.
    /// https://platform.claude.com/docs/en/build-with-claude/thinking/reference/configuration#output-limit
    /// </summary>
    private const int ClaudeThinkingRoom = 16_000;

    /// <summary>Creates the adapter for a provider family. The client is not shared between runs.</summary>
    /// <param name="kind">Provider family.</param>
    /// <param name="endpoint">Endpoint, or null for the family's public default.</param>
    /// <param name="model">Model identifier.</param>
    /// <param name="apiKey">Decrypted API key, if one is saved.</param>
    /// <param name="settings">Reasoning effort and reply length chosen for this kind of work.</param>
    public static ChatClientAssistantModel Create(AssistantProviderKind kind, Uri? endpoint, string model, string? apiKey,
        AssistantModelSettings settings) => kind switch {
        AssistantProviderKind.OpenAiCompatible => new(new OpenAI.Chat.ChatClient(
            model,
            // Local OpenAI-compatible servers accept any key; the SDK requires a non-empty one.
            new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "not-required" : apiKey),
            new OpenAIClientOptions { Endpoint = endpoint, NetworkTimeout = TimeSpan.FromMinutes(5) }).AsIChatClient(), settings),
        AssistantProviderKind.OpenRouter => new(new OpenAI.Chat.ChatClient(
            model,
            new ApiKeyCredential(apiKey ?? string.Empty),
            OpenRouterApi.ClientOptions(endpoint)).AsIChatClient(), settings),
        AssistantProviderKind.Anthropic => new(CreateAnthropic(endpoint, apiKey).AsIChatClient(model), settings, ClaudeThinkingRoom, returnsThinking: true),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported provider family.")
    };

    private static AnthropicClient CreateAnthropic(Uri? endpoint, string? apiKey) {
        var options = new Anthropic.Core.ClientOptions { ApiKey = apiKey ?? string.Empty };
        if (endpoint is not null) options.BaseUrl = endpoint.ToString().TrimEnd('/');
        return new AnthropicClient(options);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(
        AssistantModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var messages = new List<ChatMessage> { new(ChatRole.System, request.SystemPrompt) };
        foreach (var message in request.Messages) messages.Add(ToChatMessage(message));
        var replyLimit = request.Messages.Any(m => m is AssistantImageMessage)
            ? Math.Min(settings.MaxOutputTokens ?? request.MaxOutputTokens, request.MaxOutputTokens)
            : settings.MaxOutputTokens ?? request.MaxOutputTokens;
        var options = new ChatOptions {
            MaxOutputTokens = replyLimit + thinkingRoom,
            Reasoning = settings.ReasoningEffort is { } effort ? new ReasoningOptions { Effort = ToEffort(effort) } : null,
            Tools = request.Tools.Count == 0 ? null : request.Tools
                .Select(tool => (AITool)AIFunctionFactory.CreateDeclaration(tool.Name, tool.Description, tool.ParametersSchema))
                .ToList()
        };

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var received = new List<ChatResponseUpdate>();
        ChatFinishReason? finish = null;
        await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken)) {
            finish = update.FinishReason ?? finish;
            if (returnsThinking) received.Add(update);
            foreach (var content in update.Contents) {
                switch (content) {
                    case TextContent text when !string.IsNullOrEmpty(text.Text):
                        yield return new AssistantTextDelta(text.Text);
                        break;
                    case FunctionCallContent call when emitted.Add(call.CallId):
                        yield return new AssistantToolCallUpdate(new AssistantToolCallRequest(
                            call.CallId, call.Name, JsonSerializer.SerializeToElement(call.Arguments ?? new Dictionary<string, object?>())));
                        break;
                    case UsageContent usage:
                        yield return new AssistantUsageUpdate(usage.Details.InputTokenCount ?? 0, usage.Details.OutputTokenCount ?? 0);
                        break;
                }
            }
        }
        if (emitted.Count > 0) {
            var contents = received.ToChatResponse().Messages.SelectMany(message => message.Contents).ToList();
            if (contents.Any(content => content is TextReasoningContent)) yield return new AssistantReplyStateUpdate(new ClaudeReply(contents));
        }
        if (finish == ChatFinishReason.Length) yield return new AssistantEarlyStopUpdate(AssistantEarlyStop.OutputLimit);
        if (finish == ChatFinishReason.ContentFilter) yield return new AssistantEarlyStopUpdate(AssistantEarlyStop.Declined);
    }

    private static ReasoningEffort ToEffort(AssistantReasoningEffort effort) => effort switch {
        AssistantReasoningEffort.None => ReasoningEffort.None,
        AssistantReasoningEffort.ExtraHigh => ReasoningEffort.ExtraHigh,
        AssistantReasoningEffort.Low => ReasoningEffort.Low,
        AssistantReasoningEffort.High => ReasoningEffort.High,
        _ => ReasoningEffort.Medium
    };

    private static ChatMessage ToChatMessage(AssistantModelMessage message) => message switch {
        AssistantUserMessage user => new ChatMessage(ChatRole.User, user.Text),
        AssistantImageMessage images => new ChatMessage(ChatRole.User, [
            new TextContent(images.Text),
            .. images.Thumbnails.Select(bytes => (AIContent)new DataContent(bytes, MediaContentTypes.ImageJpeg))
        ]),
        AssistantReplyMessage { State: ClaudeReply claude } => new ChatMessage(ChatRole.Assistant, claude.Contents),
        AssistantReplyMessage reply => new ChatMessage(ChatRole.Assistant, [
            .. string.IsNullOrEmpty(reply.Text) ? Array.Empty<AIContent>() : [new TextContent(reply.Text)],
            .. reply.ToolCalls.Select(call => (AIContent)new FunctionCallContent(call.CallId, call.Name,
                call.Arguments.Deserialize<Dictionary<string, object?>>() ?? []))
        ]),
        AssistantToolResultMessage result => new ChatMessage(ChatRole.Tool, [new FunctionResultContent(result.CallId, result.Content)]),
        _ => throw new ArgumentOutOfRangeException(nameof(message), message.GetType().Name, "Unknown message type.")
    };

    /// <summary>
    /// A whole Claude reply in its original order. Claude rejects thinking that was edited, reordered or partly dropped.
    /// https://platform.claude.com/docs/en/build-with-claude/thinking/reference/tool-use#blocks-to-send-back
    /// </summary>
    private sealed class ClaudeReply(IList<AIContent> contents) : AssistantReplyState {
        public IList<AIContent> Contents => contents;
    }
}
