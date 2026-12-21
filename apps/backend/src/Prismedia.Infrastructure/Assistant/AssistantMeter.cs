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
        new(row?.DailyCalls, row?.MonthlyCalls, row?.DailyAutomationCalls, row?.DailyUsd, row?.MonthlyUsd,
            row?.DailyAutomationTokens, row?.WeeklyPlanAutomationCalls);

    private static readonly AssistantConsumption Empty = new(0, 0, 0, 0, 0, 0, 0);

    private static DateTimeOffset Start(DateTimeOffset now, AssistantUsagePeriod period) {
        var day = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        return period switch {
            AssistantUsagePeriod.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
            AssistantUsagePeriod.Month => day.AddDays(1 - day.Day),
            _ => day
        };
    }

    private static IQueryable<AssistantCallRow> Calls(PrismediaDbContext db, DateTimeOffset now, AssistantUsagePeriod period) {
        var start = Start(now, period);
        return db.Set<AssistantCallRow>().AsNoTracking().Where(x => x.At >= start && x.At <= now);
    }

    private static IQueryable<AssistantUsageGroup> Groups(IQueryable<AssistantCallRow> calls, bool detail) =>
        calls.GroupBy(x => new {
            Connection = detail ? x.Connection : "", Model = detail ? x.Model : "", Role = detail ? x.Role : "",
            Work = detail ? x.Work : null, Plan = detail && x.Plan
        }).Select(g => new AssistantUsageGroup(g.Key.Connection, g.Key.Model, g.Key.Role,
            new AssistantConsumption(g.Count(), g.Count(x => x.Automation), g.Count(x => x.Plan),
                g.Count(x => !x.Plan && x.EstimatedUsd == null), g.Sum(x => x.InputTokens), g.Sum(x => x.OutputTokens),
                g.Sum(x => x.EstimatedUsd ?? 0), g.Sum(x => x.Automation ? x.InputTokens + x.OutputTokens : 0),
                g.Count(x => x.Plan && x.Automation), g.Count(x => x.InputTokens == 0 && x.OutputTokens == 0)), g.Key.Work));

    private static async Task<AssistantConsumption> TotalAsync(PrismediaDbContext db, DateTimeOffset now,
        AssistantUsagePeriod period, CancellationToken token) =>
        (await Groups(Calls(db, now, period), false).SingleOrDefaultAsync(token))?.Usage ?? Empty;

    internal static async Task<AssistantUsageReport> ReportAsync(PrismediaDbContext db, DateTimeOffset now, Guid owner,
        bool showNsfw, AssistantUsagePeriod period, CancellationToken token) {
        var limits = ToLimits(await db.Set<AssistantLimitRow>().AsNoTracking().SingleOrDefaultAsync(token));
        var calls = Calls(db, now, period);
        var groups = await Groups(calls, true).ToListAsync(token);
        var chats = await (from call in calls
            join chat in db.VisibleChats(owner, showNsfw) on call.ConversationId equals chat.Id
            group call by new { chat.Id, chat.Title } into g
            orderby g.Sum(c => c.EstimatedUsd ?? 0) descending, g.Sum(c => c.InputTokens + c.OutputTokens) descending, g.Key.Id
            select new AssistantChatUsage(g.Key.Id, g.Key.Title, g.Sum(c => c.InputTokens + c.OutputTokens),
                g.Count(), g.Sum(c => c.EstimatedUsd ?? 0))).Take(5).ToListAsync(token);
        var automation = await calls.Where(c => c.Automation)
            .OrderByDescending(c => c.EstimatedUsd ?? 0).ThenByDescending(c => c.InputTokens + c.OutputTokens).ThenByDescending(c => c.At)
            .Take(5).Select(c => new AssistantAutomationUsage(c.At, c.Work, c.Model, c.InputTokens + c.OutputTokens, c.Plan, c.EstimatedUsd))
            .ToListAsync(token);
        return new(limits, await TotalAsync(db, now, AssistantUsagePeriod.Today, token),
            await TotalAsync(db, now, AssistantUsagePeriod.Month, token), groups.OrderByDescending(x => x.Usage.Calls).ToList(),
            await TotalAsync(db, now, AssistantUsagePeriod.Week, token), chats, automation, await OpenAiReferenceRates.CompareAsync(calls, token));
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
        string name, bool priced, AssistantModelRequest request, CancellationToken token) {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // Serialize chat and worker admission, including the very first call before a policy is saved.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE assistant_limits IN SHARE ROW EXCLUSIVE MODE", token);
        var now = clock.GetUtcNow();
        var plan = provider.Kind == AssistantProviderKind.ChatGpt;
        var automation = role is AssistantModelRole.Background or AssistantModelRole.Vision;
        if (await db.Set<AssistantLimitRow>().AsNoTracking().SingleOrDefaultAsync(token) is { } policy) {
            var today = await TotalAsync(db, now, AssistantUsagePeriod.Today, token);
            var month = await TotalAsync(db, now, AssistantUsagePeriod.Month, token);
            var weekly = automation && plan && policy.WeeklyPlanAutomationCalls.HasValue
                ? await Calls(db, now, AssistantUsagePeriod.Week).CountAsync(x => x.Plan && x.Automation, token) : 0;
            if (AssistantUsagePolicy.StopReason(ToLimits(policy), today, month, automation, plan, priced, weekly) is { } reason)
                throw new AssistantRunException(reason);
        }
        var receipt = new AssistantCallRow { Id = Guid.NewGuid(), At = now, Connection = provider.Name, Model = name,
            Role = role.ToCode(), Plan = plan, Automation = automation, Work = request.Work?.ToCode(), ConversationId = request.ConversationId };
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
                info is { PromptPricePerMillion: >= 0, CompletionPricePerMillion: >= 0 }, request, cancellationToken);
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
