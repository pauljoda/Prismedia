using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Prismedia.Contracts.Security;

namespace Prismedia.Api.Tests;

/// <summary>Library creation privileges must never grant shared metadata editing rights.</summary>
public sealed class BulkEditEndpointTests {
    [Fact]
    public async Task AllBulkActionsRequireAnAdministrator() {
        using var factory = new WebApplicationFactory<Program>().WithTestAuth(allowNsfw: false);
        using var member = factory.CreateClient();
        using var admin = factory.CreateAuthenticatedClient();
        string[] routes = ["/api/entities/bulk-edit/preview", "/api/entities/bulk-edit/apply", "/api/entities/bulk-edit/undo"];
        foreach (var route in routes) {
            using var anonymous = await member.PostAsJsonAsync(route, new { });
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using var account = await admin.PostAsJsonAsync("/api/users",
            new { Username = "viewer", Password = "viewer-test-password", CanCreateLibraries = true });
        account.EnsureSuccessStatusCode();
        using var login = await member.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer", "viewer-test-password"));
        login.EnsureSuccessStatusCode();
        foreach (var route in routes) {
            using var forbidden = await member.PostAsJsonAsync(route, new { });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
    }
}
