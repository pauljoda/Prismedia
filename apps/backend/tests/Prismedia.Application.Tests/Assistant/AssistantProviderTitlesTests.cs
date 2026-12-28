using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Application.Entities;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Contracts.Requests;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;

namespace Prismedia.Application.Tests.Assistant;

/// <summary>Guards the path from a pasted provider link to the exact request a person approves.</summary>
public sealed class AssistantProviderTitlesTests {
    private static readonly ExternalIdentity Identity = new("catalog", "77");

    [Fact]
    public async Task APastedLinkBecomesACitedTitleAndThenACardForThatExactRecord() {
        var providers = new FakeProviders(RequestMediaKind.Movie, Proposal(EntityKind.Movie, "root", "Example"));
        var context = Context();

        var found = await new FindProviderTitlesTool(providers.Titles).InvokeAsync(Json(new { link = "https://catalog.example/77" }), context, default);
        Assert.Null(found.Error);
        Assert.Contains("[e1] NOT IN LIBRARY", found.ModelText);
        Assert.Contains("kind=movie pluginId=catalog namespace=catalog value=77", found.ModelText);

        var store = new CardStore();
        var asked = await new RequestProviderTitleTool(providers.Titles, store, TimeProvider.System)
            .InvokeAsync(Json(new { kind = "movie", pluginId = "catalog", @namespace = "catalog", value = "77" }), context, default);
        Assert.Null(asked.Error);
        var card = Assert.Single(store.Added);
        Assert.Equal(AssistantActionKind.Request, card.Action);
        Assert.Equal("77", card.Values.Provider!.Title.Request.Value);
        Assert.Equal("Request “Example”", card.Summary);
    }

