using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Process-wide cache of provider model lists, keyed by provider and its last change.</summary>
public sealed class AssistantModelCatalogCache {
    /// <summary>How long a list is reused.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<(Guid, DateTimeOffset), (DateTimeOffset Read, AssistantModelCatalogView View)> entries = new();

    /// <summary>Returns a fresh cached list, if any.</summary>
    public AssistantModelCatalogView? Get(Guid providerId, DateTimeOffset version, DateTimeOffset now) =>
        entries.TryGetValue((providerId, version), out var entry) && now - entry.Read < Lifetime ? entry.View : null;

    /// <summary>Caches a list that was read successfully, dropping older versions of the provider.</summary>
    public void Set(Guid providerId, DateTimeOffset version, DateTimeOffset now, AssistantModelCatalogView view) {
        foreach (var key in entries.Keys.Where(key => key.Item1 == providerId && key.Item2 != version)) entries.TryRemove(key, out _);
        entries[(providerId, version)] = (now, view);
    }
}

/// <summary>
/// Reads the models each provider offers and what they can do. OpenRouter reports modalities,
/// tool support, reasoning efforts and prices; Anthropic models all call tools and see images;
/// OpenAI-compatible servers list names only, so their capabilities are unknown.
/// </summary>
public sealed class AssistantModelCatalog(
    EfAssistantProviderStore providers,
    IHttpClientFactory http,
    AssistantModelCatalogCache cache,
    TimeProvider clock, ChatGptConnection? chatGpt = null) : IAssistantModelCatalog {
    private static readonly Uri AnthropicBase = new("https://api.anthropic.com/");

    /// <inheritdoc />
    public async Task<AssistantModelCatalogView?> GetAsync(Guid providerId, bool refresh, CancellationToken cancellationToken) {
        var connection = await providers.GetConnectionAsync(providerId, cancellationToken);
        if (connection is null) return null;
        var now = clock.GetUtcNow();
        if (!refresh && cache.Get(providerId, connection.UpdatedAt, now) is { } cached) return cached;
        AssistantModelCatalogView view;
        try {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var models = connection.Kind switch {
                AssistantProviderKind.ChatGpt => await ChatGptModel.ModelsAsync(chatGpt ?? throw new InvalidOperationException(), connection, timeout.Token),
                AssistantProviderKind.OpenRouter => await ReadOpenRouterAsync(connection, timeout.Token),
                AssistantProviderKind.Anthropic => await ReadAnthropicAsync(connection, timeout.Token),
                _ => await ReadOpenAiCompatibleAsync(connection, timeout.Token)
            };
            view = new AssistantModelCatalogView(providerId, connection.Kind == AssistantProviderKind.ChatGpt
                ? models : models.OrderBy(model => model.Name, StringComparer.OrdinalIgnoreCase).ToArray(), null);
            cache.Set(providerId, connection.UpdatedAt, now, view);
        } catch (AssistantRunException exception) {
            return new AssistantModelCatalogView(providerId, [], exception.Message);
        } catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException ||
                                            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested) {
            view = new AssistantModelCatalogView(providerId, [], Describe(exception));
        }
        return view;
    }

    /// <inheritdoc />
    public async Task<AssistantProviderAccountView?> GetAccountAsync(Guid providerId, CancellationToken cancellationToken) {
        var connection = await providers.GetConnectionAsync(providerId, cancellationToken);
        if (connection is not { Kind: AssistantProviderKind.OpenRouter, ApiKey: not null }) return null;
        try {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base(connection), "key"));
            Authorize(request, connection);
            using var json = await SendAsync(request, cancellationToken);
            // prism-vocab: external
            var data = json.RootElement.GetProperty("data");
            return new AssistantProviderAccountView(
                Text(data, "label"), Number(data, "usage") ?? 0m, Number(data, "limit"), Number(data, "limit_remaining"),
                data.TryGetProperty("is_free_tier", out var free) && free.ValueKind == JsonValueKind.True);
        } catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException) {
            return null;
        }
    }

    /// <summary>Maps one OpenRouter model record. Returns null for models that do not reply in text.</summary>
    public static AssistantModelInfo? MapOpenRouterModel(JsonElement model) {
        // prism-vocab: external
        var id = Text(model, "id");
        if (id is null) return null;
        var architecture = model.TryGetProperty("architecture", out var arch) ? arch : default;
        var inputs = Strings(architecture, "input_modalities");
        var outputs = Strings(architecture, "output_modalities");
        if (outputs.Count > 0 && !outputs.Contains("text")) return null;
        var parameters = Strings(model, "supported_parameters");

        var capabilities = new List<AssistantModelCapability>();
        if (parameters.Contains("tools")) capabilities.Add(AssistantModelCapability.Tools);
        if (inputs.Contains("image")) capabilities.Add(AssistantModelCapability.ImageInput);
        if (inputs.Contains("audio")) capabilities.Add(AssistantModelCapability.AudioInput);
        if (inputs.Contains("video")) capabilities.Add(AssistantModelCapability.VideoInput);
        var offered = model.TryGetProperty("reasoning", out var reasoning) ? Strings(reasoning, "supported_efforts") : [];
        var reasons = offered.Count > 0 || parameters.Contains("reasoning") || parameters.Contains("reasoning_effort");
        if (reasons) capabilities.Add(AssistantModelCapability.Reasoning);
        if (parameters.Contains("structured_outputs")) capabilities.Add(AssistantModelCapability.StructuredOutput);

        var efforts = new List<string>();
        if (reasons) {
            foreach (var effort in Enum.GetValues<AssistantReasoningEffort>()) {
                if (offered.Count == 0 ? effort is AssistantReasoningEffort.Low or AssistantReasoningEffort.Medium or AssistantReasoningEffort.High : offered.Contains(effort.ToCode())) efforts.Add(effort.ToCode());
            }
        }

        var pricing = model.TryGetProperty("pricing", out var price) ? price : default;
        return new AssistantModelInfo(
            id,
            Text(model, "name") ?? id,
            Text(model, "description") is { } description ? Shorten(description) : null,
            model.TryGetProperty("context_length", out var context) && context.ValueKind == JsonValueKind.Number && context.TryGetInt32(out var length) ? length : null,
            capabilities.Select(capability => capability.ToCode()).ToArray(),
            parameters.Count > 0,
            efforts,
            PerMillion(pricing, "prompt"),
            PerMillion(pricing, "completion"));
    }

    private async Task<IReadOnlyList<AssistantModelInfo>> ReadOpenRouterAsync(AssistantProviderConnection connection, CancellationToken cancellationToken) {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Base(connection), "models"));
        Authorize(request, connection);
        using var json = await SendAsync(request, cancellationToken);
        // prism-vocab: external
        return json.RootElement.GetProperty("data").EnumerateArray().Select(MapOpenRouterModel).OfType<AssistantModelInfo>().ToArray();
    }

    private async Task<IReadOnlyList<AssistantModelInfo>> ReadAnthropicAsync(AssistantProviderConnection connection, CancellationToken cancellationToken) {
        var root = connection.Endpoint ?? AnthropicBase;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(WithSlash(root), "v1/models?limit=1000"));
        // prism-vocab: external
        request.Headers.TryAddWithoutValidation("x-api-key", connection.ApiKey ?? string.Empty);
        request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        using var json = await SendAsync(request, cancellationToken);
        string[] capabilities = [AssistantModelCapability.Tools.ToCode(), AssistantModelCapability.ImageInput.ToCode()];
        return json.RootElement.GetProperty("data").EnumerateArray()
            .Select(model => Text(model, "id") is { } id ? new AssistantModelInfo(id, Text(model, "display_name") ?? id, null, null,
                capabilities, true, [], null, null) : null)
            .OfType<AssistantModelInfo>().ToArray();
    }

    private async Task<IReadOnlyList<AssistantModelInfo>> ReadOpenAiCompatibleAsync(AssistantProviderConnection connection, CancellationToken cancellationToken) {
        if (connection.Endpoint is null) throw new InvalidOperationException("The provider has no endpoint.");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(WithSlash(connection.Endpoint), "models"));
        if (!string.IsNullOrEmpty(connection.ApiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.ApiKey);
        using var json = await SendAsync(request, cancellationToken);
        // prism-vocab: external
        return json.RootElement.GetProperty("data").EnumerateArray()
            .Select(model => MapCompatibleModel(model, connection.Endpoint))
            .OfType<AssistantModelInfo>().ToArray();
    }

    /// <summary>Respect metadata when a compatible server provides it. Direct OpenAI lists only ids.</summary>
    public static AssistantModelInfo? MapCompatibleModel(JsonElement model, Uri endpoint) {
        var info = MapOpenRouterModel(model);
        if (info is null) return null;
        // Standard public rates only for OpenAI's own service. A proxy may bill the same id differently.
        // https://developers.openai.com/api/docs/models/gpt-6-luna
        if (endpoint is { Scheme: "https", Host: "api.openai.com", IsDefaultPort: true } && info.Id == OpenAiReferenceRates.Luna)
            return info with {
                Name = "OpenAI: GPT-6 Luna", ContextLength = 1_050_000, CapabilitiesKnown = true,
                Capabilities = [AssistantModelCapability.Tools.ToCode(), AssistantModelCapability.ImageInput.ToCode(), AssistantModelCapability.Reasoning.ToCode()],
                ReasoningEfforts = Enum.GetValues<AssistantReasoningEffort>().Select(value => value.ToCode()).ToArray(),
                PromptPricePerMillion = OpenAiReferenceRates.LunaInput, CompletionPricePerMillion = OpenAiReferenceRates.LunaOutput
            };
        return info;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        using var response = await http.CreateClient(nameof(AssistantModelCatalog)).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) {
            throw new HttpRequestException(response.StatusCode switch {
                System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => "The provider refused the API key.",
                _ => $"The provider answered {(int)response.StatusCode}."
            }, null, response.StatusCode);
        }
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
    }

    private static Uri Base(AssistantProviderConnection connection) => WithSlash(connection.Endpoint ?? OpenRouterApi.ApiBase);

    private static Uri WithSlash(Uri uri) => uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");

    private static void Authorize(HttpRequestMessage request, AssistantProviderConnection connection) {
        if (!string.IsNullOrEmpty(connection.ApiKey)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.ApiKey);
        OpenRouterApi.Attribute(request);
    }

    private static string Describe(Exception exception) => exception switch {
        HttpRequestException { Message: { Length: > 0 } message } when message.StartsWith("The provider", StringComparison.Ordinal) => message,
        HttpRequestException => "The provider could not be reached.",
        OperationCanceledException => "The provider took too long to answer.",
        _ => "The provider's model list could not be read."
    };

    private static string Shorten(string text) {
        var line = text.Split('\n', 2)[0].Trim();
        return line.Length <= 280 ? line : line[..279] + "…";
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static decimal? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;

    private static HashSet<string> Strings(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!).ToHashSet(StringComparer.Ordinal)
            : [];

    private static decimal? PerMillion(JsonElement pricing, string name) {
        if (pricing.ValueKind != JsonValueKind.Object || !pricing.TryGetProperty(name, out var price)) return null;
        if (!decimal.TryParse(price.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var perToken)
            || perToken is < 0 or > 1_000_000m) return null;
        return perToken * 1_000_000m;
    }
}
