using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Security;

/// <summary>EF-backed persistence for users and sessions.</summary>
public sealed class EfSecurityPersistence : ISecurityPersistence {
    private const int ClientMaxLength = 128;
    private const int DeviceNameMaxLength = 128;
    private const int DeviceIdMaxLength = 256;
    private const int ApplicationVersionMaxLength = 64;

    private readonly PrismediaDbContext _db;

    public EfSecurityPersistence(PrismediaDbContext db) {
        _db = db;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<User>> ListUsersAsync(bool includeDisabled, CancellationToken cancellationToken) =>
        await _db.Users.AsNoTracking()
            .Where(row => includeDisabled || row.Enabled)
            .OrderBy(row => row.Username)
            .Select(row => ToUser(row))
            .ToArrayAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<User?> GetUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await _db.Users.AsNoTracking()
            .Where(row => row.Id == userId)
            .Select(row => ToUser(row))
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<User?> FindUserByUsernameAsync(string username, CancellationToken cancellationToken) {
        var normalized = NormalizeUsername(username);
        return await _db.Users.AsNoTracking()
            .Where(row => row.NormalizedUsername == normalized)
            .Select(row => ToUser(row))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<UserWithPasswordHash?> FindUserWithPasswordHashByUsernameAsync(
        string username,
        CancellationToken cancellationToken) {
        var normalized = NormalizeUsername(username);
        var row = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(user => user.NormalizedUsername == normalized, cancellationToken);
        return row is null ? null : new UserWithPasswordHash(ToUser(row), row.PasswordHash);
    }

    /// <inheritdoc />
    public Task<bool> AnyEnabledAdminAsync(CancellationToken cancellationToken) =>
        _db.Users.AnyAsync(
            row => row.Role == UserRole.Admin && row.Enabled && row.PasswordHash != null,
            cancellationToken);

    /// <inheritdoc />
    public Task<bool> AnyUsersAsync(CancellationToken cancellationToken) =>
        _db.Users.AnyAsync(cancellationToken);

    /// <inheritdoc />
    public Task<int> CountEnabledAdminsAsync(CancellationToken cancellationToken) =>
        _db.Users.CountAsync(
            row => row.Role == UserRole.Admin && row.Enabled && row.PasswordHash != null,
            cancellationToken);

    /// <inheritdoc />
    public async Task<User> CreateUserAsync(
        string username,
        string displayName,
        string? passwordHash,
        UserRole role,
        bool allowNsfw,
        bool canCreateLibraries,
        bool canRequestContent,
        bool enabled,
        CancellationToken cancellationToken) {
        var normalized = NormalizeUsername(username);
        if (await _db.Users.AnyAsync(row => row.NormalizedUsername == normalized, cancellationToken)) {
            throw new InvalidOperationException("A user with that username already exists.");
        }

        var now = DateTimeOffset.UtcNow;
        var row = new UserRow {
            Id = Guid.NewGuid(),
            Username = username,
            NormalizedUsername = normalized,
            DisplayName = displayName,
            PasswordHash = passwordHash,
            PasswordUpdatedAt = passwordHash is null ? null : now,
            Role = role,
            AllowNsfw = allowNsfw,
            CanCreateLibraries = canCreateLibraries,
            CanRequestContent = canRequestContent,
            Enabled = enabled,
            CreatedAt = now,
            UpdatedAt = now
        };
        _db.Users.Add(row);
        await _db.SaveChangesAsync(cancellationToken);
        return ToUser(row);
    }

    /// <inheritdoc />
    public async Task<User?> UpdateUserAsync(
        Guid userId,
        string? username,
        string? displayName,
        UserRole? role,
        bool? allowNsfw,
        bool? canCreateLibraries,
        bool? canRequestContent,
        bool? enabled,
        CancellationToken cancellationToken) {
        var row = await _db.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (row is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(username)) {
            var normalized = NormalizeUsername(username);
            var duplicate = await _db.Users.AnyAsync(
                user => user.Id != userId && user.NormalizedUsername == normalized,
                cancellationToken);
            if (duplicate) {
                throw new InvalidOperationException("A user with that username already exists.");
            }

            row.Username = username;
            row.NormalizedUsername = normalized;
        }

        if (displayName is not null) {
            row.DisplayName = string.IsNullOrWhiteSpace(displayName) ? row.Username : displayName;
        }

        if (role is { } newRole) {
            row.Role = newRole;
        }

        if (allowNsfw is { } allow) {
            row.AllowNsfw = allow;
        }

        if (canCreateLibraries is { } canCreate) {
            row.CanCreateLibraries = canCreate;
        }

        if (canRequestContent is { } canRequest) {
            row.CanRequestContent = canRequest;
        }

        if (enabled is { } isEnabled) {
            row.Enabled = isEnabled;
            if (!isEnabled) {
                await InvalidateSessionRowsAsync(userId, keepSessionId: null, cancellationToken);
            }
        }

        row.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return ToUser(row);
    }

    /// <inheritdoc />
    public async Task<bool> SetPasswordHashAsync(Guid userId, string passwordHash, CancellationToken cancellationToken) {
        var row = await _db.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (row is null) {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        row.PasswordHash = passwordHash;
        row.PasswordUpdatedAt = now;
        row.UpdatedAt = now;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken) {
        var row = await _db.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (row is null) {
            return false;
        }

        var ownedCollectionIds = await _db.CollectionDetails
            .Where(collection => collection.OwnerUserId == userId)
            .Select(collection => collection.EntityId)
            .ToArrayAsync(cancellationToken);
        if (ownedCollectionIds.Length > 0) {
            var ownedCollections = await _db.Entities
                .Where(entity => ownedCollectionIds.Contains(entity.Id))
                .ToArrayAsync(cancellationToken);
            _db.Entities.RemoveRange(ownedCollections);
        }

        _db.Users.Remove(row);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<UserSession> CreateSessionAsync(
        Guid userId,
        string tokenHash,
        ClientIdentity client,
        CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var row = new UserSessionRow {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = tokenHash,
            Client = Truncate(client.Client, ClientMaxLength),
            DeviceName = Truncate(client.DeviceName, DeviceNameMaxLength),
            DeviceId = Truncate(client.DeviceId, DeviceIdMaxLength),
            ApplicationVersion = Truncate(client.ApplicationVersion, ApplicationVersionMaxLength),
            CreatedAt = now,
            LastSeenAt = now
        };
        _db.UserSessions.Add(row);
        await _db.SaveChangesAsync(cancellationToken);
        return ToSession(row);
    }

    /// <inheritdoc />
    public async Task<UserSessionResolution?> ResolveSessionAsync(
        string tokenHash,
        TimeSpan slidingWindow,
        TimeSpan touchStaleness,
        CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var expiryFloor = now - slidingWindow;
        var result = await (
            from session in _db.UserSessions
            join user in _db.Users on session.UserId equals user.Id
            where session.TokenHash == tokenHash &&
                session.InvalidatedAt == null &&
                session.LastSeenAt > expiryFloor &&
                user.Enabled
            select new { Session = session, User = user })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (result is null || result.Session.LastSeenAt < CleanupFor(result.User).Cutoff(now)) {
            return null;
        }

        // This runs on every authenticated request; tracking two entities and running change
        // detection just to refresh a timestamp at most once per staleness window is wasted
        // work, so the touch is a targeted update instead. The in-memory test provider cannot
        // translate ExecuteUpdate, so it takes the tracked path.
        var touched = now - result.Session.LastSeenAt > touchStaleness;
        if (touched) {
            if (_db.Database.IsRelational()) {
                var refreshed = await _db.UserSessions
                    .Where(session => session.Id == result.Session.Id && session.InvalidatedAt == null)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(session => session.LastSeenAt, now),
                        cancellationToken);
                if (refreshed == 0) return null;
            } else {
                var tracked = await _db.UserSessions
                    .FirstAsync(session => session.Id == result.Session.Id, cancellationToken);
                tracked.LastSeenAt = now;
                await _db.SaveChangesAsync(cancellationToken);
            }

            result.Session.LastSeenAt = now;
        }

        return new UserSessionResolution(ToSession(result.Session), ToUser(result.User), touched);
    }

    /// <inheritdoc />
    public async Task<AccountDevices> ListSessionsAsync(Guid userId, CancellationToken cancellationToken) {
        var policy = await _db.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new DeviceCleanupPolicy(user.AutoClearStaleDevices, user.StaleDeviceDays))
            .SingleAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var cutoff = policy.Cutoff(now);
        var expiryFloor = now - UserAuthService.SessionSlidingWindow;
        var sessions = await _db.UserSessions.AsNoTracking()
            .Where(row => row.UserId == userId && row.InvalidatedAt == null &&
                row.LastSeenAt >= cutoff && row.LastSeenAt > expiryFloor)
            .OrderByDescending(row => row.LastSeenAt)
            .Select(row => ToSession(row))
            .ToArrayAsync(cancellationToken);
        return new AccountDevices(sessions, policy);
    }

    /// <inheritdoc />
    public async Task SetDeviceCleanupAsync(Guid userId, DeviceCleanupPolicy policy, CancellationToken cancellationToken) {
        // Lock the account while replacing its policy. A concurrent change must see the previous
        // window before it can lengthen it. Never revive a session by turning cleanup off.
        var relational = _db.Database.IsRelational();
        await using var transaction = relational ? await _db.Database.BeginTransactionAsync(cancellationToken) : null;
        var user = relational
            ? await _db.Users.FromSql($"SELECT * FROM users WHERE id = {userId} FOR UPDATE").SingleAsync(cancellationToken)
            : await _db.Users.SingleAsync(row => row.Id == userId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var previous = CleanupFor(user).Cutoff(now);
        var cutoff = previous > policy.Cutoff(now) ? previous : policy.Cutoff(now);
        var expired = _db.UserSessions.Where(row =>
            row.UserId == userId && row.InvalidatedAt == null && row.LastSeenAt < cutoff);
        if (relational) {
            await expired.ExecuteUpdateAsync(setters => setters.SetProperty(row => row.InvalidatedAt, now), cancellationToken);
        } else {
            foreach (var session in await expired.ToListAsync(cancellationToken)) session.InvalidatedAt = now;
        }

        user.AutoClearStaleDevices = policy.Enabled;
        user.StaleDeviceDays = policy.Days;
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
    }

    private static DeviceCleanupPolicy CleanupFor(UserRow user) => new(user.AutoClearStaleDevices, user.StaleDeviceDays);

    /// <inheritdoc />
    public async Task<bool> InvalidateSessionAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken) {
        var row = await _db.UserSessions.FirstOrDefaultAsync(
            session => session.Id == sessionId && session.UserId == userId && session.InvalidatedAt == null,
            cancellationToken);
        if (row is null) {
            return false;
        }

        row.InvalidatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<int> InvalidateSessionsAsync(Guid userId, Guid? keepSessionId, CancellationToken cancellationToken) {
        var invalidated = await InvalidateSessionRowsAsync(userId, keepSessionId, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return invalidated;
    }

    /// <inheritdoc />
    public async Task TouchUserLoginAsync(Guid userId, CancellationToken cancellationToken) {
        var row = await _db.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);
        if (row is null) {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        row.LastLoginAt = now;
        row.UpdatedAt = now;
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> InvalidateSessionRowsAsync(Guid userId, Guid? keepSessionId, CancellationToken cancellationToken) {
        var now = DateTimeOffset.UtcNow;
        var sessions = await _db.UserSessions
            .Where(session => session.UserId == userId && session.InvalidatedAt == null &&
                (keepSessionId == null || session.Id != keepSessionId))
            .ToArrayAsync(cancellationToken);
        foreach (var session in sessions) {
            session.InvalidatedAt = now;
        }

        return sessions.Length;
    }

    internal static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();

    private static string? Truncate(string? value, int maxLength) =>
        value is { Length: > 0 }
            ? value.Length <= maxLength ? value : value[..maxLength]
            : value;

    private static User ToUser(UserRow row) =>
        new(
            row.Id,
            row.Username,
            row.DisplayName,
            row.Role,
            row.AllowNsfw,
            row.CanCreateLibraries,
            row.CanRequestContent,
            row.Enabled,
            row.PasswordHash != null,
            row.LastLoginAt,
            row.CreatedAt,
            row.UpdatedAt);

    private static UserSession ToSession(UserSessionRow row) =>
        new(
            row.Id,
            row.UserId,
            row.TokenHash,
            row.Client,
            row.DeviceName,
            row.DeviceId,
            row.ApplicationVersion,
            row.CreatedAt,
            row.LastSeenAt,
            row.InvalidatedAt);
}
