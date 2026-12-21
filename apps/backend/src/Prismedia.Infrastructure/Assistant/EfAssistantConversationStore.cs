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
            conversation = await db.VisibleChats(turn.UserId, !turn.HideNsfw).FirstOrDefaultAsync(item => item.Id == existing, cancellationToken);
            if (conversation is null) return null;
            if (await db.AssistantRuns.AnyAsync(run => run.ConversationId == existing &&
                (run.Status == AssistantRunStatus.Paused || run.Status == AssistantRunStatus.Pausing || run.Status == AssistantRunStatus.Running ||
                 run.Status == AssistantRunStatus.Queued), cancellationToken))
                throw new AssistantRunException("Resume or stop this conversation’s open task before sending another message.");
            conversation.UpdatedAt = now;
        } else {
            conversation = new AssistantConversationRow {
                Id = Guid.CreateVersion7(), UserId = turn.UserId, CreatedAt = now, UpdatedAt = now,
                Title = turn.Text.Length > TitleLength ? turn.Text[..(TitleLength - 1)].TrimEnd() + "…" : turn.Text
            };
            db.AssistantConversations.Add(conversation);
        }
        if (turn.ChangeSelection) Select(conversation, turn.Selection);
        await PinPersonalDefault(conversation, turn.UserId, cancellationToken);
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
            AttachmentsJson = turn.Attachments == null ? null : JsonSerializer.Serialize(turn.Attachments, AssistantJson.Options),
            AdditionalContextEntityIds = turn.AdditionalContextEntityIds,
            ContextEntityId = turn.ContextEntityId, ContextRoute = turn.ContextRoute, ContextPositionSeconds = turn.ContextPositionSeconds,
            HideNsfw = turn.HideNsfw, Autonomy = turn.Autonomy,
            ProviderId = conversation.ModelProviderId, Model = conversation.Model, ReasoningEffort = conversation.ReasoningEffort,
            BudgetJson = JsonSerializer.Serialize(turn.Budget, AssistantJson.Options), CreatedAt = now
        });
        await db.SaveChangesAsync(cancellationToken);
        return new AssistantChatStart(conversation.Id, userMessage.Id, assistantMessage.Id, runId);
    }

    /// <inheritdoc />
    public async Task<(AssistantChatStart? Started, string? Error)?> RetryTurnAsync(RetryAssistantTurn turn, CancellationToken cancellationToken) {
        var conversation = await db.VisibleChats(turn.UserId, !turn.HideNsfw).FirstOrDefaultAsync(item => item.Id == turn.ConversationId, cancellationToken);
        if (conversation is null) return null;
        if (await db.AssistantRuns.AnyAsync(run => run.ConversationId == conversation.Id &&
                (run.Status == AssistantRunStatus.Queued || run.Status == AssistantRunStatus.Running || run.Status == AssistantRunStatus.AwaitingApproval || run.Status == AssistantRunStatus.Pausing || run.Status == AssistantRunStatus.Paused), cancellationToken)) {
            return (null, "Wait for the current reply to finish, or stop it.");
        }
        var lastUser = await db.AssistantMessages.Where(message => message.ConversationId == conversation.Id && message.Role == AssistantMessageRole.User)
            .OrderByDescending(message => message.CreatedAt).ThenByDescending(message => message.Id).FirstOrDefaultAsync(cancellationToken);
        if (lastUser is null) return (null, "There is no message to answer.");

        var later = await db.AssistantMessages.Where(message => message.ConversationId == conversation.Id && message.CreatedAt > lastUser.CreatedAt)
            .ToArrayAsync(cancellationToken);
        var laterRunIds = later.Where(message => message.RunId is not null).Select(message => message.RunId!.Value).ToArray();
        var previous = await db.AssistantRuns.AsNoTracking().Where(run => laterRunIds.Contains(run.Id))
            .OrderBy(run => run.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (await db.AssistantProposals.AnyAsync(card => laterRunIds.Contains(card.RunId), cancellationToken))
            return (null, "This reply has approval cards. Send a follow-up to preserve their history and Undo.");
        var spend = new AssistantSpend(0, 0, 0, false, ModelCalls: 0, PlanTokens: 0);
        foreach (var oldId in laterRunIds) {
            var events = await db.AssistantRunEvents.AsNoTracking().Where(item => item.RunId == oldId &&
                (item.Kind == AssistantEventKind.Usage || item.Kind == AssistantEventKind.PriorUsage))
                .OrderBy(item => item.Sequence).ToArrayAsync(cancellationToken);
            if (events.LastOrDefault(item => item.Kind == AssistantEventKind.PriorUsage) is { } past)
                spend = JsonSerializer.Deserialize<AssistantSpend>(past.PayloadJson, AssistantJson.Options)!;
            if (events.LastOrDefault(item => item.Kind == AssistantEventKind.Usage) is { } latest)
                spend = JsonSerializer.Deserialize<AssistantUsageEvent>(latest.PayloadJson, AssistantJson.Options)!.AddTo(spend);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AssistantRuns.Where(run => laterRunIds.Contains(run.Id)).ExecuteDeleteAsync(cancellationToken);
        db.AssistantMessages.RemoveRange(later);

        var now = clock.GetUtcNow();
        if (turn.Text is { } text) lastUser.Text = text;
        if (turn.ChangeSelection) Select(conversation, turn.Selection);
        await PinPersonalDefault(conversation, turn.UserId, cancellationToken);
        conversation.UpdatedAt = now;
        var runId = Guid.CreateVersion7();
        var assistantMessage = new AssistantMessageRow {
            Id = Guid.CreateVersion7(), ConversationId = conversation.Id, Role = AssistantMessageRole.Assistant, Text = string.Empty,
            RunId = runId, CreatedAt = now
        };
        db.AssistantMessages.Add(assistantMessage);
        db.AssistantRuns.Add(new AssistantRunRow {
            Id = runId, UserId = turn.UserId, ConversationId = conversation.Id, AssistantMessageId = assistantMessage.Id,
            Origin = AssistantRunOrigin.Chat, Status = AssistantRunStatus.Queued, Prompt = lastUser.Text,
            AttachmentsJson = previous?.AttachmentsJson,
            AdditionalContextEntityIds = previous?.AdditionalContextEntityIds,
            ContextEntityId = previous?.ContextEntityId, ContextRoute = previous?.ContextRoute, ContextPositionSeconds = previous?.ContextPositionSeconds,
            HideNsfw = turn.HideNsfw, Autonomy = turn.Autonomy,
            ProviderId = conversation.ModelProviderId, Model = conversation.Model, ReasoningEffort = conversation.ReasoningEffort,
            BudgetJson = previous?.BudgetJson ?? JsonSerializer.Serialize(turn.Budget, AssistantJson.Options), CreatedAt = now
        });
        db.AssistantRunEvents.Add(new AssistantRunEventRow {
            RunId = runId, Sequence = 1, Kind = AssistantEventKind.PriorUsage, CreatedAt = now,
            PayloadJson = JsonSerializer.Serialize(spend, AssistantJson.Options)
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (new AssistantChatStart(conversation.Id, lastUser.Id, assistantMessage.Id, runId), null);
    }

    /// <inheritdoc />
    public async Task<bool> RenameAsync(Guid userId, Guid conversationId, string title, CancellationToken cancellationToken) =>
        await db.AssistantConversations.Where(item => item.Id == conversationId && item.UserId == userId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Title, title), cancellationToken) > 0;

    private async Task PinPersonalDefault(AssistantConversationRow conversation, Guid userId, CancellationToken cancellationToken) {
        if (conversation.ModelProviderId is null) {
            // Pin personal defaults so sign-out or a later change of billing cannot reroute a chat.
            var plan = await (from choice in db.AssistantModelAssignments.AsNoTracking()
                join provider in db.AssistantProviders on choice.ProviderId equals provider.Id
                where choice.Role == AssistantModelRole.Chat && provider.Kind == AssistantProviderKind.ChatGpt
                    && provider.OwnerUserId == userId
                select choice).SingleOrDefaultAsync(cancellationToken);
            if (plan != null) Select(conversation, new(plan.ProviderId, plan.Model, plan.ReasoningEffort));
        }
    }

    private static void Select(AssistantConversationRow conversation, AssistantModelSelection? selection) {
        conversation.ModelProviderId = selection?.ProviderId;
        conversation.Model = selection?.Model;
        conversation.ReasoningEffort = selection?.ReasoningEffort;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AssistantConversationSummary>> ListAsync(Guid userId, int limit, CancellationToken cancellationToken, bool showNsfw = false) =>
        await db.VisibleChats(userId, showNsfw).AsNoTracking()
            .OrderByDescending(item => item.UpdatedAt).ThenByDescending(item => item.Id)
            .Take(limit)
            .Select(item => new AssistantConversationSummary(item.Id, item.Title, item.UpdatedAt))
            .ToArrayAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<AssistantStoredConversation?> GetAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken, bool showNsfw = false) {
        var visible = db.VisibleChats(userId, showNsfw);
        var conversation = await visible.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == conversationId, cancellationToken);
        if (conversation is null) return null;
        var messages = await (
            from message in db.AssistantMessages.AsNoTracking()
            where message.ConversationId == conversationId && visible.Any(chat => chat.Id == conversationId)
            join run in db.AssistantRuns.AsNoTracking() on message.RunId equals run.Id into runs
            from run in runs.DefaultIfEmpty()
            orderby message.CreatedAt, message.Id
            select new { message.Id, message.Role, message.Text, message.RunId, Status = run == null ? (AssistantRunStatus?)null : run.Status, message.CreatedAt })
            .ToArrayAsync(cancellationToken);
        var selection = conversation is { ModelProviderId: { } providerId, Model: { } model }
            ? new AssistantModelSelection(providerId, model, conversation.ReasoningEffort)
            : null;
        return new AssistantStoredConversation(conversation.Title, selection, messages.Select(item =>
            new AssistantStoredMessage(item.Id, item.Role.ToCode(), item.Text, item.RunId, item.Status, item.CreatedAt)).ToArray());
    }

    /// <inheritdoc />
    public Task<bool> CanReadRunAsync(Guid userId, Guid runId, bool showNsfw, CancellationToken token) =>
        db.VisibleRuns(userId, showNsfw).AnyAsync(run => run.Id == runId, token);

    /// <inheritdoc />
    public Task<bool> CanReadProposalAsync(Guid userId, Guid proposalId, bool showNsfw, CancellationToken token) {
        var runs = db.VisibleRuns(userId, showNsfw);
        return db.AssistantProposals.AnyAsync(p => p.Id == proposalId && p.UserId == userId && runs.Any(run => run.Id == p.RunId), token);
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken) =>
        await db.AssistantConversations.Where(item => item.Id == conversationId && item.UserId == userId).ExecuteDeleteAsync(cancellationToken) > 0;

    /// <inheritdoc />
    public async Task<bool> RequestCancelAsync(Guid userId, Guid runId, CancellationToken cancellationToken) {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var cancelledQueued = await db.AssistantRuns
            .Where(run => run.Id == runId && run.UserId == userId && (run.Status == AssistantRunStatus.Queued || run.Status == AssistantRunStatus.Paused))
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.Status, AssistantRunStatus.Cancelled)
                .SetProperty(run => run.CancelRequested, true).SetProperty(run => run.CompletedAt, now), cancellationToken);
        if (cancelledQueued > 0) {
            db.AssistantRunEvents.Add(new AssistantRunEventRow {
                RunId = runId, Sequence = (await db.AssistantRunEvents.Where(item => item.RunId == runId).MaxAsync(item => (long?)item.Sequence, cancellationToken) ?? 0) + 1, Kind = AssistantEventKind.Status, CreatedAt = now,
                PayloadJson = JsonSerializer.Serialize(new AssistantStatusEvent(AssistantRunStatus.Cancelled.ToCode(), "Cancelled."), AssistantJson.Options)
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        var changed = await db.AssistantRuns
            .Where(run => run.Id == runId && run.UserId == userId && (run.Status == AssistantRunStatus.Running || run.Status == AssistantRunStatus.Pausing))
            .ExecuteUpdateAsync(update => update.SetProperty(run => run.CancelRequested, true), cancellationToken) > 0;
        await transaction.CommitAsync(cancellationToken);
        return changed;
    }
}
