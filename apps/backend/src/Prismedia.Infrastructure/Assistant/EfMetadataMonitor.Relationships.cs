using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    private static readonly string TagsCode = RelationshipKind.Tags.ToCode(), StudioCode = RelationshipKind.Studio.ToCode();
    private static readonly string[] Collectable = EntityKindRegistry.All.Where(k => Collection.CanContain(EntityKindRegistry.Require(k.Code))).Select(k => k.Code).ToArray();
    private sealed record SavedLink(MetadataPatchField Field, Guid Target, string Title, int Order);
    private sealed record SavedMembership(Guid Collection, Guid Item, string Title, int Order);

    // Match only a single visible, existing record, and never edit a different relationship owner.
    private async Task<SavedLink[]> LinkReferencesAsync(EntityRow entity, FillPlan plan, List<MetadataPatchField> protectedFields,
        DateTimeOffset now, CancellationToken token) {
        var result = new List<SavedLink>();
        if (plan.Tags.Length != 0) await LinkAsync(MetadataPatchField.Tags, EntityKind.Tag, TagsCode, "Tags", plan.Tags);
        if (plan.Studio != null) await LinkAsync(MetadataPatchField.Studio, EntityKind.Studio, StudioCode, "Studio", [plan.Studio]);
        return result.ToArray();

        async Task LinkAsync(MetadataPatchField field, EntityKind kind, string code, string label, string[] names) {
            if (protectedFields.Contains(field) || await db.EntityRelationshipLinks.AnyAsync(l =>
                l.EntityId == entity.Id && l.RelationshipCode == code, token)) return;
            var keys = names.Select(n => n.ToLowerInvariant()).Distinct().ToArray();
            var targets = await Visible(entity.IsNsfw).Where(e => e.KindCode == kind.ToCode() && !e.IsWanted
                && e.ParentEntityId == null && e.IsNsfw == entity.IsNsfw && keys.Contains(e.Title.ToLower()))
                .Select(e => new { e.Id, e.Title }).ToListAsync(token);
            var order = 0;
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase)) {
                var matches = targets.Where(t => string.Equals(t.Title, name, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1) continue;
                var target = matches[0];
                db.EntityRelationshipLinks.Add(new() { EntityId = entity.Id, TargetEntityId = target.Id, TargetKindCode = kind.ToCode(),
                    RelationshipCode = code, Label = label, SortOrder = order, CreatedAt = now });
                result.Add(new(field, target.Id, target.Title, order++));
            }
        }
    }

    // A full record should not cost a provider lookup just because a collection might fit.
    private async Task LocalCollectionHintsAsync(EntityRow entity, FillPlan plan, CancellationToken token) {
        var visible = Visible(entity.IsNsfw).Where(e => e.IsNsfw == entity.IsNsfw);
        var references = await (from link in db.EntityRelationshipLinks
            join target in visible on link.TargetEntityId equals target.Id
            where link.EntityId == entity.Id && (link.RelationshipCode == TagsCode || link.RelationshipCode == StudioCode)
            select new { target.Title, link.RelationshipCode }).Take(40).ToArrayAsync(token);
        foreach (var link in references)
            plan.CollectionHints.TryAdd(link.Title, link.RelationshipCode == TagsCode ? "Genre or tag" : "Studio");
        var parentId = entity.ParentEntityId;
        for (var depth = 0; depth < 2 && parentId != null; depth++) {
            var parent = await visible.Where(e => e.Id == parentId).Select(e => new { e.Title, e.ParentEntityId }).SingleOrDefaultAsync(token);
            if (parent == null) break;
            plan.CollectionHints.TryAdd(parent.Title, "Parent title");
            parentId = parent.ParentEntityId;
        }
    }

    private static void GatherHints(FillPlan plan, MetadataFacts facts, EntityMetadataProposal proposal) {
        foreach (var related in (proposal.Relationships ?? []).Where(r => r.TargetKind == EntityKind.Collection
            && r.Patch?.Flags?.IsNsfw != true).Take(5)) Hint(related.Patch?.Title, "Plugin collection");
        Hint(facts.Series ?? facts.Parent, "Parent title");
        Hint(proposal.Patch.Studio, "Studio");
        foreach (var tag in proposal.Patch.Tags.Take(20)) Hint(tag, "Genre or tag");
        void Hint(string? text, string reason) {
            if (Value(text, 180) is { } name) plan.CollectionHints.TryAdd(name, reason);
        }
    }

    private IQueryable<EntityRow> PrivateCollections(EntityRow entity) => Visible(entity.IsNsfw).Where(c =>
        c.KindCode == EntityKind.Collection.ToCode() && c.IsNsfw == entity.IsNsfw && !c.IsWanted &&
        db.CollectionDetails.Any(d => d.EntityId == c.Id && d.OwnerUserId == user.UserId && !d.IsShared && d.Mode == CollectionMode.Manual));

    private async Task SuggestCollectionsAsync(EntityRow entity, FillPlan plan, MetadataReviewRow review, CancellationToken token) {
        if (plan.CollectionHints.Count == 0 || !Collectable.Contains(entity.KindCode)) return;
        var names = plan.CollectionHints.Keys.Select(t => t.ToLowerInvariant()).ToArray();
        var collections = await PrivateCollections(entity).Where(c => names.Contains(c.Title.ToLower())
            && !db.CollectionItemDetails.Any(i => i.CollectionEntityId == c.Id && i.ItemEntityId == entity.Id))
            .OrderBy(c => c.Title).Take(40).Select(c => new { c.Id, c.Title }).ToArrayAsync(token);
        var previous = await db.MetadataReviews.Where(r => r.EntityId == entity.Id && r.CollectionOwnerId == user.UserId)
            .Where(r => r.AdditionsJson != null || r.DismissedAt != null || r.Version == review.Version)
            .Select(r => new { r.OptionsJson, r.AdditionsJson }).ToArrayAsync(token);
        var seen = previous.SelectMany(r => Options(r.OptionsJson).Select(o => o.CollectionId)).ToHashSet();
        foreach (var entry in previous.Where(r => r.AdditionsJson != null))
            seen.Add(JsonSerializer.Deserialize<Additions>(entry.AdditionsJson!)?.Membership?.Collection);
        foreach (var group in collections.GroupBy(c => c.Title, StringComparer.OrdinalIgnoreCase)) {
            if (group.Count() != 1 || !plan.CollectionHints.TryGetValue(group.Key, out var basis)) continue;
            var c = group.Single();
            if (seen.Contains(c.Id)) continue;
            var option = new StoredOption(new(Guid.NewGuid(), c.Title, null, null, $"{basis} matches the collection name.", false), null, c.Id);
            db.MetadataReviews.Add(new() { Id = Guid.NewGuid(), EntityId = entity.Id, Version = review.Version, At = review.At,
                Coverage = CollectionGrant, CollectionOwnerId = user.UserId, Provider = review.Provider,
                Reason = "Suggested private collection", OptionsJson = JsonSerializer.Serialize(new[] { option }) });
        }
    }

    private async Task<bool> VerifyReferencesAsync(MetadataReviewRow review, Additions additions, List<object> remove, CancellationToken token) {
        foreach (var group in (additions.Links ?? []).GroupBy(link => link.Field)) {
            var tags = group.Key == MetadataPatchField.Tags;
            var code = tags ? TagsCode : StudioCode;
            var links = await db.EntityRelationshipLinks.Where(l => l.EntityId == review.EntityId && l.RelationshipCode == code).ToArrayAsync(token);
            if (links.Length != group.Count()) return false;
            foreach (var saved in group) {
                var row = links.SingleOrDefault(l => l.TargetEntityId == saved.Target);
                if (row == null || row.CreatedAt != review.At || row.SortOrder != saved.Order || row.MetadataJson != null
                    || row.Label != (tags ? "Tags" : "Studio") || row.TargetKindCode != (tags ? EntityKind.Tag : EntityKind.Studio).ToCode()) return false;
                remove.Add(row);
            }
        }
        if (additions.Membership is { } savedItem) {
            var entity = await db.Entities.FindAsync([review.EntityId], token);
            if (entity == null || review.CollectionOwnerId != user.UserId) return false;
            var collection = await PrivateCollections(entity).SingleOrDefaultAsync(c => c.Id == savedItem.Collection, token);
            var item = await db.CollectionItemDetails.FindAsync([savedItem.Item], token);
            if (collection == null || item == null || item.CollectionEntityId != savedItem.Collection || item.ItemEntityId != review.EntityId
                || item.SortOrder != savedItem.Order || item.Source != CollectionItemSource.Manual || item.AddedAt != review.At
                || await db.CollectionDetails.AnyAsync(d => d.EntityId == collection.Id && d.CoverItemEntityId == review.EntityId, token)) return false;
            collection.UpdatedAt = Now;
            remove.Add(item);
        }
        return true;
    }
}
