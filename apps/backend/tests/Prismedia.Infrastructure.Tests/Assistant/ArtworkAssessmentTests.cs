using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenAI;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Media;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class ArtworkAssessmentTests {
    [Fact]
    public async Task ProviderReceivesOnlyOrderedInlineJpegsAndTheReferenceWithoutTools() {
        var capture = new Capture();
        using var transport = new HttpClient(capture);
        using var client = new OpenAI.Chat.ChatClient("fixture", new ApiKeyCredential("unused"),
            new OpenAIClientOptions { Transport = new HttpClientPipelineTransport(transport) }).AsIChatClient();
        var vision = new ResolvedAssistantModel(new(Guid.NewGuid(), "Test", AssistantProviderKind.OpenAiCompatible, "fixture",
            new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata, AssistantEgressCategory.Artwork }),
            new ChatClientAssistantModel(client, AssistantModelSettings.Default));
        byte[][] thumbnails = [[255, 216, 1, 255, 217], [255, 216, 2, 255, 217]];
        Assert.Null(await ArtworkAssessment.InspectAsync(vision, new("Island", [], null, 2001, null, null), thumbnails, default));
        // prism-vocab: external OpenAI-compatible wire fixture
        using var body = JsonDocument.Parse(capture.Body);
        var request = body.RootElement;
        Assert.False(request.TryGetProperty("tools", out _));
        var parts = request.GetProperty("messages")[1].GetProperty("content");
        Assert.Equal(3, parts.GetArrayLength());
        Assert.Contains("Island", parts[0].GetProperty("text").GetString());
        for (var i = 0; i < thumbnails.Length; i++)
            Assert.Equal($"data:{MediaContentTypes.ImageJpeg};base64,{Convert.ToBase64String(thumbnails[i])}",
                parts[i + 1].GetProperty("image_url").GetProperty("url").GetString());
    }

    private sealed class Capture : HttpMessageHandler {
        public string Body = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            Body = await request.Content!.ReadAsStringAsync(token);
            return new() { Content = new StringContent("data: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
        }
    }
}
