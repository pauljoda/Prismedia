using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using static Prismedia.Infrastructure.Assistant.ChatGptProtocol;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Stateless Responses adapter. Only a completed response can release tool calls to the agent loop.</summary>
internal sealed class ChatGptModel(ChatGptConnection account, AssistantProviderConnection provider, AssistantModelRole role,
    string model, AssistantReasoningEffort? effort) : IAssistantChatModel {
    private const string Namespace = "namespace";
    private const string Text = "input_text";
    private const string Image = "input_image";
    private const string User = "user";
    private const string Assistant = "assistant";
    private const string Function = "function";
    private const string Error = "error";
    private const string ImageModality = "image";
    private static readonly JsonSerializerOptions Wire = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static string? Field(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    internal static async Task<IReadOnlyList<AssistantModelInfo>> ModelsAsync(ChatGptConnection account, AssistantProviderConnection provider,
        CancellationToken token) {
        using var request = new HttpRequestMessage(HttpMethod.Get, Resource + "/models");
        using var response = await account.SendAsync(provider, AssistantModelRole.Chat, request, token);
        return Models(await response.Content.ReadFromJsonAsync<JsonElement>(token));
    }

    // prism-vocab: external
    internal static AssistantModelInfo[] Models(JsonElement json) {
        var models = new List<AssistantModelInfo>();
        foreach (var item in json.GetProperty("models").EnumerateArray()) {
            if (Field(item, "visibility") != Listed || Field(item, "slug") is not { Length: > 0 and <= 200 } slug) continue;
            var efforts = item.TryGetProperty("supported_reasoning_levels", out var levels) && levels.ValueKind == JsonValueKind.Array
                ? levels.EnumerateArray().Select(level => Field(level, "effort")).OfType<string>()
                    .Where(code => code.TryDecodeAs<AssistantReasoningEffort>(out _)).Distinct().ToArray() : [];
            var capabilities = new List<string> { AssistantModelCapability.Tools.ToCode() };
            if (item.TryGetProperty("input_modalities", out var inputs) && inputs.ValueKind == JsonValueKind.Array &&
                inputs.EnumerateArray().Any(i => i.ToString() == ImageModality)) capabilities.Add(AssistantModelCapability.ImageInput.ToCode());
            if (efforts.Length > 0) capabilities.Add(AssistantModelCapability.Reasoning.ToCode());
            models.Add(new(slug, Field(item, "display_name") ?? slug, Field(item, "description"),
                item.TryGetProperty("context_window", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt32(out var n) ? n : null,
                capabilities, true, efforts, null, null));
        }
        return models.DistinctBy(m => m.Id).ToArray();
    }

    internal static JsonContent Body(AssistantModelRequest request, string slug, AssistantReasoningEffort? effort) {
        var input = new List<object>();
        foreach (var message in request.Messages) {
            switch (message) {
                case AssistantUserMessage user:
                    input.Add(new { role = User, content = user.Text });
                    break;
                case AssistantImageMessage images:
                    var parts = new List<object> { new { type = Text, text = images.Text } };
                    foreach (var bytes in images.Thumbnails) parts.Add(new { type = Image, image_url = "data:image/jpeg;base64," + Convert.ToBase64String(bytes) });
                    input.Add(new { role = User, content = parts });
                    break;
                case AssistantReplyMessage reply:
                    if (reply.Text.Length > 0) input.Add(new { role = Assistant, content = reply.Text });
                    foreach (var call in reply.ToolCalls) input.Add(new { type = FunctionCall, @namespace = ToolNamespace,
                        call_id = call.CallId, name = call.Name, arguments = call.Arguments.GetRawText() });
                    break;
                case AssistantToolResultMessage result:
                    input.Add(new { type = FunctionResult, call_id = result.CallId, output = result.Content });
                    break;
                default: throw new AssistantRunException("This input is unavailable with ChatGPT.");
            }
        }
        return JsonContent.Create(new {
            model = slug, store = false, stream = true, instructions = request.SystemPrompt, input,
            reasoning = effort.HasValue ? new { effort = effort.Value.ToCode() } : null,
            tools = request.Tools.Count == 0 ? null : new[] { new {
                type = Namespace, name = ToolNamespace, description = "Prismedia library and app actions",
                tools = request.Tools.Select(t => new { type = Function, name = t.Name, description = t.Description,
                    parameters = t.ParametersSchema, strict = false })
            } }
        }, options: Wire);
    }

    public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken) {
        using var message = new HttpRequestMessage(HttpMethod.Post, Resource + "/responses") { Content = Body(request, model, effort) };
        using var response = await account.SendAsync(provider, role, message, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await foreach (var update in ReadAsync(stream, code => account.FailureAsync(provider.Id, code, 0), cancellationToken))
            yield return update;
    }

    internal static async IAsyncEnumerable<AssistantModelUpdate> ReadAsync(Stream stream, Func<string?, Task<AssistantRunException>> failure,
        [EnumeratorCancellation] CancellationToken token) {
        await foreach (var frame in SseParser.Create(stream).EnumerateAsync(token)) {
            if (string.IsNullOrWhiteSpace(frame.Data)) continue;
            using var doc = JsonDocument.Parse(frame.Data);
            var item = doc.RootElement;
            switch (Field(item, "type")) {
                case TextDelta:
                    yield return new AssistantTextDelta(item.GetProperty("delta").GetString()!);
                    break;
                case Completed:
                    var response = item.GetProperty("response");
                    if (response.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                        yield return new AssistantUsageUpdate(usage.GetProperty("input_tokens").GetInt64(), usage.GetProperty("output_tokens").GetInt64());
                    foreach (var call in response.GetProperty("output").EnumerateArray()) {
                        if (Field(call, "type") != FunctionCall) continue;
                        if (Field(call, "namespace") != ToolNamespace || Field(call, "call_id") is not { Length: > 0 } id ||
                            Field(call, "name") is not { Length: > 0 } name || Field(call, "arguments") is not { } args)
                            throw new AssistantRunException("ChatGPT returned an invalid tool request.");
                        yield return new AssistantToolCallUpdate(new(id, name, JsonSerializer.Deserialize<JsonElement>(args)));
                    }
                    yield break;
                case Failed:
                case Error:
                    var source = item.TryGetProperty("response", out var failed) ? failed : item;
                    throw await failure(Field(source.TryGetProperty("error", out var error) ? error : source, "code"));
                case Incomplete:
                    throw new AssistantRunException("ChatGPT stopped before finishing the reply.");
            }
        }
        throw new AssistantRunException("The ChatGPT stream ended before completion. Try again.");
    }
}
