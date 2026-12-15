using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Prismedia.Application.Files;
using Prismedia.Contracts.Files;
using Prismedia.Contracts.Security;

namespace Prismedia.Api.Tests;

/// <summary>Storage warnings are private administrative data, including the existence of restricted roots.</summary>
public sealed class AttentionStorageEndpointTests {
    private const string Route = "/api/attention/storage";
    private const string WorkRoute = "/api/attention/work";

    [Fact]
    public async Task OnlyAdministratorsCanAccessStorageAndWorkSummaries() {
        var reader = new Reader();
        using var factory = CreateFactory(reader, allowNsfw: false);
        using var member = factory.CreateClient();
        using var admin = factory.CreateAuthenticatedClient();
        var retry = $"{Route}/{Guid.NewGuid()}/retry";
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.PostAsync(retry, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync(WorkRoute)).StatusCode);
        using var account = await admin.PostAsJsonAsync("/api/users",
            new { Username = "viewer", Password = "viewer-test-password", CanCreateLibraries = true });
        account.EnsureSuccessStatusCode();
        using var login = await member.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-test-password"));
        login.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsync(retry, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(WorkRoute)).StatusCode);
        Assert.Empty(reader.Requests);

        using var response = await admin.GetAsync($"{Route}?hideNsfw=false");
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(Assert.Single(reader.Requests));
        var issue = Assert.Single((await response.Content.ReadFromJsonAsync<AttentionStorageIssue[]>())!);
        Assert.Equal(Reader.Warning, issue);
    }

    [Fact]
    public async Task ExplicitPrivacyChoiceReachesAuthorizedReader() {
        var reader = new Reader();
        using var factory = CreateFactory(reader, allowNsfw: true);
        using var client = factory.CreateAuthenticatedClient();
        using var hidden = await client.GetAsync($"{Route}?hideNsfw=true");
        using var visible = await client.GetAsync($"{Route}?hideNsfw=false");
        hidden.EnsureSuccessStatusCode();
        visible.EnsureSuccessStatusCode();
        Assert.Equal([true, false], reader.Requests);
    }

    private static WebApplicationFactory<Program> CreateFactory(Reader reader, bool allowNsfw) =>
        new WebApplicationFactory<Program>().WithTestAuth(allowNsfw)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => {
                services.RemoveAll<IAttentionStorageReader>();
                services.AddSingleton<IAttentionStorageReader>(reader);
            }));

    private sealed class Reader : IAttentionStorageReader {
        internal static readonly AttentionStorageIssue Warning = new(Guid.NewGuid(), "Movies", 12, true);
        internal List<bool> Requests { get; } = [];
        public Task<IReadOnlyList<AttentionStorageIssue>> ListAsync(bool hideNsfw, CancellationToken cancellationToken) {
            Requests.Add(hideNsfw);
            return Task.FromResult<IReadOnlyList<AttentionStorageIssue>>([Warning]);
        }
    }
}
