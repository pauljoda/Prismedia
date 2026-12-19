using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Assistant;

/// <summary>
/// A configured model provider as administrators see it. Secrets are never returned; only whether
/// one is saved.
/// </summary>
/// <param name="Id">Provider identifier.</param>
/// <param name="Name">Display name chosen by the administrator.</param>
/// <param name="Kind">Adapter family code from <c>AssistantProviderKind</c>.</param>
/// <param name="Endpoint">Base URL for the provider, or null for the family's public default.</param>
/// <param name="Model">Model used for chat and tool planning.</param>
/// <param name="VisionModel">Optional model used to look at frames; null reuses <paramref name="Model"/> when it has vision.</param>
/// <param name="HasApiKey">Whether an API key is saved.</param>
/// <param name="Enabled">Whether runs may use this provider.</param>
/// <param name="IsDefault">Whether new runs use this provider when none is chosen.</param>
/// <param name="EgressCategories">Data categories (codes from <c>AssistantEgressCategory</c>) that may be sent to this provider.</param>
/// <param name="UpdatedAt">When the configuration last changed.</param>
public sealed record AssistantProviderView(
    Guid Id,
    string Name,
    string Kind,
    string? Endpoint,
    string Model,
    string? VisionModel,
    bool HasApiKey,
    bool Enabled,
    bool IsDefault,
    IReadOnlyList<string> EgressCategories,
    DateTimeOffset UpdatedAt);

/// <summary>Creates or replaces a model provider's configuration.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Adapter family code from <c>AssistantProviderKind</c>.</param>
/// <param name="Endpoint">Base URL, or null for the family's public default.</param>
/// <param name="Model">Chat model identifier.</param>
/// <param name="VisionModel">Optional vision model identifier.</param>
/// <param name="ApiKey">New API key to save; null keeps the saved key.</param>
/// <param name="ClearApiKey">Removes the saved key when true.</param>
/// <param name="Enabled">Whether runs may use the provider.</param>
/// <param name="IsDefault">Whether new runs use it by default.</param>
/// <param name="EgressCategories">Data categories that may be sent to it.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAssistantProviderRequest(
    string Name,
    string Kind,
    string? Endpoint,
    string Model,
    string? VisionModel,
    string? ApiKey,
    bool ClearApiKey,
    bool Enabled,
    bool IsDefault,
    IReadOnlyList<string> EgressCategories);

/// <summary>Result of sending a short test request to a provider.</summary>
/// <param name="Ok">Whether the provider answered.</param>
/// <param name="Message">Error text when it did not, or the model's short reply when it did.</param>
/// <param name="ElapsedMilliseconds">Round-trip time of the test request.</param>
public sealed record AssistantProviderTestResult(bool Ok, string? Message, long ElapsedMilliseconds);
