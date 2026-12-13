using Microsoft.AspNetCore.Mvc.Testing;

namespace Prismedia.Api.Tests;

public sealed class DatabaseGuardTests {
    [Fact]
    public async Task RequestsThatReachTheDatabaseFailWithTheBlockedConnection() {
        using var factory = new WebApplicationFactory<Program>().WithTestAuth();
        using var client = factory.CreateAuthenticatedClient();

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync("/api/jobs"));

        Assert.Contains(DatabaseGuard.BlockedHost, failure.ToString(), StringComparison.Ordinal);
    }
}
