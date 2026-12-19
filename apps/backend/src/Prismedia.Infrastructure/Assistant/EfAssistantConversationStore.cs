using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prismedia.Application.Assistant;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Persistence;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Assistant;

/// <summary>Private conversations. The owner is part of every lookup.</summary>
public sealed class EfAssistantConversationStore(PrismediaDbContext db, TimeProvider clock) : IAssistantConversationStore {
    private const int TitleLength = 80;

    /// <inheritdoc />
    public async Task<AssistantChatStart?> StartTurnAsync(NewAssistantChatTurn turn, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        AssistantConversationRow? conversation;
        if (turn.ConversationId is { } existing) {
            conversation = await db.AssistantConversations.FirstOrDefaultAsync(item => item.Id == existing && item.UserId == turn.UserId, cancellationToken);
            if (conversation is null) return null;
            conversation.UpdatedAt = now;
        } else {
            conversation = new AssistantConversationRow {
                Id = Guid.CreateVersion7(), UserId = turn.UserId, CreatedAt = now, UpdatedAt = now,
                Title = turn.Text.Length > TitleLength ? turn.Text[..(TitleLength - 1)].TrimEnd() + "…" : turn.Text
            };
            db.AssistantConversations.Add(conversation);
        }
        var runId = Guid.CreateVersion7();
        var userMessage = new AssistantMessageRow {
            Id = Guid.CreateVersion7(), ConversationId = conversation.Id, Role = AssistantMessageRole.User, Text = turn.Text, CreatedAt = now
        };
        var assistantMessage = new AssistantMessageRow {
            Id = Guid.CreateVersion7(), ConversationId = conversation.Id, Role = AssistantMessageRole.Assistant, Text = string.Empty,
            RunId = runId, CreatedAt = now.AddMilliseconds(1)
        };
        db.AssistantMessages.AddRange(userMessage, assistantMessage);
        db.AssistantRuns.Add(new AssistantRunRow {
            Id = runId, UserId = turn.UserId, ConversationId = conversation.Id, AssistantMessageId = assistantMessage.Id,
            Origin = AssistantRunOrigin.Chat, Status = AssistantRunStatus.Queued, Prompt = turn.Text,
            ContextEntityId = turn.ContextEntityId, ContextRoute = turn.ContextRoute, ContextPositionSeconds = turn.ContextPositionSeconds,
            HideNsfw = turn.HideNsfw, Autonomy = turn.Autonomy,
            BudgetJson = JsonSerializer.Serialize(turn.Budget, AssistantJson.Options), CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
        return new AssistantChatStart(conversation.Id, userMessage.Id, assistantMessage.Id, runId);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(Guid userId, int limit, CancellationToken cancellationToken) =>
        await db.AssistantConversations.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.UpdatedAt).ThenByDescending(item => item.Id)
            .Take(limit)
            .Select(item => new AssistantConversationSummary(item.Id, item.Title, item.UpdatedAt))
            .ToArrayAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<(string Title, IReadOnlyList<AssistantStoredMessage> Messages)?> GetAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken) {
        var conversation = await db.AssistantConversations.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == conversationId && item.UserId == userId, cancellationToken);
        if (conversation is null) return null;
        var messages = await (
            from message in db.AssistantMessages.AsNoTracking()
            where message.ConversationId == conversationId
            join run in db.AssistantRuns.AsNoTracking() on message.RunId equals run.Id into runs
            from run in runs.DefaultIfEmpty()
            orderby message.CreatedAt, message.Id
            select new { message.Id, message.Role, message.Text, message.RunId, Status = run == null ? (AssistantRunStatus?)null : run.Status, message.CreatedAt })
            .ToArrayAsync(cancellationToken);
        return (conversation.Title, messages.Select(item =>
            new AssistantStoredMessage(item.Id, item.Role.ToCode(), item.Text, item.RunId, item.Status, item.CreatedAt)).ToArray());
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken) =>
        await db.AssistantConversations.Where(item => item.Id == conversationId && item.UserId == userId).ExecuteDeleteAsync(cancellationToken) > 0;

    /// <inheritdoc />
    public async Task<bool> RequestCancelAsync(Guid userId, Guid runId, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        var cancelledQueued = await db.AssistantRuns
            .Where(run => run.Id == runId && run.UserId == userId && run.Status == AssistantRunStatus.Queued)
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, AssistantRunStatus.Cancelled)
                .SetProperty(run => run.CancelRequested, true).SetProperty(run => run.CompletedAt, now), cancellationToken);
        if (cancelledQueued > 0) {
            db.AssistantRunEvents.Add(new AssistantRunEventRow {
                RunId = runId, Sequence = 1, Kind = AssistantEventKind.Status, CreatedAt = now,
                PayloadJson = JsonSerializer.Serialize(new AssistantStatusEvent(AssistantRunStatus.Cancelled.ToCode(), "Cancelled."), AssistantJson.Options)
            });
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        return await db.AssistantRuns
            .Where(run => run.Id == runId && run.UserId == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.CancelRequested, true), cancellationToken) > 0;
    }
}
