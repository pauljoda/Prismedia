using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Contracts.Plugins;
using Prismedia.Domain.Capabilities;
using Prismedia.Domain.Entities;
using Prismedia.Domain.Media;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Plugins;

namespace Prismedia.Infrastructure.Assistant;

internal sealed partial class EfMetadataMonitor {
    private sealed record StoredOption(MetadataOption Summary, Dictionary<string, string>? Ids, Guid? CollectionId, string? ImageHash = null);
    private static StoredOption[] Options(string? json) => json == null ? [] : JsonSerializer.Deserialize<StoredOption[]>(json) ?? [];

    private static string? HoldOptions(EntitySearchCandidate[] choices, MetadataSignal[] signals, MetadataFacts facts, FrameAgreement?[] visual) {
        var list = new List<StoredOption>();
        for (var i = 0; i < choices.Length; i++) {
            var item = choices[i];
            var signal = signals[i];
            if (item.ExternalIds.Count is 0 or > 12 || item.ExternalIds.Any(p => Value(p.Key, 64) == null || Value(p.Value, 200) == null)
                || Value(item.Title, 300) is not { } title) continue;
            var evidence = new List<string>();
            if (facts.IsEpisode && facts.Season != null && facts.Episode != null)
                evidence.Add($"Local S{facts.Season:00}E{facts.Episode:00}");
            if (signal.Conflict) evidence.Add(facts.Year != null && item.Year != null && facts.Year != item.Year
                ? $"Conflicts with local year {facts.Year}" : "Conflicting provider ID");
            if (signal.Identity) evidence.Add("Matching provider ID");
            if (signal.Title) evidence.Add("Matching title");
            if (signal.Year) evidence.Add("Matching year");
            if (signal.Terms > 0) evidence.Add($"{signal.Terms} synopsis terms in subtitles at {TimeSpan.FromSeconds(signal.Lines[0].Seconds):g}");
            if (visual[i] is { Evidence.Length: > 0 } frame) evidence.Add(frame.Evidence);
            if (visual[i]?.Title != true && !signal.Conflict && !signal.Identity && !signal.Title && !signal.Year && signal.Terms == 0) evidence.Add("No independent match");
            var overview = item.Overview is { Length: > 600 } text
                ? text[..(char.IsHighSurrogate(text[599]) ? 599 : 600)] + "…" : item.Overview;
            list.Add(new(new(Guid.NewGuid(), title, item.Year, Value(overview, 602), string.Join(" · ", evidence), signal.Conflict),
                new(item.ExternalIds), null));
        }
        return list.Count == 0 ? null : JsonSerializer.Serialize(list);
    }

    private static MetadataPreview? Preview(MetadataReviewRow review, MetadataSelection selection, Additions additions, FillPlan plan) {
        var fields = new List<MetadataAddition>();
        if (review.Description != null) fields.Add(new("Description", review.Description));
        if (review.Classification != null) fields.Add(new("Content rating", review.Classification));
        fields.AddRange(additions.Display());
        if (fields.Count == 0) return null;
        // Surrogate row IDs are generated afresh on each pass. Only the reviewed values and target identities matter.
        var snapshot = JsonSerializer.SerializeToUtf8Bytes(new {
            review.Id, review.Version, selection.OptionId, review.Match, fields, additions.Credits, additions.Links, additions.Image,
            additions.Membership?.Collection
        });
        return new(Convert.ToHexString(SHA256.HashData(snapshot)), review.Match, fields, additions.Image == null ? null : plan.Image?.Thumbnail());
    }

    private IQueryable<MetadataReviewRow> Held(Guid id, bool show) =>
        from r in db.MetadataReviews
        join e in Visible(show) on r.EntityId equals e.Id
        where r.Id == id && r.OptionsJson != null && r.Version == e.UpdatedAt && r.UndoneAt == null
            && (r.CollectionOwnerId == null || r.CollectionOwnerId == user.UserId)
            && !db.MetadataReviews.Any(other => other.EntityId == e.Id && other.CollectionOwnerId == null
                && (other.UndoneAt != null || r.CollectionOwnerId == null && other.At > r.At))
        select r;

