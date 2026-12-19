using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Runs and their append-only event logs in PostgreSQL.</summary>
public sealed class EfAssistantRunStore(PrismediaDbContext db, TimeProvider clock) : IAssistantRunStore {
    /// <inheritdoc />
    public async Task<AssistantRunSnapshot?> ClaimNextAsync(string workerId, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        // SKIP LOCKED lets several worker processes claim without ever handing one run to two of them.
        var claimed = await db.Database.SqlQuery<Guid>($"""
            UPDATE assistant_runs SET status = {AssistantRunStatus.Running.ToCode()}, claimed_by = {workerId},
                   heartbeat_at = {now}, started_at = {now}
            WHERE id = (SELECT id FROM assistant_runs WHERE status = {AssistantRunStatus.Queued.ToCode()}
                        ORDER BY created_at FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
        if (claimed.Count == 0) return null;
        var row = await db.AssistantRuns.AsNoTracking().FirstAsync(run => run.Id == claimed[0], cancellationToken);
        var budget = JsonSerializer.Deserialize<AssistantRunBudget>(row.BudgetJson, AssistantJson.Options) ?? AssistantRunBudget.ChatTurn;
        return new AssistantRunSnapshot(row.Id, row.ConversationId, row.AssistantMessageId, row.UserId, row.Origin, row.Prompt,
            row.ContextEntityId, row.ContextPositionSeconds, row.HideNsfw, row.ProviderId, row.Autonomy, budget, row.Model, row.ReasoningEffort);
    }

    /// <inheritdoc />
    public async Task<int> FailAbandonedAsync(TimeSpan heartbeatTimeout, CancellationToken cancellationToken) {
        var cutoff = clock.GetUtcNow() - heartbeatTimeout;
        var now = clock.GetUtcNow();
        return await db.AssistantRuns
            .Where(run => (run.Status == AssistantRunStatus.Running || run.Status == AssistantRunStatus.Queued && run.CancelRequested) &&
                (run.HeartbeatAt == null || run.HeartbeatAt < cutoff))
            .ExecuteUpdateAsync(update => update
                .SetProperty(run => run.Status, AssistantRunStatus.Failed)
                .SetProperty(run => run.Error, "The worker stopped while this run was in progress.")
                .SetProperty(run => run.CompletedAt, now), cancellationToken);
    }

    /// <inheritdoc />
    public Task HeartbeatAsync(Guid runId, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        return db.AssistantRuns.Where(run => run.Id == runId)
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.HeartbeatAt, now), cancellationToken);
    }

    /// <inheritdoc />
    public async Task AppendAsync(Guid runId, IReadOnlyList<AssistantRunEventDraft> events, CancellationToken cancellationToken) {
        if (events.Count == 0) return;
        // The executing worker appends most events, but a decision on a proposal is appended from the
        // person's request and can race it. The primary key rejects a duplicate sequence; re-read and retry.
        for (var attempt = 1; ; attempt++) {
            var next = (await db.AssistantRunEvents.Where(item => item.RunId == runId).MaxAsync(item => (long?)item.Sequence, cancellationToken) ?? 0) + 1;
            var now = clock.GetUtcNow();
            foreach (var draft in events) {
                db.AssistantRunEvents.Add(new AssistantRunEventRow {
                    RunId = runId, Sequence = next++, Kind = draft.Kind, PayloadJson = draft.Payload.GetRawText(), CreatedAt = now
                });
            }
            try {
                await db.SaveChangesAsync(cancellationToken);
                return;
            } catch (DbUpdateException) when (attempt < 5) {
                // Another writer took the sequence; try again with a fresh maximum.
            } finally {
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <inheritdoc />
    public Task SetStatusAsync(Guid runId, AssistantRunStatus status, string? error, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        var terminal = status is AssistantRunStatus.Completed or AssistantRunStatus.Failed or AssistantRunStatus.Cancelled;
        return db.AssistantRuns.Where(run => run.Id == runId).ExecuteUpdateAsync(update => update
            .SetProperty(run => run.Status, status)
            .SetProperty(run => run.Error, run => error ?? run.Error)
            .SetProperty(run => run.CompletedAt, run => terminal ? now : run.CompletedAt), cancellationToken);
    }

    /// <inheritdoc />
    public async Task CompleteMessageAsync(Guid runId, string text, AssistantRunUsage usage, CancellationToken cancellationToken) {
        var run = await db.AssistantRuns.FirstOrDefaultAsync(item => item.Id == runId, cancellationToken);
        if (run is null) return;
        run.ModelCalls = usage.ModelCalls;
        run.ToolCalls = usage.ToolCalls;
        run.InputTokens = usage.InputTokens;
        run.OutputTokens = usage.OutputTokens;
        var message = await db.AssistantMessages.FirstOrDefaultAsync(item => item.Id == run.AssistantMessageId, cancellationToken);
        if (message is not null) message.Text = text;
        if (run.ConversationId is { } conversationId &&
            await db.AssistantConversations.FirstOrDefaultAsync(item => item.Id == conversationId, cancellationToken) is { } conversation) {
            conversation.UpdatedAt = clock.GetUtcNow();
        }
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public Task<bool> IsCancelRequestedAsync(Guid runId, CancellationToken cancellationToken) =>
        db.AssistantRuns.AsNoTracking().AnyAsync(run => run.Id == runId && run.CancelRequested, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantHistoryTurn>> LoadHistoryAsync(Guid conversationId, Guid beforeRunId, int maxTurns, CancellationToken cancellationToken) {
        var messages = await db.AssistantMessages.AsNoTracking()
            .Where(message => message.ConversationId == conversationId && message.RunId != beforeRunId)
            .OrderByDescending(message => message.CreatedAt).ThenByDescending(message => message.Id)
            .Take(maxTurns * 2 + 2)
            .ToListAsync(cancellationToken);
        messages.Reverse();
        // Drop the trailing user message that belongs to the run being executed.
        var current = await db.AssistantMessages.AsNoTracking()
            .Where(message => message.RunId == beforeRunId).Select(message => message.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        messages = messages.Where(message => message.CreatedAt < current).ToList();
        var turns = new List<AssistantHistoryTurn>();
        for (var index = 0; index < messages.Count; index++) {
            if (messages[index].Role != AssistantMessageRole.User) continue;
            var reply = index + 1 < messages.Count && messages[index + 1].Role == AssistantMessageRole.Assistant ? messages[index + 1].Text : null;
            turns.Add(new AssistantHistoryTurn(messages[index].Text, reply));
        }
        return turns.TakeLast(maxTurns).ToArray();
    }

    /// <inheritdoc />
    public async Task<AssistantRunState?> GetStateAsync(Guid runId, CancellationToken cancellationToken) =>
        await db.AssistantRuns.AsNoTracking().Where(run => run.Id == runId)
            .Select(run => new AssistantRunState(run.Id, run.UserId, run.ConversationId, run.AssistantMessageId, run.Status))
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantRunEvent>> ReadEventsAsync(Guid runId, long afterSequence, CancellationToken cancellationToken) {
        var rows = await db.AssistantRunEvents.AsNoTracking()
            .Where(item => item.RunId == runId && item.Sequence > afterSequence)
            .OrderBy(item => item.Sequence)
            .Take(1000)
            .ToArrayAsync(cancellationToken);
        return rows.Select(row => new AssistantRunEvent(row.RunId, row.Sequence, row.Kind,
            JsonDocument.Parse(row.PayloadJson).RootElement.Clone(), row.CreatedAt)).ToArray();
    }
}
