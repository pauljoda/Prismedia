using System.Text.Json;
using System.Text.Json.Nodes;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>Follows a tool call through the real provider SDKs and checks what the next request sends back.</summary>
public sealed class ThinkingReplayTests {
    // prism-vocab: external Anthropic wire fixture
    private static readonly string[] ClaudeReply = [
        """{"type":"thinking","thinking":"Compare both, then search. ","signature":"c2lnbmVkLW9uZQ=="}""",
        """{"type":"redacted_thinking","data":"cmVkYWN0ZWQ="}""",
        """{"type":"thinking","thinking":"","signature":"c2lnbmVkLXR3bw=="}""",
        """{"type":"text","text":"Looking."}""",
        """{"type":"tool_use","id":"call-1","name":"lookup","input":{"query":"café","limit":2}}""",
        """{"type":"tool_use","id":"call-2","name":"lookup","input":{}}"""
    ];

    [Fact]
    public async Task ClaudeGetsItsWholeReplyBackWithTheToolResults() {
        var bodies = new List<JsonNode>();
        using var claude = new FakeProvider(body => {
            // The cache marks move along with each request. They are not part of what Claude compares.
            bodies.Add(JsonNode.Parse(System.Text.RegularExpressions.Regex.Replace(body.GetRawText(), ""","cache_control":\{[^}]*\}""", ""))!);
            return Claude(ClaudeReply);
        });

        var updates = await AskTwiceAsync(AssistantProviderKind.Anthropic, claude);

        AssertJson($"[{string.Join(',', ClaudeReply)}]", bodies[1]["messages"]![1]!["content"]);
        // Claude also rejects thinking when anything before it changed.
        foreach (var part in (string[])["system", "tools"]) AssertJson(bodies[0][part]!.ToJsonString(), bodies[1][part]);
        AssertJson(bodies[0]["messages"]![0]!.ToJsonString(), bodies[1]["messages"]![0]);
        Assert.Equal("Looking.", string.Concat(updates.OfType<AssistantTextDelta>().Select(delta => delta.Text)));
        Assert.DoesNotContain("Compare", string.Concat(updates.Select(update => update.ToString())));
    }

    [Theory]
    [InlineData(AssistantProviderKind.OpenAiCompatible)]
    [InlineData(AssistantProviderKind.OpenRouter)]
    public async Task OtherProvidersNeverGetReasoningBack(AssistantProviderKind kind) {
        var bodies = new List<JsonNode>();
        // prism-vocab: external OpenAI-compatible wire fixture
        using var provider = new FakeProvider(body => {
            bodies.Add(JsonNode.Parse(body.GetRawText())!);
            return [
                Chunk("""{"role":"assistant","reasoning_content":"secret","reasoning":"secret","reasoning_details":[{"type":"reasoning.text","text":"secret"}]}"""),
                Chunk("""{"content":"Looking."}"""),
                Chunk("""{"tool_calls":[{"index":0,"id":"call-1","type":"function","function":{"name":"lookup","arguments":"{}"}}]}"""),
                Chunk("{}", "\"tool_calls\"")
            ];
        });

        var updates = await AskTwiceAsync(kind, provider);

        Assert.DoesNotContain(updates, update => update is AssistantReplyStateUpdate);
        AssertJson("""
            [{"role":"system","content":"system"},{"role":"user","content":"question"},
             {"role":"assistant","content":"Looking.","tool_calls":[{"id":"call-1","type":"function","function":{"name":"lookup","arguments":"{}"}}]},
             {"role":"tool","tool_call_id":"call-1","content":"found"}]
            """, bodies[1]["messages"]);
    }

    /// <summary>Asks, answers every tool call and asks again, as the agent loop does. Returns the first reply's updates.</summary>
    private static async Task<List<AssistantModelUpdate>> AskTwiceAsync(AssistantProviderKind kind, FakeProvider provider) {
        var model = ChatClientAssistantModel.Create(kind, new Uri(provider.Endpoint), "model", "unused", AssistantModelSettings.Default);
        var tools = new[] { new AssistantToolSpec("lookup", "Search", JsonSerializer.SerializeToElement(new { type = "object" })) };
        var messages = new List<AssistantModelMessage> { new AssistantUserMessage("question") };
        var updates = await model.StreamAsync(new("system", messages, tools), default).ToListAsync();
        var calls = updates.OfType<AssistantToolCallUpdate>().Select(update => update.Call).ToArray();
        messages.Add(new AssistantReplyMessage(string.Concat(updates.OfType<AssistantTextDelta>().Select(delta => delta.Text)), calls) {
            State = updates.OfType<AssistantReplyStateUpdate>().SingleOrDefault()?.State
        });
        messages.AddRange(calls.Select(call => new AssistantToolResultMessage(call.CallId, call.Name, "found")));
        await model.StreamAsync(new("system", messages, tools), default).ToListAsync();
        return updates;
    }

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"Expected {expected}\nActual   {actual?.ToJsonString()}");

    private static string Chunk(string delta, string finish = "null") =>
        $$$"""{"id":"c","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{{{delta}}},"finish_reason":{{{finish}}}}]}""";

    /// <summary>Streams whole blocks the way Claude does: text, thinking, signatures and arguments arrive in separate deltas.</summary>
    // prism-vocab: external Anthropic wire fixture
    private static IEnumerable<string> Claude(IEnumerable<string> blocks) {
        yield return """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"m","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":1}}}""";
        var index = 0;
        foreach (var json in blocks) {
            var block = JsonNode.Parse(json)!;
            var deltas = new List<JsonObject>();
            switch ((string)block["type"]!) {
                case "thinking":
                    var thinking = (string)block["thinking"]!;
                    foreach (var part in Halves(thinking)) deltas.Add(new() { ["type"] = "thinking_delta", ["thinking"] = part });
                    deltas.Add(new() { ["type"] = "signature_delta", ["signature"] = (string)block["signature"]! });
                    block["thinking"] = "";
                    block["signature"] = "";
                    break;
                case "text":
                    foreach (var part in Halves((string)block["text"]!)) deltas.Add(new() { ["type"] = "text_delta", ["text"] = part });
                    block["text"] = "";
                    break;
                case "tool_use":
                    foreach (var part in Halves(block["input"]!.ToJsonString())) deltas.Add(new() { ["type"] = "input_json_delta", ["partial_json"] = part });
                    block["input"] = new JsonObject();
                    break;
            }
            yield return new JsonObject { ["type"] = "content_block_start", ["index"] = index, ["content_block"] = block }.ToJsonString();
            foreach (var delta in deltas) yield return new JsonObject { ["type"] = "content_block_delta", ["index"] = index, ["delta"] = delta }.ToJsonString();
            yield return new JsonObject { ["type"] = "content_block_stop", ["index"] = index++ }.ToJsonString();
        }
        yield return """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":20}}""";
        yield return """{"type":"message_stop"}""";
    }

    private static string[] Halves(string text) => [text[..(text.Length / 2)], text[(text.Length / 2)..]];
}
