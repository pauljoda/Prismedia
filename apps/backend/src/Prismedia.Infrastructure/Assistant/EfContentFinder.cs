using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Prismedia.Application.Acquisition;
using Prismedia.Application.Assistant;
using Prismedia.Application.Security;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>The worker's system scope cannot authorize model use. Bind a fresh scope to the
/// approving administrator for each attempt, including the final check after indexer I/O.</summary>
internal sealed class ContentFinder(IServiceScopeFactory scopes, ILogger<ContentFinder> log) : IContentFinder, IContentInspector {
    public Task InspectAsync(CancellationToken token) => RunAsync(null, async (finder, ct) => {
        await finder.InspectAsync(ct);
        return true;
    }, token);

    public Task<ContentRetry?> PlanAsync(Guid monitorId, AcquisitionSearchInput input, IReadOnlyCollection<string> tried,
        IReadOnlyList<ScoredRelease> rejected, CancellationToken token) =>
        RunAsync<ContentRetry?>(null, (finder, ct) => finder.PlanAsync(monitorId, input, tried, rejected, ct), token);

    public Task<bool> CompleteAsync(ContentRetry retry, ContentSearchEvidence evidence, CancellationToken token) =>
        RunAsync(retry.OwnerId, (finder, ct) => finder.CompleteAsync(retry, evidence, ct), token);

    private async Task<T> RunAsync<T>(Guid? owner, Func<EfContentFinder, CancellationToken, Task<T>> run, CancellationToken token) {
        try {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(TimeSpan.FromSeconds(30));
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var db = services.GetRequiredService<PrismediaDbContext>();
            var id = await db.Set<ContentFinderRow>().Where(r => r.Enabled && !db.DisabledAi().Any())
                .Select(r => (Guid?)r.UserId).SingleOrDefaultAsync(budget.Token);
            if (id == null || owner != null && owner != id) return default!;
            var admin = await services.GetRequiredService<ISecurityPersistence>().GetUserAsync(id.Value, budget.Token);
            if (admin is not { Enabled: true, Role: UserRole.Admin }) return default!;
            services.GetRequiredService<CurrentUserContextHolder>().Set(admin, Guid.Empty);
            return await run(services.GetRequiredService<EfContentFinder>(), budget.Token);
        } catch (Exception error) when (!token.IsCancellationRequested) {
            log.LogWarning("Skipping assisted content work ({ErrorType}). Normal monitoring continues.", error.GetType().Name);
            return default!;
        }
    }
}

