using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Maintains one durable plan per series. Worker reads never inherit the API's user scope.</summary>
public sealed class EfSeriesOptimizationStore(PrismediaDbContext db, TimeProvider clock, ICurrentUserContext user,
    EfEntityLibraryVisibilityFilter visibility) : ISeriesOptimizationStore {
    private static SeriesOptimizationRequest Preferences(SeriesOptimizationRow row) =>
        JsonSerializer.Deserialize<SeriesOptimizationRequest>(row.PreferencesJson)!;

    /// <inheritdoc />
    public async Task<IReadOnlyList<SeriesOptimizationView>> ListAsync(Guid? id, bool hideNsfw, CancellationToken token) {
        if (!user.IsAdmin) return [];
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var visible = visibility.ApplyCatalogNsfwVisibility(visibility.ApplyCurrentUserVisibility(db.Entities.AsNoTracking()
            .Where(item => !item.IsLibraryArchived && item.LifecycleClaimKind == null)), hideNsfw);
        var titles = await visible.Where(item => item.KindCode == EntityKind.VideoSeries.ToCode()
            && (id != null ? item.Id == id : db.SeriesOptimizations.Any(plan => plan.SeriesId == item.Id)))
            .OrderBy(item => item.Title).Select(item => new { item.Id, item.Title }).ToArrayAsync(token);
        var ids = titles.Select(item => item.Id).ToArray();
        var plans = await db.SeriesOptimizations.AsNoTracking().Where(row => ids.Contains(row.SeriesId)).ToDictionaryAsync(row => row.SeriesId, token);
        SeriesOptimizationEventRow[] events = id is null ? [] : await db.SeriesOptimizationEvents.AsNoTracking()
            .Where(row => row.SeriesId == id && ids.Contains(row.SeriesId)).OrderByDescending(row => row.At).Take(15).ToArrayAsync(token);
        var changes = await (from row in db.EpisodeUpgrades.AsNoTracking()
            join episode in visible on row.EpisodeId equals episode.Id
            where ids.Contains(row.SeriesId)
            orderby row.CreatedAt descending
            select new { Row = row, Status = db.Acquisitions.Where(child => child.Id == row.ChildId)
                .Select(child => (AcquisitionStatus?)child.Status).FirstOrDefault() }).ToArrayAsync(token);
        var now = clock.GetUtcNow();
        return titles.Select(title => {
            var plan = plans.GetValueOrDefault(title.Id);
            var restricted = plan is not null && (!plan.HideNsfw && hideNsfw || plan.UserId != user.UserId);
            var preferences = plan is null ? null : Preferences(plan);
            if (restricted && preferences is not null)
                preferences = preferences with { Tips = null, RequireReleaseText = null, ExcludeReleaseText = null, ShowNsfw = false };
            var history = events.Where(item => !restricted && item.SeriesId == title.Id).OrderByDescending(item => item.At)
                .Select(item => new SeriesOptimizationEvent(item.Id, item.At, item.Description,
                    item.ReportJson is null ? null : JsonSerializer.Deserialize<SeriesOptimizationReport>(item.ReportJson))).ToArray();
            var items = changes.Where(item => item.Row.SeriesId == title.Id).Select(item => {
                var row = item.Row;
                var receipt = row.ReceiptJson is null ? null : EpisodeRecovery.Read(row);
                var deadline = row.InstalledAt?.AddDays(EpisodeRecovery.RetentionDays);
                return new EpisodeUpgradeView(row.ChildId, row.EpisodeId, row.Title, row.Release, row.CreatedAt,
                    row.InstalledAt, row.RestoredAt, row.RestoredAt is null && deadline > now ? deadline : null,
                    item.Status?.ToCode(), receipt?.Quality, receipt?.Review, EpisodeRecovery.CanCompare(row, receipt, now));
            }).ToArray();
            return new SeriesOptimizationView(title.Id, title.Title, preferences,
                plan?.LeaseUntil > now, plan?.Resting == true, plan is { Enabled: true, Resting: false } ? plan.NextCheck : null, history, items);
        }).ToArray();
    }

    /// <inheritdoc />
    public async Task<bool> ConfigureAsync(Guid id, SeriesOptimizationRequest preferences, CancellationToken token) {
        if (!user.IsAdmin || preferences.Enabled && await db.DisabledAi().AnyAsync(token)) return false;
        var row = await db.SeriesOptimizations.SingleOrDefaultAsync(item => item.SeriesId == id, token);
        if (row is null) {
            if (!preferences.Enabled) return false;
            row = new() { SeriesId = id, UserId = user.UserId };
            db.SeriesOptimizations.Add(row);
        } else if (row.UserId != user.UserId) return false;
        row.UserId = user.UserId;
        row.Revision = Guid.NewGuid();
        row.PreferencesJson = JsonSerializer.Serialize(preferences);
        row.HideNsfw = !user.AllowNsfw || !preferences.ShowNsfw;
        row.Enabled = preferences.Enabled;
        row.NextCheck = clock.GetUtcNow();
        row.Resting = false;
        row.KnownEpisodes = [];
        row.Cursor = null;
        row.LeaseId = null;
        row.LeaseUntil = null;
        AddEvent(row, row.Enabled ? "Monitoring approved. First check queued." : "Monitoring paused.", null);
        try { await db.SaveChangesAsync(token); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }

    /// <inheritdoc />
    public async Task<bool> CheckNowAsync(Guid id, bool hideNsfw, CancellationToken token) {
        if (!user.IsAdmin) return false;
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var visible = visibility.ApplyCatalogNsfwVisibility(visibility.ApplyCurrentUserVisibility(db.Entities
            .Where(e => e.Id == id && !e.IsLibraryArchived && e.LifecycleClaimKind == null)), hideNsfw || !user.AllowNsfw);
        var now = clock.GetUtcNow();
        // Resume an unfinished pass at its cursor. An explicit check of a resting plan starts a new pass.
        return await db.SeriesOptimizations.Where(r => r.SeriesId == id && r.Enabled && r.UserId == user.UserId
                && (r.HideNsfw || !hideNsfw && user.AllowNsfw) && !db.DisabledAi().Any() && visible.Any()
                && (r.LeaseUntil == null || r.LeaseUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.NextCheck, now)
                .SetProperty(r => r.KnownEpisodes, r => r.Resting ? Array.Empty<Guid>() : r.KnownEpisodes)
                .SetProperty(r => r.Resting, false), token) == 1;
    }

    /// <inheritdoc />
    public async Task<SeriesReviewClaim?> ClaimAsync(CancellationToken token) {
        var now = clock.GetUtcNow();
        // Dormant plans do not run a review just to poll. Use the parent index to detect new catalog IDs.
        var episodes = db.Entities.Where(item => item.KindCode == EntityKind.VideoEpisode.ToCode()
            && !item.IsLibraryArchived && item.LifecycleClaimKind == null);
        var disabled = db.DisabledAi();
        var due = db.SeriesOptimizations.AsNoTracking().Where(row => !disabled.Any() && row.Enabled && row.NextCheck <= now
            && (row.LeaseUntil == null || row.LeaseUntil <= now)
            && (!row.Resting || episodes.Any(item => !row.KnownEpisodes.Contains(item.Id)
                && (item.ParentEntityId == row.SeriesId || db.Entities.Any(season => season.Id == item.ParentEntityId
                    && season.ParentEntityId == row.SeriesId && season.KindCode == EntityKind.VideoSeason.ToCode())))));
        var row = await due.OrderBy(item => item.NextCheck).FirstOrDefaultAsync(token);
        if (row is null) return null;
        var lease = Guid.NewGuid();
        if (await due.Where(item => item.SeriesId == row.SeriesId && item.Revision == row.Revision)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.LeaseId, lease)
                .SetProperty(item => item.LeaseUntil, now.AddMinutes(10)), token) != 1) return null;
        return new(row.SeriesId, row.UserId, row.Revision, lease, row.HideNsfw, Preferences(row), row.Cursor, row.Resting, row.KnownEpisodes);
    }

    /// <inheritdoc />
    public Task<bool> CurrentAsync(SeriesReviewClaim claim, CancellationToken token) =>
        db.SeriesOptimizations.AsNoTracking().AnyAsync(item => !db.DisabledAi().Any() && item.SeriesId == claim.SeriesId && item.Enabled
            && item.Revision == claim.Revision && item.LeaseId == claim.Lease && item.LeaseUntil > clock.GetUtcNow()
            && db.Users.Any(account => account.Id == item.UserId && account.Enabled && account.Role == UserRole.Admin
                && (item.HideNsfw || account.AllowNsfw)), token);

    /// <inheritdoc />
    public async Task FinishAsync(SeriesReviewClaim claim, SeriesReviewResult result, CancellationToken token) {
        var row = await db.SeriesOptimizations.SingleOrDefaultAsync(item => item.SeriesId == claim.SeriesId
            && item.Revision == claim.Revision && item.LeaseId == claim.Lease, token);
        if (row is null) return;
        row.LeaseId = null;
        row.LeaseUntil = null;
        row.Cursor = result.Cursor ?? row.Cursor;
        row.Resting = result.Completed != null;
        row.KnownEpisodes = result.Completed ?? (claim.Preferences.Automatic
            ? result.Reviewed is Guid id ? [.. claim.KnownEpisodes, id] : claim.KnownEpisodes
            : []);
        row.NextCheck = clock.GetUtcNow().AddMinutes(result.ContinueSoon ? 15 : row.Resting ? 60 : 1440);
        if (result.Description.Length > 0) AddEvent(row, result.Description, result.Report);
        await db.SaveChangesAsync(token);
        await db.SeriesOptimizationEvents.Where(item => item.SeriesId == row.SeriesId
            && item.At < clock.GetUtcNow().AddDays(-30) && item.ReportJson != null)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ReportJson, (string?)null), token);
    }

    private void AddEvent(SeriesOptimizationRow row, string description, SeriesOptimizationReport? report) =>
        db.SeriesOptimizationEvents.Add(new() { Id = Guid.NewGuid(), SeriesId = row.SeriesId, UserId = row.UserId,
            At = clock.GetUtcNow(), Description = description, ReportJson = report is null ? null : JsonSerializer.Serialize(report) });

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, EpisodeState>> InspectAsync(Guid seriesId, Guid[] ids, CancellationToken token) {
        var media = await (from source in db.MediaSources.AsNoTracking()
            join file in db.EntityFiles on source.EntityFileId equals file.Id
            where ids.Contains(source.EntityId) && source.EntityId == file.EntityId && source.Path == file.Path && file.Role == EntityFileRole.Source
            select new { source.Id, source.EntityId, source.Width, source.Height, source.VideoCodec, source.FrameRate,
                source.DurationSeconds, source.BitRate }).ToArrayAsync(token);
        var sourceIds = media.Select(item => item.Id).ToArray();
        var streams = (await db.MediaStreams.AsNoTracking().Where(item => sourceIds.Contains(item.MediaSourceId))
            .Select(item => new { item.MediaSourceId, item.EntityId, item.Type, item.BitRate, item.Language, item.Channels, item.IsDefault, item.StreamIndex })
            .ToArrayAsync(token)).ToLookup(item => (item.MediaSourceId, item.EntityId));
        var pending = await db.Acquisitions.Where(item => item.EntityId.HasValue && ids.Contains(item.EntityId.Value)
            && item.Status != AcquisitionStatus.Imported && item.Status != AcquisitionStatus.Cancelled && item.Status != AcquisitionStatus.Failed)
            .Select(item => new { Id = item.EntityId!.Value, Held = item.Status == AcquisitionStatus.ManualImportRequired
                && db.EpisodeUpgrades.Any(change => change.SeriesId == seriesId && change.EpisodeId == item.EntityId
                    && change.ChildId == item.Id && change.InstalledAt == null) }).ToArrayAsync(token);
        // A review hold reserves its own episode. Active transfers and imports still serialize the entire series.
        var busy = pending.Where(item => !item.Held).Select(item => item.Id).ToHashSet();
        var held = pending.Where(item => item.Held).Select(item => item.Id).ToHashSet();
        var parents = await db.Entities.Where(item => ids.Contains(item.Id) && item.ParentEntityId.HasValue)
            .Select(item => new { item.Id, Parent = item.ParentEntityId!.Value }).ToDictionaryAsync(item => item.Id, item => item.Parent, token);
        var scope = ids.Concat(parents.Values).Append(seriesId).Distinct().ToArray();
        var paused = await db.Monitors.Where(row => row.EntityId.HasValue && scope.Contains(row.EntityId.Value)
            && (row.Status == MonitorStatus.Paused || row.Status == MonitorStatus.Stopping || row.Status == MonitorStatus.DeletingFiles))
            .Select(row => row.EntityId!.Value).ToArrayAsync(token);
        var installed = await db.EpisodeUpgrades.Where(row => row.SeriesId == seriesId && row.InstalledAt != null)
            .Select(row => new { row.EpisodeId, row.RestoredAt }).ToArrayAsync(token);
        var restored = installed.Where(item => item.RestoredAt != null).Select(item => item.EpisodeId).ToHashSet();
        var upgraded = installed.Select(item => item.EpisodeId).ToHashSet();
        var lookup = media.ToLookup(item => item.EntityId);
        return ids.ToDictionary(id => id, id => {
            var stream = lookup[id].Count() == 1 ? lookup[id].First() : null;
            EpisodeMediaFacts? facts = null;
            if (stream is not null) {
                var tracks = streams[(stream.Id, id)];
                var audio = tracks.Where(item => item.Type == StreamKind.Audio.ToCode())
                    .OrderByDescending(item => item.IsDefault).ThenBy(item => item.StreamIndex).ToArray();
                var video = tracks.Where(item => item.Type == StreamKind.Video.ToCode()).ToArray();
                var languages = audio.Select(item => ReleaseLanguageDetection.Canonicalize(item.Language ?? string.Empty))
                    .Where(ReleaseLanguageDetection.KnownLanguages.Contains).Distinct().ToArray();
                facts = new(stream.Width, stream.Height, stream.VideoCodec, stream.FrameRate, stream.DurationSeconds,
                    video.Length == 1 ? video[0].BitRate : null, audio.Length, languages, audio.FirstOrDefault()?.Channels, video.Length, stream.BitRate);
            }
            return new EpisodeState(VideoPayloadProfileValidation.ResolutionTier(stream?.Width, stream?.Height),
                stream is null ? null : $"{stream.Width} × {stream.Height} {stream.VideoCodec}", busy.Contains(id), restored.Contains(id), paused.Contains(id) || paused.Contains(seriesId) || paused.Contains(parents.GetValueOrDefault(id)), held.Contains(id), facts, upgraded.Contains(id));
        });
    }
}
