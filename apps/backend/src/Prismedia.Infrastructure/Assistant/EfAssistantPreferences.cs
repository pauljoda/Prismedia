using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;
using Prismedia.Infrastructure.Security;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Stores deliberate account notes and reports server-local activity without invoking a model.</summary>
internal sealed class EfAssistantPreferences(PrismediaDbContext db, ICurrentUserContext user, ProviderCredentialProtector protector,
    TimeProvider clock, EfEntityLibraryVisibilityFilter visibility) : IAssistantPreferences {
    private const string ChatPurpose = "assistant-chat-memory";
    private const string UpgradePurpose = "assistant-upgrade-memory";
    private Guid Account => user.IsAuthenticated && !user.IsSystem && user.UserId != Guid.Empty ? user.UserId : throw new UnauthorizedAccessException();
    private string? Protect(string? text, string purpose) => string.IsNullOrWhiteSpace(text) ? null : protector.Protect(Account, purpose, text.Trim());
    private string? Reveal(string? value, string purpose) => value == null ? null :
        protector.Unprotect(Account, purpose, value, ProviderCredentialProtector.CurrentVersion);

    public async Task<AssistantPreferences> ReadAsync(CancellationToken token) {
        var id = Account;
        var row = await db.Set<AssistantPreferenceRow>().AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id, token);
        return new(Reveal(row?.Chat, ChatPurpose), user.IsAdmin ? Reveal(row?.Upgrade, UpgradePurpose) : null, row?.ShowActivity ?? true);
    }

    public async Task<bool> SaveAsync(AssistantPreferences preferences, CancellationToken token) {
        if (preferences.ChatNotes?.Length > 2000 || preferences.UpgradeNotes?.Length > 2000
            || !user.IsAdmin && !string.IsNullOrWhiteSpace(preferences.UpgradeNotes)) return false;
        var id = Account;
        var row = await db.Set<AssistantPreferenceRow>().FindAsync([id], token);
        if (row == null) db.Add(row = new AssistantPreferenceRow { UserId = id });
        row.Chat = Protect(preferences.ChatNotes, ChatPurpose);
        row.Upgrade = Protect(preferences.UpgradeNotes, UpgradePurpose);
        row.ShowActivity = preferences.ShowActivity;
        await db.SaveChangesAsync(token);
        return true;
    }

    public Task<AssistantUsageReport> UsageAsync(CancellationToken token, AssistantUsagePeriod period = AssistantUsagePeriod.Month, bool showNsfw = false) => user.IsAdmin
        ? AssistantMeter.ReportAsync(db, clock.GetUtcNow(), Account, showNsfw && user.AllowNsfw, period, token) : throw new UnauthorizedAccessException();

    public async Task<bool> SetLimitsAsync(AssistantLimits limits, CancellationToken token) {
        if (!user.IsAdmin) throw new UnauthorizedAccessException();
        if (limits.DailyCalls < 0 || limits.MonthlyCalls < 0 || limits.DailyAutomationCalls < 0 || limits.DailyUsd < 0 || limits.MonthlyUsd < 0
            || limits.DailyAutomationTokens < 0 || limits.WeeklyPlanAutomationCalls < 0) return false;
        var row = await db.Set<AssistantLimitRow>().SingleOrDefaultAsync(token);
        if (row == null) db.Add(row = new AssistantLimitRow());
        row.DailyCalls = limits.DailyCalls;
        row.MonthlyCalls = limits.MonthlyCalls;
        row.DailyAutomationCalls = limits.DailyAutomationCalls;
        row.DailyAutomationTokens = limits.DailyAutomationTokens;
        row.WeeklyPlanAutomationCalls = limits.WeeklyPlanAutomationCalls;
        row.DailyUsd = limits.DailyUsd;
        row.MonthlyUsd = limits.MonthlyUsd;
        await db.SaveChangesAsync(token);
        return true;
    }

    public async Task<AssistantActivity?> ActivityAsync(bool showNsfw, CancellationToken token) {
        var id = Account;
        if (await db.Set<AssistantPreferenceRow>().AnyAsync(x => x.UserId == id && !x.ShowActivity, token)) return null;
        var since = clock.GetUtcNow().AddDays(-1);
        var visibleRuns = db.VisibleRuns(id, showNsfw && user.AllowNsfw);
        var runs = visibleRuns.Where(x => x.CompletedAt >= since);
        var approvals = db.AssistantProposals.Where(x => x.UserId == id && x.Status == AssistantProposalStatus.Pending
            && visibleRuns.Any(run => run.Id == x.RunId));
        var finished = await runs.CountAsync(x => x.Status == AssistantRunStatus.Completed, token);
        var failed = await runs.CountAsync(x => x.Status == AssistantRunStatus.Failed, token);
        var pending = await approvals.CountAsync(token);
        var latest = await runs.MaxAsync(x => x.CompletedAt, token);
        void Include(DateTimeOffset? date) { if (latest == null || date > latest) latest = date; }
        Include(await approvals.MaxAsync(x => (DateTimeOffset?)x.CreatedAt, token));
        if (!user.IsAdmin) return new(latest, finished, failed, pending, 0, 0, 0, 0);

        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var visible = visibility.ApplyCatalogNsfwVisibility(visibility.ApplyCurrentUserVisibility(db.Entities.AsNoTracking()
            .Where(entity => !entity.IsLibraryArchived && entity.LifecycleClaimKind == null)), !showNsfw || !user.AllowNsfw);
        var changes = db.EpisodeUpgrades.Where(x => x.InstalledAt >= since && x.RestoredAt == null
            && visible.Any(e => e.Id == x.SeriesId) && visible.Any(e => e.Id == x.EpisodeId));
        var caughtUp = db.SeriesOptimizationEvents.Where(x => x.At >= since && x.UserId == id && visible.Any(e => e.Id == x.SeriesId)
            && db.SeriesOptimizations.Any(p => p.SeriesId == x.SeriesId && p.Enabled && p.Resting && p.UserId == id));
        var reviews = db.MetadataReviews.Where(x => (x.CollectionOwnerId == null || x.CollectionOwnerId == id)
            && x.UndoneAt == null && visible.Any(e => e.Id == x.EntityId));
        var filled = reviews.Where(x => x.At >= since && (x.Description != null || x.Classification != null || x.AdditionsJson != null));
        var waiting = reviews.Where(x => x.OptionsJson != null && x.DismissedAt == null
            && visible.Any(e => e.Id == x.EntityId && e.UpdatedAt == x.Version)
            && !db.MetadataReviews.Any(y => y.EntityId == x.EntityId && y.CollectionOwnerId == null &&
                (y.UndoneAt != null || x.CollectionOwnerId == null && y.At > x.At)));
        Include(await changes.MaxAsync(x => x.InstalledAt, token));
        Include(await caughtUp.MaxAsync(x => (DateTimeOffset?)x.At, token));
        Include(await filled.MaxAsync(x => (DateTimeOffset?)x.At, token));
        Include(await waiting.MaxAsync(x => (DateTimeOffset?)x.At, token));
        return new(latest, finished, failed, pending, await changes.CountAsync(token), await filled.CountAsync(token),
            await waiting.CountAsync(token), await caughtUp.Select(x => x.SeriesId).Distinct().CountAsync(token));
    }
}
