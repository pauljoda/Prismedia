using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Reads one person's own favorite, rating and watched state for assistant undo.</summary>
public sealed class EfAssistantUserStateReader(PrismediaDbContext db) : IAssistantUserStateReader {
    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantTitleState>> ReadAsync(Guid userId, IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken) {
        var rows = await db.UserEntityStates.AsNoTracking()
            .Where(state => state.UserId == userId && entityIds.Contains(state.EntityId))
            .Select(state => new AssistantTitleState(state.EntityId, state.IsFavorite, state.RatingValue, state.CompletedAt != null, state.ResumeSeconds))
            .ToDictionaryAsync(state => state.EntityId, cancellationToken);
        return entityIds.Select(id => rows.GetValueOrDefault(id) ?? new AssistantTitleState(id, false, null, false, 0)).ToArray();
    }
}