    public async Task<bool> RecheckAsync(Guid reviewId, bool showNsfw, CancellationToken token) {
        if (!user.IsAdmin || !(await access.ReadAsync(token)).UpgradeReady) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var target = await db.MetadataReviews.AsNoTracking().SingleOrDefaultAsync(r => r.Id == reviewId && r.CollectionOwnerId == null
            && r.AdditionsJson == null && r.Description == null && r.Classification == null && r.DismissedAt == null, token);
        if (target == null) return false;
        var queued = false;
        await lifecycle.ExecuteAsync(target.EntityId, async ct => {
            var config = await db.MetadataMonitors.AsNoTracking().SingleOrDefaultAsync(r => r.Enabled && r.UserId == user.UserId, ct);
            if (config == null) return;
            var lease = new MetadataLease(Guid.Empty, user.UserId, showNsfw && config.IncludeNsfw, Decode(config.Coverage));
            if (!await Gaps(lease).AnyAsync(e => e.Id == target.EntityId && e.UpdatedAt == target.Version, ct)) return;
            var history = db.MetadataReviews.Where(r => r.EntityId == target.EntityId && r.CollectionOwnerId == null);
            if (await history.AnyAsync(r => r.UndoneAt != null || r.At > target.At, ct)
                || !await history.AnyAsync(r => r.Id == reviewId && r.DismissedAt == null && r.OptionsJson == target.OptionsJson, ct)) return;
            var now = Now;
            // Release the current version for a single ordinary worker pass. Never take over an active lease.
            if (await db.MetadataMonitors.Where(r => r.Revision == config.Revision && r.Lease == null)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.Due, now), ct) != 1) return;
            await history.Where(r => r.Version == target.Version).ExecuteUpdateAsync(set => set
                .SetProperty(r => r.RetryAt, now).SetProperty(r => r.OptionsJson, (string?)null), ct);
            queued = true;
        }, token);
        return queued;
    }

    public async Task<bool> DismissAsync(Guid reviewId, bool dismissed, bool showNsfw, CancellationToken token) {
        if (!user.IsAdmin) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var target = await Held(reviewId, showNsfw).AsNoTracking().SingleOrDefaultAsync(token);
        if (target == null) return false;
        var changed = false;
        await lifecycle.ExecuteAsync(target.EntityId, async ct => {
            DateTimeOffset? when = dismissed ? Now : null;
            changed = await Held(reviewId, showNsfw).Where(r => (r.DismissedAt == null) == dismissed)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.DismissedAt, when), ct) == 1;
        }, token);
        return changed;
    }

    public async Task<MetadataPreview?> SelectAsync(Guid reviewId, MetadataSelection selection, bool showNsfw, CancellationToken token) {
        if (!user.IsAdmin) return null;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var target = await Held(reviewId, showNsfw).AsNoTracking().SingleOrDefaultAsync(r => r.DismissedAt == null, token);
        if (target == null || Options(target.OptionsJson).SingleOrDefault(o => o.Summary.Id == selection.OptionId) is not { } option
            || option.Summary.Conflict) return null;
        var config = await Active().AsNoTracking().SingleOrDefaultAsync(r => r.UserId == user.UserId, token);
        if (config == null || !(await access.ReadAsync(token)).UpgradeReady) return null;
        var lease = new MetadataLease(Guid.Empty, config.UserId, showNsfw && config.IncludeNsfw, Decode(config.Coverage & target.Coverage));
        var entity = await Gaps(lease).AsNoTracking().SingleOrDefaultAsync(e => e.Id == target.EntityId && e.UpdatedAt == target.Version, token);
        if (entity == null || !(await eligibility.EvaluateAsync(entity.Id, token)).IsEligible) return null;
        var plan = new FillPlan();
        if (option.CollectionId == null && !await LookupHeldAsync(lease, entity, target, option, plan, token)) return null;
        MetadataPreview? result = null;
        MetadataReviewRow? saved = null;
        try {
            await lifecycle.ExecuteManyAsync(option.CollectionId is { } cid ? [entity.Id, cid] : [entity.Id], async ct => {
                db.ChangeTracker.Clear();
                var row = await Held(reviewId, lease.IncludeNsfw).SingleOrDefaultAsync(r => r.DismissedAt == null, ct);
                var current = await Gaps(lease).SingleOrDefaultAsync(e => e.Id == entity.Id && e.UpdatedAt == target.Version, ct);
                if (current == null || row == null || row.OptionsJson != target.OptionsJson || !await SameVideoAsync(row, lease.IncludeNsfw, ct)
                    || !(await eligibility.EvaluateAsync(entity.Id, ct)).IsEligible
                    || !await Active().AnyAsync(r => r.Revision == config.Revision, ct)) return;
                if (option.CollectionId is { } collection) {
                    if (lease.Coverage.Collections) result = await SelectCollectionAsync(current, collection, option.Summary, row, selection, ct);
                    return;
                }
                saved = row;
                row.Match = target.Match;
                row.Description = target.Description;
                row.Classification = target.Classification;
                row.Reason = option.ImageHash != null
                    ? $"{target.Reason} Artwork confirmed in review. {option.Summary.Evidence}."
                    : $"Confirmed in review. {option.Summary.Evidence}.";
                result = await SaveReviewAsync(current, row, plan, ct, selection);
            }, token);
        } catch {
            if (saved != null && Additions.Read(saved).Image is { } image && !await db.EntityFiles.AsNoTracking()
                .AnyAsync(f => f.Id == image.Id, CancellationToken.None)) artwork?.Remove(entity.Id, image.Id);
            throw;
        } finally {
            db.ChangeTracker.Clear();
        }
        if (result != null && selection.Revision != null && saved != null && Additions.Read(saved).Image != null && thumbnails != null)
            await thumbnails.EnsureAsync(entity.Id, token);
        return result;
    }

    private async Task<bool> LookupHeldAsync(MetadataLease lease, EntityRow entity, MetadataReviewRow review, StoredOption option,
        FillPlan plan, CancellationToken token) {
        if (option.Ids == null || review.Provider == null || option.ImageHash != null && !lease.Coverage.Artwork) return false;
        var config = await settings.GetAutoIdentifySettingsAsync(token);
        var allowed = (await plugins.ListProvidersAsync(entity.KindCode, token)).Where(p => p.Enabled && p.Installed
            && p.MissingAuthKeys.Count == 0 && (!p.IsNsfw || entity.IsNsfw && lease.IncludeNsfw)).ToArray();
        if (!AutoIdentifyProviderSelection.Select(config.Providers, allowed, entity.KindCode,
            await settings.GetIdentifyProviderSettingsAsync(token), _ => true).Contains(review.Provider)) return false;
        var facts = await FactsAsync(entity, lease.IncludeNsfw, token);
        if (entity.ParentEntityId != null && facts.Parent == null) return false;
        using var slot = gate?.TryEnterBackground();
        if (gate != null && slot == null) return false;
        var response = await plugins.IdentifyAsync(entity.Id, review.Provider, option.Ids.Count == 0 ? null : new IdentifyQuery(null, null, option.Ids),
            null, !lease.IncludeNsfw, token, cascadeChildren: false, hydrateRelationships: false);
        if (!response.Ok || response.Result is not { Patch: { } patch } proposal
            || proposal.TargetKind != EntityKindRegistry.Require(entity.KindCode) || proposal.TargetEntityId is { } id && id != entity.Id
            || (patch.Flags?.IsNsfw == true || ContentClassificationNsfwPolicy.IsMature(patch.Classification)) && !entity.IsNsfw
            || patch.RetiredExternalIds is { Count: > 0 }
            || (option.Ids.Count == 0 ? option.ImageHash == null || review.Match == null || patch.Title != review.Match
                : !option.Ids.Any(p => patch.ExternalIds.GetValueOrDefault(p.Key) == p.Value))
            || option.Ids.Any(p => patch.ExternalIds.TryGetValue(p.Key, out var value) && value != p.Value)) return false;
        var candidate = Candidate(proposal);
        var numbers = EntityMetadataPositionRules.Normalize(patch);
        if (MetadataMatch.Evaluate(facts, candidate).Conflict
            || option.Summary.Year.HasValue && candidate.Year.HasValue && option.Summary.Year != candidate.Year
            || facts.IsEpisode && (facts.Parent == null || facts.Season is not > 0 || facts.Episode is not > 0
                || facts.Season != numbers.GetValueOrDefault(EntityPositionCodes.Season)
                || facts.Episode != numbers.GetValueOrDefault(EntityPositionCodes.Episode))) return false;
        review.Match = Value(patch.Title, 300) ?? option.Summary.Title;
        if (option.ImageHash is { } hash) {
            if (artwork == null) return false;
            var ranked = await artwork.RankAsync(proposal.TargetKind, proposal.Images, token);
            plan.Image = ranked.SingleOrDefault(image => image.Hash == hash);
            return plan.Image != null;
        }
        review.Description = Value(patch.Description, 16000);
        review.Classification = Value(patch.Classification, 64);
        await PreparePlanAsync(lease, entity, review, plan, proposal, facts, numbers, token, manual: true);
        return true;
    }

    private async Task<MetadataPreview?> SelectCollectionAsync(EntityRow entity, Guid id, MetadataOption option,
        MetadataReviewRow row, MetadataSelection selection, CancellationToken token) {
        if (row.CollectionOwnerId != user.UserId || !Collection.CanContain(EntityKindRegistry.Require(entity.KindCode))) return null;
        var collection = await PrivateCollections(entity).SingleOrDefaultAsync(c => c.Id == id && c.Title == option.Title, token);
        if (collection == null || await db.CollectionItemDetails.AnyAsync(i => i.CollectionEntityId == id && i.ItemEntityId == entity.Id, token)) return null;
        var order = await db.CollectionItemDetails.Where(i => i.CollectionEntityId == id).MaxAsync(i => (int?)i.SortOrder, token) ?? -1;
        var item = new CollectionItemDetailRow { Id = Guid.NewGuid(), CollectionEntityId = id, ItemEntityId = entity.Id,
            Source = CollectionItemSource.Manual, SortOrder = checked(order + 1), AddedAt = Now };
        var additions = new Additions(new(), [], null, null, Membership: new(id, item.Id, collection.Title, item.SortOrder));
        var preview = Preview(row, selection, additions, new());
        if (selection.Revision == null) return preview;
        if (preview == null || preview.Revision != selection.Revision) return null;
        db.CollectionItemDetails.Add(item);
        collection.UpdatedAt = row.At = item.AddedAt;
        row.OptionsJson = null;
        row.AdditionsJson = additions.Serialize();
        row.Reason = $"Added after review. {option.Evidence}";
        await db.SaveChangesAsync(token);
        return preview;
    }
}
