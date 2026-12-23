using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Tests.Assistant;

/// <summary>Sends requests through the real provider SDKs to a local stand-in for each provider.</summary>
public sealed class ReplyLimitTests {
    private const int ThinkingTokens = 3000;

    [Theory]
    [InlineData(AssistantModelRole.Chat, null, 2048)]
    [InlineData(AssistantModelRole.Chat, 1000, 2048)]
    [InlineData(AssistantModelRole.Background, null, 128)]
    [InlineData(AssistantModelRole.Vision, null, 768)]
    public async Task ClaudeCanThinkAndStillFinishItsReply(AssistantModelRole role, int? saved, int requested) {
        using var claude = new FakeProvider(body => Claude(body.GetProperty("max_tokens").GetInt32(), ThinkingTokens));
        var updates = await AskAsync(AssistantProviderKind.Anthropic, claude, role, saved, requested);
        Assert.Equal("answer", Assert.Single(updates.OfType<AssistantTextDelta>()).Text);
        Assert.DoesNotContain(updates, update => update is AssistantEarlyStopUpdate);
    }

    [Fact]
    public async Task ClaudeReportsAReplyThatStillReachesTheLimit() {
        using var claude = new FakeProvider(body => Claude(body.GetProperty("max_tokens").GetInt32(), int.MaxValue));
        var updates = await AskAsync(AssistantProviderKind.Anthropic, claude, AssistantModelRole.Chat, null, 2048);
        Assert.True(Assert.Single(updates.OfType<AssistantUsageUpdate>()).OutputTokens > 0);
        Assert.Equal(new AssistantEarlyStopUpdate(AssistantEarlyStop.OutputLimit), updates[^1]);
    }

    [Theory]
    [InlineData(AssistantProviderKind.OpenRouter, AssistantModelRole.Chat, null, 2048)]
    [InlineData(AssistantProviderKind.OpenRouter, AssistantModelRole.Background, 4000, 128)]
    [InlineData(AssistantProviderKind.OpenAiCompatible, AssistantModelRole.Chat, 1000, 2048)]
    [InlineData(AssistantProviderKind.OpenAiCompatible, AssistantModelRole.Vision, null, 768)]
    public async Task OtherThinkingModelsCanFinishTheirReplyToo(AssistantProviderKind kind, AssistantModelRole role, int? saved, int requested) {
        using var provider = new FakeProvider(body => Limit(body) > ThinkingTokens
            ? [Chunk("""{"content":"answer"}"""), Chunk("{}", "stop")] : [Chunk("{}", "length")]);
        var updates = await AskAsync(kind, provider, role, saved, requested);
        Assert.Equal(new AssistantTextDelta("answer"), Assert.Single(updates));
    }

    [Theory]
    [InlineData(AssistantProviderKind.Anthropic)]
    [InlineData(AssistantProviderKind.OpenRouter)]
    [InlineData(AssistantProviderKind.OpenAiCompatible)]
    public async Task AModelThatRefusesTheRoomIsAskedWithTheReplyLimitAlone(AssistantProviderKind kind) {
        var limits = new List<int>();
        using var provider = new FakeProvider(body => {
            limits.Add(Limit(body));
            if (limits[^1] > 4096) throw new InvalidOperationException("The limit is too large.");
            return kind == AssistantProviderKind.Anthropic ? Claude(limits[^1], 0) : [Chunk("""{"content":"answer"}"""), Chunk("{}", "stop")];
        });
        var updates = await AskAsync(kind, provider, AssistantModelRole.Chat, null, 2048);
        Assert.Equal([18_048, 2048], limits);
        Assert.Equal("answer", Assert.Single(updates.OfType<AssistantTextDelta>()).Text);
    }

    [Theory]
    [InlineData(AssistantProviderKind.Anthropic)]
    [InlineData(AssistantProviderKind.OpenAiCompatible)]
    public async Task TheLastCallKeepsItsToolsButMayNotUseThem(AssistantProviderKind kind) {
        JsonElement sent = default;
        using var provider = new FakeProvider(body => {
            sent = body.Clone();
            return kind == AssistantProviderKind.Anthropic ? Claude(4096, 0) : [Chunk("""{"content":"answer"}"""), Chunk("{}", "stop")];
        });
        var tool = new AssistantToolSpec("look_up", "Looks things up.", JsonSerializer.SerializeToElement(new { type = "object", properties = new { } }));
        await AskAsync(kind, provider, AssistantModelRole.Chat, null, 2048, new("system", [new AssistantUserMessage("question")], [tool]) { FinalAnswer = true });

        Assert.Equal(1, sent.GetProperty("tools").GetArrayLength());
        var choice = sent.GetProperty("tool_choice");
        Assert.Equal("none", choice.ValueKind == JsonValueKind.Object ? choice.GetProperty("type").GetString() : choice.GetString());
        // Claude reuses only what a request marks. Other providers must not receive the marks.
        Assert.Equal(kind == AssistantProviderKind.Anthropic ? 2 : 0, sent.GetRawText().Split("\"cache_control\"").Length - 1);
    }

