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
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Api.Tests;

/// <summary>Viewers can read shared adjustments, but only admins may replace or clear them.</summary>
public sealed class VisualFilterEndpointTests {
    [Fact]
    public async Task AccessAndValidationAreEnforcedBeforeEditingTheLibrary() {
        var options = new DbContextOptionsBuilder<PrismediaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var factory = new WebApplicationFactory<Program>().WithTestAuth()
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => {
                services.RemoveAll<PrismediaDbContext>();
                services.AddScoped(_ => new PrismediaDbContext(options));
            }));
        var movie = Guid.NewGuid();
        var sensitive = Guid.NewGuid();
        await using (var db = new PrismediaDbContext(options)) {
            db.Entities.AddRange(
                new EntityRow { Id = movie, KindCode = EntityKind.Movie.ToCode(), Title = "Sample" },
                new EntityRow { Id = sensitive, KindCode = EntityKind.Video.ToCode(), Title = "Sensitive", IsNsfw = true });
            db.EntityVisualFilters.Add(new EntityVisualFilterRow { EntityId = movie, Shadows = 45 });
            await db.SaveChangesAsync();
        }

        using var member = factory.CreateClient();
        using var admin = factory.CreateAuthenticatedClient();
        var route = $"/api/entities/{movie}/visual-filters";
        var settings = new VisualFilterAdjustments(45, 0, 0, 0, 0, 0);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync($"{route}/sources")).StatusCode);
        using var account = await admin.PostAsJsonAsync("/api/users",
            new { Username = "viewer", Password = "viewer-test-password", CanCreateLibraries = true });
        account.EnsureSuccessStatusCode();
        using var login = await member.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-test-password"));
        login.EnsureSuccessStatusCode();
        using var response = await member.GetAsync(route);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var state = Assert.IsType<VisualFilterState>(await response.Content.ReadFromJsonAsync<VisualFilterState>());
        Assert.False(state.CanEdit);
        Assert.Equal(settings, state.Effective!.Adjustments);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(route, settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.DeleteAsync(route)).StatusCode);

        Assert.True((await admin.GetFromJsonAsync<VisualFilterState>(route))!.CanEdit);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.GetAsync($"/api/entities/{sensitive}/visual-filters?hideNsfw=false")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(route, new { brightness = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(route, settings with { Hue = 181 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(route, settings with { Brightness = -101 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{route}/sources?limit=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{route}/sources?offset=-1")).StatusCode);
    }
}
