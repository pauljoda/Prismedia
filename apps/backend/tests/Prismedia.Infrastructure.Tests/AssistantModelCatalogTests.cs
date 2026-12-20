using System.Text.Json;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;

namespace Prismedia.Infrastructure.Tests;

/// <summary>Maps OpenRouter's model records to Prismedia capabilities, efforts and prices.</summary>
public sealed class AssistantModelCatalogTests {
    [Fact]
    public void MapsModalitiesToolsReasoningAndPrice() {
        using var json = JsonDocument.Parse("""
            {"id":"vendor/model","name":"Vendor: Model","description":"First line.\nMore.","context_length":128000,
             "architecture":{"input_modalities":["text","image"],"output_modalities":["text"]},
             "pricing":{"prompt":"0.00000125","completion":"0.00001"},
             "supported_parameters":["tools","reasoning","structured_outputs"],
             "reasoning":{"supported_efforts":["xhigh","high","medium"]}}
            """);
        var model = AssistantModelCatalog.MapOpenRouterModel(json.RootElement)!;
        Assert.Equal("First line.", model.Description);
        Assert.Equal(128000, model.ContextLength);
        Assert.Equal(
            new[] { AssistantModelCapability.Tools, AssistantModelCapability.ImageInput, AssistantModelCapability.Reasoning, AssistantModelCapability.StructuredOutput }
                .Select(capability => capability.ToCode()),
            model.Capabilities);
        Assert.Equal(new[] { AssistantReasoningEffort.Medium.ToCode(), AssistantReasoningEffort.High.ToCode(), AssistantReasoningEffort.ExtraHigh.ToCode() }, model.ReasoningEfforts);
        Assert.Equal(1.25m, model.PromptPricePerMillion);
        Assert.Equal(10m, model.CompletionPricePerMillion);
    }

    [Fact]
    public void MissingParametersAreUnknownAndDirectLunaPricingDoesNotLeakToProxies() {
        using var json = JsonDocument.Parse("""{"id":"gpt-6-luna","context_length":null}""");
        var direct = AssistantModelCatalog.MapCompatibleModel(json.RootElement, new Uri("https://api.openai.com/v1"))!;
        Assert.Contains(AssistantModelCapability.Tools.ToCode(), direct.Capabilities);
        Assert.Equal(0.1m, direct.PromptPricePerMillion);
        Assert.Equal(0.5m, direct.CompletionPricePerMillion);
        var proxy = AssistantModelCatalog.MapCompatibleModel(json.RootElement, new Uri("https://example.org/v1"))!;
        Assert.False(proxy.CapabilitiesKnown);
        Assert.Null(proxy.PromptPricePerMillion);
    }

    [Fact]
    public void SkipsImageOnlyModelsAndHidesRouterPrices() {
        using var image = JsonDocument.Parse("""{"id":"img/gen","architecture":{"input_modalities":["text"],"output_modalities":["image"]}}""");
        Assert.Null(AssistantModelCatalog.MapOpenRouterModel(image.RootElement));

        using var router = JsonDocument.Parse("""{"id":"openrouter/auto","pricing":{"prompt":"-1","completion":"-1"},"supported_parameters":[]}""");
        var model = AssistantModelCatalog.MapOpenRouterModel(router.RootElement)!;
        Assert.Null(model.PromptPricePerMillion);
        Assert.Empty(model.Capabilities);
    }
}