    [Fact]
    public async Task ASeriesNeedsAChoiceAndPickedSeasonsNeverFollowNewReleases() {
        var root = Proposal(EntityKind.VideoSeries, "root", "Example", Season(1), Season(2));
        var providers = new FakeProviders(RequestMediaKind.Series, root);
        var store = new CardStore();
        var tool = new RequestProviderTitleTool(providers.Titles, store, TimeProvider.System);
        object Ask(string? preset, int[]? itemNumbers) => new { kind = "series", pluginId = "catalog", @namespace = "catalog", value = "77", preset, itemNumbers };

        Assert.NotNull((await tool.InvokeAsync(Json(Ask(null, null)), Context(), default)).Error);
        Assert.Contains("1, 2", (await tool.InvokeAsync(Json(Ask(null, [3])), Context(), default)).Error);
        Assert.Empty(store.Added);

        Assert.Null((await tool.InvokeAsync(Json(Ask(null, [2])), Context(), default)).Error);
        Assert.Null((await tool.InvokeAsync(Json(Ask("all", null)), Context(), default)).Error);
        var picked = AssistantProviderTitles.CommitFor(store.Added[0].Values.Provider!, providers.Review);
        Assert.Equal(["season-2"], picked.SelectedProposalIds);
        Assert.Equal(MonitorPreset.None, picked.Preset);
        var everything = AssistantProviderTitles.CommitFor(store.Added[1].Values.Provider!, providers.Review);
        Assert.Empty(everything.SelectedProposalIds);
        Assert.Equal(MonitorPreset.All, everything.Preset);
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static AssistantToolContext Context() => new(Guid.NewGuid(), Guid.NewGuid(),
        new AssistantRunAuthority(AssistantAutonomyLevel.Investigate, false, true), true, null, new HashSet<AssistantEgressCategory>());

    private static EntityMetadataProposal Season(int number) => Proposal(EntityKind.VideoSeason, $"season-{number}", $"Season {number}");

    private static EntityMetadataProposal Proposal(EntityKind kind, string id, string title, params EntityMetadataProposal[] children) =>
        new(id, "catalog", kind, 1, "external-id",
            new EntityMetadataPatch(title, null, new Dictionary<string, string> { [Identity.Namespace] = Identity.Value }, [], [], null, [],
                new Dictionary<string, string>(), new Dictionary<string, int>(), new Dictionary<string, int>(), null), [], children, [], null, []);

    private sealed class FakeProviders : IPluginCatalogService, IPluginRequestLinkSource, IPluginRequestSearchSource,
        IPluginRequestProgressiveReviewSource, IEntityExternalIdentityStore {
        private readonly RequestKindDescriptor _kind;

        public FakeProviders(RequestMediaKind kind, EntityMetadataProposal proposal) {
            _kind = RequestKindRegistry.Find(kind)!;
            RequestReviewTarget[] targets = [new(proposal.ProposalId, kind, proposal.TargetKind, Identity, true),
                .. proposal.Children.Select((child, index) => new RequestReviewTarget(child.ProposalId, _kind.ChildKind!.Value, child.TargetKind,
                    new ExternalIdentity("season", child.ProposalId), true, index + 1))];
            Review = new RequestReviewResponse("catalog", Identity, proposal.TargetKind, kind, proposal, "revision", targets);
            Titles = new AssistantProviderTitles(this, this, this, this, this, null!);
        }

        public RequestReviewResponse Review { get; }
        public AssistantProviderTitles Titles { get; }

        public Task<RequestLinkResolution> ResolveAsync(Uri link, RequestMediaKind? kind, bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult(new RequestLinkResolution([new RequestLinkMatch(_kind, "Catalog", new PluginIdentityRoute("catalog", Identity), Review.Proposal)], []));
        public Task<RequestReviewResponse?> StartReviewAsync(RequestReviewRequest request, bool hideNsfw, CancellationToken cancellationToken) =>
            Task.FromResult<RequestReviewResponse?>(request.ExternalIdentity == Identity && request.Kind == _kind.Kind ? Review : null);
        public Task<ExternalIdentityResolution> ResolveAsync(EntityKind kind, IReadOnlyCollection<ExternalIdentity> identities, Guid? parentEntityId, CancellationToken cancellationToken) =>
            Task.FromResult(new ExternalIdentityResolution([]));
        public Task<IReadOnlyList<PluginProvider>> ListInstalledProvidersAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PluginProvider>>([]);

        public Task<IReadOnlyList<RequestSearchResult>> SearchAsync(RequestKindDescriptor descriptor, string pluginId, IReadOnlyDictionary<string, string> fields, bool hideNsfw, CancellationToken cancellationToken, int limit) => throw new NotSupportedException();
        public Task<string?> GetReviewProviderRevisionAsync(RequestReviewRequest request, bool hideNsfw, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<RequestReviewResponse> EnrichReviewAsync(RequestReviewResponse seed, bool hideNsfw, bool hydrateRelationships, Func<RequestReviewProgressUpdate, CancellationToken, Task> publish, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<EntityExternalId>> ListAsync(Guid entityId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task WriteAsync(Guid entityId, IReadOnlyCollection<EntityExternalId> identities, ExternalIdentityWriteMode mode, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<PluginProvider>> ListProvidersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PluginProvider?> InstallAsync(string providerId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PluginProvider?> UpdateAsync(string providerId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string providerId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> SaveAuthAsync(string providerId, IReadOnlyDictionary<string, string?> values, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<StashScraperListing>> ListStashScrapersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class CardStore : IAssistantProposalStore {
        public List<AssistantProposal> Added { get; } = [];
        public Task AddAsync(AssistantProposal proposal, CancellationToken cancellationToken) { Added.Add(proposal); return Task.CompletedTask; }
        public Task<AssistantProposal?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> TransitionAsync(Guid id, AssistantProposalStatus from, AssistantProposalStatus to, string? result, CancellationToken cancellationToken,
            AssistantProposalUndo? undo = null, IReadOnlyList<AssistantProposalTarget>? targets = null) => throw new NotSupportedException();
    }
}
