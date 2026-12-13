using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Application.Security;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Stores the days of dismissed trips for the current user.</summary>
public sealed class EfPhotoTripDismissals(PrismediaDbContext db, ICurrentUserContext currentUser) : IPhotoTripDismissals {
    /// <inheritdoc />
    public async Task<IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)>> ListAsync(CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var rows = await db.PhotoTripDismissals.AsNoTracking()
            .Where(row => row.UserId == userId)
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => (row.FirstDay, row.LastDay)).ToArray();
    }

    /// <inheritdoc />
    public async Task SetAsync(DateOnly firstDay, DateOnly lastDay, bool dismissed, CancellationToken cancellationToken) {
        var userId = currentUser.UserId;
        var overlapping = await db.PhotoTripDismissals
            .Where(row => row.UserId == userId && row.FirstDay <= lastDay && row.LastDay >= firstDay)
            .ToArrayAsync(cancellationToken);
        if (dismissed && overlapping.Any(row => row.FirstDay <= firstDay && row.LastDay >= lastDay)) return;

        db.PhotoTripDismissals.RemoveRange(overlapping);
        if (dismissed) db.PhotoTripDismissals.Add(new PhotoTripDismissalRow { UserId = userId, FirstDay = firstDay, LastDay = lastDay });
        await db.SaveChangesAsync(cancellationToken);
    }
}
