using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Jobs.Ports;
using Prismedia.Application.Entities;
using Prismedia.Application.Jobs.Handlers;
using Prismedia.Application.Plugins;
using Prismedia.Application.Security;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Plugins;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Library-wide opt-in. Provider I/O is outside the short entity lease that commits values and history together.</summary>
internal sealed partial class EfMetadataMonitor(PrismediaDbContext db, TimeProvider clock, ICurrentUserContext user,
    EfEntityLibraryVisibilityFilter visibility, IEntityLifecycleMutationLease lifecycle, IAssistantAvailability access,
    IAssistantModelResolver models, IIdentifyTargetEligibilityService eligibility, IIdentifyProviderService plugins,
    SettingsService settings, AutoIdentifyConcurrencyGate? gate = null, IPluginIdentityRouter? router = null,
    MonitorArtwork? artwork = null, IGridThumbnailService? thumbnails = null) : IMetadataMonitor {
    private const int DailyLimit = 25, PageSize = 20;
    private static readonly JobType[] Priority = [JobType.AutoIdentify, JobType.BulkIdentify, JobType.IdentifySearch,
        JobType.IdentifyApply, JobType.IdentifyCascade, JobType.IdentifyProviderCall, JobType.ImportMetadata,
        JobType.ScanLibrary, JobType.ScanBook, JobType.ScanGallery, JobType.ScanAudio, JobType.ScanComic, JobType.AcquisitionImport];
    private static readonly string[] Kinds = EntityKindRegistry.All.Where(kind => kind.Category == EntityKindCategory.Media
        && kind.Identification.AllowsProviderMetadata && kind.Navigation != null).Select(kind => kind.Code).ToArray();
    private DateTimeOffset Now => clock.GetUtcNow();
    private DateTimeOffset Today => new(Now.UtcDateTime.Date, TimeSpan.Zero);

    private IQueryable<EntityRow> Visible(bool show) => visibility.ApplyCatalogNsfwVisibility(
        visibility.ApplyCurrentUserVisibility(db.Entities.Where(row => !row.IsLibraryArchived && row.LifecycleClaimKind == null)),
        !show || !user.AllowNsfw);

    private IQueryable<MetadataMonitorRow> Active() => db.MetadataMonitors.Where(row => row.Enabled && !db.DisabledAi().Any()
        && db.Users.Any(admin => admin.Id == row.UserId && admin.Enabled && admin.Role == UserRole.Admin && (!row.IncludeNsfw || admin.AllowNsfw))
        && !db.JobRuns.Any(job => Priority.Contains(job.Type) && (job.Status == JobRunStatus.Queued || job.Status == JobRunStatus.Running)));

    private IQueryable<MetadataMonitorRow> Current(MetadataLease lease) =>
        Active().Where(row => row.Lease == lease.Id && row.UserId == user.UserId && row.Due > Now);

    public async Task<MetadataMonitorView> ReadAsync(bool showNsfw, int offset, bool changesOnly, CancellationToken token) {
        if (!user.IsAdmin) throw new UnauthorizedAccessException();
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var config = await db.MetadataMonitors.AsNoTracking().SingleOrDefaultAsync(token);
        var history = await (from review in db.MetadataReviews.AsNoTracking()
            join entity in Visible(showNsfw) on review.EntityId equals entity.Id
            where !changesOnly || review.Description != null || review.Classification != null || review.AdditionsJson != null
            orderby review.At descending, review.Id descending
            select new { Review = review, entity.KindCode, entity.Title })
            .Skip(Math.Max(0, offset)).Take(PageSize + 1).ToArrayAsync(token);
        var receipts = history.ToDictionary(h => h.Review.Id, h => Additions.Read(h.Review));
        var images = receipts.Values.Select(item => item.Image?.Id).OfType<Guid>().ToArray();
        var live = images.Length == 0 ? new Dictionary<Guid, EntityFileRow>() : await db.EntityFiles.AsNoTracking()
            .Where(f => images.Contains(f.Id)).ToDictionaryAsync(f => f.Id, token);
        return new(config?.Enabled == true, config?.IncludeNsfw == true, config?.Status,
            config?.Day == Today ? config.Calls : 0, DailyLimit, history.Take(PageSize).Select(item => {
                var r = item.Review;
                var receipt = receipts[r.Id];
                var preview = r.UndoneAt == null && receipt.Image is { } image && live.TryGetValue(image.Id, out var file)
                    && file.EntityId == r.EntityId && file.UpdatedAt == r.At && file.Path == MonitorArtwork.Url(r.EntityId, image.Id)
                    ? file.Path : null;
                return new MetadataReview(r.Id, r.EntityId, EntityKindRegistry.Require(item.KindCode), item.Title, r.At,
                    r.Provider, r.Model, r.Match, r.Reason, r.Description, r.Classification, r.SentExcerpts, r.UndoneAt, receipt.Display(), preview);
            }).ToArray(), history.Length > PageSize, Decode(config?.Coverage ?? 0));
    }

    public async Task<bool> ConfigureAsync(MetadataMonitorRequest request, CancellationToken token) {
        if (!user.IsAdmin || request.Enabled && (!user.AllowNsfw && request.IncludeNsfw || !(await access.ReadAsync(token)).UpgradeReady)) return false;
        var row = await db.MetadataMonitors.SingleOrDefaultAsync(token);
        if (row == null) db.MetadataMonitors.Add(row = new());
        row.Revision = Guid.NewGuid();
        row.UserId = user.UserId;
        row.Enabled = request.Enabled;
        if (request.Enabled) row.Coverage = Encode(request.Coverage ?? new());
        row.IncludeNsfw = request.Enabled && request.IncludeNsfw;
        row.Due = Now;
        row.Lease = null;
        row.Status = row.Enabled ? "Waiting for scans and Identify jobs to finish." : "Off";
        try { await db.SaveChangesAsync(token); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }

    public async Task<MetadataLease?> ClaimAsync(CancellationToken token) {
        var now = Now;
        var due = Active().AsNoTracking().Where(row => row.Due <= now);
        var config = await due.SingleOrDefaultAsync(token);
        if (config == null) return null;
        var id = Guid.NewGuid();
        var claimed = await due.Where(row => row.Revision == config.Revision).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.Lease, id).SetProperty(row => row.Due, now.AddMinutes(3))
            .SetProperty(row => row.Status, "Checking the library…"), token);
        return claimed == 1 ? new(id, config.UserId, config.IncludeNsfw, Decode(config.Coverage)) : null;
    }

    private Task<int> Finish(MetadataLease lease, string status, DateTimeOffset due, CancellationToken token) =>
        db.MetadataMonitors.Where(row => row.Lease == lease.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.Lease, (Guid?)null)
            .SetProperty(row => row.Status, status).SetProperty(row => row.Due, due), token);

    private IQueryable<EntityRow> Gaps(MetadataLease lease) {
        var fields = db.EntityMetadataFields;
        var scope = lease.Coverage;
        return Visible(lease.IncludeNsfw).Where(row => Kinds.Contains(row.KindCode) && !row.IsWanted
            && !db.IdentifyQueueItems.Any(item => item.EntityId == row.Id && item.State != IdentifyQueueState.Done && item.State != IdentifyQueueState.Error)
            && ((!db.EntityDescriptions.Any(d => d.EntityId == row.Id) && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.Description))
             || (!db.EntityClassifications.Any(d => d.EntityId == row.Id) && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.Classification))
             || scope.Dates && !db.EntityDates.Any(d => d.EntityId == row.Id && ReleaseDates.Contains(d.Code))
                && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.Dates)
             || scope.Credits && CreditOwners.Contains(row.KindCode)
                && !db.EntityRelationshipLinks.Any(l => l.EntityId == row.Id && CreditCodes.Contains(l.RelationshipCode))
                && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.Credits)
             || scope.Artwork && !db.EntityFiles.Any(file => file.EntityId == row.Id && Covers.Contains(file.Role))
                && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.Images)
             || scope.EpisodeIds && row.KindCode == EpisodeKind && !db.EntityExternalIds.Any(ext => ext.EntityId == row.Id)
                && !fields.Any(f => f.EntityId == row.Id && f.Field == MetadataPatchField.ExternalIds)));
    }

    public async Task ReviewAsync(MetadataLease lease, CancellationToken token) {
        if (!user.IsAdmin || !await Current(lease).AnyAsync(token)) return;
        if (!(await access.ReadAsync(token)).UpgradeReady) {
            await Finish(lease, "Waiting for a background model with metadata access.", Now.AddMinutes(2), token);
            return;
        }
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var now = Now;
        var config = await settings.GetAutoIdentifySettingsAsync(token);
        var installed = (await plugins.ListProvidersAsync(null, token)).Where(p => p.Installed && p.Enabled
            && p.MissingAuthKeys.Count == 0 && (!p.IsNsfw || lease.IncludeNsfw)
            && (config.Providers.Count == 0 || config.Providers.Contains(p.Id, StringComparer.OrdinalIgnoreCase))).ToArray();
        var supported = Kinds.Where(kind => installed.Any(plugin =>
            plugin.Supports.Any(support => PluginEntityKindCompatibility.SupportsKind(support, kind)))).ToArray();
        if (supported.Length == 0) {
            await Finish(lease, "Waiting for a configured Identify plugin.", now.AddMinutes(5), token);
            return;
        }
        var scope = Encode(lease.Coverage);
        var candidates = await Gaps(lease).AsNoTracking().Where(e => supported.Contains(e.KindCode))
            .Where(entity => !db.MetadataReviews.Any(r => r.EntityId == entity.Id && (r.UndoneAt != null ||
                (r.Coverage & scope) == scope && r.Version >= entity.UpdatedAt && (r.RetryAt == null || r.RetryAt > now)
                && !db.SubtitleCueIndexes.Any(index => index.EntityId == entity.Id && index.IndexedAt > r.At && index.CueCount > 0))))
            .OrderByDescending(entity => entity.AutoIdentifyAttempts).ThenBy(entity => entity.UpdatedAt).ThenBy(entity => entity.Id)
            .Take(40).ToArrayAsync(token);
        if (candidates.Length == 0) {
            await Finish(lease, "Caught up. Waiting for catalog changes.", now.AddMinutes(5), token);
            return;
        }
        var eligible = await eligibility.EvaluateManyAsync(candidates.Select(e => e.Id).ToArray(), token);
        var entity = candidates.FirstOrDefault(e => eligible[e.Id].IsEligible);
        if (entity == null) {
            foreach (var item in candidates) db.MetadataReviews.Add(new() { Id = Guid.NewGuid(), EntityId = item.Id, At = now,
                Version = item.UpdatedAt, Coverage = scope, Reason = "Waiting for source media.", RetryAt = now.AddDays(7) });
            await db.SaveChangesAsync(token);
            await Finish(lease, "Checking remaining items.", Now, token);
            return;
        }
        var review = new MetadataReviewRow { Id = Guid.NewGuid(), EntityId = entity.Id, At = now, Version = entity.UpdatedAt, Coverage = scope };
        var plan = new FillPlan();
        try {
            await MatchAsync(lease, entity, review, plan, token);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            plan = new();
            review.Reason = "Lookup failed. Will retry tomorrow.";
            review.Match = null;
            review.RetryAt = Now.AddDays(1);
            review.Description = review.Classification = null;
        }
        if (review.Reason.Length == 0) return;
        db.ChangeTracker.Clear();
        try {
            await lifecycle.ExecuteAsync(entity.Id, async ct => {
                var current = await Gaps(lease).SingleOrDefaultAsync(e => e.Id == entity.Id && e.UpdatedAt == entity.UpdatedAt, ct);
                if (current == null || !(await eligibility.EvaluateAsync(entity.Id, ct)).IsEligible
                    || !(await access.ReadAsync(ct)).UpgradeReady
                    || await Current(lease).ExecuteUpdateAsync(set => set.SetProperty(r => r.Lease, (Guid?)null)
                        .SetProperty(r => r.Due, Now).SetProperty(r => r.Status, "Checking remaining items."), ct) != 1) return;
                await SaveReviewAsync(current, review, plan, ct);
            }, token);
        } catch {
            // A failed commit can be indeterminate. Only discard files proven unpublished.
            if (Additions.Read(review).Image is { } image && !await db.EntityFiles.AsNoTracking()
                .AnyAsync(f => f.Id == image.Id, CancellationToken.None)) artwork?.Remove(entity.Id, image.Id);
            throw;
        }
        if (review.AdditionsJson != null && Additions.Read(review).Image != null && thumbnails != null)
            await thumbnails.EnsureAsync(entity.Id, token);
    }

    private async Task SaveReviewAsync(EntityRow entity, MetadataReviewRow review, FillPlan plan, CancellationToken token) {
        var id = entity.Id;
        var now = Now;
        if (plan.Episode != null && !await EpisodeAvailableAsync(entity, plan, token)) {
            review.Reason = "Episode identity is in use or the numbering changed. Review in Identify.";
            review.Description = review.Classification = null;
            plan = new();
        }
        var offered = review.Description != null || review.Classification != null;
        var existing = await db.EntityMetadataFields.Where(f => f.EntityId == id).Select(f => f.Field).ToListAsync(token);
        if (existing.Contains(MetadataPatchField.Description) || await db.EntityDescriptions.AnyAsync(d => d.EntityId == id, token))
            review.Description = null;
        if (existing.Contains(MetadataPatchField.Classification) || await db.EntityClassifications.AnyAsync(d => d.EntityId == id, token))
            review.Classification = null;
        var additions = await ApplyPlanAsync(entity, plan, existing, now, token);
        if (additions.Credits.Length > 0) AddEvidence(MetadataPatchField.Credits);
        if (additions.Any) {
            entity.UpdatedAt = now;
            review.AdditionsJson = additions.Serialize();
        } else if (review.Description == null && review.Classification == null && (offered || plan.Matched)) {
            review.Reason += " No eligible missing fields to fill.";
        }
        if (review.Description != null) {
            AddEvidence(MetadataPatchField.Description);
            db.EntityDescriptions.Add(new() { EntityId = id, Value = review.Description, UpdatedAt = now });
        }
        if (review.Classification != null) {
            AddEvidence(MetadataPatchField.Classification);
            db.EntityClassifications.Add(new() { EntityId = id, Value = review.Classification, System = EntityClassificationRow.PluginSystem, UpdatedAt = now });
        }
        review.Version = entity.UpdatedAt;
        review.At = now;
        db.MetadataReviews.Add(review);
        await db.SaveChangesAsync(token);

        void AddEvidence(MetadataPatchField field) {
            var evidence = new EntityMetadataFieldRow { EntityId = id, Field = field };
            evidence.Apply(MetadataFieldEvidence.Unknown.WrittenByProvider(review.Provider!, null, now));
            db.EntityMetadataFields.Add(evidence);
            entity.UpdatedAt = now;
        }
    }

    public async Task<bool> UndoAsync(Guid reviewId, bool showNsfw, CancellationToken token) {
        if (!user.IsAdmin) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var id = await db.MetadataReviews.Where(row => row.Id == reviewId).Select(row => row.EntityId).SingleOrDefaultAsync(token);
        if (id == Guid.Empty) return false;
        var undone = false;
        SavedImage? removed = null;
        await lifecycle.ExecuteAsync(id, async ct => {
            // A reused scope can still track the original values after a concurrent edit.
            db.ChangeTracker.Clear();
            var row = await db.MetadataReviews.SingleOrDefaultAsync(r => r.Id == reviewId && r.UndoneAt == null, ct);
            var entity = await Visible(showNsfw).SingleOrDefaultAsync(e => e.Id == id, ct);
            if (row == null || entity == null || row.Description == null && row.Classification == null && row.AdditionsJson == null) return;
            var fields = await db.EntityMetadataFields.Where(f => f.EntityId == id && f.ProviderId == row.Provider && f.Revision == 1
                && f.ObservedAt == row.At && !f.IsLocked && !f.IsCleared && f.Origin == MetadataValueOrigin.Provider).ToDictionaryAsync(f => f.Field, ct);
            var description = await db.EntityDescriptions.FindAsync([id], ct);
            var classification = await db.EntityClassifications.FindAsync([id], ct);
            if (row.Description != null && (description?.Value != row.Description || description.UpdatedAt != row.At
                || !fields.ContainsKey(MetadataPatchField.Description))) return;
            if (row.Classification != null && (classification?.Value != row.Classification || classification.UpdatedAt != row.At
                || !fields.ContainsKey(MetadataPatchField.Classification))) return;
            var additions = Additions.Read(row);
            if (additions.Credits.Length > 0 && !fields.ContainsKey(MetadataPatchField.Credits)) return;
            if (!await RevertPlanAsync(row, additions, ct)) return;
            removed = additions.Image;
            if (additions.Credits.Length > 0) db.EntityMetadataFields.Remove(fields[MetadataPatchField.Credits]);
            if (row.Description != null) {
                db.EntityDescriptions.Remove(description!);
                db.EntityMetadataFields.Remove(fields[MetadataPatchField.Description]);
            }
            if (row.Classification != null) {
                db.EntityClassifications.Remove(classification!);
                db.EntityMetadataFields.Remove(fields[MetadataPatchField.Classification]);
            }
            row.UndoneAt = entity.UpdatedAt = Now;
            await db.SaveChangesAsync(ct);
            undone = true;
        }, token);
        if (undone && removed != null) {
            artwork?.Remove(id, removed.Id);
            if (thumbnails != null) await thumbnails.EnsureAsync(id, token);
        }
        return undone;
    }
}
