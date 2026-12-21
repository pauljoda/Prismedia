using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Reads task summaries without loading large tool outputs. Identity and state are checked in the transition itself.</summary>
public sealed class EfAssistantTaskStore(PrismediaDbContext db, IAssistantRunStore runs) : IAssistantTaskStore {
    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantTaskView>> ListAsync(Guid userId, CancellationToken token, bool showNsfw = false) {
        var query = from run in db.AssistantRuns.AsNoTracking()
                    join chat in db.VisibleChats(userId, showNsfw) on run.ConversationId equals chat.Id
                    where run.UserId == userId && chat.UserId == userId
                    select new {
                        run.Id, ChatId = chat.Id, chat.Title, run.Prompt, run.Status, run.CreatedAt, run.CompletedAt, run.BudgetJson, run.ModelCalls,
                        Pending = db.AssistantProposals.Count(card => card.RunId == run.Id && card.UserId == userId &&
                            (card.Status == AssistantProposalStatus.Pending || card.Status == AssistantProposalStatus.Applying))
                    };
        var rows = await query.OrderByDescending(row => row.Status == AssistantRunStatus.Running || row.Status == AssistantRunStatus.Queued
                || row.Status == AssistantRunStatus.Pausing || row.Status == AssistantRunStatus.Paused)
            .ThenByDescending(row => row.Pending > 0).ThenByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
            .Take(50).ToArrayAsync(token);
        var ids = rows.Select(row => row.Id).ToArray();
        var events = await db.AssistantRunEvents.AsNoTracking().Where(item => ids.Contains(item.RunId) &&
                (item.Kind == AssistantEventKind.ToolCall || item.Kind == AssistantEventKind.ToolResult || item.Kind == AssistantEventKind.Usage))
            .OrderBy(item => item.Sequence).Select(item => new {
                item.RunId, item.CreatedAt, item.Kind, Failed = EF.Functions.JsonExists(item.PayloadJson, "error"),
                Payload = item.Kind == AssistantEventKind.ToolResult ? null : item.PayloadJson
            }).ToArrayAsync(token);
        var byRun = events.ToLookup(item => item.RunId);
        return rows.Select(row => {
            var budget = JsonSerializer.Deserialize<AssistantRunBudget>(row.BudgetJson, AssistantJson.Options) ?? AssistantRunBudget.ChatTurn;
            var steps = new List<AssistantTaskStep>();
            var calls = row.ModelCalls;
            foreach (var item in byRun[row.Id]) {
                if (item.Kind == AssistantEventKind.Usage) {
                    calls = JsonSerializer.Deserialize<AssistantUsageEvent>(item.Payload!, AssistantJson.Options)!.ModelCalls;
                } else if (item.Kind == AssistantEventKind.ToolCall) {
                    var call = JsonSerializer.Deserialize<AssistantToolCallEvent>(item.Payload!, AssistantJson.Options)!;
                    steps.Add(new AssistantTaskStep(call.Tool, item.CreatedAt, null, false));
                } else if (steps.Count > 0 && steps[^1].FinishedAt is null) {
                    // The agent dispatches tools serially.
                    steps[^1] = steps[^1] with { FinishedAt = item.CreatedAt, Failed = item.Failed };
                }
            }
            return new AssistantTaskView(row.Id, row.ChatId, row.Title, row.Prompt, row.Status.ToCode(), row.CreatedAt, row.CompletedAt,
                row.Pending, calls, budget.MaxModelCalls, budget.MaxToolCalls, budget.MaxTotalTokens, (int)budget.MaxDuration.TotalMinutes, steps);
        }).ToArray();
    }

    /// <inheritdoc />
    public async Task<bool> PauseAsync(Guid userId, Guid runId, CancellationToken token) {
        if (await TransitionAsync(userId, runId, AssistantRunStatus.Queued, AssistantRunStatus.Paused, token)) return true;
        return await db.AssistantRuns.Where(run => run.UserId == userId && run.Id == runId && !run.CancelRequested && run.Status == AssistantRunStatus.Running)
            .ExecuteUpdateAsync(set => set.SetProperty(run => run.Status, AssistantRunStatus.Pausing), token) == 1;
    }

    /// <inheritdoc />
    public Task<bool> ResumeAsync(Guid userId, Guid runId, CancellationToken token) =>
        TransitionAsync(userId, runId, AssistantRunStatus.Paused, AssistantRunStatus.Queued, token);

    private async Task<bool> TransitionAsync(Guid userId, Guid runId, AssistantRunStatus from, AssistantRunStatus to, CancellationToken token) {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var changed = await db.AssistantRuns.Where(run => run.UserId == userId && run.Id == runId && !run.CancelRequested && run.Status == from)
            .ExecuteUpdateAsync(set => set.SetProperty(run => run.Status, to), token);
        if (changed == 0) return false;
        await runs.AppendAsync(runId, [AssistantRunEventDraft.Of(AssistantEventKind.Status, new AssistantStatusEvent(to.ToCode(), null))], token);
        await transaction.CommitAsync(token);
        return true;
    }
}
