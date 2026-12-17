using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prismedia.Application.Entities;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;

namespace Prismedia.Api.Tests;

public sealed class EntityListEndpointTests {
    [Fact]
    public async Task DiscoveryFiltersReachBothListAndShelfAndNormalizeAliases() {
        var service = new CapturingEntityReadService();
        using var factory = CreateFactory(service);
        using var client = factory.CreateAuthenticatedClient();
        var tag = Guid.NewGuid();
        var person = Guid.NewGuid();
        var filters = $"?durationMaxSeconds=7200&relationIds={tag},{person},{tag}&status=reading&linkedSourceKinds={EntityKind.Movie.ToCode()}";

        using var list = await client.GetAsync("/api/entities" + filters);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(EntityKind.Movie.ToCode(), service.LinkedSourceKinds);
        Assert.Equal(7200, service.DurationMaxSeconds);
        Assert.Equal([tag, person], service.RelationIds);
        Assert.Equal(EntityListStatus.InProgress.ToCode(), service.Status);

        using var shelf = await client.GetAsync("/api/entities/shelf" + filters);
        Assert.Equal(HttpStatusCode.OK, shelf.StatusCode);
        Assert.Equal(EntityKind.Movie.ToCode(), service.ShelfQuery?.LinkedSourceKinds);
        Assert.Equal(7200, service.ShelfQuery?.DurationMaxSeconds);
        Assert.Equal([tag, person], service.ShelfQuery?.RelationIds);
        Assert.Equal(EntityListStatus.InProgress.ToCode(), service.ShelfQuery?.Status);
    }

    [Theory]
    [InlineData("durationMaxSeconds=-1")]
    [InlineData("durationMaxSeconds=0")]
    [InlineData("linkedSourceKinds=")]
    [InlineData("linkedSourceKinds=unknown")]
    [InlineData("relationIds=")]
    [InlineData("relationIds=00000000-0000-0000-0000-000000000000")]
    [InlineData("relationIds=11111111-1111-1111-1111-111111111111,")]
    [InlineData("relationIds=11111111-1111-1111-1111-111111111111,unknown")]
    [InlineData("status=typo")]
    public async Task InvalidDiscoveryFiltersNeverBroadenResults(string query) {
        var service = new CapturingEntityReadService();
        using var factory = CreateFactory(service);
        using var client = factory.CreateAuthenticatedClient();
        using var list = await client.GetAsync($"/api/entities?{query}");
        using var shelf = await client.GetAsync($"/api/entities/shelf?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, list.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, shelf.StatusCode);
        Assert.Equal(0, service.ListCallCount);
        Assert.Equal(0, service.ShelfCallCount);
    }

    [Fact]
    public async Task KindQueryAcceptsMultipleCanonicalEntityKinds() {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/api/entities?kind=movie%2Cvideo%2Cvideo-series%2Cvideo-season");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "movie,video,video-series,video-season",
            entityReadService.Kind);
    }