/// <summary>Keep a rolling month of receipts with at most one paid attempt per entity per 24 hours.
/// Only ordinary, unfulfilled monitored searches are eligible, even on a shared server.</summary>
internal sealed partial class EfContentFinder(PrismediaDbContext db, TimeProvider clock, ICurrentUserContext user,
    EfEntityLibraryVisibilityFilter visibility, IAssistantAvailability availability, IAssistantModelResolver models, Application.Entities.IEntityLifecycleMutationLease? lifecycle = null,
    Application.Jobs.IJobQueueService? jobs = null)
    : IContentFinderSettings {
    private const int DailyLimit = 25;
    private const int PerSeriesLimit = 3;
    private static readonly EntityKind[] TvKinds = [EntityKind.VideoEpisode, EntityKind.VideoSeason];
    private DateTimeOffset Now => clock.GetUtcNow();
    private DateTimeOffset Today => new(Now.UtcDateTime.Date, TimeSpan.Zero);
    private DbSet<ContentFinderRow> Settings => db.Set<ContentFinderRow>();
    private DbSet<ContentRetryRow> Attempts => db.Set<ContentRetryRow>();
    private IQueryable<EntityRow> Visible => visibility.ApplyCatalogNsfwVisibility(
        visibility.ApplyCurrentUserVisibility(db.Entities.Where(e => !e.IsLibraryArchived && e.LifecycleClaimKind == null)), true);

    public async Task<ContentFinderView> ReadAsync(CancellationToken token) {
        if (!user.IsAdmin) throw new UnauthorizedAccessException();
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        var config = await Settings.AsNoTracking().SingleOrDefaultAsync(token);
        var recent = await (from a in Attempts.AsNoTracking()
            join e in Visible on a.EntityId equals e.Id
            where a.At >= Now.AddDays(-30)
            orderby a.At descending
            select new ContentRetryView(e.Title, a.At, a.Found == true && db.Acquisitions.Any(acquisition =>
                acquisition.Id == a.AcquisitionId && acquisition.EntityId == e.Id && acquisition.Status == AcquisitionStatus.Imported)
                ? a.Result + " · Acquisition imported" : a.Result, a.Query)).Take(DailyLimit).ToListAsync(token);
        return new(config?.Enabled == true, (await availability.ReadAsync(token)).UpgradeReady,
            config?.Day == Today ? config.Calls : 0, DailyLimit, recent, await InspectionsAsync(token));
    }

    public async Task<bool> ConfigureAsync(ContentFinderRequest request, CancellationToken token) {
        if (!user.IsAdmin || request.Enabled && !(await availability.ReadAsync(token)).UpgradeReady) return false;
        var config = await Settings.SingleOrDefaultAsync(token);
        if (config == null) Settings.Add(config = new());
        config.UserId = user.UserId;
        config.Enabled = request.Enabled;
        config.Revision = Guid.NewGuid();
        try { await db.SaveChangesAsync(token); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }

    private async Task<bool> EligibleAsync(Guid monitorId, Guid acquisitionId, Guid entityId, CancellationToken token) {
        await visibility.RequiresCurrentUserVisibilityAsync(token);
        return user.IsAdmin && await InScopeAsync(entityId, token) && await Settings.AnyAsync(c => c.Enabled && c.UserId == user.UserId && !db.DisabledAi().Any()
            && db.AssistantAdmins().Any(admin => admin.Id == c.UserId), token)
            && await Visible.AnyAsync(e => e.Id == entityId
                && !db.EntityFiles.Any(f => f.EntityId == e.Id && f.Role == EntityFileRole.Source)
                && db.Monitors.Any(m => m.Id == monitorId && m.EntityId == e.Id && m.Status == MonitorStatus.Active
                    && m.AcquisitionId == acquisitionId && m.UpgradeChildAcquisitionId == null)
                && db.Acquisitions.Any(a => a.Id == acquisitionId && a.EntityId == e.Id && a.Status == AcquisitionStatus.Searching
                    && a.UpgradeOfAcquisitionId == null && a.RecoveryOfAcquisitionId == null && a.TeardownIntent == null
                    && a.FinalSourcePath == null && !a.ImportManualReview)
                && !db.ReleaseCandidates.Any(r => r.AcquisitionId == acquisitionId && r.Accepted)
                && !db.DownloadTransfers.Any(t => t.AcquisitionId == acquisitionId)
                && !db.AcquisitionImportHints.Any(h => h.AcquisitionId == acquisitionId && !h.Consumed), token);
    }

    private async Task<bool> ReserveForOtherWorkAsync(AcquisitionSearchInput input, CancellationToken token) {
        if (!TvKinds.Contains(input.Kind) || string.IsNullOrWhiteSpace(input.Series)) return false;
        var series = input.Series;
        var today = Today;
        var used = await (from attempt in Attempts
            join acquisition in db.Acquisitions on attempt.AcquisitionId equals acquisition.Id
            join visible in Visible on attempt.EntityId equals visible.Id
            where attempt.At >= today && TvKinds.Contains(acquisition.Kind) && acquisition.Series == series
            select attempt.AttemptId).CountAsync(token);
        if (used < PerSeriesLimit) return false;

        // Leave normal monitor scheduling alone. Reserve the remaining paid checks for
        // other visible missing works, releasing the cap when no other work is waiting.
        var now = Now;
        return await (from m in db.Monitors
            join a in db.Acquisitions on m.AcquisitionId equals a.Id
            join e in Visible on m.EntityId equals e.Id
            where m.Status == MonitorStatus.Active && m.UpgradeChildAcquisitionId == null && a.EntityId == e.Id &&
                (!TvKinds.Contains(a.Kind) || a.Series != series) &&
                (a.Status == AcquisitionStatus.AwaitingSelection || a.Status == AcquisitionStatus.Searching || a.Status == AcquisitionStatus.Pending) &&
                a.UpgradeOfAcquisitionId == null && a.RecoveryOfAcquisitionId == null && a.TeardownIntent == null &&
                a.FinalSourcePath == null && !a.ImportManualReview &&
                !db.AcquisitionImportHints.Any(h => h.AcquisitionId == a.Id && !h.Consumed) &&
                !db.EntityFiles.Any(f => f.EntityId == e.Id && f.Role == EntityFileRole.Source) &&
                !db.ReleaseCandidates.Any(c => c.AcquisitionId == a.Id && c.Accepted) &&
                !Attempts.Any(r => r.EntityId == e.Id && (r.At > now.AddDays(-1) || r.RetryAfter > now))
            select e.Id).AnyAsync(token);
    }

    internal async Task<ContentRetry?> PlanAsync(Guid monitorId, AcquisitionSearchInput input,
        IReadOnlyCollection<string> tried, IReadOnlyList<ScoredRelease> rejected, CancellationToken token) {
        if (input.EntityId is not Guid id || !await EligibleAsync(monitorId, input.Id, id, token)) return null;
        var config = await Settings.SingleAsync(token);
        if (!config.Enabled || config.UserId != user.UserId || config.Day == Today && config.Calls >= DailyLimit) return null;
        var now = Now;
        var history = await Attempts.AsNoTracking().Where(a => a.EntityId == id && a.At >= now.AddDays(-30))
            .OrderByDescending(a => a.At).ToListAsync(token);
        if (history.FirstOrDefault() is { } prior && (prior.At > now.AddDays(-1) || prior.RetryAfter > now)) return null;
        var options = ContentSearchStrategy.Options(input, tried.Concat(history.Where(a => a.At > now.AddDays(-7)).Select(a => a.Query).OfType<string>()));
        if (options.Count == 0 || await ReserveForOtherWorkAsync(input, token)) return null;
        var model = await models.ResolveAsync(AssistantModelRole.Background, token);
        if (model == null || !model.Profile.Egress.Contains(AssistantEgressCategory.Metadata)) return null;
        var last = new ContentRetryRow { EntityId = id, AcquisitionId = input.Id, AttemptId = Guid.NewGuid(),
            At = now, Result = "Check started" };
        Attempts.Add(last);
        if (config.Day != Today) await Attempts.Where(a => a.At < now.AddDays(-30)).ExecuteDeleteAsync(token);
        config.Revision = Guid.NewGuid();
        config.Calls = config.Day == Today ? config.Calls + 1 : 1;
        config.Day = Today;
        await db.SaveChangesAsync(token);
        if (!await EligibleAsync(monitorId, input.Id, id, token)) return null;
        var choice = await MetadataMatch.ChooseAsync(model.Chat, ContentSearchStrategy.Prompt(input, options, rejected), options.Count, token);
        if (!await EligibleAsync(monitorId, input.Id, id, token)) return null;
        last.Query = choice >= 0 ? options[choice] : null;
        if (last.Query == null) last.RetryAfter = NextAttempt(now, history);
        last.Result = last.Query == null ? "No reliable alternative" : "Search requested";
        await db.SaveChangesAsync(token);
        return last.Query is null ? null : new(monitorId, input.Id, id, last.AttemptId, user.UserId, last.Query);
    }

    private static DateTimeOffset NextAttempt(DateTimeOffset at, IEnumerable<ContentRetryRow> history) {
        var consecutive = history.TakeWhile(r => r.RetryAfter != null).Take(3).Count();
        return at.AddDays(Math.Min(7, 1 << consecutive));
    }

    internal async Task<bool> CompleteAsync(ContentRetry retry, ContentSearchEvidence evidence, CancellationToken token) {
        if (!await EligibleAsync(retry.MonitorId, retry.AcquisitionId, retry.EntityId, token)) return false;
        var row = await Attempts.SingleOrDefaultAsync(a => a.EntityId == retry.EntityId && a.AttemptId == retry.AttemptId, token);
        if (row == null || row.AcquisitionId != retry.AcquisitionId || row.Found != null || row.Query != retry.Query ||
            await Attempts.AnyAsync(a => a.EntityId == retry.EntityId && a.At > row.At, token)) return false;
        row.Found = evidence.Found;
        row.NewReleases = evidence.NewReleases;
        row.Result = evidence.Found ? "Eligible match found" : evidence.Unavailable ? "Indexer unavailable" : "No eligible match";
        if (!evidence.Unavailable) row.Result += $" · {evidence.NewReleases} new releases";
        if (!evidence.Found && !evidence.Unavailable) {
            var history = await Attempts.AsNoTracking().Where(a => a.EntityId == row.EntityId && a.At < row.At)
                .OrderByDescending(a => a.At).Take(3).ToListAsync(token);
            row.RetryAfter = NextAttempt(row.At, history);
            if (evidence.MainRejection is { } reason) row.Result += $" · {reason.ToCode().Replace('-', ' ')}";
            if (evidence.PossibleRecordings > 0)
                row.Result += $" · {evidence.PossibleRecordings} possible recordings in search results. Check the edition.";
        }
        await db.SaveChangesAsync(token);
        return true;
    }
}
