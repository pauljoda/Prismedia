using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Photos;
using Prismedia.Application.Security;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>Stores photo ratings with everything else a user thinks of an Entity.</summary>
public sealed class EfPhotoRatingStore(
    PrismediaDbContext db,
    ICurrentUserContext currentUser,
    EfEntityLibraryVisibilityFilter visibility) : IPhotoRatingStore {
    /// <inheritdoc />
    public async Task<int> SetAsync(IReadOnlyCollection<Guid> photoIds, int? rating, CancellationToken cancellationToken) {
        var imageKind = EntityKind.Image.ToCode();
        var photos = db.Entities.AsNoTracking().Where(entity => entity.KindCode == imageKind && photoIds.Contains(entity.Id));
        if (await visibility.RequiresCurrentUserVisibilityAsync(cancellationToken)) {
            photos = visibility.ApplyCurrentUserVisibility(photos, imageKind);
        }
        var ids = await photos.Select(photo => photo.Id).ToArrayAsync(cancellationToken);

        var userId = currentUser.UserId;
        var now = DateTimeOffset.UtcNow;
        var states = await db.UserEntityStates
            .Where(state => state.UserId == userId && ids.Contains(state.EntityId))
            .ToListAsync(cancellationToken);
        foreach (var state in states) {
            state.RatingValue = rating;
            state.UpdatedAt = now;
        }
        if (rating is not null) {
            db.UserEntityStates.AddRange(ids
                .Except(states.Select(state => state.EntityId))
                .Select(id => new UserEntityStateRow { UserId = userId, EntityId = id, RatingValue = rating, UpdatedAt = now }));
        }
        await db.SaveChangesAsync(cancellationToken);
        return ids.Length;
    }
}
