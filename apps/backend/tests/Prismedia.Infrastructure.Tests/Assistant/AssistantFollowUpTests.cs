using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Domain.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Entities;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantFollowUpTests {
    [Fact]
    public async Task PrivateTasksSurvivePauseResumeAndRetryWithoutLosingUsage() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new UserRow { Id = owner, Username = "owner", NormalizedUsername = "OWNER", DisplayName = "Owner", CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();
        var chats = new EfAssistantConversationStore(db, TimeProvider.System);
        var runs = new EfAssistantRunStore(db, TimeProvider.System);
        var tasks = new EfAssistantTaskStore(db, runs);
        var turn = new NewAssistantChatTurn(owner, null, "Check this series", Guid.NewGuid(), null, 14, false,
            AssistantAutonomyLevel.Investigate, AssistantRunBudget.Investigation, AdditionalContextEntityIds: [Guid.NewGuid(), Guid.NewGuid()]);
        var chat = (await chats.StartTurnAsync(turn, default))!;
        var id = chat.RunId;
        Assert.False(await tasks.PauseAsync(Guid.NewGuid(), id, default));
        Assert.True(await tasks.PauseAsync(owner, id, default));
        Assert.Null(await runs.ClaimNextAsync("test", default));
        Assert.False(await tasks.ResumeAsync(Guid.NewGuid(), id, default));
        Assert.True(await tasks.ResumeAsync(owner, id, default));
        Assert.False(await tasks.ResumeAsync(owner, id, default));
        Assert.Equal(id, (await runs.ClaimNextAsync("test", default))!.RunId);
        Assert.True(await tasks.PauseAsync(owner, id, default));
        var tool = AssistantToolKind.FindTitles.ToCode();
        var data = JsonSerializer.SerializeToElement(new { secret = "payload withheld" });
        var usage = new AssistantUsageEvent(1, 1, 1000, 200, "Test", "model", [], 0.0002m, false, 500);
        await runs.AppendAsync(id, [
            AssistantRunEventDraft.Of(AssistantEventKind.ToolCall, new AssistantToolCallEvent("c", tool, data)),
            AssistantRunEventDraft.Of(AssistantEventKind.ToolResult, new AssistantToolResultEvent("c", tool, data, null)),
            AssistantRunEventDraft.Of(AssistantEventKind.Usage, usage)
        ], default);
        await runs.CompleteMessageAsync(id, "Partial answer", new AssistantRunUsage(1, 1, 1000, 200, TimeSpan.Zero), default);
        await runs.RecordStatusAsync(id, AssistantRunStatus.Paused, null, default);
        Assert.Empty(await tasks.ListAsync(Guid.NewGuid(), default));
        Assert.Empty(await tasks.ListAsync(owner, default));
        Assert.Empty(await chats.ListAsync(owner, 50, default));
        Assert.Null(await chats.GetAsync(owner, chat.ConversationId, default));
        Assert.False(await chats.CanReadRunAsync(owner, id, false, default));
        Assert.True(await chats.CanReadRunAsync(owner, id, true, default));
        Assert.False(await chats.CanReadRunAsync(Guid.NewGuid(), id, true, default));
        Assert.NotNull(await chats.GetAsync(owner, chat.ConversationId, default, showNsfw: true));
        var view = Assert.Single(await tasks.ListAsync(owner, default, showNsfw: true));
        Assert.Equal(32, view.MaxModelCalls);
        Assert.NotNull(Assert.Single(view.Steps).FinishedAt);
        Assert.DoesNotContain("payload withheld", JsonSerializer.Serialize(view));
        Assert.True(await tasks.ResumeAsync(owner, id, default));
        var continued = (await runs.ClaimNextAsync("other", default))!;
        Assert.Equal(turn.ContextEntityId, continued.ContextEntityId);
        Assert.Equal(turn.AdditionalContextEntityIds, continued.AdditionalContextEntityIds);
        Assert.Equal(usage.EstimatedUsd, continued.Checkpoint!.Usage.EstimatedUsd);
        Assert.Equal(tool, Assert.Single(continued.Checkpoint.CompletedTools));
        await runs.SetStatusAsync(id, AssistantRunStatus.Completed, null, default);
        Assert.Null(await chats.StartTurnAsync(turn with { ConversationId = chat.ConversationId, HideNsfw = true }, default));
        Assert.Null(await chats.RetryTurnAsync(new RetryAssistantTurn(owner, chat.ConversationId, null, true, turn.Autonomy, turn.Budget, null, false), default));
        var retry = await chats.RetryTurnAsync(new RetryAssistantTurn(owner, chat.ConversationId, null, false, turn.Autonomy, turn.Budget, null, false), default);
        var replacement = retry!.Value.Started!.RunId;
        Assert.Equal(turn.AdditionalContextEntityIds, (await db.AssistantRuns.FindAsync(replacement))!.AdditionalContextEntityIds);
        Assert.True(await chats.RequestCancelAsync(owner, replacement, default));
        var events = await runs.ReadEventsAsync(replacement, 0, default);
        Assert.Equal(AssistantEventKind.PriorUsage, events.First().Kind);
        Assert.Equal(usage.EstimatedUsd, events.First().Payload.GetProperty("knownUsd").GetDecimal());
        Assert.Equal(AssistantEventKind.Status, events.Last().Kind);
    }

    [Fact]
    public async Task FollowUpsRecoverCurrentCardStatesAndOriginalPositionsWithCurrentVisibility() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new UserRow { Id = owner, Username = "owner", NormalizedUsername = "OWNER", DisplayName = "Owner", CreatedAt = now, UpdatedAt = now });
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var collection = Guid.NewGuid();
        db.CollectionDetails.Add(new CollectionDetailRow { EntityId = collection, OwnerUserId = owner });
        db.Entities.AddRange(
            new EntityRow { Id = collection, KindCode = EntityKind.Collection.ToCode(), Title = "Owner only", CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = first, KindCode = EntityKind.Movie.ToCode(), Title = "Private", IsNsfw = true, CreatedAt = now, UpdatedAt = now },
            new EntityRow { Id = second, KindCode = EntityKind.Movie.ToCode(), Title = "Current", CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();
        var conversations = new EfAssistantConversationStore(db, TimeProvider.System);
        var runs = new EfAssistantRunStore(db, TimeProvider.System);
        var proposals = new EfAssistantProposalStore(db, TimeProvider.System);
        var turn = new NewAssistantChatTurn(owner, null, "Show my shelf", null, null, null, false, AssistantAutonomyLevel.Investigate, AssistantRunBudget.ChatTurn);
        var prior = (await conversations.StartTurnAsync(turn, default))!;
        var result = new AssistantToolResultEvent("shelf", AssistantToolKind.RecentlyAdded.ToCode(),
            JsonSerializer.SerializeToElement(new { secret = "old data" }), null, [first, second]);
        await runs.AppendAsync(prior.RunId, [AssistantRunEventDraft.Of(AssistantEventKind.ToolResult, result)], default);
        await runs.CompleteMessageAsync(prior.RunId, "Here it is.", AssistantRunUsage.None, default);
        await runs.SetStatusAsync(prior.RunId, AssistantRunStatus.Completed, null, default);
        var card = new AssistantProposal(Guid.NewGuid(), prior.RunId, owner, AssistantActionKind.SetFavorite, "A private title", [],
            new(), AssistantProposalStatus.Pending, null);
        await proposals.AddAsync(card, default);
        Assert.False(await conversations.CanReadProposalAsync(owner, card.Id, false, default));
        Assert.True(await conversations.CanReadProposalAsync(owner, card.Id, true, default));
        var safe = (await conversations.StartTurnAsync(turn with { HideNsfw = true }, default))!;
        Assert.Equal(safe.ConversationId, Assert.Single(await conversations.ListAsync(owner, 1, default)).Id);
        Assert.NotNull(await conversations.GetAsync(owner, safe.ConversationId, default));
        await proposals.TransitionAsync(card.Id, card.Status, AssistantProposalStatus.Declined, null, default);
        var current = (await conversations.StartTurnAsync(turn with { ConversationId = prior.ConversationId, Text = "The second one" }, default))!;
        var history = Assert.Single(await runs.LoadHistoryAsync(prior.ConversationId, current.RunId, 6, default));
        Assert.Equal(turn.Text, history.UserText);
        Assert.Equal("Here it is.", history.AssistantText);
        Assert.Equal(AssistantProposalStatus.Declined, Assert.Single(history.Cards).Status);
        Assert.Empty(await runs.LoadHistoryAsync(Guid.NewGuid(), current.RunId, 6, default));
        var reader = new EfAssistantCatalogReader(db, new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin()), TestUserContext.Admin());
        Assert.Equal(second, Assert.Single(await reader.ReadContextAsync([first, collection, second], true, default)).Id);
        var asOwner = new EfAssistantCatalogReader(db, new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin(owner)), TestUserContext.Admin(owner));
        Assert.Equal(collection, Assert.Single(await asOwner.VisibleAsync([collection], true, default)));
        Assert.Empty(await reader.RecallAsync(prior.RunId, Guid.NewGuid(), true, default));
        var list = Assert.Single(await reader.RecallAsync(history.RunId, owner, true, default));
        Assert.Null(list.Items[0]);
        Assert.Equal(second, list.Items[1]!.Id);
        Assert.Equal("Current", list.Items[1]!.Title);
    }
}
