using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Entities;
using Prismedia.Application.Plugins;
using Prismedia.Application.Requests;
using Prismedia.Contracts.Acquisition;
using Prismedia.Contracts.Integrations;
using Prismedia.Contracts.Plugins;
using Prismedia.Contracts.Requests;
using Prismedia.Contracts.Security;
using Prismedia.Contracts.System;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Serialization;

namespace Prismedia.Api.Tests;

public sealed class RequestEndpointTests {
    private static readonly JsonSerializerOptions CodecJson =
        new(JsonSerializerDefaults.Web) { Converters = { new CodecJsonConverterFactory() } };

    [Fact]
    public async Task OpenApiExposesExactPluginSearchWithoutLegacyAggregateOrDetailGets() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        var search = paths.GetProperty("/api/requests/search");

        Assert.True(search.TryGetProperty("post", out _));
        Assert.False(search.TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/requests/review/{reviewId}").TryGetProperty("get", out _));
        Assert.DoesNotContain(paths.EnumerateObject(), path =>
            path.Name.StartsWith("/api/requests/details/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenApiExposesAdditiveEntityAcquisitionAndMonitorCollections() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.GetProperty("/api/acquisitions/for-entity/{entityId}/all")
            .TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/monitors/for-entity/{entityId}/all")
            .TryGetProperty("get", out _));
    }

    [Fact]
    public async Task CommitReturnsConflictWhenAnExternalIdentityMatchesMultipleEntities() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/commit",
            new RequestCommitRequest(RequestMediaKind.Movie, "tmdb:603", []),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ApiProblemCodes.ExternalIdentityAmbiguous, problem!.Code);
    }

    [Fact]
    public async Task ReviewReturnsTheCompleteNestedProposalWithoutFlatteningIt() {
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(reviews);
        using var client = factory.CreateAuthenticatedClient();
        var identity = new ExternalIdentity("tmdb", "series:603");

        using var response = await client.PostAsJsonAsync(
            "/api/requests/review?hideNsfw=false",
            new RequestReviewRequest(RequestMediaKind.Series, "cinema-metadata", identity),
            CodecJson);
        var review = await response.Content.ReadFromJsonAsync<RequestReviewResponse>(CodecJson);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(review);
        Assert.Equal("cinema-metadata", review.PluginId);
        Assert.Equal(identity, review.ExternalIdentity);
        Assert.Equal("series-root", review.Proposal.ProposalId);
        var season = Assert.Single(review.Proposal.Children);
        Assert.Equal("season-child", season.ProposalId);
        var episode = Assert.Single(season.Children);
        Assert.Equal("episode:one", episode.Patch.ExternalIds["episode-db"]);
        Assert.Equal(["series-root", "season-child", "episode-child"], review.Targets.Select(target => target.ProposalId).ToArray());
        Assert.True(reviews.LastHideNsfw);
    }

    [Fact]
    public async Task EntityReviewRoutesStoredIdentitiesWithoutQualifiedStringIds() {
        var entityId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var identity = new ExternalIdentity("tmdb", "series:603:opaque");
        var identityStore = new EndpointIdentityStore(entityId, [new EntityExternalId(identity)]);
        var identityRouter = new EndpointIdentityRouter([
            new PluginIdentityRoute("cinema-metadata", identity)
        ]);
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(reviews, identityStore: identityStore, identityRouter: identityRouter);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/review-entity?hideNsfw=false",
            new RequestEntityReviewRequest(entityId, RequestMediaKind.Series),
            CodecJson);
        var review = await response.Content.ReadFromJsonAsync<RequestReviewResponse>(CodecJson);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(review);
        Assert.Equal("cinema-metadata", review.PluginId);
        Assert.Equal(identity, review.ExternalIdentity);
        Assert.Equal(entityId, identityStore.LastEntityId);
        Assert.Equal(EntityKind.VideoSeries.ToCode(), identityRouter.LastEntityKindCode);
        Assert.Equal(IdentifyAction.LookupId, identityRouter.LastAction);
        Assert.Equal([identity], identityRouter.LastIdentities);
        Assert.True(reviews.LastHideNsfw);
    }

    [Fact]
    public async Task EntityReviewReturnsNotFoundWhenNoPluginCanRouteStoredIdentities() {
        var entityId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var identity = new ExternalIdentity("tmdb", "series:603");
        using var factory = CreateFactory(
            reviewSource: new NestedReviewSource(),
            identityStore: new EndpointIdentityStore(entityId, [new EntityExternalId(identity)]),
            identityRouter: new EndpointIdentityRouter([]));
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/review-entity",
            new RequestEntityReviewRequest(entityId, RequestMediaKind.Series),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>(CodecJson);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ApiProblemCodes.NotFound, problem!.Code);
    }

    [Fact]
    public async Task EntityReviewRequiresAuthentication() {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/review-entity",
            new RequestEntityReviewRequest(Guid.NewGuid(), RequestMediaKind.Series),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>(CodecJson);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ApiProblemCodes.AuthenticationRequired, problem!.Code);
    }

    [Fact]
    public async Task MemberWithRequestPermissionCanReviewContentAndLoadRequestConfiguration() {
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(
            reviews,
            pluginCatalog: new EndpointPluginCatalog(),
            profileStore: new EndpointProfileStore());
        using var client = await CreateMemberClientAsync(factory, canRequestContent: true);

        using var reviewResponse = await client.PostAsJsonAsync(
            "/api/requests/review",
            new RequestReviewRequest(
                RequestMediaKind.Series,
                "cinema-metadata",
                new ExternalIdentity("tmdb", "series:603")),
            CodecJson);
        using var pluginsResponse = await client.GetAsync("/api/plugins");
        using var profilesResponse = await client.GetAsync("/api/acquisitions/profiles");

        Assert.Equal(HttpStatusCode.OK, reviewResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, pluginsResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, profilesResponse.StatusCode);
    }

    [Fact]
    public async Task MemberWithoutRequestPermissionCannotUseRequestEndpoints() {
        using var factory = CreateFactory();
        using var client = await CreateMemberClientAsync(factory, canRequestContent: false);

        using var response = await client.GetAsync($"/api/requests/review/{Guid.NewGuid():D}");
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>(CodecJson);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestPermissionRequired, problem!.Code);
    }

    [Fact]
    public async Task RevokingRequestPermissionAppliesToAnExistingSession() {
        using var factory = CreateFactory();
        using var member = await CreateMemberClientAsync(factory, canRequestContent: true);
        using var admin = factory.CreateAuthenticatedClient();
        var users = await admin.GetFromJsonAsync<UsersResponse>("/api/users", CodecJson);
        var memberUser = users!.Items.Single(user => user.Username == "request-member");

        using var update = await admin.PatchAsJsonAsync(
            $"/api/users/{memberUser.Id:D}",
            new UserUpdateRequest(CanRequestContent: false),
            CodecJson);
        update.EnsureSuccessStatusCode();

        using var response = await member.GetAsync($"/api/requests/review/{Guid.NewGuid():D}");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
        Assert.Equal(ApiProblemCodes.RequestPermissionRequired, problem!.Code);
    }

    [Fact]
    public async Task ReviewedCommitReturnsCanonicalConflictWhenProposalRevisionChanged() {
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(reviews);
        using var client = factory.CreateAuthenticatedClient();
        var identity = new ExternalIdentity("tmdb", "series:603");

        using var response = await client.PostAsJsonAsync(
            "/api/requests/commit-reviewed?hideNsfw=false",
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "cinema-metadata",
                identity,
                ProposalRevision: "stale-revision",
                SelectedProposalIds: ["season-child"]),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestProposalChanged, problem!.Code);
        Assert.True(reviews.LastHideNsfw);
    }

    [Fact]
    public async Task ExternalManagerReviewedCommitRejectsMissingRequestAsBadRequest() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        var input = new CommitReviewedManagedRequestInput(
            Guid.NewGuid(), 1, [new(LibraryRootId: Guid.NewGuid())], "profile", true, true);

        using var response = await client.PostAsJsonAsync(
            $"/api/connections/{Guid.NewGuid():D}/manager/requests/commit-reviewed",
            input,
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestInvalid, problem!.Code);
    }

    [Fact]
    public async Task ExternalManagerReviewedCommitRejectsMissingProposalSelectionAsBadRequest() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        var request = new ReviewedRequestCommitRequest(
            RequestMediaKind.Movie,
            "movie-plugin",
            new ExternalIdentity(Prismedia.Contracts.Entities.ExternalIdProviders.Tmdb, "603"),
            "revision",
            null!);
        var input = new CommitReviewedManagedRequestInput(
            Guid.NewGuid(), 1, [new(LibraryRootId: Guid.NewGuid())], "profile", true, true, Request: request);

        using var response = await client.PostAsJsonAsync(
            $"/api/connections/{Guid.NewGuid():D}/manager/requests/commit-reviewed",
            input,
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestInvalid, problem!.Code);
    }

    [Fact]
    public async Task ReviewedCommitRejectsDuplicateProposalIdsBeforeProposalResolution() {
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(reviews);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/commit-reviewed",
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "cinema-metadata",
                new ExternalIdentity("tmdb", "series:603"),
                ProposalRevision: "revision",
                SelectedProposalIds: ["season-child", "season-child"]),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestInvalid, problem!.Code);
        Assert.Equal(0, reviews.ReviewCount);
    }

    [Fact]
    public async Task ReviewedCommitRejectsNestedEpisodeSelectionForSeriesRoot() {
        var reviews = new NestedReviewSource();
        using var factory = CreateFactory(reviews);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/commit-reviewed",
            new ReviewedRequestCommitRequest(
                RequestMediaKind.Series,
                "cinema-metadata",
                new ExternalIdentity("tmdb", "series:603"),
                ProposalRevision: "revision",
                SelectedProposalIds: ["episode-child"]),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestInvalid, problem!.Code);
        Assert.Equal(1, reviews.ReviewCount);
    }

    [Fact]
    public async Task PluginSearchUsesTheSelectedSchemaFieldsAndSessionVisibility() {
        var searches = new EndpointPluginSearchSource();
        using var factory = CreateFactory(searchSource: searches);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.PostAsJsonAsync(
            "/api/requests/search?hideNsfw=false",
            new RequestPluginSearchRequest(
                RequestMediaKind.Movie,
                "cinema-metadata",
                new Dictionary<string, string> { ["title"] = "Film:CaseSensitive" },
                Limit: 50),
            CodecJson);
        var body = await response.Content.ReadFromJsonAsync<RequestSearchResponse>(CodecJson);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = Assert.Single(body!.Results);
        Assert.Equal("cinema-metadata", result.PluginId);
        Assert.Equal(new ExternalIdentity("tmdb", "Movie:CaseSensitive"), result.ExternalIdentity);
        Assert.Equal("cinema-metadata", searches.LastPluginId);
        Assert.Equal(50, searches.LastLimit);
        Assert.True(searches.LastHideNsfw);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task PluginSearchRejectsMissingRequiredAndUnknownFields(bool includeTitle, bool includeUnknown) {
        var searches = new EndpointPluginSearchSource();
        using var factory = CreateFactory(searchSource: searches);
        using var client = factory.CreateAuthenticatedClient();
        var fields = new Dictionary<string, string>();
        if (includeTitle) {
            fields["title"] = "Known title";
        }
        if (includeUnknown) {
            fields["unknown"] = "value";
        }

        using var response = await client.PostAsJsonAsync(
            "/api/requests/search",
            new RequestPluginSearchRequest(RequestMediaKind.Movie, "cinema-metadata", fields),
            CodecJson);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>(CodecJson);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ApiProblemCodes.RequestInvalid, problem!.Code);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        IPluginRequestReviewSource? reviewSource = null,
        IPluginRequestSearchSource? searchSource = null,
        IEntityExternalIdentityStore? identityStore = null,
        IPluginIdentityRouter? identityRouter = null,
        IPluginCatalogService? pluginCatalog = null,
        IBookAcquisitionProfileStore? profileStore = null) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => {
                builder.ConfigureServices(services => {
                    services.RemoveAll<IPluginRequestProposalSource>();
                    services.RemoveAll<IWantedEntityWriter>();
                    services.AddSingleton<IPluginRequestProposalSource, MovieProposalSource>();
                    services.AddSingleton<IWantedEntityWriter, AmbiguousWantedEntityWriter>();
                    if (reviewSource is not null) {
                        services.RemoveAll<IPluginRequestReviewSource>();
                        services.AddSingleton(reviewSource);
                        services.RemoveAll<IRequestReviewPreparationService>();
                        services.AddSingleton<IRequestReviewPreparationService>(
                            new EndpointReviewPreparationService(reviewSource));
                    }
                    if (searchSource is not null) {
                        services.RemoveAll<IPluginRequestSearchSource>();
                        services.AddSingleton(searchSource);
                    }
                    if (identityStore is not null) {
                        services.RemoveAll<IEntityExternalIdentityStore>();
                        services.AddSingleton(identityStore);
                    }
                    if (identityRouter is not null) {
                        services.RemoveAll<IPluginIdentityRouter>();
                        services.AddSingleton(identityRouter);
                    }
                    if (pluginCatalog is not null) {
                        services.RemoveAll<IPluginCatalogService>();
                        services.AddSingleton(pluginCatalog);
                    }
                    if (profileStore is not null) {
                        services.RemoveAll<IBookAcquisitionProfileStore>();
                        services.AddSingleton(profileStore);
                    }
                });
            })
            .WithTestAuth();

    private static async Task<HttpClient> CreateMemberClientAsync(
        WebApplicationFactory<Program> factory,
        bool canRequestContent) {
        using var admin = factory.CreateAuthenticatedClient();
        using var createResponse = await admin.PostAsJsonAsync(
            "/api/users",
            new UserCreateRequest(
                "request-member",
                "member-password",
                CanRequestContent: canRequestContent),
            CodecJson);
        createResponse.EnsureSuccessStatusCode();

        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("request-member", "member-password"),
            CodecJson);
        login.EnsureSuccessStatusCode();
        var auth = await login.Content.ReadFromJsonAsync<LoginResponse>(CodecJson);
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth!.AccessToken);
        return client;
    }

    private sealed class EndpointPluginCatalog : IPluginCatalogService {
        public Task<IReadOnlyList<PluginProvider>> ListProvidersAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PluginProvider>>([]);

        public Task<IReadOnlyList<PluginProvider>> ListInstalledProvidersAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PluginProvider>>([]);

        public Task<PluginProvider?> InstallAsync(string providerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PluginProvider?> UpdateAsync(string providerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> RemoveAsync(string providerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> SaveAuthAsync(
            string providerId,
            IReadOnlyDictionary<string, string?> values,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<StashScraperListing>> ListStashScrapersAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class EndpointProfileStore : IBookAcquisitionProfileStore {
        public Task<IReadOnlyList<BookAcquisitionProfileView>> ListAsync(
            bool hideNsfw,
            IReadOnlySet<Guid>? allowedRootIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BookAcquisitionProfileView>>([]);

        public Task<BookAcquisitionRules> GetRulesAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<BookImportProfile?> GetImportProfileAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> GetAutoPickAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> GetAutoRedownloadAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetDownloadCategoryAsync(Guid? profileId, EntityKind kind, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<BookAcquisitionProfileView?> GetAsync(Guid id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<BookAcquisitionProfileView> SaveAsync(BookAcquisitionProfileSaveCommand command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class EndpointReviewPreparationService(
        IPluginRequestReviewSource source) : IRequestReviewPreparationService {
        private readonly Dictionary<Guid, RequestReviewResponse> _reviews = [];

        public async Task<RequestReviewResponse?> StartAsync(
            RequestReviewRequest request,
            bool hideNsfw,
            CancellationToken cancellationToken) {
            var review = await source.ReviewAsync(request, hideNsfw, cancellationToken);
            if (review is null) {
                return null;
            }

            var id = Guid.NewGuid();
            review = review with {
                Enrichment = new RequestReviewEnrichment(id, false, [], null, DateTimeOffset.UtcNow)
            };
            _reviews[id] = review;
            return review;
        }

        public RequestReviewResponse Continue(RequestReviewResponse seed, bool hideNsfw) => throw new NotSupportedException();

        public RequestReviewResponse? Get(Guid reviewId) => _reviews.GetValueOrDefault(reviewId);
    }

    private sealed class EndpointIdentityStore(
        Guid expectedEntityId,
        IReadOnlyList<EntityExternalId> identities) : IEntityExternalIdentityStore {
        public Guid? LastEntityId { get; private set; }

        public Task<IReadOnlyList<EntityExternalId>> ListAsync(
            Guid entityId,
            CancellationToken cancellationToken) {
            Assert.Equal(expectedEntityId, entityId);
            LastEntityId = entityId;
            return Task.FromResult(identities);
        }

        public Task<ExternalIdentityResolution> ResolveAsync(
            EntityKind kind,
            IReadOnlyCollection<ExternalIdentity> identities,
            Guid? parentEntityId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task WriteAsync(
            Guid entityId,
            IReadOnlyCollection<EntityExternalId> identities,
            ExternalIdentityWriteMode mode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class EndpointIdentityRouter(IReadOnlyList<PluginIdentityRoute> routes)
        : IPluginIdentityRouter {
        public string? LastEntityKindCode { get; private set; }
        public IdentifyAction? LastAction { get; private set; }
        public IReadOnlyList<ExternalIdentity> LastIdentities { get; private set; } = [];

        public Task<IReadOnlyList<PluginIdentityRoute>> ResolveAsync(
            string entityKindCode,
            IdentifyAction action,
            IReadOnlyList<ExternalIdentity> identities,
            CancellationToken cancellationToken) {
            LastEntityKindCode = entityKindCode;
            LastAction = action;
            LastIdentities = identities;
            return Task.FromResult(routes);
        }
    }

    private sealed class EndpointPluginSearchSource : IPluginRequestSearchSource {
        public string? LastPluginId { get; private set; }
        public bool LastHideNsfw { get; private set; }
        public int LastLimit { get; private set; }

        public Task<IReadOnlyList<RequestSearchResult>> SearchAsync(
            RequestKindDescriptor descriptor,
            string pluginId,
            IReadOnlyDictionary<string, string> fields,
            bool hideNsfw,
            CancellationToken cancellationToken,
            int limit = PluginSearchPaging.DefaultLimit) {
            if (!fields.TryGetValue("title", out var title) || string.IsNullOrWhiteSpace(title)) {
                throw new RequestSearchValidationException("The required title field is missing.");
            }
            if (fields.Keys.Any(key => key != "title")) {
                throw new RequestSearchValidationException("The search contains an unknown field.");
            }

            LastPluginId = pluginId;
            LastHideNsfw = hideNsfw;
            LastLimit = limit;
            return Task.FromResult<IReadOnlyList<RequestSearchResult>>([
                new(
                    Guid.Empty,
                    RequestProviderKind.Plugin,
                    descriptor.Kind,
                    "tmdb:Movie:CaseSensitive",
                    title,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    [],
                    false,
                    null,
                    null,
                    true,
                    "Cinema Metadata",
                    pluginId,
                    new ExternalIdentity("tmdb", "Movie:CaseSensitive"))
            ]);
        }
    }

    private sealed class NestedReviewSource : IPluginRequestReviewSource {
        public bool LastHideNsfw { get; private set; }
        public int ReviewCount { get; private set; }

        public Task<RequestReviewResponse?> ReviewAsync(
            RequestReviewRequest request,
            bool hideNsfw,
            CancellationToken cancellationToken) {
            ReviewCount++;
            LastHideNsfw = hideNsfw;
            var episode = new EntityMetadataProposal(
                "episode-child",
                request.PluginId,
                EntityKind.VideoEpisode,
                1,
                "cascade",
                Patch("Episode", "episode-db", "episode:one"),
                [],
                [],
                [],
                null,
                []);
            var season = new EntityMetadataProposal(
                "season-child",
                request.PluginId,
                EntityKind.VideoSeason,
                1,
                "cascade",
                Patch("Season 1", "tvdb", "season:one"),
                [],
                [episode],
                [],
                null,
                []);
            var proposal = new EntityMetadataProposal(
                "series-root",
                request.PluginId,
                EntityKind.VideoSeries,
                1,
                "external-id",
                Patch("Series", request.ExternalIdentity.Namespace, request.ExternalIdentity.Value),
                [],
                [season],
                [],
                null,
                []);

            return Task.FromResult<RequestReviewResponse?>(new RequestReviewResponse(
                request.PluginId,
                request.ExternalIdentity,
                EntityKind.VideoSeries,
                request.Kind,
                proposal,
                "revision",
                [
                    new("series-root", RequestMediaKind.Series, EntityKind.VideoSeries, request.ExternalIdentity, true),
                    new("season-child", RequestMediaKind.Season, EntityKind.VideoSeason, new ExternalIdentity("tvdb", "season:one"), true, 1),
                    new("episode-child", RequestMediaKind.Episode, EntityKind.VideoEpisode, new ExternalIdentity("episode-db", "episode:one"), true, 1)
                ]));
        }

        private static EntityMetadataPatch Patch(string title, string identityNamespace, string identityValue) =>
            new(
                title,
                null,
                new Dictionary<string, string> { [identityNamespace] = identityValue },
                [],
                [],
                null,
                [],
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, int>(),
                null);
    }

    private sealed class MovieProposalSource : IPluginRequestProposalSource {
        public Task<RequestReviewResponse?> ResolveFreshReviewAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            CancellationToken cancellationToken) {
            var proposal = Proposal(route.Identity);
            return Task.FromResult<RequestReviewResponse?>(new RequestReviewResponse(
                route.PluginId,
                route.Identity,
                EntityKind.Movie,
                descriptor.Kind,
                proposal,
                "revision",
                [new RequestReviewTarget(
                    proposal.ProposalId,
                    descriptor.Kind,
                    EntityKind.Movie,
                    route.Identity,
                    true)]));
        }

        public Task<EntityMetadataProposal?> ResolveFreshProposalAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) =>
            ResolveProposalAsync(descriptor, route, hideNsfw, includeChildren, cancellationToken);

        public Task<EntityMetadataProposal?> ResolveProposalAsync(
            RequestKindDescriptor descriptor,
            PluginIdentityRoute route,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) =>
            Task.FromResult<EntityMetadataProposal?>(Proposal(route.Identity));

        public Task<RoutedRequestProposal?> ResolveProposalAsync(
            RequestKindDescriptor descriptor,
            ExternalIdentity identity,
            bool hideNsfw,
            bool includeChildren,
            CancellationToken cancellationToken) =>
            Task.FromResult<RoutedRequestProposal?>(new RoutedRequestProposal(
                new PluginIdentityRoute("movie-plugin", identity),
                Proposal(identity)));

        private static EntityMetadataProposal Proposal(ExternalIdentity identity) =>
            new(
                ProposalId: "movie-603",
                Provider: "movie-plugin",
                TargetKind: EntityKind.Movie,
                Confidence: 1,
                MatchReason: "lookup-id",
                Patch: new EntityMetadataPatch(
                    Title: "The Matrix",
                    Description: null,
                    ExternalIds: new Dictionary<string, string> { [identity.Namespace] = identity.Value },
                    Urls: [],
                    Tags: [],
                    Studio: null,
                    Credits: [],
                    Dates: new Dictionary<string, string>(),
                    Stats: new Dictionary<string, int>(),
                    Positions: new Dictionary<string, int>(),
                    Classification: null),
                Images: [],
                Children: [],
                Candidates: [],
                TargetEntityId: null,
                Relationships: []);
    }

    private sealed class AmbiguousWantedEntityWriter : IWantedEntityWriter {
        public Task<WantedEntityResult> EnsureAsync(
            EntityKind kind,
            ExternalIdentity identity,
            string title,
            Guid? parentEntityId,
            bool matchTitleKindWide,
            CancellationToken cancellationToken) {
            var resolution = new ExternalIdentityResolution([
                new ExternalIdentityMatch(Guid.Parse("11111111-1111-1111-1111-111111111111"), [identity]),
                new ExternalIdentityMatch(Guid.Parse("22222222-2222-2222-2222-222222222222"), [identity])
            ]);
            throw new ExternalIdentityAmbiguityException(kind, resolution);
        }

        public Task<bool> BindProviderIdentityAsync(
            Guid entityId,
            PluginIdentityRoute route,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task ApplyProposalAsync(
            Guid entityId,
            EntityMetadataProposal proposal,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task ApplyProposalWithDeferredArtworkAsync(
            Guid entityId,
            EntityMetadataProposal proposal,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteIfWantedAsync(Guid entityId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MonitorableEntity?> GetEntityAsync(Guid entityId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListWantedChildIdsAsync(
            Guid parentEntityId,
            EntityKind childKind,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListChildIdsAsync(
            Guid parentEntityId,
            EntityKind childKind,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
