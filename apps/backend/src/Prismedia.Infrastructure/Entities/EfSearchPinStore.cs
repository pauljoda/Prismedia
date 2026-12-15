using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Stores only normalized search criteria. The signed-in owner is part of every key.</summary>
public sealed class EfSearchPinStore(PrismediaDbContext db, ICurrentUserContext currentUser, TimeProvider clock) : ISearchPinStore {
    private Guid OwnerId => currentUser.IsAuthenticated && currentUser.UserId != Guid.Empty
        ? currentUser.UserId
        : throw new InvalidOperationException("Search pins require a signed-in user.");

    /// <inheritdoc />
    public async Task<IReadOnlyList<SearchPin>> ListAsync(CancellationToken cancellationToken) {
        var userId = OwnerId;
        var rows = await db.UserSearchPins.AsNoTracking()
            .Where(row => row.UserId == userId)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id)
            .ToArrayAsync(cancellationToken);
        return rows.Select(ToPin).ToArray();
    }

    /// <inheritdoc />
    public async Task<SearchPin> CreateAsync(string name, SearchPinCriteria criteria, CancellationToken cancellationToken) {
        var row = new UserSearchPinRow {
            UserId = OwnerId,
            Id = Guid.CreateVersion7(),
            CreatedAt = clock.GetUtcNow(),
            Name = name,
            CriteriaJson = JsonSerializer.Serialize(criteria, JsonSerializerOptions.Web)
        };
        db.UserSearchPins.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return new SearchPin(row.Id, name, criteria);
    }

    /// <inheritdoc />
    public async Task<SearchPin?> RenameAsync(Guid id, string name, CancellationToken cancellationToken) {
        var row = await db.UserSearchPins.FindAsync([OwnerId, id], cancellationToken);
        if (row is null) return null;
        row.Name = name;
        await db.SaveChangesAsync(cancellationToken);
        return ToPin(row);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) {
        var row = await db.UserSearchPins.FindAsync([OwnerId, id], cancellationToken);
        if (row is null) return false;
        db.UserSearchPins.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static SearchPin ToPin(UserSearchPinRow row) =>
        new(row.Id, row.Name, JsonSerializer.Deserialize<SearchPinCriteria>(row.CriteriaJson, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Missing stored search criteria."));
}
