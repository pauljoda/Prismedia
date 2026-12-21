using System.Text.Json;
using Prismedia.Application.Assistant;
using Prismedia.Application.Assistant.Tools;
using Prismedia.Contracts.Assistant;
using Prismedia.Domain.Entities;
using Prismedia.Infrastructure.Assistant;
using Prismedia.Infrastructure.Persistence.Entities;

namespace Prismedia.Infrastructure.Tests.Assistant;

public sealed class AssistantActivityTests {
    [Fact]
    public async Task ReadsAcrossChatsAndBackgroundWorkWithPagedVisibleChangesOnly() {
        await using var database = await PostgresTestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        var admin = TestUserContext.Admin();
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var reader = new EfAssistantActivityReader(db, admin, new(db, admin), TimeProvider.System);
        db.Users.Add(new() { Id = admin.UserId, Username = "admin", NormalizedUsername = "ADMIN", Enabled = true, Role = UserRole.Admin });
        var book = new EntityRow { Id = Guid.NewGuid(), Title = "Lighthouse", KindCode = EntityKind.Book.ToCode(), CreatedAt = now, UpdatedAt = now };
        var hidden = new EntityRow { Id = Guid.NewGuid(), Title = "Private", KindCode = EntityKind.Book.ToCode(), IsNsfw = true, CreatedAt = now, UpdatedAt = now };
        db.Entities.AddRange(book, hidden);
        foreach (var entity in new[] { book, hidden }) {
            db.MetadataReviews.Add(new() { Id = Guid.NewGuid(), EntityId = entity.Id, At = now.AddDays(-1), Version = now,
                UndoneAt = now, Description = "Secret description", Classification = "Secret rating" });
        }
        db.SeriesOptimizations.Add(new() { SeriesId = book.Id, UserId = admin.UserId, HideNsfw = true, NextCheck = now });
        db.SeriesOptimizationEvents.Add(new() { Id = Guid.NewGuid(), SeriesId = book.Id, UserId = admin.UserId, At = now, Description = "No confident match",
            ReportJson = JsonSerializer.Serialize(new SeriesOptimizationReport(12, 8, [], null, [], "4 releases considered", null, null)) });
        db.EpisodeUpgrades.Add(new() { ChildId = Guid.NewGuid(), SeriesId = book.Id, EpisodeId = book.Id,
            CreatedAt = now.AddDays(-10), InstalledAt = now.AddDays(-8), RestoredAt = now,
            ReceiptJson = JsonSerializer.Serialize(new EpisodeRecovery.Receipt(Guid.NewGuid(), Guid.NewGuid(), "Secret path",
                "Secret original", "Secret replacement", null, 1, 1, 60, new(true, "Passed", [new("Display", "480p → 720p", true)]))) });
        db.Set<ContentInspectionRow>().Add(new() { EntityId = book.Id, Finding = "Missing chapter", CheckedAt = now });
        for (var i = 0; i < 23; i++) db.Set<ContentRetryRow>().Add(new() { EntityId = book.Id, AttemptId = Guid.NewGuid(),
            At = now, Found = true, Result = $"Search {i}", Query = "Secret search" });
        foreach (var hide in new[] { true, false }) {
            var chat = Guid.NewGuid();
            var run = Guid.NewGuid();
            db.AssistantConversations.Add(new() { Id = chat, UserId = admin.UserId, CreatedAt = now, UpdatedAt = now });
            db.AssistantRuns.Add(new() { Id = run, ConversationId = chat, UserId = admin.UserId, CreatedAt = now,
                AssistantMessageId = Guid.NewGuid(), HideNsfw = hide, Status = AssistantRunStatus.Completed, Prompt = "Secret prompt" });
            db.AssistantProposals.Add(new() { Id = Guid.NewGuid(), RunId = run, UserId = admin.UserId, CreatedAt = now,
                Action = AssistantActionKind.SetFavorite, Status = AssistantProposalStatus.Applied, Summary = "Secret summary",
                TargetsJson = JsonSerializer.Serialize(new[] { new { entityId = book.Id, title = "Old label", kind = book.KindCode } }) });
        }
        await db.SaveChangesAsync();
        var first = await reader.ReadAsync(new(), true, default);
        Assert.Equal(29, first.Total);
        Assert.Equal(4, first.Counts.Sum(c => c.Changes));
        var next = await reader.ReadAsync(new(Offset: first.Items.Count, AsOf: first.AsOf), true, default);
        var items = first.Items.Concat(next.Items).ToList();
        Assert.Equal(29, items.Distinct().Count());
        Assert.DoesNotContain("Secret", JsonSerializer.Serialize(items));
        Assert.DoesNotContain(items, item => item.Title == hidden.Title);
        Assert.Contains(items, item => item.Title == book.Title && item.ConversationId != null);
        Assert.Contains(items, item => item.Detail == "Original restored");
        Assert.Contains(items, item => item.Detail.Contains("Undone"));
        Assert.Contains(items, item => item.Detail.Contains("8 of 12 attached") && item.Detail.Contains("4 releases considered") && !item.Changed);
        var all = await reader.ReadAsync(new(Days: 0, ChangesOnly: true), true, default);
        Assert.Equal(5, all.Total);
        Assert.Contains(all.Items, item => item.Detail.Contains("480p → 720p"));
        Assert.DoesNotContain("Secret", JsonSerializer.Serialize(all));
        Assert.All(all.Items, item => Assert.True(item.Changed));
        var member = TestUserContext.Member();
        var personal = await new EfAssistantActivityReader(db, member, new(db, member), TimeProvider.System).ReadAsync(new(), true, default);
        Assert.False(personal.IncludesBackground);
        Assert.Single(personal.Items);
        var stranger = TestUserContext.MemberAs(Guid.NewGuid());
        Assert.Empty((await new EfAssistantActivityReader(db, stranger, new(db, stranger), TimeProvider.System).ReadAsync(new(), false, default)).Items);
        var tool = new ReadActivityTool(reader);
        var result = await tool.InvokeAsync(JsonSerializer.SerializeToElement(new { source = AssistantActivitySource.Metadata.ToCode() }),
            new(Guid.NewGuid(), admin.UserId, new(AssistantAutonomyLevel.Investigate, true, true), true, null,
                new HashSet<AssistantEgressCategory> { AssistantEgressCategory.Metadata }), default);
        Assert.Null(result.Error);
        Assert.Equal(2, result.Output.Deserialize<AssistantActivityPage>(AssistantJson.Options)!.Total);
        Assert.Contains("description", result.ModelText);
        Assert.DoesNotContain("Secret", result.ModelText);
    }
}
