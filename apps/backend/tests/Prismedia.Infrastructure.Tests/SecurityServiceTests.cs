using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Tests;

public sealed class SecurityServiceTests {
    [Fact]
    public void PasswordHasherRoundTripsAndRejectsWrongPassword() {
        var hasher = new IdentityPasswordHasher();
        var hash = hasher.Hash("correct horse battery staple");

        Assert.Equal(PasswordVerification.Success, hasher.Verify(hash, "correct horse battery staple"));
        Assert.Equal(PasswordVerification.Failed, hasher.Verify(hash, "wrong password"));
        Assert.NotEqual(hash, hasher.Hash("correct horse battery staple"));
    }

    [Fact]
    public async Task CreateSessionTruncatesClientIdentityToDatabaseLimits() {
        await using var db = CreateContext();
        var persistence = new EfSecurityPersistence(db);
        var user = await CreateUserAsync(persistence, "reader");
        var longClient = new string('c', 200);
        var longDeviceName = new string('d', 200);
        var longDeviceId = new string('i', 300);
        var longVersion = new string('v', 100);

        var session = await persistence.CreateSessionAsync(
            user.Id,
            new string('a', 64),
            new ClientIdentity(longClient, longDeviceName, longDeviceId, longVersion),
            CancellationToken.None);

        Assert.Equal(128, session.Client?.Length);
        Assert.Equal(128, session.DeviceName?.Length);
        Assert.Equal(256, session.DeviceId?.Length);
        Assert.Equal(64, session.ApplicationVersion?.Length);
    }

    [Fact]
    public async Task ResolveSessionEnforcesSlidingWindowAndTouchStaleness() {
        await using var db = CreateContext();
        var persistence = new EfSecurityPersistence(db);
        var user = await CreateUserAsync(persistence, "sliding");
        var tokenHash = new string('b', 64);
        await persistence.CreateSessionAsync(user.Id, tokenHash, new ClientIdentity(null, null, null, null), CancellationToken.None);

        // Fresh session: resolves without touching (last seen is brand new).
        var resolved = await persistence.ResolveSessionAsync(
            tokenHash, TimeSpan.FromDays(90), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.NotNull(resolved);
        Assert.False(resolved!.Touched);

        // Stale last-seen: resolves and touches.
        var row = await db.UserSessions.SingleAsync();
        row.LastSeenAt = DateTimeOffset.UtcNow - TimeSpan.FromHours(1);
        await db.SaveChangesAsync();
        resolved = await persistence.ResolveSessionAsync(
            tokenHash, TimeSpan.FromDays(90), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.NotNull(resolved);
        Assert.True(resolved!.Touched);

        // Beyond the sliding window: expired.
        row = await db.UserSessions.SingleAsync();
        row.LastSeenAt = DateTimeOffset.UtcNow - TimeSpan.FromDays(91);
        await db.SaveChangesAsync();
        resolved = await persistence.ResolveSessionAsync(
            tokenHash, TimeSpan.FromDays(90), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.Null(resolved);
    }

    [Fact]
    [Trait("Category", "PostgreSQL")]
    public async Task ShorterInactivityLimitRejectsStaleSessionsAndNeverRestoresAccess() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var persistence = new EfSecurityPersistence(db);
        var account = await CreateUserAsync(persistence, "first");
        var other = await CreateUserAsync(persistence, "other");
        var token = CancellationToken.None;
        var client = new ClientIdentity(null, null, null, null);
        var active = await persistence.CreateSessionAsync(account.Id, "active", client, token);
        await persistence.CreateSessionAsync(account.Id, "older", client, token);
        await persistence.CreateSessionAsync(other.Id, "independent", client, token);
        foreach (var row in db.UserSessions.Where(row => row.Id != active.Id)) {
            row.LastSeenAt = DateTimeOffset.UtcNow.AddDays(-61);
        }
        await db.SaveChangesAsync();
        Assert.Equal(2, (await persistence.ListSessionsAsync(account.Id, token)).Items.Count);
        await persistence.SetDeviceCleanupAsync(account.Id, new DeviceCleanupPolicy(true), token);
        Assert.Equal(active.Id, Assert.Single((await persistence.ListSessionsAsync(account.Id, token)).Items).Id);
        Assert.Single((await persistence.ListSessionsAsync(other.Id, token)).Items);
        Assert.NotNull((await db.UserSessions.AsNoTracking().SingleAsync(row => row.TokenHash == "older")).InvalidatedAt);

        // Expiry must also work when nobody opens Account after saving the policy.
        var rowAfter = await db.UserSessions.SingleAsync(row => row.Id == active.Id);
        rowAfter.LastSeenAt = DateTimeOffset.UtcNow.AddDays(-61);
        await db.SaveChangesAsync();
        Task<UserSessionResolution?> Resolve() => persistence.ResolveSessionAsync(
            active.TokenHash, UserAuthService.SessionSlidingWindow, UserAuthService.SessionTouchStaleness, token);
        Assert.Null(await Resolve());
        Assert.Empty((await persistence.ListSessionsAsync(account.Id, token)).Items);
        await persistence.SetDeviceCleanupAsync(account.Id, new DeviceCleanupPolicy(false, 60), token);
        Assert.Null(await Resolve());
        await db.Entry(rowAfter).ReloadAsync();
        Assert.NotNull(rowAfter.InvalidatedAt);
    }

    [Fact]
    public async Task DisablingUserInvalidatesActiveSessions() {
        await using var db = CreateContext();
        var persistence = new EfSecurityPersistence(db);
        var user = await CreateUserAsync(persistence, "disabled");
        var tokenHash = new string('e', 64);
        await persistence.CreateSessionAsync(user.Id, tokenHash, new ClientIdentity(null, null, null, null), CancellationToken.None);

        await persistence.UpdateUserAsync(
            user.Id,
            username: null,
            displayName: null,
            role: null,
            allowNsfw: null,
            canCreateLibraries: null,
            canRequestContent: null,
            enabled: false,
            CancellationToken.None);

        var resolved = await persistence.ResolveSessionAsync(
            tokenHash, TimeSpan.FromDays(90), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.Null(resolved);
    }

    private static Task<User> CreateUserAsync(EfSecurityPersistence persistence, string username) =>
        persistence.CreateUserAsync(
            username,
            username,
            passwordHash: "hash",
            UserRole.Member,
            allowNsfw: false,
            canCreateLibraries: false,
            canRequestContent: false,
            enabled: true,
            CancellationToken.None);

    private static PrismediaDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PrismediaDbContext>()
            .UseInMemoryDatabase($"security-{Guid.NewGuid():N}")
            .Options);
}
