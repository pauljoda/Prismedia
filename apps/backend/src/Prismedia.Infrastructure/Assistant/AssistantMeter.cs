using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Reserves a call in an independent scope before streaming. No database lock spans provider I/O.</summary>
public sealed class AssistantMeter(IServiceProvider services, IServiceScopeFactory scopes, TimeProvider clock) {
    internal static AssistantLimits ToLimits(AssistantLimitRow? row) =>
        new(row?.DailyCalls, row?.MonthlyCalls, row?.DailyAutomationCalls, row?.DailyUsd, row?.MonthlyUsd);

    private static readonly AssistantConsumption Empty = new(0, 0, 0, 0, 0, 0, 0);

    internal static IQueryable<AssistantCallRow> Month(PrismediaDbContext db, DateTimeOffset now) {
        var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return db.Set<AssistantCallRow>().AsNoTracking().Where(x => x.At >= start);
    }

    private static IQueryable<AssistantUsageGroup> Groups(IQueryable<AssistantCallRow> calls, bool detail) =>
        calls.GroupBy(x => new { Connection = detail ? x.Connection : "", Model = detail ? x.Model : "", Role = detail ? x.Role : "" })
            .Select(g => new AssistantUsageGroup(g.Key.Connection, g.Key.Model, g.Key.Role,
                new AssistantConsumption(g.Count(), g.Count(x => x.Automation), g.Count(x => x.Plan),
                    g.Count(x => !x.Plan && x.EstimatedUsd == null), g.Sum(x => x.InputTokens), g.Sum(x => x.OutputTokens),
                    g.Sum(x => x.EstimatedUsd ?? 0))));

    internal static async Task<AssistantUsageReport> ReportAsync(PrismediaDbContext db, DateTimeOffset now, bool detail, CancellationToken token) {
        var limits = ToLimits(await db.Set<AssistantLimitRow>().AsNoTracking().SingleOrDefaultAsync(token));
        var month = Month(db, now);
        var day = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var today = await Groups(month.Where(x => x.At >= day), false).SingleOrDefaultAsync(token);
        var total = await Groups(month, false).SingleOrDefaultAsync(token);
        var groups = detail ? await Groups(month, true).ToListAsync(token) : [];
        return new(limits, today?.Usage ?? Empty, total?.Usage ?? Empty, groups.OrderByDescending(x => x.Usage.Calls).ToList());
    }

    internal IAssistantChatModel Wrap(IAssistantChatModel model, AssistantProviderConnection provider, AssistantModelRole role, string name) =>
        new MeteredModel(this, model, provider, role, name);

    private async Task<AssistantModelInfo?> PriceAsync(AssistantProviderConnection provider, string name, CancellationToken token) {
        if (provider.Kind is AssistantProviderKind.ChatGpt or AssistantProviderKind.Anthropic) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try {
            var list = await services.GetRequiredService<IAssistantModelCatalog>().GetAsync(provider.Id, false, timeout.Token);
            return list?.Models.FirstOrDefault(item => item.Id == name);
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    private async Task<AssistantCallRow> ReserveAsync(PrismediaDbContext db, AssistantProviderConnection provider, AssistantModelRole role,
        string name, bool priced, CancellationToken token) {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // Serialize chat and worker admission, including the very first call before a policy is saved.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE assistant_limits IN SHARE ROW EXCLUSIVE MODE", token);
        var now = clock.GetUtcNow();
        var plan = provider.Kind == AssistantProviderKind.ChatGpt;
        var automation = role is AssistantModelRole.Background or AssistantModelRole.Vision;
        if (await db.Set<AssistantLimitRow>().AnyAsync(token)) {
            var report = await ReportAsync(db, now, false, token);
            if (AssistantUsagePolicy.StopReason(report.Limits, report.Today, report.Month, automation, plan, priced) is { } reason)
                throw new AssistantRunException(reason);
        }
        var receipt = new AssistantCallRow { Id = Guid.NewGuid(), At = now, Connection = provider.Name, Model = name,
            Role = role.ToCode(), Plan = plan, Automation = automation };
        db.Add(receipt);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return receipt;
    }

    private sealed class MeteredModel(AssistantMeter meter, IAssistantChatModel inner, AssistantProviderConnection provider,
        AssistantModelRole role, string name) : IAssistantChatModel {
        public async IAsyncEnumerable<AssistantModelUpdate> StreamAsync(AssistantModelRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken) {
            var info = await meter.PriceAsync(provider, name, cancellationToken);
            await using var scope = meter.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PrismediaDbContext>();
            var row = await meter.ReserveAsync(db, provider, role, name,
                info is { PromptPricePerMillion: >= 0, CompletionPricePerMillion: >= 0 }, cancellationToken);
            try {
                await foreach (var update in inner.StreamAsync(request, cancellationToken)) {
                    if (update is AssistantUsageUpdate usage) {
                        row.InputTokens += Math.Max(0, usage.InputTokens);
                        row.OutputTokens += Math.Max(0, usage.OutputTokens);
                    }
                    yield return update;
                }
            } finally {
                if (row.InputTokens > 0 || row.OutputTokens > 0) {
                    row.EstimatedUsd = (row.InputTokens * info?.PromptPricePerMillion + row.OutputTokens * info?.CompletionPricePerMillion) / 1_000_000m;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
            }
        }
    }

    private AsyncServiceScope CreateScope() => scopes.CreateAsyncScope();
}
