using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Entities;
using Prismedia.Application.Security;
using Prismedia.Contracts.Entities;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Entities;

/// <summary>
/// Bulk curation with one lifecycle lease and one transaction per item. The receipt stores only
/// the inverse of the actual change, and never authorizes access to an otherwise hidden entity.
/// </summary>
public sealed class EfBulkEditStore(
    PrismediaDbContext db, ICurrentUserContext user, EfEntityLibraryVisibilityFilter visibility,
    IEntityLifecycleMutationLease lease, TimeProvider clock) : IBulkEditStore {
    private static readonly string TagKind = EntityKind.Tag.ToCode();
    private static readonly string Tags = RelationshipKind.Tags.ToCode();
    private static readonly string[] Media = EntityKindRegistry.All
        .Where(kind => kind.Category == EntityKindCategory.Media).Select(kind => kind.Code).ToArray();
    private static readonly string[] Owners = EntityKindRegistry.All
        .Where(kind => kind.OwnsMetadataRelationships).Select(kind => kind.Code).ToArray();
    private static readonly BulkEditResult Skipped = new(false, true);

    /// <inheritdoc />
    public async Task<BulkEditPreview> PreviewAsync(PreviewBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        RequireAdministrator();
        var edit = new Edit(request.AddTagIds, request.RemoveTagIds, request.MarkOrganized);
        var states = await ReadAsync(request.EntityIds, edit.TagIds, hideNsfw, cancellationToken);
        await ExcludeLifecycleConflictsAsync(states, edit.TagIds, cancellationToken);
        return new(request.EntityIds.Select(id => states.TryGetValue(id, out var state)
            ? new BulkEditPreviewItem(id, Token(state, edit), state.Plan(edit).Changed, false, state.Item.Title)
            : new BulkEditPreviewItem(id, null, false, true, null)).ToArray());
    }

    /// <inheritdoc />
    public async Task<BulkEditResult> ApplyAsync(ApplyBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        RequireAdministrator();
        var edit = new Edit(request.AddTagIds, request.RemoveTagIds, request.MarkOrganized);
        var hash = Digest(new { request.Revision, edit });
        return await MutateAsync(request.EntityId, edit.TagIds, hideNsfw, async (state, ct) => {
            var prior = await Receipt(request.OperationId, request.EntityId).SingleOrDefaultAsync(ct);
            if (prior != null) return prior.Undone || prior.RequestHash != hash
                ? Skipped : new BulkEditResult(ReadDelta(prior).Changed, false);
            if (Token(state, edit) != request.Revision) return Skipped;

            var delta = state.Plan(edit);
            var now = clock.GetUtcNow();
            if (delta.Changed) {
                var order = state.Links.Select(link => link.SortOrder).DefaultIfEmpty(-1).Max();
                var additions = delta.Added.Select(id => new EntityRelationshipLinkRow {
                    EntityId = request.EntityId, TargetEntityId = id, TargetKindCode = TagKind,
                    RelationshipCode = Tags, Label = "Tags", SortOrder = ++order, CreatedAt = now
                });
                await WriteAsync(state.Item, delta.Removed.Select(link => link.TargetEntityId).ToArray(),
                    additions, state.Item.IsOrganized || delta.Organized, now, ct);
            }

            // Re-read the persisted timestamps and PostgreSQL xmin inside this transaction.
            var after = delta.Changed
                ? (await SnapshotAsync(db.Entities.Where(row => row.Id == request.EntityId), ct))[request.EntityId]
                : state;
            db.BulkEditReceipts.Add(new BulkEditReceiptRow {
                UserId = user.UserId, OperationId = request.OperationId, EntityId = request.EntityId,
                RequestHash = hash, AfterRevision = Digest(after), DeltaJson = JsonSerializer.Serialize(delta), CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
            return new BulkEditResult(delta.Changed, false);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<BulkEditResult> UndoAsync(UndoBulkEditRequest request, bool hideNsfw, CancellationToken cancellationToken) {
        RequireAdministrator();
        var query = Receipt(request.OperationId, request.EntityId);
        var existing = await query.SingleOrDefaultAsync(cancellationToken);
        if (existing == null) return Skipped;
        var delta = ReadDelta(existing);
        Guid[] tags = [.. delta.Added, .. delta.Removed.Select(link => link.TargetEntityId)];
        return await MutateAsync(request.EntityId, tags, hideNsfw, async (state, ct) => {
            // Another undo may have won the lease while we waited.
            var receipt = await query.SingleOrDefaultAsync(ct);
            if (receipt == null || receipt.RequestHash != existing.RequestHash) return Skipped;
            if (receipt.Undone) return new BulkEditResult(delta.Changed, false);
            if (Digest(state) != receipt.AfterRevision) return Skipped;
            if (delta.Changed) {
                await WriteAsync(state.Item, delta.Added, delta.Removed,
                    state.Item.IsOrganized && !delta.Organized, clock.GetUtcNow(), ct);
            }
            await query.ExecuteUpdateAsync(update => update.SetProperty(row => row.Undone, true), ct);
            return new BulkEditResult(delta.Changed, false);
        }, cancellationToken);
    }

    private async Task<BulkEditResult> MutateAsync(Guid id, Guid[] tags, bool hideNsfw,
        Func<Snapshot, CancellationToken, Task<BulkEditResult>> mutate, CancellationToken cancellationToken) {
        var result = Skipped;
        await lease.ExecuteManyAsync([id, .. tags], async ct => {
            var states = await ReadAsync([id], tags, hideNsfw, ct, lockTags: true);
            if (states.TryGetValue(id, out var state)) result = await mutate(state, ct);
        }, cancellationToken);
        return result;
    }

    private async Task WriteAsync(EntityRow item, Guid[] remove, IEnumerable<EntityRelationshipLinkRow> insert,
        bool organized, DateTimeOffset now, CancellationToken ct) {
        // Direct link deltas preserve unrelated links and let the normal PostgreSQL rollup triggers
        // update reference counts. Keep a removed tag even at zero references so undo can restore it.
        if (remove.Length > 0) {
            await db.EntityRelationshipLinks.Where(link => link.EntityId == item.Id && link.RelationshipCode == Tags &&
                remove.Contains(link.TargetEntityId)).ExecuteDeleteAsync(ct);
        }
        db.EntityRelationshipLinks.AddRange(insert);
        await db.Entities.Where(row => row.Id == item.Id).ExecuteUpdateAsync(update => {
            update.SetProperty(row => row.UpdatedAt, now);
            if (organized != item.IsOrganized) update.SetProperty(row => row.IsOrganized, organized);
        }, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<Dictionary<Guid, Snapshot>> ReadAsync(Guid[] ids, Guid[] tagIds, bool hideNsfw,
        CancellationToken ct, bool lockTags = false) {
        hideNsfw |= !user.AllowNsfw;
        var items = db.Entities.AsNoTracking().Where(item =>
            !item.IsLibraryArchived && !item.IsWanted && item.LifecycleClaimKind == null);
        if (await visibility.RequiresCurrentUserVisibilityAsync(ct)) items = visibility.ApplyCurrentUserVisibility(items);
        var protectedRoots = db.LibraryRoots.Where(root => !root.Enabled || (hideNsfw && root.IsNsfw) ||
            db.ExternalLibraryMounts.Any(mount => mount.LibraryRootId == root.Id)).Select(root => root.Id);
        items = items.Where(item => (!hideNsfw || !item.IsNsfw) &&
            !db.EntityRollups.Any(row => row.EntityId == item.Id && ((hideNsfw && row.EffectiveIsNsfw) ||
                (row.EffectiveLibraryRootId != null && protectedRoots.Contains(row.EffectiveLibraryRootId.Value)))) &&
            !db.EntityDescendantCounts.Any(row => row.EntityId == item.Id && protectedRoots.Contains(row.LibraryRootId)));
        if (tagIds.Length > 0 && await items.CountAsync(item =>
            tagIds.Contains(item.Id) && item.KindCode == TagKind, ct) != tagIds.Length) return [];

        // Never silently redirect a child selection to a different relationship owner.
        var targets = items.Where(item => ids.Contains(item.Id) && Media.Contains(item.KindCode));
        if (tagIds.Length > 0) targets = targets.Where(item => Owners.Contains(item.KindCode));
        targets = await new EfEntitySourceOwnershipProjection(db).ApplyFilterAsync(targets, true, ct);
        return await SnapshotAsync(targets, ct, lockTags);
    }

    // Preview is read-only. Mirror the lease's ancestor and monitor checks in batches by depth.
    // The lease itself remains authoritative when apply or undo acquires its locks.
    private async Task ExcludeLifecycleConflictsAsync(Dictionary<Guid, Snapshot> states, Guid[] tags, CancellationToken ct) {
        if (states.Count == 0) return;
        var stopping = db.Monitors.Where(m => m.Status == MonitorStatus.Stopping || m.Status == MonitorStatus.DeletingFiles);
        var parents = new Dictionary<Guid, Guid?>();
        Guid[] level = [.. states.Keys, .. tags];
        while (level.Length > 0) {
            var available = await db.Entities.AsNoTracking().Where(item => level.Contains(item.Id) &&
                    item.LifecycleClaimKind == null && !stopping.Any(m => m.EntityId == item.Id ||
                        db.Acquisitions.Any(a => a.Id == m.AcquisitionId && a.EntityId == item.Id)))
                .Select(item => new { item.Id, item.ParentEntityId }).ToArrayAsync(ct);
            foreach (var row in available) parents[row.Id] = row.ParentEntityId;
            level = available.Where(row => row.ParentEntityId.HasValue)
                .Select(row => row.ParentEntityId!.Value).Except(parents.Keys).ToArray();
        }
        bool Blocked(Guid id) {
            var visited = new HashSet<Guid>();
            while (visited.Add(id) && parents.TryGetValue(id, out var parent)) {
                if (parent == null) return false;
                id = parent.Value;
            }
            return true;
        }
        if (tags.Any(Blocked)) states.Clear();
        else foreach (var id in states.Keys.Where(Blocked).ToArray()) states.Remove(id);
    }

    private async Task<Dictionary<Guid, Snapshot>> SnapshotAsync(IQueryable<EntityRow> items,
        CancellationToken ct, bool lockTags = false) {
        var rows = await items.AsNoTracking().Select(item => new { Item = item, Version = EF.Property<uint>(item, "Version") })
            .ToArrayAsync(ct);
        if (rows.Length == 0) return [];
        var ids = rows.Select(row => row.Item.Id).ToArray();
        // The lease locks parent entities and therefore new FK references. Lock existing links
        // against edits or deletions until the revision check and write have both completed.
        var query = lockTags
            ? db.EntityRelationshipLinks.FromSqlInterpolated($"""
                SELECT * FROM entity_relationship_links WHERE entity_id = ANY ({ids})
                  AND relationship_code = {Tags} ORDER BY target_entity_id FOR UPDATE
                """)
            : db.EntityRelationshipLinks.Where(link => ids.Contains(link.EntityId) && link.RelationshipCode == Tags);
        var links = (await query.AsNoTracking().OrderBy(link => link.TargetEntityId).ToArrayAsync(ct))
            .ToLookup(link => link.EntityId);
        return rows.ToDictionary(row => row.Item.Id, row => new Snapshot(row.Item, row.Version, links[row.Item.Id].ToArray()));
    }

    private IQueryable<BulkEditReceiptRow> Receipt(Guid operationId, Guid entityId) => db.BulkEditReceipts.AsNoTracking()
        .Where(row => row.UserId == user.UserId && row.OperationId == operationId && row.EntityId == entityId);

    private void RequireAdministrator() {
        if (!user.IsAuthenticated || !user.IsAdmin || user.UserId == Guid.Empty) throw new UnauthorizedAccessException();
    }

    private string Token(Snapshot state, Edit edit) => Digest(new { user.UserId, state, edit });
    private static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static Delta ReadDelta(BulkEditReceiptRow row) => JsonSerializer.Deserialize<Delta>(row.DeltaJson)
        ?? throw new InvalidOperationException("Invalid bulk edit receipt.");

    private sealed record Edit(Guid[] Add, Guid[] Remove, bool Mark) {
        internal Guid[] TagIds => [.. Add, .. Remove];
    }

    private sealed record Snapshot(EntityRow Item, uint Version, EntityRelationshipLinkRow[] Links) {
        internal Delta Plan(Edit edit) => new(
            edit.Add.Except(Links.Select(link => link.TargetEntityId)).ToArray(),
            Links.Where(link => edit.Remove.Contains(link.TargetEntityId)).ToArray(),
            edit.Mark && !Item.IsOrganized);
    }

    private sealed record Delta(Guid[] Added, EntityRelationshipLinkRow[] Removed, bool Organized) {
        internal bool Changed => Added.Length > 0 || Removed.Length > 0 || Organized;
    }
}
