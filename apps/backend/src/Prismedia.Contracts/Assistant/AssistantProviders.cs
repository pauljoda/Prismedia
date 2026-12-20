using System.Text.Json.Serialization;

namespace Prismedia.Contracts.Assistant;

/// <summary>A connection to a model provider. The API key is never returned.</summary>
/// <param name="Id">Provider identifier.</param>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Provider family code.</param>
/// <param name="Endpoint">Base URL, or null for the family's public default.</param>
/// <param name="HasApiKey">Whether a key is saved.</param>
/// <param name="Enabled">Whether runs may use it.</param>
/// <param name="EgressCategories">Data categories it may receive.</param>
/// <param name="UpdatedAt">Last change.</param>
public sealed record AssistantProviderView(
    Guid Id,
    string Name,
    string Kind,
    string? Endpoint,
    bool HasApiKey,
    bool Enabled,
    IReadOnlyList<string> EgressCategories,
    DateTimeOffset UpdatedAt,
    bool? AllowAutomation = null);

/// <summary>Creates or replaces a provider connection.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Kind">Provider family code.</param>
/// <param name="Endpoint">Base URL; empty uses the family default.</param>
/// <param name="ApiKey">New key; empty keeps the saved one.</param>
/// <param name="ClearApiKey">Removes the saved key.</param>
/// <param name="Enabled">Whether runs may use it.</param>
/// <param name="EgressCategories">Data categories it may receive.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAssistantProviderRequest(
    string Name,
    string Kind,
    string? Endpoint,
    string? ApiKey,
    bool ClearApiKey,
    bool Enabled,
    IReadOnlyList<string> EgressCategories);

/// <summary>Result of a provider test.</summary>
public sealed record AssistantProviderTestResult(bool Ok, string? Message, long ElapsedMilliseconds);

/// <summary>One model a provider offers.</summary>
/// <param name="Id">Model identifier sent to the provider.</param>
/// <param name="Name">Display name.</param>
/// <param name="Description">Provider's short description, if any.</param>
/// <param name="ContextLength">Largest prompt plus reply, in tokens, if known.</param>
/// <param name="Capabilities">Capability codes. Meaningful only when <paramref name="CapabilitiesKnown"/>.</param>
/// <param name="CapabilitiesKnown">False when the provider does not say what the model can do, as with most local servers.</param>
/// <param name="ReasoningEfforts">Reasoning effort codes the model accepts.</param>
/// <param name="PromptPricePerMillion">US dollars per million input tokens, if known.</param>
/// <param name="CompletionPricePerMillion">US dollars per million output tokens, if known.</param>
public sealed record AssistantModelInfo(
    string Id,
    string Name,
    string? Description,
    int? ContextLength,
    IReadOnlyList<string> Capabilities,
    bool CapabilitiesKnown,
    IReadOnlyList<string> ReasoningEfforts,
    decimal? PromptPricePerMillion,
    decimal? CompletionPricePerMillion);

/// <summary>The models a provider offers.</summary>
/// <param name="ProviderId">Provider.</param>
/// <param name="Models">Models, by name.</param>
/// <param name="Error">Why the list could not be read, when it could not.</param>
public sealed record AssistantModelCatalogView(Guid ProviderId, IReadOnlyList<AssistantModelInfo> Models, string? Error);

/// <summary>The model chosen for one kind of work.</summary>
/// <param name="Role">Role code.</param>
/// <param name="RequiredCapabilities">Capability codes a model needs for this role.</param>
/// <param name="FallbackRole">Role whose model is used when none is chosen, if any.</param>
/// <param name="ProviderId">Chosen provider, or null when unset.</param>
/// <param name="Model">Chosen model, or null when unset.</param>
/// <param name="ReasoningEffort">Reasoning effort code, or null for the model default.</param>
/// <param name="MaxOutputTokens">Longest reply, or null for Prismedia's default.</param>
public sealed record AssistantModelAssignmentView(
    string Role,
    IReadOnlyList<string> RequiredCapabilities,
    string? FallbackRole,
    Guid? ProviderId,
    string? Model,
    string? ReasoningEffort,
    int? MaxOutputTokens);

/// <summary>Chooses the model for one kind of work. A null provider clears the choice.</summary>
/// <param name="ProviderId">Provider, or null to clear.</param>
/// <param name="Model">Model identifier.</param>
/// <param name="ReasoningEffort">Reasoning effort code, or null for the model default.</param>
/// <param name="MaxOutputTokens">Longest reply, 256 to 32000, or null for the default.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAssistantModelAssignmentRequest(Guid? ProviderId, string? Model, string? ReasoningEffort, int? MaxOutputTokens);

/// <summary>Starts connecting an OpenRouter account.</summary>
/// <param name="CallbackUrl">Where OpenRouter returns the person after they approve, or null to show a code to paste.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StartOpenRouterConnectionRequest(string? CallbackUrl);

/// <summary>Where to send the person to approve the connection.</summary>
/// <param name="AuthorizationUrl">OpenRouter's approval page.</param>
/// <param name="State">Value that must come back with the code.</param>
public sealed record OpenRouterConnectionStart(string AuthorizationUrl, string State);

/// <summary>Finishes connecting an OpenRouter account with the code OpenRouter issued.</summary>
/// <param name="State">The value returned when the connection started.</param>
/// <param name="Code">The code from OpenRouter.</param>
/// <param name="ProviderId">Existing OpenRouter provider to reconnect, or null to add one.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CompleteOpenRouterConnectionRequest(string State, string Code, Guid? ProviderId);

/// <summary>Spending on a provider account, when the provider reports it.</summary>
/// <param name="Label">The key's label at the provider.</param>
/// <param name="UsageUsd">Spent so far, in US dollars.</param>
/// <param name="LimitUsd">Spending limit, or null for none.</param>
/// <param name="RemainingUsd">Left before the limit, or null for none.</param>
/// <param name="IsFreeTier">Whether the account has never bought credits.</param>
public sealed record AssistantProviderAccountView(string? Label, decimal UsageUsd, decimal? LimitUsd, decimal? RemainingUsd, bool IsFreeTier);
