using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Persistence;

/// <summary>Preserves manual clears for unattended fills without introducing new field locks.</summary>
internal static class MetadataClearHistory {
    /// <summary>Remember explicit removal from a section that has no user-facing field lock.</summary>
    internal static async Task RememberClearAsync(PrismediaDbContext db, Guid id, MetadataPatchField section, CancellationToken token) {
        var row = await db.EntityMetadataFields.FindAsync([id, section], token);
        if (row == null) {
            row = new() { EntityId = id, Field = section };
            db.EntityMetadataFields.Add(row);
        }
        var prior = row.Evidence();
        row.Apply(prior.WrittenByUser(true, DateTimeOffset.UtcNow).WithLock(prior.IsLocked));
    }
}
