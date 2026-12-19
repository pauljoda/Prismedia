using System.ClientModel.Primitives;
using OpenAI;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>OpenRouter addresses and the attribution OpenRouter asks apps to send.</summary>
public static class OpenRouterApi {
    /// <summary>OpenAI-compatible API root.</summary>
    public static readonly Uri ApiBase = new("https://openrouter.ai/api/v1/");

    /// <summary>Page where the person approves a key for Prismedia.</summary>
    public static readonly Uri AuthorizePage = new("https://openrouter.ai/auth");

    /// <summary>Name shown in the person's OpenRouter activity and on the key.</summary>
    public const string AppTitle = "Prismedia";

    /// <summary>Project page sent as the referring site.</summary>
    public const string AppReferrer = "https://github.com/pauljoda/Prismedia";

    /// <summary>Header carrying the referring site.</summary>
    public const string ReferrerHeader = "HTTP-Referer";

    /// <summary>Header carrying the app name.</summary>
    public const string TitleHeader = "X-OpenRouter-Title";

    /// <summary>Client options for the OpenAI SDK pointed at OpenRouter.</summary>
    /// <param name="endpoint">Override, or null for the public API.</param>
    public static OpenAIClientOptions ClientOptions(Uri? endpoint) {
        var options = new OpenAIClientOptions { Endpoint = endpoint ?? ApiBase, NetworkTimeout = TimeSpan.FromMinutes(5) };
        options.AddPolicy(new AttributionPolicy(), PipelinePosition.PerCall);
        return options;
    }

    /// <summary>Adds the attribution headers to a plain HTTP request.</summary>
    public static void Attribute(HttpRequestMessage request) {
        request.Headers.TryAddWithoutValidation(ReferrerHeader, AppReferrer);
        request.Headers.TryAddWithoutValidation(TitleHeader, AppTitle);
    }

    private sealed class AttributionPolicy : PipelinePolicy {
        public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) {
            Apply(message);
            ProcessNext(message, pipeline, currentIndex);
        }

        public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex) {
            Apply(message);
            return ProcessNextAsync(message, pipeline, currentIndex);
        }

        private static void Apply(PipelineMessage message) {
            message.Request.Headers.Set(ReferrerHeader, AppReferrer);
            message.Request.Headers.Set(TitleHeader, AppTitle);
        }
    }
}
