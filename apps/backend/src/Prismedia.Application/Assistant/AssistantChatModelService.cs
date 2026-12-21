using Prismedia.Contracts.Assistant;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Assistant;

/// <summary>Result of choosing a model for a message.</summary>
/// <param name="Selection">The chosen model, or null for the chat default.</param>
/// <param name="Error">Why the choice was refused.</param>
public sealed record AssistantModelChoiceResult(AssistantModelSelection? Selection, string? Error = null);

/// <summary>
/// The models people may choose in chat: the chat model from Assistant settings plus any others an
/// administrator offers. Every offered model must be able to call tools, and people can only pick
/// from this list, so an administrator keeps control of which models (and costs) are used.
/// </summary>
public sealed class AssistantChatModelService(
    IAssistantChatModelOptionStore options,
    IAssistantModelAssignmentStore assignments,
    IAssistantProviderStore providers,
    IAssistantModelCatalog catalog,
    AssistantModelSettingsService settings,
    ICurrentUserContext? user = null) {
    /// <summary>Most models offered besides the default.</summary>
    public const int MaxOptions = 12;

    /// <summary>Lists the models people may choose, default first. Disabled providers are left out.</summary>
    public async Task<AssistantChatModelsView> ListAsync(CancellationToken cancellationToken, bool includeCatalog = false) {
        var enabled = (await providers.ListAsync(cancellationToken)).Where(provider => provider.Enabled).ToDictionary(provider => provider.Id);
        var chat = (await assignments.ListAsync(cancellationToken)).FirstOrDefault(item => item.Role == AssistantModelRole.Chat);
        var entries = new List<(AssistantProviderView Provider, string Model, bool IsDefault)>();
        if (chat is not null && enabled.TryGetValue(chat.ProviderId, out var chatProvider)) entries.Add((chatProvider, chat.Model, true));
        foreach (var (providerId, model) in await options.ListAsync(cancellationToken)) {
            if (!enabled.TryGetValue(providerId, out var provider) ||
                entries.Any(entry => entry.Provider.Id == providerId && entry.Model == model)) continue;
            entries.Add((provider, model, false));
        }

        var catalogs = new Dictionary<Guid, AssistantModelCatalogView?>();
        var browse = includeCatalog && user?.IsAdmin == true;
        var seen = entries.Select(entry => (entry.Provider.Id, entry.Model)).ToHashSet();
        foreach (var provider in enabled.Values) {
            if (!browse && !entries.Any(entry => entry.Provider.Id == provider.Id)) continue;
            var list = await catalog.GetAsync(provider.Id, refresh: false, cancellationToken);
            catalogs[provider.Id] = list;
            if (!browse || list is null) continue;
            foreach (var model in list.Models) {
                if (model.CapabilitiesKnown && !model.Capabilities.Contains(AssistantModelCapability.Tools.ToCode())) continue;
                if (model.Id.Length is > 0 and <= 200 && seen.Add((provider.Id, model.Id))) entries.Add((provider, model.Id, false));
            }
        }
        var views = entries.Select(entry => {
            var info = catalogs[entry.Provider.Id]?.Models.FirstOrDefault(item => item.Id == entry.Model);
            var efforts = info is null || !info.CapabilitiesKnown && info.ReasoningEfforts.Count == 0
                ? new[] { AssistantReasoningEffort.Low.ToCode(), AssistantReasoningEffort.Medium.ToCode(), AssistantReasoningEffort.High.ToCode() }
                : info.ReasoningEfforts;
            return new AssistantChatModelOption(entry.Provider.Id, entry.Provider.Name, entry.Model, info?.Name ?? entry.Model,
                info?.CapabilitiesKnown == true ? info.Capabilities : [], efforts, info?.ContextLength,
                info?.PromptPricePerMillion, info?.CompletionPricePerMillion, entry.IsDefault, info?.CapabilitiesKnown == true, entry.Provider.Kind == AssistantProviderKind.ChatGpt.ToCode() ? true : null,
                entry.Provider.EgressCategories.Contains(AssistantEgressCategory.Attachments.ToCode()));
        }).ToArray();
        return new AssistantChatModelsView(views, chat?.ReasoningEffort?.ToCode());
    }

    /// <summary>Replaces the models offered besides the default. Each must be able to call tools.</summary>
    /// <returns>The updated list, or why it was refused.</returns>
    public async Task<(AssistantChatModelsView? View, string? Error)> SaveAsync(SaveAssistantChatModelsRequest request, CancellationToken cancellationToken) {
        var requested = (request.Models ?? []).Select(item => (item.ProviderId, Model: item.Model?.Trim() ?? string.Empty)).Distinct().ToArray();
        if (requested.Length > MaxOptions) return (null, $"Offer at most {MaxOptions} models.");
        var known = (await providers.ListAsync(cancellationToken)).ToDictionary(provider => provider.Id);
        foreach (var (providerId, model) in requested) {
            if (!known.TryGetValue(providerId, out var provider)) return (null, "One of those providers no longer exists.");
            if (provider.Kind == AssistantProviderKind.ChatGpt.ToCode()) return (null, "Personal ChatGPT models cannot be shared.");
            if (model.Length is < 1 or > 200) return (null, "Choose a model.");
            if (await settings.CheckAsync(AssistantModelRole.Chat, provider, model, null, cancellationToken) is { } error) return (null, error);
        }
        await options.ReplaceAsync(requested, cancellationToken);
        return (await ListAsync(cancellationToken), null);
    }

    /// <summary>Checks a person's choice against the offered models. Null chooses the default.</summary>
    public async Task<AssistantModelChoiceResult> ChooseAsync(AssistantModelChoice? choice, CancellationToken cancellationToken) {
        if (choice is null) return new(null);
        AssistantReasoningEffort? effort = null;
        if (choice.ReasoningEffort is { } code) {
            if (!code.TryDecodeAs<AssistantReasoningEffort>(out var decoded)) return new(null, "Unknown reasoning effort.");
            effort = decoded;
        }
        var offered = (await ListAsync(cancellationToken, includeCatalog: true)).Options
            .FirstOrDefault(option => option.ProviderId == choice.ProviderId && option.Model == choice.Model);
        if (offered is null) return new(null, "That model is not offered in chat. Choose another.");
        if (effort is { } chosen && !offered.ReasoningEfforts.Contains(chosen.ToCode())) return new(null, $"{offered.Name} does not offer that reasoning effort.");
        // The default as configured follows later changes to Assistant settings.
        if (offered.IsDefault && effort is null && offered.UsesChatGptPlan != true) return new(null);
        return new(new AssistantModelSelection(choice.ProviderId, choice.Model, effort));
    }
}
