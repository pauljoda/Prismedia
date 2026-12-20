using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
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

    [Fact]
    public async Task ChatChoiceMustBeOfferedAndTheDefaultFollowsSettings() {
        var (settings, store) = Create(AssistantProviderKind.OpenRouter, TextOnly, Seeing);
        await store.SaveAsync(new AssistantModelAssignment(AssistantModelRole.Chat, ProviderId, TextOnly.Id, null, null), default);
        var offered = new FakeOptions();
        var provider = new AssistantProviderView(ProviderId, "Provider", AssistantProviderKind.OpenRouter.ToCode(), null, true, true, [], DateTimeOffset.UnixEpoch);
        var chat = new AssistantChatModelService(offered, store, new FakeProviders(provider), new FakeCatalog([TextOnly, Seeing]), settings);

        Assert.NotNull((await chat.ChooseAsync(new(ProviderId, Seeing.Id, null), default)).Error);
        Assert.Null((await chat.SaveAsync(new([new(ProviderId, Seeing.Id)]), default)).Error);

        var picked = await chat.ChooseAsync(new(ProviderId, Seeing.Id, AssistantReasoningEffort.Low.ToCode()), default);
        Assert.Equal(new AssistantModelSelection(ProviderId, Seeing.Id, AssistantReasoningEffort.Low), picked.Selection);
        Assert.NotNull((await chat.ChooseAsync(new(ProviderId, Seeing.Id, AssistantReasoningEffort.High.ToCode()), default)).Error);
        Assert.Null((await chat.ChooseAsync(new(ProviderId, TextOnly.Id, null), default)).Selection);
    }

    [Fact]
    public async Task OnlyAdminsCanBrowseAndChooseUnlistedModelsWithUnknownToolSupport() {
        var unknown = Seeing with { CapabilitiesKnown = false, Capabilities = [] };
        var unsupported = TextOnly with { Capabilities = [] };
        var (settings, store) = Create(AssistantProviderKind.OpenRouter, unknown, unsupported);
        var provider = new AssistantProviderView(ProviderId, "Provider", AssistantProviderKind.OpenRouter.ToCode(), null, true, true, [], DateTimeOffset.UnixEpoch);
        var user = new CurrentUserContextHolder();
        var chat = new AssistantChatModelService(new FakeOptions(), store, new FakeProviders(provider), new FakeCatalog([unknown, unsupported]), settings, user);
        void SignIn(UserRole role) => user.Set(new User(Guid.NewGuid(), "test", "Test", role, false, false, false, true, true, null, default, default), Guid.NewGuid());
        SignIn(UserRole.Member);
        Assert.Empty((await chat.ListAsync(default, includeCatalog: true)).Options);
        Assert.NotNull((await chat.ChooseAsync(new(ProviderId, unknown.Id, null), default)).Error);
        SignIn(UserRole.Admin);
        Assert.Empty((await chat.ListAsync(default)).Options);
        Assert.Equal(unknown.Id, Assert.Single((await chat.ListAsync(default, includeCatalog: true)).Options).Model);
        Assert.NotNull((await chat.ChooseAsync(new(ProviderId, unknown.Id, null), default)).Selection);
        Assert.NotNull((await chat.ChooseAsync(new(ProviderId, unsupported.Id, null), default)).Error);
    }

    private sealed class FakeOptions : IAssistantChatModelOptionStore {
        private IReadOnlyList<(Guid ProviderId, string Model)> saved = [];
        public Task<IReadOnlyList<(Guid ProviderId, string Model)>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(saved);
        public Task ReplaceAsync(IReadOnlyList<(Guid ProviderId, string Model)> models, CancellationToken cancellationToken) {
            saved = models;
            return Task.CompletedTask;
        }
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
