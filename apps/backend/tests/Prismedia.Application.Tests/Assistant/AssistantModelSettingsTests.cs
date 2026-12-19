using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>
/// Guards model choice per kind of work: a model the provider's catalog says cannot do the work is
/// refused, and an unknown-capability catalog (local servers) is trusted.
/// </summary>
public sealed class AssistantModelSettingsTests {
    private static readonly Guid ProviderId = Guid.NewGuid();

    private static readonly AssistantModelInfo TextOnly = new("text/model", "Text Model", null, 8000,
        [AssistantModelCapability.Tools.ToCode()], true, [], null, null);

    private static readonly AssistantModelInfo Seeing = new("vision/model", "Seeing Model", null, 8000,
        [AssistantModelCapability.Tools.ToCode(), AssistantModelCapability.ImageInput.ToCode()], true,
        [AssistantReasoningEffort.Low.ToCode()], null, null);

    [Fact]
    public async Task VisionRefusesAModelThatCannotSeeImages() {
        var (service, store) = Create(AssistantProviderKind.OpenRouter, TextOnly, Seeing);
        var edit = await service.SaveAsync(AssistantModelRole.Vision.ToCode(), new(ProviderId, TextOnly.Id, null, null), default);
        Assert.NotNull(edit.Error);
        Assert.Empty(store.Saved);

        edit = await service.SaveAsync(AssistantModelRole.Vision.ToCode(), new(ProviderId, Seeing.Id, null, null), default);
        Assert.Null(edit.Error);
        Assert.Equal(Seeing.Id, Assert.Single(store.Saved).Model);
    }

    [Fact]
    public async Task ReasoningEffortMustBeOneTheModelOffers() {
        var (service, _) = Create(AssistantProviderKind.OpenRouter, TextOnly, Seeing);
        Assert.NotNull((await service.SaveAsync(AssistantModelRole.Chat.ToCode(),
            new(ProviderId, TextOnly.Id, AssistantReasoningEffort.Low.ToCode(), null), default)).Error);
        Assert.NotNull((await service.SaveAsync(AssistantModelRole.Chat.ToCode(),
            new(ProviderId, Seeing.Id, AssistantReasoningEffort.High.ToCode(), null), default)).Error);
        Assert.Null((await service.SaveAsync(AssistantModelRole.Chat.ToCode(),
            new(ProviderId, Seeing.Id, AssistantReasoningEffort.Low.ToCode(), 4000), default)).Error);
    }

    [Fact]
    public async Task UnlistedModelIsRefusedUnlessTheServerIsOpenAiCompatible() {
        var (openRouter, _) = Create(AssistantProviderKind.OpenRouter, TextOnly);
        Assert.NotNull((await openRouter.SaveAsync(AssistantModelRole.Chat.ToCode(), new(ProviderId, "missing/model", null, null), default)).Error);

        var (local, _) = Create(AssistantProviderKind.OpenAiCompatible, TextOnly);
        Assert.Null((await local.SaveAsync(AssistantModelRole.Chat.ToCode(), new(ProviderId, "missing/model", null, null), default)).Error);
    }

    [Fact]
    public async Task ClearingRemovesTheChoiceAndUtilityFallsBackToChat() {
        var (service, store) = Create(AssistantProviderKind.OpenRouter, TextOnly);
        await service.SaveAsync(AssistantModelRole.Utility.ToCode(), new(ProviderId, TextOnly.Id, null, null), default);
        var edit = await service.SaveAsync(AssistantModelRole.Utility.ToCode(), new(null, null, null, null), default);
        Assert.Null(edit.Error);
        Assert.Empty(store.Saved);
        Assert.Equal(AssistantModelRole.Chat.ToCode(), edit.Assignment!.FallbackRole);
    }

    private static (AssistantModelSettingsService Service, FakeAssignments Store) Create(AssistantProviderKind kind, params AssistantModelInfo[] models) {
        var store = new FakeAssignments();
        var provider = new AssistantProviderView(ProviderId, "Provider", kind.ToCode(), null, true, true, [], DateTimeOffset.UnixEpoch);
        return (new AssistantModelSettingsService(store, new FakeProviders(provider), new FakeCatalog(models)), store);
    }

    private sealed class FakeAssignments : IAssistantModelAssignmentStore {
        public List<AssistantModelAssignment> Saved { get; } = [];
        public Task<IReadOnlyList<AssistantModelAssignment>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AssistantModelAssignment>>(Saved);
        public Task SaveAsync(AssistantModelAssignment assignment, CancellationToken cancellationToken) {
            Saved.RemoveAll(item => item.Role == assignment.Role);
            Saved.Add(assignment);
            return Task.CompletedTask;
        }
        public Task ClearAsync(AssistantModelRole role, CancellationToken cancellationToken) {
            Saved.RemoveAll(item => item.Role == role);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProviders(AssistantProviderView provider) : IAssistantProviderStore {
        public Task<IReadOnlyList<AssistantProviderView>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AssistantProviderView>>([provider]);
        public Task<AssistantProviderView?> SaveAsync(Guid? id, AssistantProviderDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeCatalog(AssistantModelInfo[] models) : IAssistantModelCatalog {
        public Task<AssistantModelCatalogView?> GetAsync(Guid providerId, bool refresh, CancellationToken cancellationToken) =>
            Task.FromResult<AssistantModelCatalogView?>(new(providerId, models, null));
        public Task<AssistantProviderAccountView?> GetAccountAsync(Guid providerId, CancellationToken cancellationToken) => Task.FromResult<AssistantProviderAccountView?>(null);
    }
}
