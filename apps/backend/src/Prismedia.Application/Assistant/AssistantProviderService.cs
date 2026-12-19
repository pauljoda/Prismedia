using System.Diagnostics;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>A validated provider configuration ready to save.</summary>
public sealed record AssistantProviderDraft(
    string Name,
    AssistantProviderKind Kind,
    Uri? Endpoint,
    string Model,
    string? VisionModel,
    string? ApiKey,
    bool ClearApiKey,
    bool Enabled,
    bool IsDefault,
    IReadOnlySet<AssistantEgressCategory> Egress);

/// <summary>Persistence of model provider configurations. API keys are encrypted at rest.</summary>
public interface IAssistantProviderStore {
    /// <summary>Lists providers, default first.</summary>
    Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Creates a provider when <paramref name="id"/> is null, otherwise replaces it. Returns null when it does not exist.</summary>
    Task<AssistantProviderView?> SaveAsync(Guid? id, AssistantProviderDraft draft, CancellationToken cancellationToken);

    /// <summary>Removes a provider and its saved key.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Result of a provider edit.</summary>
public sealed record AssistantProviderEdit(AssistantProviderView? Provider, string? Error = null);

/// <summary>
/// Administrator configuration of model providers. Local and cloud providers are presented as
/// equal choices; what each may receive is configured explicitly per provider.
/// </summary>
public sealed class AssistantProviderService(
    IAssistantProviderStore store,
    IAssistantModelResolver resolver,
    Moments.ISubtitleCueIndexStore cueIndex) {
    /// <summary>Reports whether a model is available, without exposing configuration.</summary>
    public async Task<AssistantStatus> GetStatusAsync(CancellationToken cancellationToken) {
        var providers = await store.ListAsync(cancellationToken);
        var active = providers.FirstOrDefault(provider => provider.Enabled && provider.IsDefault) ?? providers.FirstOrDefault(provider => provider.Enabled);
        return new AssistantStatus(active is not null, active?.Name, active?.Model, await cueIndex.CountIndexedAsync(cancellationToken));
    }

    /// <summary>Lists providers.</summary>
    public Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken) => store.ListAsync(cancellationToken);

    /// <summary>Validates and saves a provider.</summary>
    public async Task<AssistantProviderEdit> SaveAsync(Guid? id, SaveAssistantProviderRequest request, CancellationToken cancellationToken) {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 60 || name.Any(char.IsControl)) return new(null, "Enter a name of 1 to 60 characters.");
        if (request.Kind is null || !request.Kind.TryDecodeAs<AssistantProviderKind>(out var kind)) return new(null, "Choose a provider type.");
        Uri? endpoint = null;
        if (!string.IsNullOrWhiteSpace(request.Endpoint)) {
            if (!Uri.TryCreate(request.Endpoint.Trim(), UriKind.Absolute, out endpoint) || endpoint.Scheme is not ("http" or "https") ||
                !string.IsNullOrEmpty(endpoint.UserInfo)) {
                return new(null, "Enter the endpoint as an http or https URL without credentials.");
            }
        }
        var model = request.Model?.Trim() ?? string.Empty;
        if (model.Length is < 1 or > 200) return new(null, "Enter the model name.");
        var vision = string.IsNullOrWhiteSpace(request.VisionModel) ? null : request.VisionModel.Trim();
        if (vision is { Length: > 200 }) return new(null, "The vision model name is too long.");
        var apiKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        if (apiKey is { Length: > 1000 }) return new(null, "The API key is too long.");
        var egress = new HashSet<AssistantEgressCategory>();
        foreach (var code in request.EgressCategories ?? []) {
            if (!code.TryDecodeAs<AssistantEgressCategory>(out var category)) return new(null, "One of the data-sharing choices is not recognised.");
            egress.Add(category);
        }
        var saved = await store.SaveAsync(id, new AssistantProviderDraft(name, kind, endpoint, model, vision, apiKey, request.ClearApiKey,
            request.Enabled, request.IsDefault, egress), cancellationToken);
        return new(saved);
    }

    /// <summary>Deletes a provider.</summary>
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => store.DeleteAsync(id, cancellationToken);

    /// <summary>Sends one tiny request to check the provider answers. Sends no library data.</summary>
    public async Task<AssistantProviderTestResult?> TestAsync(Guid id, CancellationToken cancellationToken) {
        var resolved = await resolver.ResolveAsync(id, cancellationToken);
        if (resolved is null) return null;
        var watch = Stopwatch.StartNew();
        try {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var reply = new System.Text.StringBuilder();
            await foreach (var update in resolved.Chat.StreamAsync(new AssistantModelRequest(
                               "Reply with the single word: ready", [new AssistantUserMessage("Are you ready?")], [], 16), timeout.Token)) {
                if (update is AssistantTextDelta delta) reply.Append(delta.Text);
            }
            return new AssistantProviderTestResult(true, reply.ToString().Trim(), watch.ElapsedMilliseconds);
        } catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested) {
            return new AssistantProviderTestResult(false, AssistantAgentLoop.ProviderMessage(exception), watch.ElapsedMilliseconds);
        }
    }
}
