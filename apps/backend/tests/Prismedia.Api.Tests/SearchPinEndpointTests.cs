using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prismedia.Contracts.Entities;
using Prismedia.Contracts.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Api.Tests;

/// <summary>Checks Home pin privacy and validation over the authenticated HTTP boundary.</summary>
public sealed class SearchPinEndpointTests {
    private const string Path = "/api/search-pins";

    [Fact]
    public async Task SignedInMembersOwnTheirSearchesEvenWhenAnotherUserIsAnAdmin() {
        using var factory = CreateFactory();
        using var member = factory.CreateClient();
        using var admin = factory.CreateAuthenticatedClient();
        var create = new CreateSearchPinRequest("  Movie night  ", new SearchPinCriteria("", [EntityKind.Movie.ToCode()]));
        var rename = new RenameSearchPinRequest("  Weekend  ");

        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.PostAsJsonAsync(Path, create)).StatusCode);
        using var account = await admin.PostAsJsonAsync("/api/users",
            new { Username = "viewer", Password = "viewer-test-password" });
        account.EnsureSuccessStatusCode();
        using var login = await member.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-test-password"));
        login.EnsureSuccessStatusCode();

        using var created = await member.PostAsJsonAsync(Path, create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pin = Assert.IsType<SearchPin>(await created.Content.ReadFromJsonAsync<SearchPin>());
        Assert.Equal("Movie night", pin.Name);
        var route = $"{Path}/{pin.Id}";
        Assert.Empty((await admin.GetFromJsonAsync<SearchPin[]>(Path))!);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PatchAsJsonAsync(route, rename)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(route)).StatusCode);

        using var renamed = await member.PatchAsJsonAsync(route, rename);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal("Weekend", (await renamed.Content.ReadFromJsonAsync<SearchPin>())!.Name);
        using var list = await member.GetAsync(Path);
        Assert.True(list.Headers.CacheControl?.NoStore);
        var saved = Assert.Single((await list.Content.ReadFromJsonAsync<SearchPin[]>())!);
        Assert.Equal(pin.Id, saved.Id);
        Assert.Equal(pin.Criteria.Kinds, saved.Criteria.Kinds);
        Assert.Equal(HttpStatusCode.NoContent, (await member.DeleteAsync(route)).StatusCode);
        Assert.Empty((await member.GetFromJsonAsync<SearchPin[]>(Path))!);
    }

    [Fact]
    public async Task InvalidCriteriaCannotBeSavedAsABroaderSearch() {
        using var factory = CreateFactory();
        using var client = factory.CreateAuthenticatedClient();
        var criteria = new SearchPinCriteria("Dune", []);
        SearchPinCriteria[] invalid = [
            criteria with { Query = "" },
            criteria with { Query = "X" },
            criteria with { Query = "", Favorite = false },
            criteria with { RatingMin = 0 },
            criteria with { RatingMin = 6 },
            criteria with { DurationMaxSeconds = -1 },
            criteria with { Status = "unknown" },
            criteria with { LibraryRootId = Guid.Empty },
            criteria with { RelationIds = [Guid.NewGuid(), Guid.Empty] },
            criteria with { Kinds = [EntityKind.Movie.ToCode(), "unknown"] },
            criteria with { Kinds = [EntityKind.BookChapter.ToCode()] }
        ];
        foreach (var input in invalid) {
            using var response = await client.PostAsJsonAsync(Path, new CreateSearchPinRequest("Search", input));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        foreach (var name in new[] { " ", new string('a', 61) }) {
            using var create = await client.PostAsJsonAsync(Path, new CreateSearchPinRequest(name, criteria));
            using var rename = await client.PatchAsJsonAsync($"{Path}/{Guid.NewGuid()}", new RenameSearchPinRequest(name));
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        }
        Assert.Empty((await client.GetFromJsonAsync<SearchPin[]>(Path))!);
    }

    private static WebApplicationFactory<Program> CreateFactory() {
        var options = new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new WebApplicationFactory<Program>().WithTestAuth()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => {
                services.RemoveAll<PrismediaDbContext>();
                services.AddScoped(_ => new PrismediaDbContext(options));
            }));
    }
}
