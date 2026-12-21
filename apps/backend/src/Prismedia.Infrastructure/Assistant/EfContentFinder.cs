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
internal sealed class ContentFinder(IServiceScopeFactory scopes, ILogger<ContentFinder> log) : IContentFinder {
    public Task<ContentRetry?> PlanAsync(Guid monitorId, AcquisitionSearchInput input, IReadOnlyCollection<string> tried,
        IReadOnlyList<ScoredRelease> rejected, CancellationToken token) =>
        RunAsync<ContentRetry?>(null, (finder, ct) => finder.PlanAsync(monitorId, input, tried, rejected, ct), token);

    public Task<bool> CompleteAsync(ContentRetry retry, bool found, bool unavailable, CancellationToken token) =>
        RunAsync(retry.OwnerId, (finder, ct) => finder.CompleteAsync(retry, found, unavailable, ct), token);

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
            log.LogWarning("Skipping assisted content search ({ErrorType}). Normal monitoring continues.", error.GetType().Name);
            return default!;
        }
    }
}

/// <summary>Each entity has one receipt and at most one paid attempt per 24 hours.
/// Only ordinary, unfulfilled monitored searches are eligible, even on a shared server.</summary>
internal sealed class EfContentFinder(PrismediaDbContext db, TimeProvider clock, ICurrentUserContext user,
    EfEntityLibraryVisibilityFilter visibility, IAssistantAvailability availability, IAssistantModelResolver models)
    : IContentFinderSettings {
    private const int DailyLimit = 25;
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
            orderby a.At descending
            select new ContentRetryView(e.Title, a.At, a.Result, a.Query)).Take(10).ToListAsync(token);
        return new(config?.Enabled == true, (await availability.ReadAsync(token)).UpgradeReady,
            config?.Day == Today ? config.Calls : 0, DailyLimit, recent);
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
        return user.IsAdmin && await Settings.AnyAsync(c => c.Enabled && c.UserId == user.UserId && !db.DisabledAi().Any()
            && db.AssistantAdmins().Any(admin => admin.Id == c.UserId), token)
            && await Visible.AnyAsync(e => e.Id == entityId
                && !db.EntityFiles.Any(f => f.EntityId == e.Id && f.Role == EntityFileRole.Source)
                && db.Monitors.Any(m => m.Id == monitorId && m.EntityId == e.Id && m.Status == MonitorStatus.Active
                    && m.AcquisitionId == acquisitionId && m.UpgradeChildAcquisitionId == null)
                && db.Acquisitions.Any(a => a.Id == acquisitionId && a.EntityId == e.Id && a.Status == AcquisitionStatus.Searching
                    && a.UpgradeOfAcquisitionId == null && a.RecoveryOfAcquisitionId == null && a.TeardownIntent == null
                    && a.FinalSourcePath == null && !a.ImportManualReview)
                && !db.AcquisitionImportHints.Any(h => h.AcquisitionId == acquisitionId && !h.Consumed), token);
    }

    internal async Task<ContentRetry?> PlanAsync(Guid monitorId, AcquisitionSearchInput input,
        IReadOnlyCollection<string> tried, IReadOnlyList<ScoredRelease> rejected, CancellationToken token) {
        if (input.EntityId is not Guid id || !await EligibleAsync(monitorId, input.Id, id, token)) return null;
        var config = await Settings.SingleAsync(token);
        if (!config.Enabled || config.UserId != user.UserId || config.Day == Today && config.Calls >= DailyLimit) return null;
        var last = await Attempts.SingleOrDefaultAsync(a => a.EntityId == id, token);
        if (last != null && last.At > Now.AddHours(-24)) return null;
        var options = ContentSearchStrategy.Options(input, last?.Query is string prior ? tried.Append(prior) : tried);
        if (options.Count == 0) return null;
        var model = await models.ResolveAsync(AssistantModelRole.Background, token);
        if (model == null || !model.Profile.Egress.Contains(AssistantEgressCategory.Metadata)) return null;
        if (last == null) Attempts.Add(last = new() { EntityId = id });
        last.AcquisitionId = input.Id;
        last.AttemptId = Guid.NewGuid();
        last.At = Now;
        last.Result = "Check started";
        last.Query = null;
        config.Revision = Guid.NewGuid();
        config.Calls = config.Day == Today ? config.Calls + 1 : 1;
        config.Day = Today;
        await db.SaveChangesAsync(token);
        if (!await EligibleAsync(monitorId, input.Id, id, token)) return null;
        var choice = await MetadataMatch.ChooseAsync(model.Chat, ContentSearchStrategy.Prompt(input, options, rejected), options.Count, token);
        if (!await EligibleAsync(monitorId, input.Id, id, token)) return null;
        last.Query = choice >= 0 ? options[choice] : null;
        last.Result = last.Query == null ? "No reliable alternative" : "Search requested";
        await db.SaveChangesAsync(token);
        return last.Query is null ? null : new(monitorId, input.Id, id, last.AttemptId, user.UserId, last.Query);
    }

    internal async Task<bool> CompleteAsync(ContentRetry retry, bool found, bool unavailable, CancellationToken token) {
        if (!await EligibleAsync(retry.MonitorId, retry.AcquisitionId, retry.EntityId, token)) return false;
        var row = await Attempts.SingleOrDefaultAsync(a => a.EntityId == retry.EntityId && a.AttemptId == retry.AttemptId, token);
        if (row == null) return false;
        row.Result = found ? "Eligible match found" : unavailable ? "Indexer unavailable" : "No eligible match";
        await db.SaveChangesAsync(token);
        return true;
    }
}
