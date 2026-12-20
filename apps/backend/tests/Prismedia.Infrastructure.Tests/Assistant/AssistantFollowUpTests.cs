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
    public async Task FollowUpsRecoverCurrentCardStatesAndOriginalPositionsWithCurrentVisibility() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var owner = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        db.Users.Add(new UserRow { Id = owner, Username = "owner", NormalizedUsername = "OWNER", DisplayName = "Owner", CreatedAt = now, UpdatedAt = now });
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        db.Entities.AddRange(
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
        await proposals.TransitionAsync(card.Id, card.Status, AssistantProposalStatus.Declined, null, default);
        var current = (await conversations.StartTurnAsync(turn with { ConversationId = prior.ConversationId, Text = "The second one" }, default))!;
        var history = Assert.Single(await runs.LoadHistoryAsync(prior.ConversationId, current.RunId, 6, default));
        Assert.Equal(turn.Text, history.UserText);
        Assert.Equal("Here it is.", history.AssistantText);
        Assert.Equal(AssistantProposalStatus.Declined, Assert.Single(history.Cards).Status);
        Assert.Empty(await runs.LoadHistoryAsync(Guid.NewGuid(), current.RunId, 6, default));
        var reader = new EfAssistantCatalogReader(db, new EfEntityLibraryVisibilityFilter(db, TestUserContext.Admin()));
        Assert.Empty(await reader.RecallAsync(prior.RunId, Guid.NewGuid(), true, default));
        var list = Assert.Single(await reader.RecallAsync(history.RunId, owner, true, default));
        Assert.Null(list.Items[0]);
        Assert.Equal(second, list.Items[1]!.Id);
        Assert.Equal("Current", list.Items[1]!.Title);
    }
}
