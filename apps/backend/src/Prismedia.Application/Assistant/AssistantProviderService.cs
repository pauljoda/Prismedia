using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A validated provider connection ready to save.</summary>
public sealed record AssistantProviderDraft(
    string Name,
    AssistantProviderKind Kind,
    Uri? Endpoint,
    string? ApiKey,
    bool ClearApiKey,
    bool Enabled,
    IReadOnlySet<AssistantEgressCategory> Egress);

/// <summary>Persistence of provider connections. API keys are encrypted at rest.</summary>
public interface IAssistantProviderStore {
    /// <summary>Lists providers by name.</summary>
    Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Creates a provider when <paramref name="id"/> is null, otherwise replaces it. Returns null when it does not exist.</summary>
    Task<AssistantProviderView?> SaveAsync(Guid? id, AssistantProviderDraft draft, CancellationToken cancellationToken);

    /// <summary>Removes a provider, its saved key and every model choice that used it.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Result of a provider edit.</summary>
public sealed record AssistantProviderEdit(AssistantProviderView? Provider, string? Error = null);

/// <summary>
/// Administrator configuration of provider connections. Local and cloud providers are presented as
/// equal choices; what each may receive is configured explicitly per provider.
/// </summary>
public sealed class AssistantProviderService(
    IAssistantProviderStore store,
    IAssistantModelAssignmentStore assignments,
    IAssistantModelCatalog catalog,
    IOpenRouterConnector openRouter,
    Moments.ISubtitleCueIndexStore cueIndex) {
    /// <summary>Reports whether a chat model is chosen, without exposing configuration.</summary>
    public async Task<AssistantStatus> GetStatusAsync(CancellationToken cancellationToken) {
        var providers = await store.ListAsync(cancellationToken);
        var chat = (await assignments.ListAsync(cancellationToken)).FirstOrDefault(item => item.Role == AssistantModelRole.Chat);
        var provider = chat is null ? null : providers.FirstOrDefault(item => item.Id == chat.ProviderId && item.Enabled);
        return new AssistantStatus(provider is not null, provider?.Name, provider is null ? null : chat!.Model,
            await cueIndex.CountIndexedAsync(cancellationToken));
    }

    /// <summary>Lists providers.</summary>
    public Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken) => store.ListAsync(cancellationToken);

    /// <summary>Validates and saves a provider.</summary>
    public async Task<AssistantProviderEdit> SaveAsync(Guid? id, SaveAssistantProviderRequest request, CancellationToken cancellationToken) {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl)) return new(null, "Enter a name of 1 to 60 characters.");
        if (request.Kind is null || !request.Kind.TryDecodeAs<AssistantProviderKind>(out var kind)) return new(null, "Choose a provider type.");
        if (kind == AssistantProviderKind.ChatGpt) return new(null, "Use Continue with ChatGPT to connect a personal plan.");
        Uri? endpoint = null;
        if (!string.IsNullOrWhiteSpace(request.Endpoint)) {
            if (!Uri.TryCreate(request.Endpoint.Trim(), UriKind.Absolute, out endpoint) || endpoint.Scheme is not ("http" or "https") ||
                !string.IsNullOrEmpty(endpoint.UserInfo)) {
                return new(null, "Enter the endpoint as an http or https URL without credentials.");
            }
        }
        if (kind == AssistantProviderKind.OpenAiCompatible && endpoint is null) return new(null, "Enter the endpoint of the OpenAI-compatible API.");
        var apiKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        if (apiKey is { Length: > 1000 }) return new(null, "The API key is too long.");
        var egress = new HashSet<AssistantEgressCategory>();
        foreach (var code in request.EgressCategories ?? []) {
            if (!code.TryDecodeAs<AssistantEgressCategory>(out var category)) return new(null, "One of the data-sharing choices is not recognised.");
            egress.Add(category);
        }
        var saved = await store.SaveAsync(id, new AssistantProviderDraft(name, kind, endpoint, apiKey, request.ClearApiKey,
            request.Enabled, egress), cancellationToken);
        return new(saved);
    }

    /// <summary>Deletes a provider and the model choices that used it.</summary>
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => store.DeleteAsync(id, cancellationToken);

    /// <summary>Checks the provider answers by reading its model list. Sends no library data and spends nothing.</summary>
    public async Task<AssistantProviderTestResult?> TestAsync(Guid id, CancellationToken cancellationToken) {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var models = await catalog.GetAsync(id, refresh: true, cancellationToken);
        if (models is null) return null;
        return models.Error is { } error
            ? new AssistantProviderTestResult(false, error, watch.ElapsedMilliseconds)
            : new AssistantProviderTestResult(true, $"{models.Models.Count} models available", watch.ElapsedMilliseconds);
    }

    /// <summary>Starts connecting an OpenRouter account.</summary>
    public AssistantProviderEditStart StartOpenRouterConnection(StartOpenRouterConnectionRequest request) {
        Uri? callback = null;
        if (!string.IsNullOrWhiteSpace(request.CallbackUrl) &&
            (!Uri.TryCreate(request.CallbackUrl, UriKind.Absolute, out callback) || callback.Scheme is not ("http" or "https"))) {
            return new(null, "The return address must be an http or https URL.");
        }
        return new(openRouter.Start(callback));
    }

    /// <summary>
    /// Finishes connecting an OpenRouter account: saves the issued key on a new or existing OpenRouter
    /// provider. A new provider may receive library metadata only, so chat works; widen it in settings.
    /// </summary>
    public async Task<AssistantProviderEdit> CompleteOpenRouterConnectionAsync(CompleteOpenRouterConnectionRequest request,
        CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 500) return new(null, "Paste the code OpenRouter showed.");
        string? key;
        try {
            key = await openRouter.ExchangeAsync(request.State ?? string.Empty, request.Code.Trim(), cancellationToken);
        } catch (HttpRequestException exception) {
            return new(null, exception.StatusCode is null ? "OpenRouter could not be reached." : exception.Message);
        }
        if (key is null) return new(null, "This connection attempt expired. Start again.");

        if (request.ProviderId is { } existingId) {
            var existing = (await store.ListAsync(cancellationToken)).FirstOrDefault(item => item.Id == existingId);
            if (existing is null || existing.Kind != AssistantProviderKind.OpenRouter.ToCode()) return new(null, "That OpenRouter connection no longer exists.");
            var egress = existing.EgressCategories.Select(code => code.DecodeAs<AssistantEgressCategory>()).ToHashSet();
            return new(await store.SaveAsync(existingId, new AssistantProviderDraft(existing.Name, AssistantProviderKind.OpenRouter, null, key,
                false, existing.Enabled, egress), cancellationToken));
        }
        return new(await store.SaveAsync(null, new AssistantProviderDraft("OpenRouter", AssistantProviderKind.OpenRouter, null, key, false, true,
            new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata }), cancellationToken));
    }
}

/// <summary>Result of starting a provider connection.</summary>
public sealed record AssistantProviderEditStart(OpenRouterConnectionStart? Start, string? Error = null);
