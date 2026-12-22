using System.Net;
using System.Net.Sockets;
using System.Text;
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
    [InlineData(AssistantProviderKind.OpenAiCompatible, AssistantModelRole.Chat, null, 2048, 2048)]
    [InlineData(AssistantProviderKind.OpenRouter, AssistantModelRole.Chat, 4000, 2048, 4000)]
    [InlineData(AssistantProviderKind.OpenRouter, AssistantModelRole.Background, 4000, 128, 256)]
    [InlineData(AssistantProviderKind.OpenAiCompatible, AssistantModelRole.Vision, 4000, 768, 768)]
    public async Task OtherProvidersKeepTheirLimits(AssistantProviderKind kind, AssistantModelRole role, int? saved, int requested, int expected) {
        var sent = 0;
        // prism-vocab: external OpenAI-compatible wire fixture
        using var provider = new FakeProvider(body => {
            sent = (body.TryGetProperty("max_completion_tokens", out var limit) ? limit : body.GetProperty("max_tokens")).GetInt32();
            return ["""{"id":"c","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{"content":"part"},"finish_reason":"length"}]}"""];
        });
        var updates = await AskAsync(kind, provider, role, saved, requested);
        Assert.Equal(expected, sent);
        Assert.IsType<AssistantEarlyStopUpdate>(updates[^1]);
    }

    private static async Task<List<AssistantModelUpdate>> AskAsync(AssistantProviderKind kind, FakeProvider provider, AssistantModelRole role,
        int? saved, int requested) {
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
            return await model!.Chat.StreamAsync(new("system", [question], [], requested), default).ToListAsync();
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

    /// <summary>Answers one streaming request on a loopback port.</summary>
    private sealed class FakeProvider : IDisposable {
        private readonly HttpListener _listener = new();

        public FakeProvider(Func<JsonElement, IEnumerable<string>> reply) {
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) {
                probe.Start();
                Endpoint = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            }
            _listener.Prefixes.Add(Endpoint);
            _listener.Start();
            _ = AnswerAsync(reply);
        }

        public string Endpoint { get; }

        private async Task AnswerAsync(Func<JsonElement, IEnumerable<string>> reply) {
            var context = await _listener.GetContextAsync();
            using var body = await JsonDocument.ParseAsync(context.Request.InputStream);
            var frames = reply(body.RootElement).Select(data => {
                using var frame = JsonDocument.Parse(data);
                var name = frame.RootElement.TryGetProperty("type", out var type) ? $"event: {type.GetString()}\n" : "";
                return $"{name}data: {data}\n\n";
            });
            context.Response.ContentType = "text/event-stream";
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(string.Concat(frames)));
            context.Response.Close();
        }

        public void Dispose() => _listener.Close();
    }
}
