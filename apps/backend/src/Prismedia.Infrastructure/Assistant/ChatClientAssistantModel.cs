using System.ClientModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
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
/// <param name="returnsThinking">Whether the provider expects its thinking back with tool results.</param>
/// <param name="caches">Whether the provider caches a prompt only where the request marks it.</param>
public sealed class ChatClientAssistantModel(IChatClient client, AssistantModelSettings settings, bool returnsThinking = false, bool caches = false) : IAssistantChatModel {
    /// <summary>
    /// Output tokens allowed on top of the reply. Providers count a model's hidden thinking toward the same limit,
    /// and many models think without being asked. This is a ceiling: only tokens the model writes are billed.
    /// https://platform.claude.com/docs/en/build-with-claude/thinking/reference/configuration#output-limit
    /// https://openrouter.ai/docs/guides/best-practices/reasoning-tokens
    /// </summary>
    private const int ThinkingRoom = 16_000;

    /// <summary>OpenRouter can give extra high effort 95% of the limit, so the reply needs a larger total to fit in the rest.</summary>
    private const int ExtraHighThinkingRoom = 40_000;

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
        AssistantProviderKind.Anthropic => new(CreateAnthropic(endpoint, apiKey).AsIChatClient(model), settings, returnsThinking: true, caches: true),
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
        if (caches) {
            // Marks the instructions with their tools, and everything so far. Each further step of a run then rereads
            // both at a tenth of the price. https://platform.claude.com/docs/en/build-with-claude/prompt-caching
            messages[0].Contents[0].WithCacheControl(Ttl.Ttl5m);
            if (messages.Count > 1 && messages[^1].Contents is [.., TextContent or FunctionResultContent] last) last[^1].WithCacheControl(Ttl.Ttl5m);
        }
        var replyLimit = request.Messages.Any(m => m is AssistantImageMessage)
            ? Math.Min(settings.MaxOutputTokens ?? request.MaxOutputTokens, request.MaxOutputTokens)
            : settings.MaxOutputTokens ?? request.MaxOutputTokens;
        var options = new ChatOptions {
            MaxOutputTokens = replyLimit + (settings.ReasoningEffort == AssistantReasoningEffort.ExtraHigh ? ExtraHighThinkingRoom : ThinkingRoom),
            Reasoning = settings.ReasoningEffort is { } effort ? new ReasoningOptions { Effort = ToEffort(effort) } : null,
            Tools = request.Tools.Count == 0 ? null : request.Tools
                .Select(tool => (AITool)AIFunctionFactory.CreateDeclaration(tool.Name, tool.Description, tool.ParametersSchema))
                .ToList(),
            ToolMode = request.FinalAnswer && request.Tools.Count > 0 ? ChatToolMode.None : null
        };

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        var received = new List<ChatResponseUpdate>();
        ChatFinishReason? finish = null;
        var refused = false;
        await foreach (var update in ReplyAsync(messages, options, replyLimit, cancellationToken)) {
            finish = update.FinishReason ?? finish;
            if (returnsThinking) received.Add(update);
            // Refusals are left out of Contents.
            if (update.RawRepresentation is OpenAI.Chat.StreamingChatCompletionUpdate { RefusalUpdate: { Length: > 0 } refusal }) {
                refused = true;
                yield return new AssistantTextDelta(refusal);
            }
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
        AssistantEarlyStop? stopped = refused || finish == ChatFinishReason.ContentFilter ? AssistantEarlyStop.Declined
            : finish == ChatFinishReason.Length ? AssistantEarlyStop.OutputLimit
            : finish is null ? AssistantEarlyStop.Interrupted : null;
        if (stopped is { } reason) yield return new AssistantEarlyStopUpdate(reason);
    }

    /// <summary>
    /// Streams one reply. A model whose own maximum, context or remaining credit is too small for the thinking room
    /// refuses the request before writing anything, so it is asked once more for the reply alone.
    /// </summary>
    private async IAsyncEnumerable<ChatResponseUpdate> ReplyAsync(List<ChatMessage> messages, ChatOptions options, int replyLimit,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        var reply = client.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        try {
            bool more;
            try {
                more = await reply.MoveNextAsync();
            } catch (Exception exception) when (RefusedRequest(exception)) {
                await reply.DisposeAsync();
                options.MaxOutputTokens = replyLimit;
                reply = client.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
                more = await reply.MoveNextAsync();
            }
            while (more) {
                yield return reply.Current;
                more = await reply.MoveNextAsync();
            }
        } finally {
            await reply.DisposeAsync();
        }
    }

    private static bool RefusedRequest(Exception exception) => exception switch {
        AnthropicBadRequestException => true,
        ClientResultException refused => (HttpStatusCode)refused.Status is HttpStatusCode.BadRequest or HttpStatusCode.PaymentRequired
            or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity,
        _ => false
    };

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
