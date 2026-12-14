using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Application.Security;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Stores what the current user decided about trips.</summary>
public sealed class EfPhotoTripStore(PrismediaDbContext db, ICurrentUserContext currentUser) : IPhotoTripStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)>> ListDismissedAsync(CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var rows = await db.PhotoTripDismissals.AsNoTracking()
            .Where(row => row.UserId == userId)
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => (row.FirstDay, row.LastDay)).ToArray();
    }

    /// <inheritdoc />
    public async Task SetDismissedAsync(DateOnly firstDay, DateOnly lastDay, bool dismissed, CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var overlapping = await db.PhotoTripDismissals
            .Where(row => row.UserId == userId && row.FirstDay <= lastDay && row.LastDay >= firstDay)
            .ToArrayAsync(cancellationToken);
        if (dismissed && overlapping.Any(row => row.FirstDay <= firstDay && row.LastDay >= lastDay)) return;

        db.PhotoTripDismissals.RemoveRange(overlapping);
        if (dismissed) db.PhotoTripDismissals.Add(new PhotoTripDismissalRow { UserId = userId, FirstDay = firstDay, LastDay = lastDay });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay, string Name)>> ListNamesAsync(CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var rows = await db.PhotoTripNames.AsNoTracking()
            .Where(row => row.UserId == userId)
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => (row.FirstDay, row.LastDay, row.Name)).ToArray();
    }

    /// <inheritdoc />
    public async Task SetNameAsync(DateOnly firstDay, DateOnly lastDay, string? name, CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var overlapping = await db.PhotoTripNames
            .Where(row => row.UserId == userId && row.FirstDay <= lastDay && row.LastDay >= firstDay)
            .ToArrayAsync(cancellationToken);
        var current = overlapping.FirstOrDefault(row => row.FirstDay == firstDay && row.LastDay == lastDay);
        db.PhotoTripNames.RemoveRange(overlapping.Where(row => name is null || row != current));
        if (name is not null) {
            if (current is not null) current.Name = name;
            else db.PhotoTripNames.Add(new PhotoTripNameRow { UserId = userId, FirstDay = firstDay, LastDay = lastDay, Name = name });
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
