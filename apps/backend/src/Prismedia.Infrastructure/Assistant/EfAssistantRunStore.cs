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
        if (await db.DisabledAi().AnyAsync(cancellationToken)) return null;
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
        var checkpoint = row.ModelCalls == 0 ? null : await ReadCheckpointAsync(row, cancellationToken);
        return new AssistantRunSnapshot(row.Id, row.ConversationId, row.AssistantMessageId, row.UserId, row.Origin, row.Prompt,
            row.ContextEntityId, row.ContextPositionSeconds, row.HideNsfw, row.ProviderId, row.Autonomy, budget, row.Model, row.ReasoningEffort, checkpoint,
            row.AttachmentsJson == null ? null : JsonSerializer.Deserialize<AssistantAttachmentBatch>(row.AttachmentsJson, AssistantJson.Options),
            row.AdditionalContextEntityIds);
    }

    private async Task<AssistantCheckpoint> ReadCheckpointAsync(AssistantRunRow row, CancellationToken token) {
        var events = db.AssistantRunEvents.AsNoTracking().Where(item => item.RunId == row.Id);
        var last = await events.Where(item => item.Kind == AssistantEventKind.Usage).OrderByDescending(item => item.Sequence)
            .Select(item => item.PayloadJson).FirstAsync(token);
        var calls = await events.Where(item => item.Kind == AssistantEventKind.ToolCall).OrderBy(item => item.Sequence)
            .Select(item => item.PayloadJson).ToArrayAsync(token);
        var names = calls.Select(json => JsonSerializer.Deserialize<AssistantToolCallEvent>(json, AssistantJson.Options)!.Tool)
            .Where(name => name.TryDecodeAs<AssistantToolKind>(out _)).ToArray();
        var text = await db.AssistantMessages.AsNoTracking().Where(item => item.Id == row.AssistantMessageId).Select(item => item.Text).SingleAsync(token);
        return new AssistantCheckpoint(JsonSerializer.Deserialize<AssistantUsageEvent>(last, AssistantJson.Options)!, text, names,
            await events.CountAsync(item => item.Kind == AssistantEventKind.Evidence, token),
            await db.AssistantProposals.AnyAsync(item => item.RunId == row.Id, token));
    }

    /// <inheritdoc />
    public async Task<int> FailAbandonedAsync(TimeSpan heartbeatTimeout, CancellationToken cancellationToken) {
        var cutoff = clock.GetUtcNow() - heartbeatTimeout;
        var now = clock.GetUtcNow();
        return await db.AssistantRuns
            .Where(run => (run.Status == AssistantRunStatus.Running || run.Status == AssistantRunStatus.Pausing || run.Status == AssistantRunStatus.Queued && run.CancelRequested) &&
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
    public async Task RecordStatusAsync(Guid runId, AssistantRunStatus status, string? message, CancellationToken token) {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await SetStatusAsync(runId, status, status == AssistantRunStatus.Failed ? message : null, token);
        if (status == AssistantRunStatus.Paused && await IsCancelRequestedAsync(runId, token)) {
            status = AssistantRunStatus.Cancelled;
            message = "Cancelled.";
            await SetStatusAsync(runId, status, null, token);
        }
        await AppendAsync(runId, [AssistantRunEventDraft.Of(AssistantEventKind.Status, new AssistantStatusEvent(status.ToCode(), message))], token);
        await transaction.CommitAsync(token);
    }

    /// <inheritdoc />
    public Task SetStatusAsync(Guid runId, AssistantRunStatus status, string? error, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        var terminal = status is AssistantRunStatus.Completed or AssistantRunStatus.Failed or AssistantRunStatus.Cancelled;
        // Claim already set Running. Do not overwrite an immediate pause request.
        if (status == AssistantRunStatus.Running) return Task.CompletedTask;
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
        db.AssistantRuns.AsNoTracking().AnyAsync(run => run.Id == runId && (run.CancelRequested || db.DisabledAi().Any()), cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantHistoryTurn>> LoadHistoryAsync(Guid conversationId, Guid beforeRunId, int maxTurns, CancellationToken cancellationToken) {
        // User messages have no RunId. Pair each earlier run with its own reply instead of
        // guessing pairs by adjacent timestamps, especially after a retry or concurrent send.
        var current = await db.AssistantRuns.AsNoTracking()
            .Where(run => run.Id == beforeRunId && run.ConversationId == conversationId)
            .Select(run => new { run.UserId, run.CreatedAt }).SingleOrDefaultAsync(cancellationToken);
        if (current is null) return [];
        var previous = await (
            from run in db.AssistantRuns.AsNoTracking()
            join reply in db.AssistantMessages.AsNoTracking() on run.AssistantMessageId equals reply.Id
            where run.UserId == current.UserId && run.ConversationId == conversationId && reply.ConversationId == conversationId
                && (run.CreatedAt < current.CreatedAt || run.CreatedAt == current.CreatedAt && run.Id.CompareTo(beforeRunId) < 0)
            orderby run.CreatedAt descending, run.Id descending
            select new { run.Id, run.Prompt, reply.Text })
            .Take(maxTurns).ToListAsync(cancellationToken);
        var ids = previous.Select(run => run.Id).ToArray();
        var cards = await db.AssistantProposals.AsNoTracking()
            .Where(card => ids.Contains(card.RunId) && card.UserId == current.UserId)
            .OrderBy(card => card.CreatedAt).ThenBy(card => card.Id)
            .Select(card => new { card.RunId, card.Action, card.Status, card.Summary, card.Result }).ToArrayAsync(cancellationToken);
        var byRun = cards.ToLookup(card => card.RunId, card => new AssistantCardState(card.Action, card.Status,
            card.Action != AssistantActionKind.Request ? null : card.Result is null ? card.Summary : $"{card.Summary}. Result: {card.Result}"));
        previous.Reverse();
        return previous.Select(run => new AssistantHistoryTurn(run.Prompt, run.Text, run.Id, byRun[run.Id].ToArray())).ToArray();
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
