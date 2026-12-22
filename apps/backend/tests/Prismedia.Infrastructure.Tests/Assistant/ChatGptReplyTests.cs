using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Prismedia.Application.Assistant;
using Prismedia.Infrastructure.Assistant;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>Reads recorded-shape ChatGPT streams and checks what the next request sends back.</summary>
// prism-vocab: external Responses API wire fixture
public sealed class ChatGptReplyTests {
    private const string Reasoning = """{"type":"reasoning","id":"rs_1","summary":[],"encrypted_content":"sealed"}""";
    private const string Preamble = """{"type":"message","id":"msg_1","role":"assistant","phase":"commentary","status":"completed","content":[{"type":"output_text","text":"Looking.","annotations":[]}]}""";
    private const string Call = """{"type":"function_call","id":"fc_1","namespace":"prismedia","call_id":"abc","name":"lookup","arguments":"{}","status":"completed"}""";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AToolStepGetsItsWholeReplyBack(bool listedAtCompletion) {
        string[] items = [Reasoning, Preamble, Call];
        var updates = await ReadAsync([Delta("Looking."), .. items.Select(Done), Completed(listedAtCompletion ? items : [])]);
        var call = Assert.Single(updates.OfType<AssistantToolCallUpdate>()).Call;
        var state = Assert.Single(updates.OfType<AssistantReplyStateUpdate>()).State;
        Assert.DoesNotContain("sealed", string.Concat(updates.Select(update => update.ToString())));

        var input = await InputAsync(new AssistantUserMessage("question"), new AssistantReplyMessage("Looking.", [call]) { State = state },
            new AssistantToolResultMessage("abc", "lookup", "found"));
        for (var i = 0; i < items.Length; i++) Assert.True(JsonNode.DeepEquals(JsonNode.Parse(items[i]), input[i + 1]), input[i + 1]!.ToJsonString());
        Assert.Equal("found", (string)input[4]!["output"]!);
    }

    [Fact]
    public async Task ReasoningThatCannotBeReplayedIsLeftOut() {
        var updates = await ReadAsync([Completed("""{"type":"reasoning","id":"rs_1","summary":[]}""", Call)]);
        Assert.Single(updates.OfType<AssistantToolCallUpdate>());
        Assert.DoesNotContain(updates, update => update is AssistantReplyStateUpdate);
    }

    [Fact]
    public async Task EarlierRepliesSayWhetherTheyWereFinished() {
        var call = new AssistantToolCallRequest("abc", "lookup", JsonSerializer.SerializeToElement(new { }));
        var input = await InputAsync(new AssistantReplyMessage("The answer.", []), new AssistantReplyMessage("Looking.", [call]));
        Assert.Equal("final_answer", (string)input[0]!["phase"]!);
        Assert.Equal("commentary", (string)input[1]!["phase"]!);
    }

    [Fact]
    public async Task ARefusalKeepsItsTextAndIsReported() {
        var updates = await ReadAsync(["""{"type":"response.refusal.delta","delta":"I can't help with that."}""",
            Completed("""{"type":"message","id":"m","role":"assistant","content":[{"type":"refusal","refusal":"I can't help with that."}]}""")]);
        Assert.Equal("I can't help with that.", Assert.Single(updates.OfType<AssistantTextDelta>()).Text);
        Assert.Equal(new AssistantEarlyStopUpdate(AssistantEarlyStop.Declined), updates[^1]);
    }

    [Fact]
    public async Task AnUnfinishedReplyStillCountsItsUsage() {
        var updates = new List<AssistantModelUpdate>();
        var error = await Assert.ThrowsAsync<AssistantRunException>(() => ReadAsync([
            """{"type":"response.incomplete","response":{"incomplete_details":{"reason":"max_output_tokens"},"usage":{"input_tokens":12,"output_tokens":900}}}"""
        ], updates));
        Assert.Contains("output limit", error.Message);
        Assert.Equal(new AssistantUsageUpdate(12, 900), Assert.Single(updates));
    }

    private static async Task<List<AssistantModelUpdate>> ReadAsync(string[] frames, List<AssistantModelUpdate>? updates = null) {
        updates ??= [];
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(frames.Select(frame => $"data: {frame}\n\n"))));
        await foreach (var update in ChatGptModel.ReadAsync(stream, code => Task.FromResult(new AssistantRunException(code ?? "unknown")), default))
            updates.Add(update);
        return updates;
    }

    private static async Task<JsonArray> InputAsync(params AssistantModelMessage[] messages) {
        using var content = ChatGptModel.Body(new("system", messages, []), "model", null);
        return (await content.ReadFromJsonAsync<JsonObject>())!["input"]!.AsArray();
    }

    private static string Delta(string text) => $$$"""{"type":"response.output_text.delta","delta":"{{{text}}}"}""";
    private static string Done(string item) => $$$"""{"type":"response.output_item.done","item":{{{item}}}}""";
    private static string Completed(params string[] items) => $$$"""{"type":"response.completed","response":{"output":[{{{string.Join(',', items)}}}]}}""";
}
