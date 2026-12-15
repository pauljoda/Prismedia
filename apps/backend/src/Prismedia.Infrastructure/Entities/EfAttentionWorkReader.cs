using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Entities;

/// <summary>
/// Projects pending decisions from local state. Opening the regular Identify queue may reconcile
/// orphaned work, and the download manager polls clients. Neither belongs in a read-only overview.
/// </summary>
public sealed class EfAttentionWorkReader(
    PrismediaDbContext db, ICurrentUserContext user, EfEntityLibraryVisibilityFilter visibility) : IAttentionWorkReader {
    private const int PreviewLimit = 3;
    private static readonly string[] Identifiable = EntityKindRegistry.All
        .Where(kind => kind.Identification.AllowsProviderMetadata)
        .Select(kind => kind.Code).ToArray();

    /// <inheritdoc />
    public async Task<AttentionWork> ReadAsync(bool hideNsfw, CancellationToken cancellationToken) {
        if (!user.IsAuthenticated || !user.IsAdmin) throw new UnauthorizedAccessException();
        hideNsfw |= !user.AllowNsfw;
        var items = db.Entities.AsNoTracking();
        if (await visibility.RequiresCurrentUserVisibilityAsync(cancellationToken)) {
            items = visibility.ApplyCurrentUserVisibility(items);
        }
        if (hideNsfw) items = items.Where(item => !item.IsNsfw);

        var eligible = await new EfEntitySourceOwnershipProjection(db).ApplyFilterAsync(
            items.Where(item => !item.IsWanted && Identifiable.Contains(item.KindCode)), true, cancellationToken);
        var identify = db.IdentifyQueueItems.AsNoTracking()
            .Where(row => row.CascadeJobId == null && row.SearchJobId == null &&
                eligible.Any(entity => entity.Id == row.EntityId))
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id);
        // JSONB canonicalizes an empty array. No candidate payload needs to leave PostgreSQL.
        var matches = identify.Where(row =>
            (row.State == IdentifyQueueState.Proposal && row.ProposalJson != null && row.ProposalJson != "null") ||
            (row.State == IdentifyQueueState.Search && row.CandidatesJson != null &&
                row.CandidatesJson != "[]" && row.CandidatesJson != "null"));
        var errors = identify.Where(row => row.State == IdentifyQueueState.Error);

        var roots = db.LibraryRoots.AsNoTracking().Where(root => root.Enabled && (!hideNsfw || !root.IsNsfw));
        var downloads = db.Acquisitions.AsNoTracking()
            .Where(row => (row.EntityId == null || items.Any(item => item.Id == row.EntityId))
                && (row.TargetLibraryRootId == null || roots.Any(root => root.Id == row.TargetLibraryRootId)))
            .OrderBy(row => row.UpdatedAt).ThenBy(row => row.Id);
        return new AttentionWork(
            await PreviewAsync(matches.Select(row => row.EntityId), cancellationToken),
            await PreviewAsync(errors.Select(row => row.EntityId), cancellationToken),
            await PreviewAsync(downloads.Where(row => row.Status == AcquisitionStatus.ManualImportRequired)
                .Select(row => row.Id), cancellationToken),
            await PreviewAsync(downloads.Where(row => row.Status == AcquisitionStatus.Failed)
                .Select(row => row.Id), cancellationToken));
    }

    private static async Task<AttentionQueue> PreviewAsync(IQueryable<Guid> ids, CancellationToken cancellationToken) {
        var preview = await ids.Take(PreviewLimit).ToArrayAsync(cancellationToken);
        return new AttentionQueue(preview.Length < PreviewLimit ? preview.Length : await ids.CountAsync(cancellationToken), preview);
    }
}