    [Theory]
    [InlineData("movie,unknown")]
    [InlineData("unknown,movie")]
    [InlineData("movie,,video")]
    public async Task KindQueryRejectsTheWholeListWhenAnyTokenIsInvalid(string kind) {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync($"/api/entities?kind={Uri.EscapeDataString(kind)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, entityReadService.ListCallCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WantedQueryParameterReachesEntityReadService(bool wanted) {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync($"/api/entities?wanted={wanted.ToString().ToLowerInvariant()}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(wanted, entityReadService.Wanted);
    }

    [Theory]
    [InlineData("downloaded", AcquisitionStatus.Downloaded)]
    [InlineData("awaiting-selection", AcquisitionStatus.AwaitingSelection)]
    [InlineData("manual-import-required", AcquisitionStatus.ManualImportRequired)]
    public async Task AcquisitionStatusQueryUsesCanonicalCode(string code, AcquisitionStatus expected) {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync($"/api/entities?acquisitionStatus={code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, entityReadService.AcquisitionStatus);
    }

    [Fact]
    public async Task KindSpecificListUsesCanonicalFiltersAndForcesItsRouteKind() {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/api/movies?kind=video&wanted=true&acquisitionStatus=downloaded");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(EntityKind.Movie.ToCode(), entityReadService.Kind);
        Assert.True(entityReadService.Wanted);
        Assert.Equal(AcquisitionStatus.Downloaded, entityReadService.AcquisitionStatus);
    }

    [Fact]
    public async Task CanonicalConsumptionFiltersReachEntityReadService() {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/api/entities?sort=last-active&sortDirection=desc&engaged=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(EntityListSort.LastActive, entityReadService.Sort);
        Assert.Equal(EntitySortDirection.Descending, entityReadService.SortDirection);
        Assert.True(entityReadService.Engaged);
    }

    [Fact]
    public async Task ShelfUsesCompactReadContractWithCanonicalFilters() {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/api/entities/shelf?kind=book&status=in-progress&sort=last-active&sortDirection=desc&limit=20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, entityReadService.ShelfCallCount);
        Assert.Equal(EntityKind.Book.ToCode(), entityReadService.ShelfQuery?.Kind);
        Assert.Equal("in-progress", entityReadService.ShelfQuery?.Status);
        Assert.Equal(EntityListSort.LastActive, entityReadService.ShelfQuery?.Sort);
        Assert.Equal(EntitySortDirection.Descending, entityReadService.ShelfQuery?.SortDirection);
        Assert.Equal(20, entityReadService.ShelfQuery?.Limit);
        Assert.Equal(0, entityReadService.ListCallCount);
    }

    [Fact]
    public async Task RemovedLastPlayedSortCodeIsRejected() {
        var entityReadService = new CapturingEntityReadService();
        using var factory = CreateFactory(entityReadService);
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync("/api/entities?sort=last-played");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, entityReadService.ListCallCount);
    }

    private static WebApplicationFactory<Program> CreateFactory(IEntityReadService entityReadService) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => {
                builder.ConfigureServices(services => {
                    services.RemoveAll<IEntityReadService>();
                    services.AddSingleton(entityReadService);
                });
            })
            .WithTestAuth();

    private sealed class CapturingEntityReadService : EntityReadServiceStub {
        public string? Kind { get; private set; }
        public int ListCallCount { get; private set; }
        public bool? Wanted { get; private set; }
        public AcquisitionStatus? AcquisitionStatus { get; private set; }
        public EntityListSort? Sort { get; private set; }
        public EntitySortDirection? SortDirection { get; private set; }
        public bool? Engaged { get; private set; }
        public string? LinkedSourceKinds { get; private set; }
        public int? DurationMaxSeconds { get; private set; }
        public IReadOnlyCollection<Guid>? RelationIds { get; private set; }
        public string? Status { get; private set; }
        public int ShelfCallCount { get; private set; }
        public EntityListQuery? ShelfQuery { get; private set; }

        public override Task<EntityListResponse> ListAsync(
            string? kind,
            string? query,
            string? cursor,
            bool? hideNsfw,
            int? limit,
            CancellationToken cancellationToken,
            Guid? referencedBy = null,
            string? relationshipCode = null,
            EntityListSort? sort = null,
            EntitySortDirection? sortDirection = null,
            int? seed = null,
            bool? favorite = null,
            bool? organized = null,
            int? ratingMin = null,
            int? ratingMax = null,
            bool? unrated = null,
            string? status = null,
            string? bookType = null,
            string? bookFormat = null,
            bool? nsfw = null,
            bool? hasFile = null,
            bool? engaged = null,
            bool? orphaned = null,
            bool? wanted = null,
            AcquisitionStatus? acquisitionStatus = null,
            Guid? libraryRootId = null,
            int? durationMaxSeconds = null,
            IReadOnlyCollection<Guid>? relationIds = null,
            string? linkedSourceKinds = null) {
            LinkedSourceKinds = linkedSourceKinds;
            DurationMaxSeconds = durationMaxSeconds;
            RelationIds = relationIds;
            Status = status;
            Kind = kind;
            ListCallCount++;
            Wanted = wanted;
            AcquisitionStatus = acquisitionStatus;
            Sort = sort;
            SortDirection = sortDirection;
            Engaged = engaged;
            return Task.FromResult(new EntityListResponse([], null, 0));
        }

        public override Task<EntityShelfResponse> ListShelfAsync(
            EntityListQuery query,
            CancellationToken cancellationToken) {
            ShelfCallCount++;
            ShelfQuery = query;
            return Task.FromResult(new EntityShelfResponse([], null));
        }

    }
}
