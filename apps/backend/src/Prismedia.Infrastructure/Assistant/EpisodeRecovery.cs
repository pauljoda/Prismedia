using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Application.Entities;
using Prismedia.Application.Files;
using Prismedia.Application.Jobs;
using Prismedia.Application.Jobs.Scanning;
using Prismedia.Application.Security;
using Prismedia.Application.Settings;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>The per-attempt original stays beside the source, outside ordinary recycle-bin pruning.</summary>
public sealed partial class EpisodeRecovery(PrismediaDbContext db, TimeProvider clock, ILibraryFileMutationGuard guard,
    IEntityLifecycleMutationLease lifecycle, VideoScanConcurrencyGate scans, IJobQueueService jobs,
    ICurrentUserContext user, IAssistantSeriesReader reader, EpisodeSceneCheck scenes, SeriesAssessmentService assessment,
    SettingsService? settings = null) : IEpisodeRecovery, IEpisodeEvidence {
    internal const int RetentionDays = 30;
    internal sealed record Receipt(Guid Attempt, Guid SourceId, string Path, string Original, string Installed,
        string? Quality, int Revision, int Score, double Duration, EpisodeMediaReview? Review = null, string? Incoming = null,
        bool CheckAddedSubtitles = false) {
        internal string Backup => OwnedFileReplacementArtifacts.CheckpointBackupPath(Path, Attempt);
        internal string Retired => OwnedFileReplacementArtifacts.CheckpointEvidencePath(Path, Attempt);
    }

    internal static Receipt Read(EpisodeUpgradeRow row) => JsonSerializer.Deserialize<Receipt>(row.ReceiptJson!)!;
    private static async Task<string> HashAsync(string path, CancellationToken token) {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unexpected linked episode file.");
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    private IQueryable<SeriesOptimizationRow> Active(EpisodeUpgradeRow row) =>
        db.SeriesOptimizations.Where(plan => !db.DisabledAi().Any() && plan.SeriesId == row.SeriesId && plan.Revision == row.Revision && plan.Enabled
            && db.Users.Any(account => account.Id == plan.UserId && account.Enabled && account.Role == UserRole.Admin
                && (plan.HideNsfw || account.AllowNsfw)));

    /// <inheritdoc />
    public async Task<string?> PrepareAsync(Guid childId, UpgradeReplaceTarget target, AtomicUpgradeCheckpoint checkpoint,
        MediaUpgradePayloadInspection? inspection, CancellationToken token) {
        var row = await db.EpisodeUpgrades.SingleOrDefaultAsync(item => item.ChildId == childId, token);
        if (row is null) return target.RequireDialogueImprovement ? "The dialogue trial record is missing." : null;
        if (row.RequireDialogueImprovement != target.RequireDialogueImprovement)
            return "The dialogue trial changed. Both copies were preserved.";
        var plan = await Active(row).AsNoTracking().SingleOrDefaultAsync(token);
        if (plan is null || !await StillInSeriesAsync(row, plan.HideNsfw, token) || row.EpisodeId != checkpoint.ParentEntityId || row.ParentId != checkpoint.ParentAcquisitionId
            || target.ParentKind != EntityKind.VideoEpisode || target.ChildManualPick || target.ChildSelectedTitle != row.Release
            || checkpoint.Files.OwnedPath != checkpoint.Files.InstallPath)
            return "The series approval, release or container changed. Both copies were preserved.";
        var preferences = JsonSerializer.Deserialize<SeriesOptimizationRequest>(plan.PreferencesJson)!;
        if (row.RequireDialogueImprovement && (!preferences.Automatic || !await TrialsEnabledAsync(token)))
            return "Dialogue trials are disabled. Both copies were preserved.";
        if (inspection is not { OwnedDurationSeconds: > 0, CandidateDurationSeconds: > 0, OwnedResolutionTier: > 0 }
            || inspection.CandidateResolutionTier < inspection.OwnedResolutionTier
            || !preferences.Automatic && (preferences.TargetHeight is not { } goal
                || inspection.CandidateResolutionTier < goal || inspection.OwnedResolutionTier > goal
                || inspection.OwnedResolutionTier == goal && !await assessment.StillLowBitrateAsync(row.SeriesId, row.EpisodeId, plan.HideNsfw, preferences, token))
            || inspection.OwnedHasSubtitles && !inspection.CandidateHasSubtitles
            || inspection.CandidateAudioLanguages is not { Count: > 0 }
            || Math.Abs(inspection.CandidateDurationSeconds.Value / inspection.OwnedDurationSeconds.Value - 1) > 0.02)
            return "The measured upgrade, runtime, audio or subtitles did not meet the series safeguards.";
        if (row.ReceiptJson is not null && Read(row).Attempt == checkpoint.AttemptId) return null;
        var receipt = new Receipt(checkpoint.AttemptId, checkpoint.SourceFileId, checkpoint.Files.OwnedPath,
            await HashAsync(checkpoint.Files.OwnedPath, token), await HashAsync(checkpoint.Files.IncomingPath, token),
            target.ParentOwnedMediaQuality, target.ParentOwnedMediaRevision, target.ParentOwnedFormatScore, inspection.OwnedDurationSeconds.Value, Incoming: checkpoint.Files.IncomingPath,
            CheckAddedSubtitles: preferences.Automatic && !inspection.OwnedHasSubtitles && inspection.CandidateHasSubtitles);
        row.ReceiptJson = JsonSerializer.Serialize(receipt);
        await db.SaveChangesAsync(token);
        return null;
    }

    /// <inheritdoc />
    public async Task<string?> ReviewMediaAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token) {
        var row = await db.EpisodeUpgrades.SingleOrDefaultAsync(item => item.ChildId == childId, token);
        if (row is null) return null;
        const string stale = "The replacement changed during review. Both copies were retained.";
        if (row.ReceiptJson is null || Read(row).Attempt != checkpoint.AttemptId) return stale;
        var receipt = Read(row);
        if (!await Active(row).AnyAsync(token)) return "AI Upgrade is inactive.";
        var review = await scenes.ReviewAsync(checkpoint.Files.OwnedPath, checkpoint.Files.IncomingPath, receipt.Duration, token,
            receipt.CheckAddedSubtitles, row.RequireDialogueImprovement);
        // Sampling happens outside the lease. Do not overwrite a later attempt's evidence.
        var updated = JsonSerializer.Serialize(receipt with { Review = review });
        var changed = await db.EpisodeUpgrades.Where(item => item.ChildId == childId && item.InstalledAt == null
            && item.ReceiptJson == row.ReceiptJson).ExecuteUpdateAsync(update => update.SetProperty(item => item.ReceiptJson, updated), token);
        await db.Entry(row).ReloadAsync(token);
        if (changed != 1) return stale;
        return review.Passed ? null : review.Summary;
    }

    /// <inheritdoc />
    public async Task<string?> ValidateAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token) {
        var row = await db.EpisodeUpgrades.AsNoTracking().SingleOrDefaultAsync(item => item.ChildId == childId, token);
        if (row is null) return null;
        if (row.ReceiptJson is null || await Active(row).ExecuteUpdateAsync(set => set.SetProperty(item => item.Enabled, true), token) != 1)
            return "The approved plan is no longer active.";
        var receipt = Read(row);
        if (receipt.Review is not { Passed: true }) return receipt.Review?.Summary ?? "Local quality checks have not passed.";
        if (row.RequireDialogueImprovement && !receipt.Review.Checks.Any(check =>
            check.Label == DialogueBalance.ImprovementLabel && check.Passed == true))
            return "The comparison did not establish a dialogue improvement.";
        var unchanged = receipt.Attempt == checkpoint.AttemptId && receipt.SourceId == checkpoint.SourceFileId
            && receipt.Original == await HashAsync(receipt.Path, token)
            && receipt.Installed == await HashAsync(checkpoint.Files.IncomingPath, token);
        if (!unchanged) return "File contents changed during verification. Both copies were preserved.";
        return row.RequireDialogueImprovement && !await TrialsEnabledAsync(token)
            ? "Dialogue trials are disabled. Both copies were preserved." : null;
    }

    private async Task<bool> TrialsEnabledAsync(CancellationToken token) =>
        settings != null && (await UpgradeSignals.ReadAsync(settings, token)).CanTryDialogue;

    /// <inheritdoc />
    public async Task InstalledAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token) {
        var row = await db.EpisodeUpgrades.SingleOrDefaultAsync(item => item.ChildId == childId, token);
        if (row is null) return;
        var receipt = Read(row);
        if (receipt.Attempt != checkpoint.AttemptId || receipt.Original != await HashAsync(receipt.Backup, token)
            || receipt.Installed != await HashAsync(receipt.Path, token) || !await SoleOwnerAsync(row, receipt, token))
            throw new IOException("Replacement evidence did not match the approved episode. Recovery checkpoint retained.");
        row.InstalledAt = clock.GetUtcNow();
        await db.SaveChangesAsync(token);
    }

    private async Task<bool> StillInSeriesAsync(EpisodeUpgradeRow row, bool hideNsfw, CancellationToken token) {
        var visible = db.Entities.Where(item => !item.IsLibraryArchived && item.LifecycleClaimKind == null);
        if (hideNsfw) visible = new EfEntityLibraryVisibilityFilter(db, user).ApplyCatalogNsfwVisibility(visible, true);
        var series = visible.Where(item => item.Id == row.SeriesId && item.KindCode == EntityKind.VideoSeries.ToCode());
        var seasons = visible.Where(item => item.ParentEntityId == row.SeriesId && item.KindCode == EntityKind.VideoSeason.ToCode());
        var episode = await visible.SingleOrDefaultAsync(item => item.Id == row.EpisodeId && item.KindCode == EntityKind.VideoEpisode.ToCode()
            && series.Any() && (item.ParentEntityId == row.SeriesId || seasons.Any(season => season.Id == item.ParentEntityId)), token);
        return episode != null && !await db.Monitors.AnyAsync(monitor =>
            (monitor.EntityId == row.SeriesId || monitor.EntityId == row.EpisodeId || monitor.EntityId == episode.ParentEntityId)
            && (monitor.Status == MonitorStatus.Paused || monitor.Status == MonitorStatus.Stopping || monitor.Status == MonitorStatus.DeletingFiles), token);
    }

    private async Task<bool> SoleOwnerAsync(EpisodeUpgradeRow row, Receipt receipt, CancellationToken token) {
        var owners = await db.EntityFiles.AsNoTracking().Where(item => item.Role == EntityFileRole.Source
            && (item.Path == receipt.Path || item.EntityId == row.EpisodeId)).ToArrayAsync(token);
        return owners.Length == 1 && owners[0].Id == receipt.SourceId && owners[0].EntityId == row.EpisodeId && owners[0].Path == receipt.Path;
    }

    /// <inheritdoc />
    public async Task<bool> RetainAsync(Guid childId, AtomicUpgradeCheckpoint checkpoint, CancellationToken token) {
        var row = await db.EpisodeUpgrades.AsNoTracking().SingleOrDefaultAsync(item => item.ChildId == childId, token);
        if (row is null) return false;
        if (row.InstalledAt != null && row.RestoredAt == null && Read(row).Attempt == checkpoint.AttemptId) {
            await using var protection = await guard.EnterAsync([checkpoint.EvidencePath], token);
            if (File.Exists(checkpoint.EvidencePath) && await HashAsync(checkpoint.EvidencePath, token) == Read(row).Installed)
                File.Delete(checkpoint.EvidencePath);
        }
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> RestoreAsync(Guid seriesId, Guid childId, bool hideNsfw, CancellationToken token) {
        if (!user.IsAdmin) return false;
        var series = await reader.ReadAsync(seriesId, hideNsfw, true, token);
        var original = await db.EpisodeUpgrades.AsNoTracking().SingleOrDefaultAsync(row => row.ChildId == childId && row.SeriesId == seriesId, token);
        if (original is null || series?.Episodes.Any(item => item.Id == original.EpisodeId && item.Sources == 1 && !item.SharedSource) != true) return false;
        await using var scan = await scans.EnterAsync(token);
        var restored = false;
        await lifecycle.ExecuteAsync(original.EpisodeId, async ct => {
            var row = await db.EpisodeUpgrades.SingleAsync(item => item.ChildId == childId, ct);
            if (row.RestoredAt != null || row.ExpiredAt != null || row.InstalledAt is null
                || row.InstalledAt <= clock.GetUtcNow().AddDays(-RetentionDays)) return;
            var receipt = Read(row);
            if (!await SoleOwnerAsync(row, receipt, ct)
                || await db.Acquisitions.AnyAsync(item => item.EntityId == row.EpisodeId
                    && item.Status != AcquisitionStatus.Imported && item.Status != AcquisitionStatus.Cancelled && item.Status != AcquisitionStatus.Failed, ct)) return;
            var parent = await db.Acquisitions.SingleOrDefaultAsync(item => item.Id == row.ParentId && item.EntityId == row.EpisodeId
                && item.FinalSourcePath == receipt.Path, ct);
            if (parent is null) return;
            var staging = OwnedFileReplacementArtifacts.StagedPath(receipt.Path);
            await using var protection = await guard.EnterAsync([receipt.Path, receipt.Backup, receipt.Retired, staging], ct);
            if (!File.Exists(receipt.Path) || !File.Exists(receipt.Backup) || await HashAsync(receipt.Backup, ct) != receipt.Original) return;
            var current = await HashAsync(receipt.Path, ct);
            if (current == receipt.Installed && !File.Exists(receipt.Retired) && !File.Exists(staging)) {
                File.Copy(receipt.Backup, staging, false);
                if (await HashAsync(staging, CancellationToken.None) != receipt.Original
                    || await HashAsync(receipt.Path, CancellationToken.None) != receipt.Installed) {
                    File.Delete(staging);
                    return;
                }
                File.Replace(staging, receipt.Path, receipt.Retired);
            } else if (current != receipt.Original || !File.Exists(receipt.Retired)
                || await HashAsync(receipt.Retired, ct) != receipt.Installed) return;
            // A retry after an interrupted database commit recognizes the exact reversed pair above.
            parent.OwnedMediaQuality = receipt.Quality;
            parent.OwnedMediaRevision = receipt.Revision;
            parent.OwnedFormatScore = receipt.Score;
            row.RestoredAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await jobs.EnqueueAsync(EnqueueJobRequest.ForEntity(JobType.ReconcileEntity, EntityKind.VideoEpisode, row.EpisodeId.ToString(), row.Title), ct);
            restored = true;
        }, token);
        return restored;
    }

    /// <inheritdoc />
    public async Task ExpireAsync(CancellationToken token) {
        var cutoff = clock.GetUtcNow().AddDays(-RetentionDays);
        var rows = await db.EpisodeUpgrades.Where(item => item.InstalledAt <= cutoff && item.ExpiredAt == null)
            .OrderBy(item => item.InstalledAt).Take(50).ToArrayAsync(token);
        foreach (var row in rows) {
            var receipt = Read(row);
            await using var protection = await guard.EnterAsync([receipt.Backup, receipt.Retired], token);
            if (row.RestoredAt is null && File.Exists(receipt.Retired)
                && (!File.Exists(receipt.Path) || await HashAsync(receipt.Path, token) != receipt.Installed)) continue;
            if (File.Exists(receipt.Backup) && await HashAsync(receipt.Backup, token) != receipt.Original) continue;
            if (File.Exists(receipt.Retired) && await HashAsync(receipt.Retired, token) != receipt.Installed) continue;
            File.Delete(receipt.Backup);
            File.Delete(receipt.Retired);
            row.ExpiredAt = clock.GetUtcNow();
            await db.SaveChangesAsync(token);
        }
    }
}
