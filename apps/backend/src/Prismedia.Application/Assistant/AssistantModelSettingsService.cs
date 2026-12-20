using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Result of saving a model choice.</summary>
public sealed record AssistantModelAssignmentEdit(AssistantModelAssignmentView? Assignment, string? Error = null);

/// <summary>
/// Administrator choice of model per kind of work. A choice is checked against the provider's catalog,
/// so chat gets a model that calls tools and vision gets one that sees images.
/// </summary>
public sealed class AssistantModelSettingsService(
    IAssistantModelAssignmentStore assignments,
    IAssistantProviderStore providers,
    IAssistantModelCatalog catalog) {
    /// <summary>Longest reply a choice may allow.</summary>
    public const int MaxOutputTokensLimit = 32000;

    /// <summary>Every role with its requirements and current choice.</summary>
    public async Task<IReadOnlyList<AssistantModelAssignmentView>> ListAsync(CancellationToken cancellationToken) {
        var saved = (await assignments.ListAsync(cancellationToken)).ToDictionary(item => item.Role);
        return Enum.GetValues<AssistantModelRole>().Select(role => View(role, saved.GetValueOrDefault(role))).ToArray();
    }

    /// <summary>Saves or clears the choice for <paramref name="roleCode"/>.</summary>
    public async Task<AssistantModelAssignmentEdit> SaveAsync(string roleCode, SaveAssistantModelAssignmentRequest request,
        CancellationToken cancellationToken) {
        if (!roleCode.TryDecodeAs<AssistantModelRole>(out var role)) return new(null, "Unknown kind of work.");
        if (request.ProviderId is not { } providerId) {
            await assignments.ClearAsync(role, cancellationToken);
            return new(View(role, null));
        }
        var provider = (await providers.ListAsync(cancellationToken)).FirstOrDefault(item => item.Id == providerId);
        if (provider is null) return new(null, "That provider no longer exists.");
        var model = request.Model?.Trim() ?? string.Empty;
        if (model.Length is < 1 or > 200) return new(null, "Choose a model.");
        AssistantReasoningEffort? effort = null;
        if (request.ReasoningEffort is { } effortCode) {
            if (!effortCode.TryDecodeAs<AssistantReasoningEffort>(out var decoded)) return new(null, "Unknown reasoning effort.");
            effort = decoded;
        }
        if (request.MaxOutputTokens is { } tokens && tokens is < 256 or > MaxOutputTokensLimit) {
            return new(null, $"Set the longest reply between 256 and {MaxOutputTokensLimit} tokens.");
        }

        if (provider.Kind == AssistantProviderKind.ChatGpt.ToCode() && request.MaxOutputTokens.HasValue) return new(null, "ChatGPT manages its own reply limit.");
        if (await CheckAsync(role, provider, model, effort, cancellationToken) is { } incompatible) return new(null, incompatible);

        var assignment = new AssistantModelAssignment(role, providerId, model, effort, request.MaxOutputTokens);
        await assignments.SaveAsync(assignment, cancellationToken);
        return new(View(role, assignment));
    }

    /// <summary>
    /// Checks that <paramref name="provider"/> offers <paramref name="model"/>, that it can do
    /// <paramref name="role"/>'s work, and that it accepts <paramref name="effort"/>. Returns why not, or null.
    /// OpenAI-compatible servers may serve models they do not list, and unknown capabilities are trusted.
    /// </summary>
    public async Task<string?> CheckAsync(AssistantModelRole role, AssistantProviderView provider, string model, AssistantReasoningEffort? effort,
        CancellationToken cancellationToken) {
        var offered = await catalog.GetAsync(provider.Id, refresh: false, cancellationToken);
        var info = offered?.Models.FirstOrDefault(item => string.Equals(item.Id, model, StringComparison.Ordinal));
        if (provider.Kind == AssistantProviderKind.ChatGpt.ToCode()) {
            if (!provider.Enabled || info is null) return "Choose an available model from the connected ChatGPT account.";
            if (role != AssistantModelRole.Chat && provider.AllowAutomation != true)
                return "Enable background use on this personal ChatGPT connection first.";
        }
        if (info is null && offered is { Error: null, Models.Count: > 0 } && provider.Kind != AssistantProviderKind.OpenAiCompatible.ToCode()) {
            return $"{provider.Name} does not offer {model}.";
        }
        if (info is not { CapabilitiesKnown: true }) return null;
        var capabilities = info.Capabilities.Select(code => code.TryDecodeAs<AssistantModelCapability>(out var value) ? value : (AssistantModelCapability?)null)
            .OfType<AssistantModelCapability>().ToArray();
        var missing = AssistantModelRoles.Requirements(role).Where(required => !capabilities.Contains(required)).ToArray();
        if (missing.Length > 0) return $"{info.Name} cannot {Describe(missing[0])}, which {Label(role)} needs.";
        if (effort is { } chosen && !info.ReasoningEfforts.Contains(chosen.ToCode())) {
            return info.ReasoningEfforts.Count == 0 ? $"{info.Name} does not take a reasoning effort." : $"{info.Name} does not offer that reasoning effort.";
        }
        return null;
    }

    private static AssistantModelAssignmentView View(AssistantModelRole role, AssistantModelAssignment? assignment) => new(
        role.ToCode(),
        AssistantModelRoles.Requirements(role).Select(capability => capability.ToCode()).ToArray(),
        AssistantModelRoles.FallbackFor(role)?.ToCode(),
        assignment?.ProviderId,
        assignment?.Model,
        assignment?.ReasoningEffort?.ToCode(),
        assignment?.MaxOutputTokens);

    private static string Describe(AssistantModelCapability capability) => capability switch {
        AssistantModelCapability.Tools => "call tools",
        AssistantModelCapability.ImageInput => "see images",
        AssistantModelCapability.AudioInput => "hear audio",
        _ => "do what is needed"
    };

    private static string Label(AssistantModelRole role) => role switch {
        AssistantModelRole.Chat => "chat",
        AssistantModelRole.Vision => "vision",
        AssistantModelRole.Background => "background reviews",
        _ => "this"
    };
}