    [Theory]
    [InlineData("""{"content":"part"}""", "length", AssistantEarlyStop.OutputLimit)]
    [InlineData("""{"content":"part"}""", "content_filter", AssistantEarlyStop.Declined)]
    [InlineData("""{"refusal":"No."}""", "stop", AssistantEarlyStop.Declined)]
    [InlineData("""{"content":"part"}""", null, AssistantEarlyStop.Interrupted)]
    public async Task AnUnfinishedReplySaysWhy(string delta, string? finish, AssistantEarlyStop expected) {
        using var provider = new FakeProvider(_ => finish is null ? [Chunk(delta)] : [Chunk(delta), Chunk("{}", finish)]);
        var updates = await AskAsync(AssistantProviderKind.OpenRouter, provider, AssistantModelRole.Chat, null, 2048);
        Assert.Equal(new AssistantEarlyStopUpdate(expected), updates[^1]);
        Assert.Single(updates.OfType<AssistantTextDelta>());
    }

    [Fact]
    public async Task AProviderErrorPartwayThroughAReplyIsNotTakenAsTheEnd() {
        // OpenRouter reports a failure after streaming began inside a normal chunk.
        using var provider = new FakeProvider(_ => [Chunk("""{"content":"part"}"""),
            """{"id":"c","object":"chat.completion.chunk","created":1,"model":"m","error":{"code":"server_error","message":"Provider disconnected"},"choices":[{"index":0,"delta":{"content":""},"finish_reason":"error"}]}"""]);
        await Assert.ThrowsAnyAsync<Exception>(() => AskAsync(AssistantProviderKind.OpenRouter, provider, AssistantModelRole.Chat, null, 2048));
    }

    // prism-vocab: external OpenAI-compatible wire fixture
    private static int Limit(JsonElement body) =>
        (body.TryGetProperty("max_completion_tokens", out var limit) ? limit : body.GetProperty("max_tokens")).GetInt32();

    private static string Chunk(string delta, string? finish = null) =>
        $$$"""{"id":"c","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{{{delta}}},"finish_reason":{{{JsonSerializer.Serialize(finish)}}}}]}""";

    private static async Task<List<AssistantModelUpdate>> AskAsync(AssistantProviderKind kind, FakeProvider provider, AssistantModelRole role,
        int? saved, int requested, AssistantModelRequest? request = null) {
        await using var db = new PrismediaDbContext(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var folder = Directory.CreateTempSubdirectory();
        try {
            var store = new EfAssistantProviderStore(db, new ProviderCredentialProtector(folder.FullName), TimeProvider.System, TestUserContext.Admin());
            var connection = await store.SaveAsync(null, new("Test", kind, new Uri(provider.Endpoint), "unused", false, true,
                new HashSet<AssistantEgressCategory>()), default);
            db.AssistantModelAssignments.Add(new() { Role = role, ProviderId = connection!.Id, Model = "model", MaxOutputTokens = saved });
            await db.SaveChangesAsync();
            var model = await store.ResolveAsync(role, default);
            AssistantModelMessage question = role == AssistantModelRole.Vision
                ? new AssistantFrameMessage("question", [[255, 216, 255, 217]]) : new AssistantUserMessage("question");
            return await model!.Chat.StreamAsync(request ?? new("system", [question], [], requested), default).ToListAsync();
        } finally { folder.Delete(true); }
    }

    /// <summary>Like current Claude models, spends the limit on omitted thinking before writing any text.</summary>
    // prism-vocab: external Anthropic wire fixture
    private static IEnumerable<string> Claude(int limit, int thinking) {
        yield return """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"m","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":1}}}""";
        yield return """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""";
        yield return """{"type":"content_block_stop","index":0}""";
        var finished = limit > thinking;
        if (finished) {
            yield return """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}""";
            yield return """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"answer"}}""";
            yield return """{"type":"content_block_stop","index":1}""";
        }
        yield return $$$"""{"type":"message_delta","delta":{"stop_reason":"{{{(finished ? "end_turn" : "max_tokens")}}}","stop_sequence":null},"usage":{"output_tokens":{{{Math.Min(limit, thinking)}}}}}""";
        yield return """{"type":"message_stop"}""";
    }
}
